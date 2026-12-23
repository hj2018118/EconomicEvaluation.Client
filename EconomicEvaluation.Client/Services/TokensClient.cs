namespace EconomicEvaluation.Client.Services;

using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.ViewModels;

public sealed class TokensClient
{
    // 服务端基础地址，所有API请求的根路径
    private readonly Uri _baseUri;
    // 获取令牌配额的API接口路径
    private readonly string _tokensPath;
    // HTTP请求的超时时间
    private readonly TimeSpan _timeout;

    // 默认构造函数：从全局配置读取服务端地址、接口路径和超时时间
    public TokensClient()
    {
        var settings = ConfigManager.Settings;
        _baseUri = ServerEndpointResolver.GetServerBaseUri(settings);
        _tokensPath = ServerEndpointResolver.NormalizePath(settings.TokensPath, "/get-tokens");
        _timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds <= 0 ? 10 : settings.RequestTimeoutSeconds);
    }

    // 带参数的构造函数：支持手动传入服务端地址、接口路径和超时时间
    public TokensClient(string baseUrl, string tokensPath, int timeoutSeconds)
    {
        _baseUri = new Uri(baseUrl, UriKind.Absolute);
        _tokensPath = ServerEndpointResolver.NormalizePath(tokensPath, "/get-tokens");
        _timeout = TimeSpan.FromSeconds(timeoutSeconds <= 0 ? 10 : timeoutSeconds);
    }

    public async Task<TokenQuotaResponse?> GetTokenQuotaByJwtAsync(string jwtToken, CancellationToken ct)
    {
        var token = jwtToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            var ensured = await SessionAuthHelper.EnsureSessionAsync(forceRefresh: false, ct);
            token = ensured ? UserSession.Token : string.Empty;
        }

        return await FetchTokenQuotaAsync(token, allowRefresh: true, ct);
    }

    private async Task<TokenQuotaResponse?> FetchTokenQuotaAsync(string jwtToken, bool allowRefresh, CancellationToken ct)
    {
        using var http = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
        if (!string.IsNullOrWhiteSpace(jwtToken))
        {
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jwtToken);
        }

        using var response = await http.GetAsync(_tokensPath, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized && allowRefresh)
        {
            var refreshed = await SessionAuthHelper.EnsureSessionAsync(forceRefresh: true, ct);
            if (refreshed && !string.IsNullOrWhiteSpace(UserSession.Token))
                return await FetchTokenQuotaAsync(UserSession.Token, allowRefresh: false, ct);
        }

        if (!response.IsSuccessStatusCode)
        {
            System.Diagnostics.Debug.WriteLine($"[TokensClient] GetTokenQuotaByJwtAsync failed: StatusCode={response.StatusCode}, Reason={response.ReasonPhrase}");
            return null;
        }

        TokenQuotaResponse? responseData = null;
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            System.Diagnostics.Debug.WriteLine($"[TokensClient] GetTokenQuotaByJwtAsync response: {body}");

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                int month = 0;
                long quota = 0;
                long tempTokens = 0;
                long usedTokens = 0;
                long totalTokens = 0;
                long remainingTokens = 0;
                DateTime? nextResetDate = null;
                DateTime? tempTokensExpiryDate = null;
                DateTime? serviceEndUtc = null;

                if (doc.RootElement.TryGetProperty("month", out var monthElement) && monthElement.ValueKind == JsonValueKind.Number)
                    month = monthElement.GetInt32();
                if (doc.RootElement.TryGetProperty("quota", out var quotaElement) && quotaElement.ValueKind == JsonValueKind.Number)
                    quota = quotaElement.GetInt64();
                if (doc.RootElement.TryGetProperty("tempTokens", out var tempTokensElement) && tempTokensElement.ValueKind == JsonValueKind.Number)
                    tempTokens = tempTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("usedTokens", out var usedTokensElement) && usedTokensElement.ValueKind == JsonValueKind.Number)
                    usedTokens = usedTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("totalTokens", out var totalTokensElement) && totalTokensElement.ValueKind == JsonValueKind.Number)
                    totalTokens = totalTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("remainingTokens", out var remainingTokensElement) && remainingTokensElement.ValueKind == JsonValueKind.Number)
                    remainingTokens = remainingTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("nextResetDate", out var nextResetDateElement) && nextResetDateElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(nextResetDateElement.GetString(), out var nrd))
                        nextResetDate = nrd;
                if (doc.RootElement.TryGetProperty("tempTokensExpiryDate", out var tempTokensExpiryDateElement) && tempTokensExpiryDateElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(tempTokensExpiryDateElement.GetString(), out var tted))
                        tempTokensExpiryDate = tted;
                if (doc.RootElement.TryGetProperty("serviceEndUtc", out var serviceEndUtcElement) && serviceEndUtcElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(serviceEndUtcElement.GetString(), out var seu))
                        serviceEndUtc = seu;

                responseData = new TokenQuotaResponse
                {
                    Month = month,
                    Quota = quota,
                    TempTokens = tempTokens,
                    UsedTokens = usedTokens,
                    TotalTokens = totalTokens,
                    RemainingTokens = remainingTokens,
                    NextResetDate = nextResetDate,
                    TempTokensExpiryDate = tempTokensExpiryDate,
                    ServiceEndUtc = serviceEndUtc
                };
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TokensClient] GetTokenQuotaByJwtAsync parse error: {ex.GetType().Name} - {ex.Message}");
        }

        return responseData;
    }

    // 通过用户名和密码异步获取令牌配额信息
    // username：用户登录账号；password：用户登录密码；ct：取消令牌
    // 返回值：封装了令牌配额的响应对象，请求失败或解析错误时返回null
    public async Task<TokenQuotaResponse?> GetTokenQuotaAsync(string username, string password, CancellationToken ct)
    {
        // 创建HttpClient实例，指定基础地址和超时时间
        using var http = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
        // 构造登录请求的JSON对象，包含用户名和密码
        var requestJson = new {
            username = username,
            password = password
        };
        // 将请求对象序列化为JSON字符串
        var jsonString = JsonSerializer.Serialize(requestJson, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        // 创建HTTP请求内容，设置编码为UTF-8，内容类型为application/json
        using var requestContent = new StringContent(jsonString, Encoding.UTF8, "application/json");
        // 发送POST请求到令牌接口，传入请求内容，等待响应
        using var response = await http.PostAsync(_tokensPath, requestContent, ct);

        // 如果响应状态码不是成功类型，直接返回null
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        // 初始化响应数据对象
        TokenQuotaResponse? responseData = null;
        try
        {
            // 读取响应内容的字符串形式
            var body = await response.Content.ReadAsStringAsync(ct);
            // 解析响应JSON为JsonDocument对象
            using var doc = JsonDocument.Parse(body);
            // 检查JSON根元素是否为对象类型
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                // 初始化所有配额字段的默认值，与GetTokenQuotaByJwtAsync逻辑一致
                int month = 0;
                long quota = 0;
                long tempTokens = 0;
                long usedTokens = 0;
                long totalTokens = 0;
                long remainingTokens = 0;
                DateTime? nextResetDate = null;
                DateTime? tempTokensExpiryDate = null;
                DateTime? serviceEndUtc = null;

                // 从JSON中逐个解析字段，逻辑与JWT认证方式完全一致
                if (doc.RootElement.TryGetProperty("month", out var monthElement) && monthElement.ValueKind == JsonValueKind.Number)
                    month = monthElement.GetInt32();
                if (doc.RootElement.TryGetProperty("quota", out var quotaElement) && quotaElement.ValueKind == JsonValueKind.Number)
                    quota = quotaElement.GetInt64();
                if (doc.RootElement.TryGetProperty("tempTokens", out var tempTokensElement) && tempTokensElement.ValueKind == JsonValueKind.Number)
                    tempTokens = tempTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("usedTokens", out var usedTokensElement) && usedTokensElement.ValueKind == JsonValueKind.Number)
                    usedTokens = usedTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("totalTokens", out var totalTokensElement) && totalTokensElement.ValueKind == JsonValueKind.Number)
                    totalTokens = totalTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("remainingTokens", out var remainingTokensElement) && remainingTokensElement.ValueKind == JsonValueKind.Number)
                    remainingTokens = remainingTokensElement.GetInt64();
                if (doc.RootElement.TryGetProperty("nextResetDate", out var nextResetDateElement) && nextResetDateElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(nextResetDateElement.GetString(), out var nrd))
                        nextResetDate = nrd;
                if (doc.RootElement.TryGetProperty("tempTokensExpiryDate", out var tempTokensExpiryDateElement) && tempTokensExpiryDateElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(tempTokensExpiryDateElement.GetString(), out var tted))
                        tempTokensExpiryDate = tted;
                if (doc.RootElement.TryGetProperty("serviceEndUtc", out var serviceEndUtcElement) && serviceEndUtcElement.ValueKind != JsonValueKind.Null)
                    if (DateTime.TryParse(serviceEndUtcElement.GetString(), out var seu))
                        serviceEndUtc = seu;

                // 组装解析完成的字段到响应对象
                responseData = new TokenQuotaResponse
                {
                    Month = month,                     // 当前统计的月份
                    Quota = quota,                     // 月度基础令牌配额
                    TempTokens = tempTokens,           // 临时赠送的令牌数量
                    UsedTokens = usedTokens,           // 已消耗的令牌数量
                    TotalTokens = totalTokens,         // 账户所有可用令牌总和
                    RemainingTokens = remainingTokens, // 剩余未使用的令牌数量
                    NextResetDate = nextResetDate,     // 下一次月度配额重置日期
                    TempTokensExpiryDate = tempTokensExpiryDate, // 临时令牌的过期时间
                    ServiceEndUtc = serviceEndUtc     // 服务整体到期时间（UTC）
                };
            }
        }
        // 捕获所有解析异常，返回null
        catch
        {
        }

        // 返回最终的配额响应对象
        return responseData;
    }
}

// 令牌配额响应数据模型，所有属性使用init修饰，仅在初始化时可赋值
public sealed class TokenQuotaResponse
{
    public int Month { get; init; }                  // 当前统计的月份
    public long Quota { get; init; }                 // 月度基础令牌配额
    public long TempTokens { get; init; }            // 临时赠送的令牌数量
    public long UsedTokens { get; init; }            // 已消耗的令牌数量
    public long TotalTokens { get; init; }           // 账户所有可用令牌总和
    public long RemainingTokens { get; init; }       // 剩余未使用的令牌数量
    public DateTime? NextResetDate { get; init; }    // 下一次月度配额重置日期
    public DateTime? TempTokensExpiryDate { get; init; } // 临时令牌的过期时间
    public DateTime? ServiceEndUtc { get; init; }    // 服务整体到期时间（UTC）
}
