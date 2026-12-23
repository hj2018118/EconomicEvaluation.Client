namespace EconomicEvaluation.Client.Services;

using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;

public sealed class TokenClient : IDisposable
{
    /// <summary>
    /// 服务端基础地址，所有请求的根路径
    /// </summary>
    private readonly Uri _baseUri;
    /// <summary>
    /// HTTP请求超时时间
    /// </summary>
    private readonly TimeSpan _timeout;
    /// <summary>
    /// 用于发送HTTP请求的客户端实例
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// 默认构造函数，从配置文件中读取服务端地址和超时时间初始化TokenClient
    /// </summary>
    public TokenClient()
    {
        var settings = ConfigManager.Settings;
        _baseUri = ServerEndpointResolver.GetServerBaseUri(settings);
        _timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds <= 0 ? 10 : settings.RequestTimeoutSeconds);
        _httpClient = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
    }

    /// <summary>
    /// 带参数的构造函数，使用指定的服务端地址和超时时间初始化TokenClient
    /// </summary>
    /// <param name="baseUrl">服务端基础地址</param>
    /// <param name="timeoutSeconds">请求超时时间（秒），小于等于0时使用默认10秒</param>
    public TokenClient(string baseUrl, int timeoutSeconds)
    {
        _baseUri = new Uri(baseUrl, UriKind.Absolute);
        _timeout = TimeSpan.FromSeconds(timeoutSeconds <= 0 ? 10 : timeoutSeconds);
        _httpClient = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
    }

    /// <summary>
    /// 发送带身份验证的HTTP请求，返回原始响应消息
    /// </summary>
    /// <param name="method">HTTP请求方法（GET/POST/PUT/DELETE等）</param>
    /// <param name="endpoint">请求的接口路径</param>
    /// <param name="token">JWT身份验证令牌</param>
    /// <param name="content">可选的请求内容，会被序列化为JSON发送</param>
    /// <param name="ct">取消令牌，用于取消异步请求</param>
    /// <returns>返回HTTP响应消息</returns>
    /// <exception cref="ArgumentNullException">当token为空或空白时抛出</exception>
    /// <exception cref="InvalidOperationException">当token无效或已过期时抛出</exception>
    public async Task<HttpResponseMessage> SendAuthenticatedRequestAsync(HttpMethod method, string endpoint, string token, object? content = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentNullException(nameof(token), "Token cannot be null or empty");
        }

        if (!IsTokenValid(token))
        {
            throw new InvalidOperationException("Token is invalid or expired");
        }

        using var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (content != null)
        {
            var jsonString = JsonSerializer.Serialize(content, new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            request.Content = new StringContent(jsonString, Encoding.UTF8, "application/json");
        }

        return await _httpClient.SendAsync(request, ct);
    }

    /// <summary>
    /// 发送带身份验证的HTTP请求，将响应反序列化为指定的泛型类型返回
    /// </summary>
    /// <typeparam name="T">期望的响应数据类型</typeparam>
    /// <param name="method">HTTP请求方法（GET/POST/PUT/DELETE等）</param>
    /// <param name="endpoint">请求的接口路径</param>
    /// <param name="token">JWT身份验证令牌</param>
    /// <param name="content">可选的请求内容，会被序列化为JSON发送</param>
    /// <param name="ct">取消令牌，用于取消异步请求</param>
    /// <returns>返回反序列化后的指定类型数据</returns>
    /// <exception cref="HttpRequestException">当请求返回非成功状态码时抛出，包含错误详情</exception>
    /// <exception cref="InvalidOperationException">当响应反序列化失败时抛出</exception>
    public async Task<T?> SendAuthenticatedRequestAsync<T>(HttpMethod method, string endpoint, string token, object? content = null, CancellationToken ct = default)
    {
        var response = await SendAuthenticatedRequestAsync(method, endpoint, token, content, ct);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Request failed with status code {response.StatusCode}: {errorContent}");
        }

        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<T>(body);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Failed to deserialize response", ex);
        }
    }

    /// <summary>
    /// 验证JWT令牌是否有效（仅验证格式和过期时间）
    /// </summary>
    /// <param name="token">待验证的JWT令牌</param>
    /// <returns>令牌有效且未过期返回true，否则返回false</returns>
    public bool IsTokenValid(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            // JWT令牌格式为header.payload.signature，必须由3部分组成
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return false;
            }

            // 处理Base64URL编码转标准Base64编码
            var payload = parts[1];
            payload = payload.Replace('-', '+').Replace('_', '/');
            // 补全Base64编码需要的等号填充
            while (payload.Length % 4 != 0)
            {
                payload += '=';
            }

            // 解析payload中的JSON数据，提取过期时间exp
            var payloadBytes = Convert.FromBase64String(payload);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);

            using var doc = JsonDocument.Parse(payloadJson);
            if (!doc.RootElement.TryGetProperty("exp", out var expElement))
            {
                return false;
            }

            var exp = expElement.GetInt64();
            var expiryDate = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
            return expiryDate > DateTime.UtcNow;
        }
        catch
        {
            // 任何解析过程中发生异常都视为令牌无效
            return false;
        }
    }

    /// <summary>
    /// 完整验证JWT令牌，除了基础的格式和过期时间，还验证颁发者和受众
    /// </summary>
    /// <param name="token">待验证的JWT令牌</param>
    /// <param name="issuer">期望的令牌颁发者</param>
    /// <param name="audience">期望的令牌受众</param>
    /// <param name="signingKey">令牌签名密钥（当前版本未实现签名验证，预留参数）</param>
    /// <returns>令牌通过所有验证返回true，否则返回false</returns>
    public bool IsTokenValidWithValidation(string token, string issuer, string audience, string signingKey)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return false;
            }

            // 验证payload部分
            var payload = parts[1];
            payload = payload.Replace('-', '+').Replace('_', '/');
            while (payload.Length % 4 != 0)
            {
                payload += '=';
            }

            var payloadBytes = Convert.FromBase64String(payload);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);

            using var doc = JsonDocument.Parse(payloadJson);
            
            // 验证过期时间
            if (!doc.RootElement.TryGetProperty("exp", out var expElement))
            {
                return false;
            }
            var exp = expElement.GetInt64();
            var expiryDate = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
            if (expiryDate <= DateTime.UtcNow)
            {
                return false;
            }
            
            // 验证颁发者
            if (doc.RootElement.TryGetProperty("iss", out var issElement))
            {
                var tokenIssuer = issElement.GetString();
                if (!string.Equals(tokenIssuer, issuer, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            
            // 验证受众
            if (doc.RootElement.TryGetProperty("aud", out var audElement))
            {
                var tokenAudience = audElement.GetString();
                if (!string.Equals(tokenAudience, audience, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 从JWT令牌中提取过期时间
    /// </summary>
    /// <param name="token">JWT令牌</param>
    /// <returns>返回令牌的UTC过期时间，解析失败或令牌无效时返回null</returns>
    public DateTime? GetTokenExpiry(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return null;
            }

            var payload = parts[1];
            payload = payload.Replace('-', '+').Replace('_', '/');
            while (payload.Length % 4 != 0)
            {
                payload += '=';
            }

            var payloadBytes = Convert.FromBase64String(payload);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);

            using var doc = JsonDocument.Parse(payloadJson);
            if (!doc.RootElement.TryGetProperty("exp", out var expElement))
            {
                return null;
            }

            var exp = expElement.GetInt64();
            return DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从JWT令牌中提取用户名
    /// </summary>
    /// <param name="token">JWT令牌</param>
    /// <returns>返回令牌中的用户名字符串，解析失败或令牌中无此字段时返回null</returns>
    public string? GetUsernameFromToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return null;
            }

            var payload = parts[1];
            payload = payload.Replace('-', '+').Replace('_', '/');
            while (payload.Length % 4 != 0)
            {
                payload += '=';
            }

            var payloadBytes = Convert.FromBase64String(payload);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);

            using var doc = JsonDocument.Parse(payloadJson);
            if (!doc.RootElement.TryGetProperty("username", out var usernameElement))
            {
                return null;
            }

            return usernameElement.GetString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从JWT令牌中提取指定名称的声明（Claim）
    /// </summary>
    /// <param name="token">JWT令牌</param>
    /// <param name="claimName">要提取的声明名称</param>
    /// <returns>返回声明的值字符串，解析失败或令牌中无该声明时返回null</returns>
    public string? GetClaimFromToken(string token, string claimName)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(claimName))
        {
            return null;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return null;
            }

            var payload = parts[1];
            payload = payload.Replace('-', '+').Replace('_', '/');
            while (payload.Length % 4 != 0)
            {
                payload += '=';
            }

            var payloadBytes = Convert.FromBase64String(payload);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);

            using var doc = JsonDocument.Parse(payloadJson);
            if (!doc.RootElement.TryGetProperty(claimName, out var claimElement))
            {
                return null;
            }

            return claimElement.GetString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从JWT令牌中提取用户ID（对应sub声明）
    /// </summary>
    /// <param name="token">JWT令牌</param>
    /// <returns>返回用户ID字符串，解析失败或令牌中无sub声明时返回null</returns>
    public string? GetUserIdFromToken(string token)
    {
        // 从token中获取sub claim，这是服务器端用来存储用户Id的
        return GetClaimFromToken(token, "sub");
    }

    /// <summary>
    /// 释放TokenClient使用的资源，包括HttpClient实例
    /// </summary>
    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
