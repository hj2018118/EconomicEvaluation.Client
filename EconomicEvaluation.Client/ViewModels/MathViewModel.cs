using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Threading;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services;
using EconomicEvaluation.Client.Services.Logging;
using System.Net.Http;
using System.Net.Http.Headers;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Helpers;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.Json;
#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

namespace EconomicEvaluation.Client.ViewModels
{
    public partial class MathViewModel : ObservableObject
    {
        [ObservableProperty]
        private string _projectName = "未选择";

        [ObservableProperty]
        private string _workspaceTitle = "工作区";

        [ObservableProperty]
        private string _workspaceSubtitle = "项目概览 / 数据录入 / 智能分析";

        [ObservableProperty]
        private string _tokensStatus = "-";

        [ObservableProperty]
        private object? _currentProjectFile;

        [ObservableProperty]
        private object? _currentProjectData;

        private ProjectDocument? _projectDocument;
        public ProjectDocument? ProjectDocument => _projectDocument;

        [ObservableProperty]
        private long _tokensTotal = 0;

        [ObservableProperty]
        private long _tokensUsed = 0;

        [ObservableProperty]
        private long _tokensRemaining = 0;

        [ObservableProperty]
        private long _tokensBaseQuota = 0;

        [ObservableProperty]
        private long _tokensTempQuota = 0;

        [ObservableProperty]
        private DateTime? _tokensNextResetDate;

        [ObservableProperty]
        private DateTime? _tokensTempExpiryDate;

        [ObservableProperty]
        private DateTime? _tokensServiceEndDate;

        [ObservableProperty]
        private bool _isTokensPopupOpen;

        public double TokensUsedPercent => TokensTotal > 0 ? Math.Min((double)TokensUsed / TokensTotal * 100, 100) : 0;

        public string TokensUsedPercentText => TokensTotal > 0 ? $"{Math.Round(TokensUsedPercent, 1)}%" : "-";

        public string TokensNextResetDateText => TokensNextResetDate.HasValue ? TokensNextResetDate.Value.ToString("yyyy-MM-dd HH:mm") : "未设置";

        public string TokensTempExpiryDateText => TokensTempExpiryDate.HasValue ? TokensTempExpiryDate.Value.ToString("yyyy-MM-dd HH:mm") : "未知";

        public string TokensServiceEndDateText => TokensServiceEndDate.HasValue ? TokensServiceEndDate.Value.ToString("yyyy-MM-dd HH:mm") : "未设置";

        public IAsyncRelayCommand SignOutCommand { get; }
        public IAsyncRelayCommand<object?> OpenProjectCommand { get; }
        public IAsyncRelayCommand OpenHelpWebsiteCommand { get; }
        public IAsyncRelayCommand RefreshTokensCommand { get; }

        public event Action<string>? ProjectOpened;

        public Func<string, Action<string>?, Task<string>>? GetSendToLLMDelegate()
        {
            // 自动填充：custom模式直连提供商，server模式走 /LLM/autofill
            return async (prompt, onChunk) =>
            {
                var custom = TryGetCustomConfig();
                if (custom != null)
                {
                    var messages = new List<(string Role, string Content)> { ("user", prompt) };
                    return await new CustomLlmClient().StreamChatAsync(custom, messages, onChunk, Math.Max(GetRequestTimeoutSeconds(), 3600));
                }
                return await SendToLLMAsync(prompt, onChunk);
            };
        }

        /// <summary>
        /// 聊天流式委托：custom模式直连提供商，server模式走 /LLM/chat/stream（多角色消息）。
        /// </summary>
        public Func<List<(string Role, string Content)>, Action<string>?, Task<string>>? GetChatStreamDelegate()
        {
            return async (messages, onChunk) => await SendToChatStreamAsync(messages, onChunk);
        }

        public Func<string, Action<string>?, Task<string>>? GetSendToDocumentChatDelegate()
        {
            // 文档页Chat：custom模式直连提供商，server模式走 /LLM/chat/stream
            return async (prompt, onChunk) =>
            {
                var custom = TryGetCustomConfig();
                if (custom != null)
                {
                    var messages = new List<(string Role, string Content)> { ("user", prompt) };
                    return await new CustomLlmClient().StreamChatAsync(custom, messages, onChunk, GetRequestTimeoutSeconds());
                }
                return await SendToServerChatStreamAsync(new List<(string Role, string Content)> { ("user", prompt) }, onChunk);
            };
        }

        private static double GetRequestTimeoutSeconds()
        {
            var settings = Configuration.ConfigManager.Settings;
            return settings.RequestTimeoutSeconds <= 0 ? 300 : settings.RequestTimeoutSeconds;
        }

        /// <summary>
        /// 读取custom模式配置：非custom模式或配置不完整（缺少模型名）时返回null，回落服务器模式。
        /// </summary>
        private static CustomChatLlmConfig? TryGetCustomConfig()
        {
            try
            {
                var chatSettings = ChatLlmSettingsStore.Load(UserSession.Username);
                if (!string.Equals(chatSettings.Mode, "custom", StringComparison.OrdinalIgnoreCase))
                    return null;

                var provider = string.IsNullOrWhiteSpace(chatSettings.SelectedCustomProvider)
                    ? "OpenAICompatible"
                    : chatSettings.SelectedCustomProvider.Trim();

                var config = ChatLlmSettingsStore.LoadCustomConfig(UserSession.Username, provider);
                if (string.IsNullOrWhiteSpace(config.Model))
                {
                    ClientLogger.Warn(
                        "llm.custom_config_incomplete",
                        "自定义模型配置缺少模型名称，回落服务器模式",
                        new JsonObject { ["provider"] = provider },
                        category: "llm",
                        username: UserSession.Username);
                    return null;
                }

                return config;
            }
            catch (Exception ex)
            {
                ClientLogger.Warn(
                    "llm.custom_config_load_failed",
                    ex.Message,
                    category: "llm",
                    username: UserSession.Username);
                return null;
            }
        }

        private async Task<string> SendToLLMAsync(string prompt, Action<string>? onChunk)
        {
            var settings = Configuration.ConfigManager.Settings;
            var timeoutSeconds = settings.RequestTimeoutSeconds <= 0 ? 300 : settings.RequestTimeoutSeconds;
            try
            {
                var baseUrl = ServerEndpointResolver.GetServerBaseUrl(settings);
                var apiPath = ServerEndpointResolver.NormalizePath(settings.LlmChatCompletionPath, "/LLM/autofill");
                var isAutoFill = apiPath.Contains("/LLM/autofill", StringComparison.OrdinalIgnoreCase);
                var effectiveTimeoutSeconds = isAutoFill ? Math.Max(timeoutSeconds, 3600) : timeoutSeconds;
                var maxRetries = (onChunk == null && isAutoFill) ? 3 : 1;
                var projectKey = _projectDocument != null ? RuntimeOutputPaths.GetProjectKey(_projectDocument) : null;
                var callId = Guid.NewGuid().ToString("N");

                async Task<string> SendOnceAsync(bool allowSessionRefresh)
                {
                    var sw = Stopwatch.StartNew();
                    using var http = new HttpClient
                    {
                        BaseAddress = new Uri(baseUrl),
                        Timeout = TimeSpan.FromSeconds(effectiveTimeoutSeconds)
                    };

                    if (string.IsNullOrWhiteSpace(UserSession.Token))
                    {
                        await SessionAuthHelper.EnsureSessionAsync(forceRefresh: false, CancellationToken.None);
                    }

                    if (!string.IsNullOrEmpty(UserSession.Token))
                    {
                        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", UserSession.Token);
                    }

                    var providerId = await GetProviderIdAsync(http, settings);

                    ClientLogger.Info(
                        "llm.http.request",
                        data: new JsonObject
                        {
                            ["baseUrl"] = baseUrl,
                            ["path"] = apiPath,
                            ["providerId"] = providerId,
                            ["prompt"] = prompt,
                            ["promptLength"] = prompt?.Length ?? 0,
                            ["isAutoFill"] = isAutoFill
                        },
                        category: "llm",
                        traceId: callId,
                        username: UserSession.Username,
                        projectKey: projectKey);

                    var requestBody = new JsonObject
                    {
                        ["providerId"] = providerId,
                        ["prompt"] = prompt,
                        ["options"] = new JsonObject()
                    };

                    var json = requestBody.ToJsonString(new System.Text.Json.JsonSerializerOptions
                    {
                        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                    });
                    using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                    using var requestMessage = new HttpRequestMessage(HttpMethod.Post, apiPath) { Content = content };
                    requestMessage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                    requestMessage.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
                    using var response = await http.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead);

                    if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && allowSessionRefresh)
                    {
                        var refreshed = await SessionAuthHelper.EnsureSessionAsync(forceRefresh: true, CancellationToken.None);
                        if (refreshed)
                            return await SendOnceAsync(false);
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        var failBody = "";
                        try
                        {
                            failBody = await response.Content.ReadAsStringAsync();
                        }
                        catch
                        {
                        }

                        ClientLogger.Warn(
                            "llm.http.response_error",
                            data: new JsonObject
                            {
                                ["statusCode"] = (int)response.StatusCode,
                                ["reasonPhrase"] = response.ReasonPhrase ?? "",
                                ["body"] = failBody
                            },
                            category: "llm",
                            traceId: callId,
                            username: UserSession.Username,
                            projectKey: projectKey);
                        throw new HttpRequestException($"API 请求失败: {response.StatusCode}");
                    }

                    var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
                    string llmContent;
                    if (mediaType.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
                    {
                        llmContent = await ReadSseStreamAsync(response, onChunk);
                    }
                    else
                    {
                        var responseJson = await response.Content.ReadAsStringAsync();
                        llmContent = ParseLlmResponse(responseJson);
                        if (!string.IsNullOrEmpty(llmContent))
                            onChunk?.Invoke(llmContent);
                    }

                    if (string.IsNullOrWhiteSpace(llmContent))
                    {
                        throw new Exception("LLM返回空内容");
                    }

                    sw.Stop();
                    ClientLogger.Info(
                        "llm.http.response",
                        data: new JsonObject
                        {
                            ["statusCode"] = (int)response.StatusCode,
                            ["mediaType"] = mediaType,
                            ["llmResponse"] = llmContent,
                            ["length"] = llmContent.Length,
                            ["elapsedMs"] = sw.ElapsedMilliseconds
                        },
                        category: "llm",
                        traceId: callId,
                        username: UserSession.Username,
                        projectKey: projectKey);
                    return llmContent;
                }

                for (var attempt = 1; attempt <= maxRetries; attempt++)
                {
                    try
                    {
                        return await SendOnceAsync(true);
                    }
                    catch (TimeoutException) when (attempt < maxRetries)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)));
                    }
                    catch (HttpRequestException) when (attempt < maxRetries)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)));
                    }
                }

                return await SendOnceAsync(true);
            }
            catch (TaskCanceledException ex)
            {
                ClientLogger.Error(
                    "llm.http.timeout",
                    ex,
                    message: ex.Message,
                    data: new JsonObject
                    {
                        ["prompt"] = prompt
                    },
                    category: "llm",
                    username: UserSession.Username,
                    projectKey: _projectDocument != null ? RuntimeOutputPaths.GetProjectKey(_projectDocument) : null);
                throw new TimeoutException("LLM 调用超时", ex);
            }
            catch (OperationCanceledException)
            {
                ClientLogger.Warn(
                    "llm.http.cancelled",
                    data: new JsonObject
                    {
                        ["prompt"] = prompt
                    },
                    category: "llm",
                    username: UserSession.Username,
                    projectKey: _projectDocument != null ? RuntimeOutputPaths.GetProjectKey(_projectDocument) : null);
                throw;
            }
            catch (HttpRequestException ex)
            {
                ClientLogger.Error(
                    "llm.http.error",
                    ex,
                    message: ex.Message,
                    data: new JsonObject
                    {
                        ["prompt"] = prompt
                    },
                    category: "llm",
                    username: UserSession.Username,
                    projectKey: _projectDocument != null ? RuntimeOutputPaths.GetProjectKey(_projectDocument) : null);
                throw;
            }
            catch (Exception ex)
            {
                ClientLogger.Error(
                    "llm.http.exception",
                    ex,
                    message: ex.Message,
                    data: new JsonObject
                    {
                        ["prompt"] = prompt
                    },
                    category: "llm",
                    username: UserSession.Username,
                    projectKey: _projectDocument != null ? RuntimeOutputPaths.GetProjectKey(_projectDocument) : null);
                throw;
            }
        }

        private async Task<string> ReadSseStreamAsync(HttpResponseMessage response, Action<string>? onChunk)
        {
            var sb = new StringBuilder();
            await using var stream = await response.Content.ReadAsStreamAsync();
            using var reader = new StreamReader(stream);

            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line == null)
                    break;

                var trimmed = line.Trim();
                if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var payload = trimmed.Substring(5).Trim();
                if (string.IsNullOrEmpty(payload))
                    continue;

                if (string.Equals(payload, "[DONE]", StringComparison.OrdinalIgnoreCase))
                    break;

                var wrapperContent = ParseWrapperContent(payload);
                if (wrapperContent != null)
                {
                    if (!string.IsNullOrEmpty(wrapperContent))
                    {
                        sb.Append(wrapperContent);
                        onChunk?.Invoke(wrapperContent);
                    }
                    continue;
                }

                sb.Append(payload);
                onChunk?.Invoke(payload);
            }

            return sb.ToString();
        }

        /// <summary>
        /// 聊天流式发送：custom模式直连提供商，server模式走 /LLM/chat/stream。
        /// </summary>
        private async Task<string> SendToChatStreamAsync(List<(string Role, string Content)> messages, Action<string>? onChunk)
        {
            var custom = TryGetCustomConfig();
            if (custom != null)
            {
                return await new CustomLlmClient().StreamChatAsync(custom, messages, onChunk, GetRequestTimeoutSeconds());
            }

            return await SendToServerChatStreamAsync(messages, onChunk);
        }

        private async Task<string> SendToServerChatStreamAsync(List<(string Role, string Content)> messages, Action<string>? onChunk)
        {
            var settings = Configuration.ConfigManager.Settings;
            var timeoutSeconds = settings.RequestTimeoutSeconds <= 0 ? 300 : settings.RequestTimeoutSeconds;
            var baseUrl = ServerEndpointResolver.GetServerBaseUrl(settings);
            var apiPath = ServerEndpointResolver.NormalizePath(settings.LlmChatStreamPath, "/LLM/chat/stream");
            var maxRetries = 3;
            var emitted = false;

            async Task<string> SendOnceAsync(bool allowSessionRefresh)
            {
                using var http = new HttpClient
                {
                    BaseAddress = new Uri(baseUrl),
                    Timeout = TimeSpan.FromSeconds(timeoutSeconds)
                };

                if (string.IsNullOrWhiteSpace(UserSession.Token))
                {
                    await SessionAuthHelper.EnsureSessionAsync(forceRefresh: false, CancellationToken.None);
                }

                if (!string.IsNullOrEmpty(UserSession.Token))
                {
                    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", UserSession.Token);
                }

                var providerId = await GetServerProviderIdAsync(http, settings);

                var messagesArray = new JsonArray();
                foreach (var (role, msgContent) in messages)
                {
                    messagesArray.Add(new JsonObject
                    {
                        ["role"] = role,
                        ["content"] = msgContent ?? string.Empty
                    });
                }

                var requestBody = new JsonObject
                {
                    ["providerId"] = providerId,
                    ["messages"] = messagesArray,
                    ["options"] = new JsonObject()
                };

                var json = requestBody.ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                using var requestMessage = new HttpRequestMessage(HttpMethod.Post, apiPath) { Content = content };
                using var response = await http.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead);
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && allowSessionRefresh)
                {
                    var refreshed = await SessionAuthHelper.EnsureSessionAsync(forceRefresh: true, CancellationToken.None);
                    if (refreshed)
                        return await SendOnceAsync(false);
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException($"API 请求失败: {response.StatusCode}");
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
                if (mediaType.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
                {
                    var streamed = await ReadSseStreamAsync(response, chunk =>
                    {
                        emitted = true;
                        onChunk?.Invoke(chunk);
                    });
                    if (string.IsNullOrWhiteSpace(streamed))
                        throw new Exception("LLM返回空内容");
                    return streamed;
                }

                var responseJson = await response.Content.ReadAsStringAsync();
                var parsed = ParseLlmResponse(responseJson);
                if (!string.IsNullOrWhiteSpace(parsed))
                {
                    emitted = true;
                    onChunk?.Invoke(parsed);
                }
                if (string.IsNullOrWhiteSpace(parsed))
                    throw new Exception("LLM返回空内容");
                return parsed;
            }

            // 仅在尚未收到任何流式内容前重试，避免重复上屏
            for (var attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    return await SendOnceAsync(true);
                }
                catch (TimeoutException) when (attempt < maxRetries && !emitted)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)));
                }
                catch (HttpRequestException) when (attempt < maxRetries && !emitted)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)));
                }
            }

            return await SendOnceAsync(true);
        }

        private async Task<string> GetServerProviderIdAsync(HttpClient http, Configuration.ConfigSettings settings)
        {
            var username = UserSession.Username;
            var chatSettings = ChatLlmSettingsStore.Load(username);

            try
            {
                var providersPath = ServerEndpointResolver.NormalizePath(settings.LlmProvidersPath, "/LLM/providers");
                var response = await http.GetAsync(providersPath);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    var providers = ParseProviders(json);
                    if (providers != null && providers.Count > 0)
                    {
                        if (!string.IsNullOrWhiteSpace(chatSettings.SelectedServerConfigId))
                        {
                            var selected = providers.FirstOrDefault(p => string.Equals(p.Id, chatSettings.SelectedServerConfigId, StringComparison.OrdinalIgnoreCase));
                            if (selected != null && !string.IsNullOrWhiteSpace(selected.Id))
                                return selected.Id;
                        }

                        var provider = providers.FirstOrDefault(p => p.IsDefault) ?? providers[0];
                        return provider.Id ?? "auto";
                    }
                }
            }
            catch
            {
            }

            return string.IsNullOrWhiteSpace(settings.LlmDefaultProviderId) ? "auto" : settings.LlmDefaultProviderId;
        }
        
        private async Task<string> GetProviderIdAsync(HttpClient http, Configuration.ConfigSettings settings)
        {
            var username = UserSession.Username;
            var chatSettings = ChatLlmSettingsStore.Load(username);

            try
            {
                var providersPath = ServerEndpointResolver.NormalizePath(settings.LlmProvidersPath, "/LLM/providers");
                var response = await http.GetAsync(providersPath);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    var providers = ParseProviders(json);
                    if (providers != null && providers.Count > 0)
                    {
                        if (!string.IsNullOrWhiteSpace(chatSettings.SelectedServerConfigId))
                        {
                            var selected = providers.FirstOrDefault(p => string.Equals(p.Id, chatSettings.SelectedServerConfigId, StringComparison.OrdinalIgnoreCase));
                            if (selected != null && !string.IsNullOrWhiteSpace(selected.Id))
                                return selected.Id;
                        }

                        var provider = providers.FirstOrDefault(p => p.IsDefault) ?? providers[0];
                        return provider.Id;
                    }
                }
            }
            catch
            {
            }
            return "auto";
        }

        private static List<LlmProvider>? ParseProviders(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                JsonElement arrayElement;
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("providers", out var providersElement))
                {
                    arrayElement = providersElement;
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    arrayElement = doc.RootElement;
                }
                else
                {
                    return null;
                }

                var providers = new List<LlmProvider>();
                foreach (var item in arrayElement.EnumerateArray())
                {
                    providers.Add(new LlmProvider
                    {
                        Id = item.TryGetProperty("id", out var idElement) ? idElement.GetString() : null,
                        Name = item.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null,
                        IsDefault = item.TryGetProperty("isDefault", out var defaultElement) && defaultElement.ValueKind == JsonValueKind.True
                    });
                }

                return providers;
            }
            catch
            {
                return null;
            }
        }
        
        private class LlmProvider
        {
            public string? Id { get; set; }
            public string? Name { get; set; }
            public bool IsDefault { get; set; }
        }

        private string ParseLlmResponse(string? response)
        {
            if (string.IsNullOrWhiteSpace(response))
                return "";

            try
            {
                var payloads = ExtractSseDataPayloads(response);
                if (payloads.Count > 0)
                {
                    System.Diagnostics.Debug.WriteLine("[MathViewModel] 检测到 SSE 格式，提取 JSON 数据");
                    var contentParts = new List<string>();
                    string? lastNonWrapperPayload = null;

                    foreach (var payload in payloads)
                    {
                        if (string.Equals(payload, "[DONE]", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var wrapperContent = ParseWrapperContent(payload);
                        if (wrapperContent != null)
                        {
                            if (!string.IsNullOrWhiteSpace(wrapperContent))
                                contentParts.Add(wrapperContent);
                            continue;
                        }

                        lastNonWrapperPayload = payload;
                    }

                    if (contentParts.Count > 0)
                        return string.Concat(contentParts);

                    if (!string.IsNullOrWhiteSpace(lastNonWrapperPayload))
                        return ParseLlmResponseCore(lastNonWrapperPayload);

                    return "";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MathViewModel] SSE 格式解析失败: {ex.Message}");
            }

            return ParseLlmResponseCore(response);
        }

        private static List<string> ExtractSseDataPayloads(string response)
        {
            var payloads = new List<string>();
            using var reader = new StringReader(response);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var payload = trimmed.Substring(5).Trim();
                if (!string.IsNullOrEmpty(payload))
                    payloads.Add(payload);
            }
            return payloads;
        }

        private string? ParseWrapperContent(string payload)
        {
            try
            {
                var result = System.Text.Json.JsonSerializer.Deserialize<LlmResponse>(payload, new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (result == null)
                    return null;

                if (result.Content == null && result.Error == null && result.Done == null)
                    throw new InvalidOperationException();

                if (!string.IsNullOrWhiteSpace(result.Error))
                {
                    System.Diagnostics.Debug.WriteLine($"[MathViewModel] API 返回错误: {result.Error}");
                    throw new Exception($"LLM API 错误: {result.Error}");
                }

                if (!string.IsNullOrWhiteSpace(result.Content))
                    return result.Content;

                if (result.Done.HasValue && result.Done.Value)
                    return "";

                return "";
            }
            catch
            {
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                        return null;

                    if (doc.RootElement.TryGetProperty("error", out var errEl) || doc.RootElement.TryGetProperty("Error", out errEl))
                    {
                        if (errEl.ValueKind == JsonValueKind.String)
                            throw new Exception($"LLM API 错误: {errEl.GetString()}");
                        if (errEl.ValueKind == JsonValueKind.Object && errEl.TryGetProperty("message", out var msgEl))
                            throw new Exception($"LLM API 错误: {msgEl.GetString()}");
                    }

                    if ((doc.RootElement.TryGetProperty("done", out var doneEl) || doc.RootElement.TryGetProperty("Done", out doneEl)) &&
                        doneEl.ValueKind == JsonValueKind.True)
                        return "";

                    if ((doc.RootElement.TryGetProperty("content", out var contentEl) || doc.RootElement.TryGetProperty("Content", out contentEl)) &&
                        contentEl.ValueKind == JsonValueKind.String)
                        return contentEl.GetString() ?? "";

                    if (doc.RootElement.TryGetProperty("choices", out var choicesEl) && choicesEl.ValueKind == JsonValueKind.Array)
                    {
                        var first = choicesEl.EnumerateArray().FirstOrDefault();
                        if (first.ValueKind == JsonValueKind.Object)
                        {
                            if (first.TryGetProperty("finish_reason", out var finishEl) && finishEl.ValueKind == JsonValueKind.String)
                            {
                                var finish = finishEl.GetString();
                                if (string.Equals(finish, "stop", StringComparison.OrdinalIgnoreCase))
                                    return "";
                            }

                            if (first.TryGetProperty("delta", out var deltaEl) && deltaEl.ValueKind == JsonValueKind.Object)
                            {
                                if (deltaEl.TryGetProperty("content", out var deltaContentEl) && deltaContentEl.ValueKind == JsonValueKind.String)
                                    return deltaContentEl.GetString() ?? "";
                            }

                            if (first.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.Object)
                            {
                                if (msgEl.TryGetProperty("content", out var msgContentEl) && msgContentEl.ValueKind == JsonValueKind.String)
                                    return msgContentEl.GetString() ?? "";
                            }

                            if (first.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                                return textEl.GetString() ?? "";
                        }
                    }
                }
                catch
                {
                }

                return null;
            }
        }

        private string ParseLlmResponseCore(string response)
        {
            if (string.IsNullOrWhiteSpace(response))
                return "";

            try
            {
                var result = System.Text.Json.JsonSerializer.Deserialize<LlmResponse>(response, new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (result != null)
                {
                    // 检查是否存在错误
                    if (!string.IsNullOrWhiteSpace(result.Error))
                    {
                        System.Diagnostics.Debug.WriteLine($"[MathViewModel] API 返回错误: {result.Error}");
                        throw new Exception($"LLM API 错误: {result.Error}");
                    }
                    
                    if (!string.IsNullOrWhiteSpace(result.Content))
                    {
                        System.Diagnostics.Debug.WriteLine("[MathViewModel] 成功解析标准响应格式");
                        return result.Content;
                    }
                    
                    if (result.Done.HasValue && result.Done.Value)
                    {
                        System.Diagnostics.Debug.WriteLine("[MathViewModel] API 响应 Done=true 但 Content 为空");
                        throw new Exception("LLM返回空内容");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MathViewModel] 标准格式解析失败: {ex.Message}");
            }

            try
            {
                using var doc = JsonDocument.Parse(response);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("error", out var errEl))
                    {
                        if (errEl.ValueKind == JsonValueKind.String)
                            throw new Exception($"LLM API 错误: {errEl.GetString()}");
                        if (errEl.ValueKind == JsonValueKind.Object && errEl.TryGetProperty("message", out var msgEl))
                            throw new Exception($"LLM API 错误: {msgEl.GetString()}");
                    }

                    if (doc.RootElement.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
                        return contentEl.GetString() ?? "";

                    if (doc.RootElement.TryGetProperty("choices", out var choicesEl) && choicesEl.ValueKind == JsonValueKind.Array)
                    {
                        var first = choicesEl.EnumerateArray().FirstOrDefault();
                        if (first.ValueKind == JsonValueKind.Object)
                        {
                            if (first.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.Object)
                            {
                                if (msgEl.TryGetProperty("content", out var msgContentEl) && msgContentEl.ValueKind == JsonValueKind.String)
                                    return msgContentEl.GetString() ?? "";
                            }

                            if (first.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                                return textEl.GetString() ?? "";
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                var jsonMatch = System.Text.RegularExpressions.Regex.Match(response, @"```(?:json)?\s*(.*?)\s*```", System.Text.RegularExpressions.RegexOptions.Singleline);
                if (jsonMatch.Success)
                {
                    var extractedJson = jsonMatch.Groups[1].Value.Trim();
                    System.Diagnostics.Debug.WriteLine($"[MathViewModel] 从代码块中提取 JSON，长度 {extractedJson.Length}");
                    return extractedJson;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MathViewModel] Markdown 解析失败: {ex.Message}");
            }

            try
            {
                var trimmed = response.Trim();
                if ((trimmed.StartsWith("{") && trimmed.EndsWith("}")) ||
                    (trimmed.StartsWith("[") && trimmed.EndsWith("]")))
                {
                    System.Diagnostics.Debug.WriteLine("[MathViewModel] 响应本身是 JSON 格式，直接返回");
                    return response;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MathViewModel] JSON 检查失败 {ex.Message}");
            }

            System.Diagnostics.Debug.WriteLine("[MathViewModel] 返回原始响应内容");
            return response;
        }

        private class LlmResponse
        {
            public string? Content { get; set; }
            public string? Error { get; set; }
            public bool? Done { get; set; }
        }

        public MathViewModel()
        {
            SignOutCommand = new AsyncRelayCommand(PerformSignOutAsync);
            OpenProjectCommand = new AsyncRelayCommand<object?>(OpenProjectAsync);
            OpenHelpWebsiteCommand = new AsyncRelayCommand(OpenHelpWebsiteAsync);
            RefreshTokensCommand = new AsyncRelayCommand(RefreshTokensInfoAsync);

            LoadTokensFromSession();
        }

        private void LoadTokensFromSession()
        {
            TokensTotal = UserSession.TotalTokens;
            TokensUsed = UserSession.UsedTokens;
            TokensRemaining = UserSession.RemainingTokens;
            TokensBaseQuota = UserSession.BaseQuota;
            TokensTempQuota = UserSession.TempQuota;
            TokensNextResetDate = UserSession.NextResetDate;
            TokensTempExpiryDate = UserSession.TempTokensExpiryDate;
            TokensServiceEndDate = UserSession.ServiceEndUtc;
        }

        public static void PerformSignOut()
        {
            CredentialStore.Current.Clear();
            UserSession.Username = null;
            UserSession.Token = null;
            UserSession.DisplayName = null;
            UserSession.ClearTokens();

            // 版本回退到本地配置（社区版离线场景），触发 UI 实时刷新
            EditionFeatureService.Reset();
        }

        private async Task PerformSignOutAsync()
        {
            PerformSignOut();
            await Task.CompletedTask;
        }

        public async Task OpenProjectAsync(object? parameter = null)
        {
            var topLevel = GetTopLevelFromParameter(parameter);

            if (OperatingSystem.IsBrowser())
            {
                var picked = await TryPickTextFileFromBrowserAsync("application/json,.json").ConfigureAwait(true);
                if (picked is null)
                    return;

                await OpenProjectFromTextAsync(picked.Value.Name, picked.Value.Content, sourceFileName: $"browser://{picked.Value.Name}").ConfigureAwait(true);
                return;
            }

            var canUseStorageProvider = topLevel?.StorageProvider is not null && topLevel.StorageProvider.CanOpen;
            if (!canUseStorageProvider)
            {
                ShowMessage("打开项目", "当前平台不支持文件选择");
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择项目文件",
                AllowMultiple = false,
                FileTypeFilter = new FilePickerFileType[]
                {
                    new FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } },
                    FilePickerFileTypes.All
                }
            });

            var file = files.FirstOrDefault();
            if (file is null)
                return;

            CurrentProjectFile = file;

            string content;
            await using (var stream = await file.OpenReadAsync())
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                content = await reader.ReadToEndAsync();

            var sourceFileName = OperatingSystem.IsBrowser()
                ? $"browser://{file.Name}"
                : (StoragePathHelper.TryGetLocalPath(file) ?? "");
            await OpenProjectFromTextAsync(file.Name, content, sourceFileName);
        }

        private async Task OpenProjectFromTextAsync(string fileName, string content, string sourceFileName)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                ShowMessage("打开项目", $"文件为空：{fileName}");
                return;
            }

            try
            {
#if DEBUG
                var swValidate = Stopwatch.StartNew();
#endif
                using var _ = JsonDocument.Parse(content);
#if DEBUG
                swValidate.Stop();
                Debug.WriteLine($"[Perf] JsonDocument.Parse(validate) {swValidate.ElapsedMilliseconds} ms, file={fileName}, chars={content.Length}");
#endif
            }
            catch (JsonException)
            {
                ShowMessage("打开项目", $"JSON 格式无效：{fileName}");
                return;
            }

            CurrentProjectData = content;
            var displayName = Path.GetFileNameWithoutExtension(fileName);
            ProjectName = displayName;
            WorkspaceTitle = "项目已打开";
            WorkspaceSubtitle = $"当前项目：{displayName}";

#if DEBUG
            var swParse = Stopwatch.StartNew();
#endif
            _projectDocument = ProjectDocument.Parse(content, sourceFileName);
#if DEBUG
            swParse.Stop();
            Debug.WriteLine($"[Perf] ProjectDocument.Parse {swParse.ElapsedMilliseconds} ms, file={fileName}");
#endif

#if DEBUG
            var swRecalc = Stopwatch.StartNew();
#endif
            if (_projectDocument.Root["项目结果"] is not JsonObject resultRoot || resultRoot.Count == 0)
                _projectDocument.RecalculateAll();
#if DEBUG
            swRecalc.Stop();
            Debug.WriteLine($"[Perf] ProjectDocument.RecalculateAll {swRecalc.ElapsedMilliseconds} ms, file={fileName}");
#endif

            ProjectOpened?.Invoke(displayName);
        }

        private readonly record struct PickedTextFile(string Name, string Content);

        private async Task<PickedTextFile?> TryPickTextFileFromBrowserAsync(string accept)
        {
            try
            {
                if (!BrowserShowPickOverlay(accept, "选择项目文件"))
                    return null;

                var waitedMs = 0;
                while (BrowserPeekPickedTextFileResult() is null)
                {
                    await Task.Delay(50).ConfigureAwait(true);
                    waitedMs += 50;
                    if (waitedMs >= 30_000)
                    {
                        BrowserHidePickOverlay();
                        var lastErrorTimeout = BrowserGetLastError();
                        ShowMessage("打开项目", $"无法打开文件选择器，可能被浏览器拦截。{(string.IsNullOrWhiteSpace(lastErrorTimeout) ? "" : $"原因：{lastErrorTimeout}")}");
                        return null;
                    }
                }

                var json = BrowserTakePickedTextFileResult();
                if (json == "" || string.IsNullOrWhiteSpace(json))
                    return null;

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("name", out var nameEl) || !root.TryGetProperty("content", out var contentEl))
                    return null;

                var name = nameEl.GetString() ?? "";
                var content = contentEl.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(name))
                    return null;

                return new PickedTextFile(name, content);
            }
            catch
            {
                return null;
            }
        }

#if BROWSER
        [JSImport("globalThis.EconomicEvaluationFilePicker_showOverlay")]
        private static partial bool BrowserShowPickOverlay(string accept, string buttonText);

        [JSImport("globalThis.EconomicEvaluationFilePicker_hideOverlay")]
        private static partial void BrowserHidePickOverlay();

        [JSImport("globalThis.EconomicEvaluationFilePicker_peekResult")]
        private static partial string? BrowserPeekPickedTextFileResult();

        [JSImport("globalThis.EconomicEvaluationFilePicker_takeResult")]
        private static partial string? BrowserTakePickedTextFileResult();

        [JSImport("globalThis.EconomicEvaluationCredentials_getLastError")]
        private static partial string? BrowserGetLastError();
#else
        private static bool BrowserShowPickOverlay(string accept, string buttonText) => false;
        private static void BrowserHidePickOverlay()
        {
        }
        private static string? BrowserPeekPickedTextFileResult() => null;
        private static string? BrowserTakePickedTextFileResult() => null;
        private static string? BrowserGetLastError() => null;
#endif

        private TopLevel? GetTopLevelFromParameter(object? parameter)
        {
            if (parameter is Visual visual)
                return TopLevel.GetTopLevel(visual);

            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                return desktop.MainWindow as TopLevel;

            return null;
        }

        public event Action<string, string>? MessageRequested;

        private void ShowMessage(string title, string message)
        {
            MessageRequested?.Invoke(title, message);
        }

        public void DisplayMessage(string title, string message)
        {
            ShowMessage(title, message);
        }

        public void NotifyProjectOpened(string projectName)
        {
            ProjectName = projectName;
            WorkspaceTitle = "项目已打开";
            WorkspaceSubtitle = $"当前项目：{projectName}";
        }

        public async Task RefreshTokensInfoAsync()
        {
            try
            {
                var tokensClient = new TokensClient();
                var token = UserSession.Token;
                if (string.IsNullOrEmpty(token))
                {
                    ShowMessage("提示", "请先登录以获取配额信息。");
                    return;
                }

                var response = await tokensClient.GetTokenQuotaByJwtAsync(token, CancellationToken.None);
                if (response != null)
                {
                    TokensTotal = response.TotalTokens;
                    TokensUsed = response.UsedTokens;
                    TokensRemaining = response.RemainingTokens;
                    TokensBaseQuota = response.Quota;
                    TokensTempQuota = response.TempTokens;
                    TokensNextResetDate = response.NextResetDate;
                    TokensTempExpiryDate = response.TempTokensExpiryDate;
                    TokensServiceEndDate = response.ServiceEndUtc;

                    UserSession.TotalTokens = response.TotalTokens;
                    UserSession.UsedTokens = response.UsedTokens;
                    UserSession.RemainingTokens = response.RemainingTokens;
                    UserSession.BaseQuota = response.Quota;
                    UserSession.TempQuota = response.TempTokens;
                    UserSession.NextResetDate = response.NextResetDate;
                    UserSession.TempTokensExpiryDate = response.TempTokensExpiryDate;
                    UserSession.ServiceEndUtc = response.ServiceEndUtc;
                    TokensStatus = $"{response.RemainingTokens:N0}/{response.TotalTokens:N0}";
                }
                else
                {
                    TokensStatus = "配额获取失败";
                }
            }
            catch (HttpRequestException)
            {
                TokensStatus = "服务器连接失败";
            }
            catch (OperationCanceledException)
            {
                TokensStatus = "请求已超时";
            }
            catch (Exception ex)
            {
                TokensStatus = $"获取失败：{ex.Message}";
            }
        }

        private async Task OpenHelpWebsiteAsync()
        {
            var helpUrl = ConfigManager.Settings.HelpWebsiteUrl;

            if (string.IsNullOrWhiteSpace(helpUrl))
            {
                ShowMessage("帮助", "帮助网站地址未配置。");
                await Task.CompletedTask;
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = helpUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ShowMessage("帮助", $"无法打开帮助网站：{ex.Message}");
            }

            await Task.CompletedTask;
        }

        
    }
}
