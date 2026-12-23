namespace EconomicEvaluation.Client.Services;

using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.ViewModels;

/// <summary>
/// 身份认证客户端，负责处理用户登录认证相关的网络请求和响应处理
/// </summary>
public sealed class AuthClient
{
    /// <summary>
    /// 服务端基础地址URI
    /// </summary>
    private readonly Uri _baseUri;

    /// <summary>
    /// 登录接口路径
    /// </summary>
    private readonly string _loginPath;

    /// <summary>
    /// HTTP请求超时时间
    /// </summary>
    private readonly TimeSpan _timeout;

    /// <summary>
    /// 复用的HTTP客户端，避免每次登录都重新建立连接。
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// 使用配置文件初始化身份认证客户端
    /// </summary>
    public AuthClient()
    {
        var settings = ConfigManager.Settings;
        _baseUri = ServerEndpointResolver.GetServerBaseUri(settings);
        _loginPath = ServerEndpointResolver.NormalizePath(settings.LoginPath, "/login");
        _timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds <= 0 ? 10 : settings.RequestTimeoutSeconds);
        _httpClient = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
    }

    /// <summary>
    /// 使用指定参数初始化身份认证客户端
    /// </summary>
    /// <param name="baseUrl">服务端基础地址</param>
    /// <param name="loginPath">登录接口路径</param>
    /// <param name="timeoutSeconds">请求超时秒数</param>
    public AuthClient(string baseUrl, string loginPath, int timeoutSeconds)
    {
        // 初始化服务端基础地址，指定为绝对URI格式
        _baseUri = new Uri(baseUrl, UriKind.Absolute);
        _loginPath = ServerEndpointResolver.NormalizePath(loginPath, "/login");
        _timeout = TimeSpan.FromSeconds(timeoutSeconds <= 0 ? 10 : timeoutSeconds);
        _httpClient = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
    }

    /// <summary>
    /// 异步执行用户登录操作，向服务端发送认证请求并处理响应
    /// </summary>
    /// <param name="username">用户登录账号</param>
    /// <param name="password">用户登录密码</param>
    /// <param name="rememberMe">是否保持登录状态（记住我）</param>
    /// <param name="ct">取消令牌，用于取消正在进行的异步操作</param>
    /// <returns>返回登录结果对象，包含成功状态、用户令牌及相关配额信息</returns>
    public async Task<LoginResult> SignInAsync(string username, string password, bool rememberMe, CancellationToken ct)
    {
        // 构造登录请求的JSON请求体，包含用户名、密码和记住我选项
        var requestJson = new JsonObject
        {
            ["username"] = username,
            ["password"] = password,
            ["rememberMe"] = rememberMe
        }.ToJsonString();
        
        // 将JSON字符串封装为HTTP请求内容，设置UTF-8编码和JSON媒体类型
        using var requestContent = new StringContent(requestJson, Encoding.UTF8, "application/json");
        
        // 发送POST请求到登录接口，等待服务端响应
        using var response = await _httpClient.PostAsync(_loginPath, requestContent, ct);

        // 处理非成功状态码的响应（4xx/5xx错误）
        if (!response.IsSuccessStatusCode)
        {
            // 安全读取响应体内容，避免读取过程中发生异常
            var body = await SafeReadAsStringAsync(response, ct);
            // 从响应体中提取错误信息，支持多种常见的错误字段格式
            var message = TryExtractMessage(body);
            
            // 针对认证相关错误（401未授权/403禁止访问）做特殊处理
            if ((int)response.StatusCode is 401 or 403)
            {
                // 如果错误信息中包含"服务已到期"，统一格式化提示文本
                if (!string.IsNullOrWhiteSpace(message) && message.Contains("服务已到期", StringComparison.Ordinal))
                {
                    message = "服务已到期。";
                }
            }
            
            // 如果未能从响应中提取到有效错误信息，使用HTTP状态码生成默认错误提示
            if (string.IsNullOrWhiteSpace(message))
            {
                message = $"登录失败：{(int)response.StatusCode} {response.ReasonPhrase}";
            }
            
            // 返回登录失败结果，携带错误信息
            return LoginResult.Fail(message);
        }

        // 用于存储解析后的登录响应数据，初始化为null
        LoginResponse? payload = null;
        try
        {
            // 读取成功响应的原始JSON字符串
            var body = await response.Content.ReadAsStringAsync(ct);
            // 解析JSON字符串为JsonDocument，用于手动提取字段（适配可能的服务端响应格式变化）
            using var doc = JsonDocument.Parse(body);
            
            // 仅处理根元素为对象的有效JSON结构
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                // 初始化所有响应字段的默认值
                string? tokenValue = null;           // 身份认证令牌
                string? displayNameValue = null;     // 用户显示名称
                string? messageValue = null;         // 服务端返回的附加消息
                long totalTokens = 0;                // 账户总令牌数
                long baseQuota = 0;                  // 基础配额（每月重置的免费额度）
                long tempQuota = 0;                  // 临时配额（额外购买或赠送的额度）
                DateTime? baseQuotaResetTime = null; // 基础配额上次重置时间
                DateTime? tempQuotaExpiryDate = null;// 临时配额到期时间
                long usedTokens = 0;                 // 已使用的令牌数
                long remainingTokens = 0;            // 剩余可用令牌数
                DateTime? nextBaseQuotaResetTime = null; // 基础配额下次重置时间
                DateTime serviceStartUtc = DateTime.MinValue; // 服务开通时间（UTC）
                int serviceDurationDays = 0;         // 服务总时长（天）
                DateTime serviceEndUtc = DateTime.MinValue;   // 服务到期时间（UTC）

                // 逐个尝试从JSON根元素中提取字段，仅当字段存在且类型匹配时才赋值
                if (doc.RootElement.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String)
                    tokenValue = token.GetString();
                if (doc.RootElement.TryGetProperty("displayName", out var displayName) && displayName.ValueKind == JsonValueKind.String)
                    displayNameValue = displayName.GetString();
                if (doc.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                    messageValue = message.GetString();
                if (doc.RootElement.TryGetProperty("totalTokens", out var totalTokensElement) && totalTokensElement.ValueKind == JsonValueKind.Number)
                    totalTokens = totalTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("baseQuota", out var baseQuotaElement) && baseQuotaElement.ValueKind == JsonValueKind.Number)
                    baseQuota = baseQuotaElement.GetInt64();
                if (doc.RootElement.TryGetProperty("tempQuota", out var tempQuotaElement) && tempQuotaElement.ValueKind == JsonValueKind.Number)
                    tempQuota = tempQuotaElement.GetInt64();
                if (doc.RootElement.TryGetProperty("baseQuotaResetTime", out var baseQuotaResetTimeElement) && baseQuotaResetTimeElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(baseQuotaResetTimeElement.GetString(), out var bqrt))
                        baseQuotaResetTime = bqrt;
                if (doc.RootElement.TryGetProperty("tempQuotaExpiryDate", out var tempQuotaExpiryDateElement) && tempQuotaExpiryDateElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(tempQuotaExpiryDateElement.GetString(), out var tqed))
                        tempQuotaExpiryDate = tqed;
                if (doc.RootElement.TryGetProperty("usedTokens", out var usedTokensElement) && usedTokensElement.ValueKind == JsonValueKind.Number)
                    usedTokens = usedTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("remainingTokens", out var remainingTokensElement) && remainingTokensElement.ValueKind == JsonValueKind.Number)
                    remainingTokens = remainingTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("nextBaseQuotaResetTime", out var nextBaseQuotaResetTimeElement) && nextBaseQuotaResetTimeElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(nextBaseQuotaResetTimeElement.GetString(), out var nbqrt))
                        nextBaseQuotaResetTime = nbqrt;
                if (doc.RootElement.TryGetProperty("serviceStartUtc", out var serviceStartUtcElement) && serviceStartUtcElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(serviceStartUtcElement.GetString(), out var ssu))
                        serviceStartUtc = ssu;
                if (doc.RootElement.TryGetProperty("serviceDurationDays", out var serviceDurationDaysElement) && serviceDurationDaysElement.ValueKind == JsonValueKind.Number)
                    serviceDurationDays = serviceDurationDaysElement.GetInt32();
                if (doc.RootElement.TryGetProperty("serviceEndUtc", out var serviceEndUtcElement) && serviceEndUtcElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(serviceEndUtcElement.GetString(), out var seu))
                        serviceEndUtc = seu;
                int edition = 0; // 产品版本（0=社区版，2=专业版，3=企业版；历史值 1=个人版 兼容映射为专业版）
                if (doc.RootElement.TryGetProperty("edition", out var editionElement) && editionElement.ValueKind == JsonValueKind.Number)
                    edition = editionElement.GetInt32();

                // 将所有提取的字段赋值到LoginResponse对象中
                payload = new LoginResponse
                {
                    Token = tokenValue,                  // 身份认证令牌
                    DisplayName = displayNameValue,      // 用户显示名称
                    Message = messageValue,              // 服务端返回的附加消息
                    TotalTokens = totalTokens,           // 账户总令牌数
                    BaseQuota = baseQuota,               // 基础配额（每月重置的免费额度）
                    TempQuota = tempQuota,               // 临时配额（额外购买或赠送的额度）
                    BaseQuotaResetTime = baseQuotaResetTime, // 基础配额上次重置时间
                    TempQuotaExpiryDate = tempQuotaExpiryDate, // 临时配额到期时间
                    UsedTokens = usedTokens,             // 已使用的令牌数
                    RemainingTokens = remainingTokens,   // 剩余可用令牌数
                    NextBaseQuotaResetTime = nextBaseQuotaResetTime, // 基础配额下次重置时间
                    ServiceStartUtc = serviceStartUtc,   // 服务开通时间（UTC）
                    ServiceDurationDays = serviceDurationDays, // 服务总时长（天）
                    ServiceEndUtc = serviceEndUtc,       // 服务到期时间（UTC）
                    Edition = edition                    // 产品版本
                };
            }
        }
        catch
        {
            // 捕获JSON解析或字段提取过程中发生的任何异常，避免程序崩溃
            // 后续会通过payload的null值判断解析失败，返回统一错误
        }

        // 如果响应解析失败，或者解析结果中缺少必要的身份令牌，返回登录失败
        if (payload is null || string.IsNullOrWhiteSpace(payload.Token))
        {
            return LoginResult.Fail("登录失败：服务端响应缺少 token。");
        }

        // 所有验证通过，构造并返回成功的登录结果
        // 基础配额重置时间优先使用baseQuotaResetTime，不存在则使用nextBaseQuotaResetTime
        // 服务到期时间只有在有效时才返回，否则返回null
        return LoginResult.Success(
            payload.Token, 
            payload.DisplayName,
            payload.TotalTokens,
            payload.UsedTokens,
            payload.RemainingTokens,
            payload.BaseQuota,
            payload.TempQuota,
            payload.BaseQuotaResetTime ?? payload.NextBaseQuotaResetTime,
            payload.TempQuotaExpiryDate,
            payload.ServiceEndUtc != DateTime.MinValue ? payload.ServiceEndUtc : null,
            payload.Edition
        );
    }

    /// <summary>
    /// 安全读取HTTP响应内容的辅助方法，捕获读取过程中的所有异常并返回null
    /// </summary>
    /// <param name="response">HTTP响应消息对象，包含要读取的响应内容</param>
    /// <param name="ct">取消令牌，用于取消异步读取操作</param>
    /// <returns>成功读取则返回响应内容字符串，读取失败则返回null</returns>
    private static async Task<string?> SafeReadAsStringAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            // 尝试读取响应内容为字符串
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch
        {
            // 捕获所有读取过程中的异常（如网络错误、内容解码失败等），返回null避免崩溃
            return null;
        }
    }

    /// <summary>
    /// 尝试从响应体中提取错误信息，支持JSON解析和纯文本兜底的多格式处理
    /// </summary>
    /// <param name="body">HTTP响应的原始内容字符串，可能为null或空白</param>
    /// <returns>提取到的错误信息，无法提取有效信息则返回null</returns>
    private static string? TryExtractMessage(string? body)
    {
        // 输入内容为空，直接返回null
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            // 尝试将响应体解析为JSON文档，处理标准API错误格式
            using var doc = JsonDocument.Parse(body);
            // 仅处理根元素为对象的有效JSON结构，数组或基础类型跳过字段提取
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                // 按优先级尝试提取常见的错误信息字段，覆盖大部分服务端的错误返回格式
                // 1. 优先提取"message"字段（最常用的通用消息字段）
                if (doc.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                {
                    return message.GetString();
                }

                // 2. 其次提取"error"字段（部分服务端使用该字段存储错误描述）
                if (doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString();
                }

                // 3. 提取ASP.NET Core标准问题详情格式中的"title"字段（RFC7807规范）
                if (doc.RootElement.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
                {
                    return title.GetString();
                }

                // 4. 提取ASP.NET Core标准问题详情格式中的"detail"字段，包含更详细的错误描述
                if (doc.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                {
                    return detail.GetString();
                }
            }
        }
        catch
        {
            // JSON解析失败（响应体不是有效JSON格式），跳过JSON处理流程，进入纯文本兜底逻辑
        }

        // 非JSON格式响应的兜底处理：对原始内容做截断后返回，避免过长的错误信息干扰展示
        var trimmed = body.Trim();
        // 长度超过240字符的内容仅保留前240位，平衡信息完整性和界面展示效果
        return trimmed.Length <= 240 ? trimmed : trimmed[..240];
    }
}
