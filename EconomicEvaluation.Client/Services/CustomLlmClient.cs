using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services.Logging;
using EconomicEvaluation.Client.ViewModels;

namespace EconomicEvaluation.Client.Services;

/// <summary>
/// custom模式下的自定义大语言模型直连客户端。
/// 客户端直接调用提供商API进行流式对话，支持：
/// - Ollama（/api/chat，NDJSON逐行返回）
/// - DifyChat（/v1/chat-messages，SSE流式）
/// - OpenAI兼容提供商（OpenAICompatible/DeepSeek/Qwen等，/v1/chat/completions，SSE流式）
/// DifyWorkflow 暂不支持对话，调用时抛出明确异常。
/// </summary>
public sealed class CustomLlmClient
{
    // 开始流出前的最大重试次数（指数退避 1s、2s）
    private const int MaxConnectRetries = 2;

    /// <summary>
    /// 向自定义提供商发送对话请求，流式回调分片，返回完整文本。
    /// </summary>
    /// <param name="config">自定义配置（提供商、BaseUrl、Model、ApiKey等）</param>
    /// <param name="messages">消息列表，元素为(角色, 内容)，角色为 system/user/assistant</param>
    /// <param name="onChunk">分片回调，可能来自后台线程</param>
    /// <param name="timeoutSeconds">单次请求总超时（含流式读取）</param>
    /// <param name="ct">取消令牌</param>
    public async Task<string> StreamChatAsync(
        CustomChatLlmConfig config,
        List<(string Role, string Content)> messages,
        Action<string>? onChunk,
        double timeoutSeconds,
        CancellationToken ct = default)
    {
        if (config == null)
            throw new ArgumentNullException(nameof(config));
        if (messages == null || messages.Count == 0)
            throw new ArgumentException("消息列表不能为空", nameof(messages));

        var provider = (config.Provider ?? "").Trim();
        if (string.Equals(provider, "DifyWorkflow", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Dify 工作流暂不支持对话与自动填充，请切换 DifyChat 或其他提供商");

        var baseUrl = ResolveBaseUrl(config);
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("请先在模型设置中填写 BaseUrl");

        var model = (config.Model ?? "").Trim();
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("请先在模型设置中填写模型名称");

        if (timeoutSeconds <= 0)
            timeoutSeconds = 300;

        var sw = Stopwatch.StartNew();
        ClientLogger.Info(
            "custom_llm.request",
            data: new JsonObject
            {
                ["provider"] = provider,
                ["model"] = model,
                ["messageCount"] = messages.Count
            },
            category: "llm",
            username: UserSession.Username);

        try
        {
            var result = await DispatchWithRetryAsync(config, provider, baseUrl, model, messages, onChunk, timeoutSeconds, ct);
            sw.Stop();
            ClientLogger.Info(
                "custom_llm.response",
                data: new JsonObject
                {
                    ["provider"] = provider,
                    ["model"] = model,
                    ["length"] = result?.Length ?? 0,
                    ["elapsedMs"] = sw.ElapsedMilliseconds
                },
                category: "llm",
                username: UserSession.Username);
            return result;
        }
        catch (Exception ex)
        {
            ClientLogger.Error(
                "custom_llm.error",
                ex,
                ex.Message,
                data: new JsonObject
                {
                    ["provider"] = provider,
                    ["model"] = model
                },
                category: "llm",
                username: UserSession.Username);
            throw;
        }
    }

    private static async Task<string> DispatchWithRetryAsync(
        CustomChatLlmConfig config,
        string provider,
        string baseUrl,
        string model,
        List<(string Role, string Content)> messages,
        Action<string>? onChunk,
        double timeoutSeconds,
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var emitted = false;
            void Emit(string chunk)
            {
                emitted = true;
                onChunk?.Invoke(chunk);
            }

            try
            {
                if (string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase))
                    return await StreamOllamaAsync(baseUrl, model, messages, Emit, timeoutSeconds);

                if (string.Equals(provider, "DifyChat", StringComparison.OrdinalIgnoreCase))
                    return await StreamDifyChatAsync(config, baseUrl, messages, Emit, timeoutSeconds);

                return await StreamOpenAiCompatibleAsync(baseUrl, model, messages, config.ApiKey, Emit, timeoutSeconds);
            }
            catch (HttpRequestException) when (attempt <= MaxConnectRetries && !emitted)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), ct);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt <= MaxConnectRetries && !emitted)
            {
                // HttpClient 超时表现为 TaskCanceledException；外部取消时不重试
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), ct);
            }
        }
    }

    private static async Task<string> StreamOllamaAsync(
        string baseUrl, string model, List<(string Role, string Content)> messages,
        Action<string> onChunk, double timeoutSeconds)
    {
        using var http = CreateHttpClient(baseUrl, timeoutSeconds);

        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = true,
            ["messages"] = BuildMessageArray(messages)
        };

        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("api/chat", content);
        await EnsureSuccessAsync(response, "Ollama");

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var sb = new StringBuilder();
        while (true)
        {
            var line = await reader.ReadLineAsync();
            if (line == null)
                break;

            var trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;

            JsonNode? node;
            try
            {
                node = JsonNode.Parse(trimmed);
            }
            catch (JsonException)
            {
                continue;
            }

            var obj = node as JsonObject;
            if (obj == null)
                continue;

            var error = GetString(obj, "error");
            if (!string.IsNullOrWhiteSpace(error))
                throw new HttpRequestException($"Ollama 返回错误: {error}");

            var messageObj = obj["message"] as JsonObject;
            var delta = GetString(messageObj, "content");
            if (!string.IsNullOrEmpty(delta))
            {
                sb.Append(delta);
                onChunk(delta);
            }

            if (GetBool(obj, "done"))
                break;
        }

        return sb.ToString();
    }

    private static async Task<string> StreamDifyChatAsync(
        CustomChatLlmConfig config, string baseUrl, List<(string Role, string Content)> messages,
        Action<string> onChunk, double timeoutSeconds)
    {
        // Dify 对话接口为单条 query：取最后一条 user 消息作为 query，
        // 存在 system 消息时前置拼接；多轮上下文由 Dify 的 conversation_id 机制管理。
        var query = string.Empty;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(messages[i].Role, "user", StringComparison.OrdinalIgnoreCase))
            {
                query = messages[i].Content;
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(query) && messages.Count > 0)
            query = messages[messages.Count - 1].Content;

        var systemParts = new List<string>();
        foreach (var (role, msgContent) in messages)
        {
            if (string.Equals(role, "system", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(msgContent))
                systemParts.Add(msgContent);
        }
        if (systemParts.Count > 0)
            query = string.Join("\n", systemParts) + "\n\n" + query;

        var user = !string.IsNullOrWhiteSpace(config.DifyUser)
            ? config.DifyUser
            : (string.IsNullOrWhiteSpace(UserSession.Username) ? "user" : UserSession.Username);

        using var http = CreateHttpClient(baseUrl, timeoutSeconds);
        if (!string.IsNullOrWhiteSpace(config.ApiKey))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey.Trim());

        var body = new JsonObject
        {
            ["query"] = query,
            ["user"] = user,
            ["response_mode"] = "streaming",
            ["inputs"] = new JsonObject(),
            ["conversation_id"] = config.DifyConversationId ?? string.Empty
        };

        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("v1/chat-messages", content);
        await EnsureSuccessAsync(response, "Dify");

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var sb = new StringBuilder();
        while (true)
        {
            var line = await reader.ReadLineAsync();
            if (line == null)
                break;

            var trimmed = line.Trim();
            if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            var payload = trimmed.Substring(5).Trim();
            if (payload.Length == 0)
                continue;
            if (string.Equals(payload, "[DONE]", StringComparison.OrdinalIgnoreCase))
                break;

            JsonNode? node;
            try
            {
                node = JsonNode.Parse(payload);
            }
            catch (JsonException)
            {
                continue;
            }

            var obj = node as JsonObject;
            if (obj == null)
                continue;

            var evt = GetString(obj, "event");
            if (string.Equals(evt, "error", StringComparison.OrdinalIgnoreCase))
                throw new HttpRequestException($"Dify 返回错误: {GetString(obj, "message") ?? GetString(obj, "code")}");

            var answer = GetString(obj, "answer");
            if (!string.IsNullOrEmpty(answer))
            {
                sb.Append(answer);
                onChunk(answer);
            }

            if (string.Equals(evt, "message_end", StringComparison.OrdinalIgnoreCase))
                break;
        }

        return sb.ToString();
    }

    private static async Task<string> StreamOpenAiCompatibleAsync(
        string baseUrl, string model, List<(string Role, string Content)> messages,
        string? apiKey, Action<string> onChunk, double timeoutSeconds)
    {
        using var http = CreateHttpClient(baseUrl, timeoutSeconds);
        if (!string.IsNullOrWhiteSpace(apiKey))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = true,
            ["messages"] = BuildMessageArray(messages)
        };

        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync("v1/chat/completions", content);
        await EnsureSuccessAsync(response, "模型服务");

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var sb = new StringBuilder();
        while (true)
        {
            var line = await reader.ReadLineAsync();
            if (line == null)
                break;

            var trimmed = line.Trim();
            if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            var payload = trimmed.Substring(5).Trim();
            if (payload.Length == 0)
                continue;
            if (string.Equals(payload, "[DONE]", StringComparison.OrdinalIgnoreCase))
                break;

            JsonNode? node;
            try
            {
                node = JsonNode.Parse(payload);
            }
            catch (JsonException)
            {
                continue;
            }

            var obj = node as JsonObject;
            if (obj == null)
                continue;

            var errorObj = obj["error"] as JsonObject;
            if (errorObj != null)
                throw new HttpRequestException($"模型服务返回错误: {GetString(errorObj, "message")}");

            var choices = obj["choices"] as JsonArray;
            if (choices == null || choices.Count == 0)
                continue;

            var choiceObj = choices[0] as JsonObject;
            var delta = choiceObj?["delta"] as JsonObject;
            var text = GetString(delta, "content");
            if (!string.IsNullOrEmpty(text))
            {
                sb.Append(text);
                onChunk(text);
            }
        }

        return sb.ToString();
    }

    private static HttpClient CreateHttpClient(string baseUrl, double timeoutSeconds)
    {
        return new HttpClient
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };
    }

    private static JsonArray BuildMessageArray(List<(string Role, string Content)> messages)
    {
        var arr = new JsonArray();
        foreach (var (role, content) in messages)
        {
            arr.Add(new JsonObject
            {
                ["role"] = role,
                ["content"] = content ?? string.Empty
            });
        }
        return arr;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string providerLabel)
    {
        if (response.IsSuccessStatusCode)
            return;

        var bodyPreview = string.Empty;
        try
        {
            var body = await response.Content.ReadAsStringAsync();
            bodyPreview = Truncate(body ?? string.Empty, 500);
        }
        catch
        {
        }

        throw new HttpRequestException($"{providerLabel} 请求失败: {(int)response.StatusCode} {response.ReasonPhrase} {bodyPreview}".Trim());
    }

    private static string ResolveBaseUrl(CustomChatLlmConfig config)
    {
        var baseUrl = (config.BaseUrl ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(baseUrl))
            return baseUrl;

        var provider = (config.Provider ?? "").Trim();
        return provider switch
        {
            "DifyChat" or "DifyWorkflow" => "https://api.dify.ai",
            "Qwen" => "https://dashscope.aliyuncs.com/compatible-mode",
            "DeepSeek" => "https://api.deepseek.com",
            "Ollama" => "http://localhost:11434",
            _ => string.Empty
        };
    }

    private static string? GetString(JsonNode? node, string key)
    {
        if (node is JsonObject obj && obj[key] is JsonValue value)
        {
            try
            {
                return value.GetValue<string>();
            }
            catch
            {
                return null;
            }
        }
        return null;
    }

    private static bool GetBool(JsonObject obj, string key)
    {
        if (obj[key] is JsonValue value)
        {
            try
            {
                return value.GetValue<bool>();
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    private static string Truncate(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLen)
            return text ?? string.Empty;
        return text.Substring(0, maxLen) + "...";
    }
}