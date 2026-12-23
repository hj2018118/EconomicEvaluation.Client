using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;

namespace EconomicEvaluation.Client.Services;

/// <summary>
/// 授权（许可证）客户端：调用服务端 <c>/license/redeem</c> 兑换产品版本。
/// </summary>
/// <remarks>
/// 社区版用户通过导入授权码升级为个人/专业/企业版。兑换成功后服务端会下发新版本，
/// 客户端据此刷新功能门禁（Chat/模板自定义显隐）。
/// </remarks>
public sealed class LicenseClient
{
    private readonly Uri _baseUri;
    private readonly TimeSpan _timeout;
    private readonly HttpClient _httpClient;

    public LicenseClient()
    {
        var settings = ConfigManager.Settings;
        _baseUri = ServerEndpointResolver.GetServerBaseUri(settings);
        _timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds <= 0 ? 10 : settings.RequestTimeoutSeconds);
        _httpClient = new HttpClient { BaseAddress = _baseUri, Timeout = _timeout };
    }

    /// <summary>
    /// 授权兑换结果。
    /// </summary>
    public sealed class RedeemResult
    {
        /// <summary>是否兑换成功。</summary>
        public bool IsSuccess { get; init; }

        /// <summary>提示信息（成功或失败原因）。</summary>
        public string Message { get; init; } = "";

        /// <summary>兑换后的产品版本（成功时有值）。</summary>
        public ProductEdition Edition { get; init; } = ProductEdition.Community;
    }

    /// <summary>
    /// 兑换授权码：向服务端提交用户名与授权码，换取产品版本升级。
    /// </summary>
    /// <param name="username">用户名（账号）。</param>
    /// <param name="licenseKey">授权码（许可证密钥）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>兑换结果。</returns>
    public async Task<RedeemResult> RedeemAsync(string username, string licenseKey, CancellationToken ct)
    {
        try
        {
            var body = new JsonObject
            {
                ["username"] = username,
                ["licenseKey"] = licenseKey
            };
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync("/license/redeem", content, ct);
            var json = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                var message = TryExtractMessage(json) ?? $"授权兑换失败：HTTP {(int)response.StatusCode}";
                return new RedeemResult { IsSuccess = false, Message = message };
            }

            var edition = ParseEdition(json);
            return new RedeemResult
            {
                IsSuccess = true,
                Message = "授权兑换成功。",
                Edition = edition
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new RedeemResult { IsSuccess = false, Message = $"授权兑换失败：{ex.Message}" };
        }
    }

    private static ProductEdition ParseEdition(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("edition", out var ed) && ed.ValueKind == JsonValueKind.Number)
                return EditionFeatures.ParseOrDefault(ed.GetInt32().ToString());
        }
        catch
        {
            // 解析失败回退社区版
        }
        return ProductEdition.Community;
    }

    private static string? TryExtractMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                return msg.GetString();
        }
        catch
        {
            // 忽略解析异常
        }
        return null;
    }
}