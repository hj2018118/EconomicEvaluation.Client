namespace EconomicEvaluation.Client.ViewModels;

using System;
using System.Text.Json.Serialization;

public sealed record LoginRequest(
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("password")] string Password,
    [property: JsonPropertyName("rememberMe")] bool RememberMe);

public sealed class LoginResponse
{
    /// <summary>
    /// 认证令牌，用于后续API请求的身份验证
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    /// <summary>
    /// 用户的显示名称，用于界面展示
    /// </summary>
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    /// <summary>
    /// 登录响应消息，通常在失败时返回错误描述
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>
    /// 用户可用的总Token数量
    /// </summary>
    [JsonPropertyName("totalTokens")]
    public long TotalTokens { get; init; }

    /// <summary>
    /// 基础配额Token数量，每月自动重置的基础额度
    /// </summary>
    [JsonPropertyName("baseQuota")]
    public long BaseQuota { get; init; }

    /// <summary>
    /// 临时配额Token数量，通常为额外购买或赠送的额度
    /// </summary>
    [JsonPropertyName("tempQuota")]
    public long TempQuota { get; init; }

    /// <summary>
    /// 基础配额上次重置时间
    /// </summary>
    [JsonPropertyName("baseQuotaResetTime")]
    public DateTime? BaseQuotaResetTime { get; init; }

    /// <summary>
    /// 临时配额过期时间，过期后临时额度将失效
    /// </summary>
    [JsonPropertyName("tempQuotaExpiryDate")]
    public DateTime? TempQuotaExpiryDate { get; init; }

    /// <summary>
    /// 已使用的Token数量
    /// </summary>
    [JsonPropertyName("usedTokens")]
    public long UsedTokens { get; init; }

    /// <summary>
    /// 剩余可用的Token数量
    /// </summary>
    [JsonPropertyName("remainingTokens")]
    public long RemainingTokens { get; init; }

    /// <summary>
    /// 基础配额下次重置时间
    /// </summary>
    [JsonPropertyName("nextBaseQuotaResetTime")]
    public DateTime? NextBaseQuotaResetTime { get; init; }

    /// <summary>
    /// 服务开始时间（UTC）
    /// </summary>
    [JsonPropertyName("serviceStartUtc")]
    public DateTime ServiceStartUtc { get; init; }

    /// <summary>
    /// 服务持续时长（天）
    /// </summary>
    [JsonPropertyName("serviceDurationDays")]
    public int ServiceDurationDays { get; init; }

    /// <summary>
    /// 服务结束时间（UTC），过期后将无法使用服务
    /// </summary>
    [JsonPropertyName("serviceEndUtc")]
    public DateTime ServiceEndUtc { get; init; }

    /// <summary>
    /// 用户的产品版本（0=社区版，2=专业版，3=企业版；历史值 1=个人版 兼容映射为专业版）。客户端据此进行功能门禁。
    /// </summary>
    [JsonPropertyName("edition")]
    public int Edition { get; init; }
}

/// <summary>
/// 登录操作的结果封装类，用于在应用内部传递登录状态和用户信息
/// </summary>
public sealed class LoginResult
{
    /// <summary>
    /// 登录是否成功
    /// </summary>
    public bool IsSuccess { get; }
    
    /// <summary>
    /// 认证令牌，登录成功时返回
    /// </summary>
    public string? Token { get; }
    
    /// <summary>
    /// 用户的显示名称
    /// </summary>
    public string? DisplayName { get; }
    
    /// <summary>
    /// 错误消息，登录失败时返回错误描述
    /// </summary>
    public string? ErrorMessage { get; }
    
    // Chat Tokens 统计信息
    /// <summary>
    /// 用户可用的总Token数量
    /// </summary>
    public long TotalTokens { get; }
    
    /// <summary>
    /// 已使用的Token数量
    /// </summary>
    public long UsedTokens { get; }
    
    /// <summary>
    /// 剩余可用的Token数量
    /// </summary>
    public long RemainingTokens { get; }
    
    /// <summary>
    /// 基础配额Token数量，每月自动重置的基础额度
    /// </summary>
    public long BaseQuota { get; }
    
    /// <summary>
    /// 临时配额Token数量，通常为额外购买或赠送的额度
    /// </summary>
    public long TempQuota { get; }
    
    /// <summary>
    /// 基础配额下次重置时间
    /// </summary>
    public DateTime? NextResetDate { get; }
    
    /// <summary>
    /// 临时配额过期时间，过期后临时额度将失效
    /// </summary>
    public DateTime? TempTokensExpiryDate { get; }
    
    /// <summary>
    /// 服务结束时间（UTC），过期后将无法使用服务
    /// </summary>
    public DateTime? ServiceEndUtc { get; }

    /// <summary>
    /// 用户的产品版本（0=社区版，2=专业版，3=企业版；历史值 1=个人版 兼容映射为专业版）。客户端据此进行功能门禁。
    /// </summary>
    public int Edition { get; }

    /// <summary>
    /// 私有构造函数，通过静态工厂方法创建实例
    /// </summary>
    /// <param name="isSuccess">登录是否成功的状态标记</param>
    /// <param name="token">认证令牌，成功登录时返回的身份验证凭证</param>
    /// <param name="displayName">用户的显示名称，用于界面展示用户身份</param>
    /// <param name="errorMessage">登录失败时的错误描述信息，成功时为null</param>
    /// <param name="totalTokens">用户账户可用的总Token数量</param>
    /// <param name="usedTokens">当前周期内已经使用的Token数量</param>
    /// <param name="remainingTokens">当前剩余可使用的Token数量</param>
    /// <param name="baseQuota">每月自动重置的基础配额Token数量</param>
    /// <param name="tempQuota">额外购买或赠送的临时配额Token数量</param>
    /// <param name="nextResetDate">基础配额的下次自动重置时间</param>
    /// <param name="tempTokensExpiryDate">临时配额的过期时间，过期后失效</param>
    /// <param name="serviceEndUtc">服务的结束时间（UTC），过期后无法使用服务</param>
    private LoginResult(bool isSuccess, string? token, string? displayName, string? errorMessage,
                       long totalTokens, long usedTokens, long remainingTokens, long baseQuota, long tempQuota,
                       DateTime? nextResetDate, DateTime? tempTokensExpiryDate, DateTime? serviceEndUtc, int edition)
    {
        // 初始化登录成功状态属性
        IsSuccess = isSuccess;
        // 初始化认证令牌属性
        Token = token;
        // 初始化用户显示名称属性
        DisplayName = displayName;
        // 初始化错误消息属性
        ErrorMessage = errorMessage;
        // 初始化总Token数量属性
        TotalTokens = totalTokens;
        // 初始化已使用Token数量属性
        UsedTokens = usedTokens;
        // 初始化剩余可用Token数量属性
        RemainingTokens = remainingTokens;
        // 初始化基础配额Token数量属性
        BaseQuota = baseQuota;
        // 初始化临时配额Token数量属性
        TempQuota = tempQuota;
        // 初始化基础配额下次重置时间属性
        NextResetDate = nextResetDate;
        // 初始化临时配额过期时间属性
        TempTokensExpiryDate = tempTokensExpiryDate;
        // 初始化服务结束时间属性
        ServiceEndUtc = serviceEndUtc;
        // 初始化产品版本属性
        Edition = edition;
    }

    /// <summary>
    /// 创建登录成功的结果对象
    /// </summary>
    /// <param name="token">认证令牌</param>
    /// <param name="displayName">用户显示名称</param>
    /// <param name="totalTokens">总Token数量</param>
    /// <param name="usedTokens">已使用Token数量</param>
    /// <param name="remainingTokens">剩余Token数量</param>
    /// <param name="baseQuota">基础配额数量</param>
    /// <param name="tempQuota">临时配额数量</param>
    /// <param name="nextResetDate">基础配额下次重置时间</param>
    /// <param name="tempTokensExpiryDate">临时配额过期时间</param>
    /// <param name="serviceEndUtc">服务结束时间</param>
    /// <returns>登录成功的LoginResult实例</returns>
    public static LoginResult Success(string? token, string? displayName,
                                     long totalTokens = 0, long usedTokens = 0, long remainingTokens = 0,
                                     long baseQuota = 0, long tempQuota = 0,
                                     DateTime? nextResetDate = null, DateTime? tempTokensExpiryDate = null,
                                     DateTime? serviceEndUtc = null, int edition = 0) =>
        new(true, token, displayName, null, totalTokens, usedTokens, remainingTokens,
            baseQuota, tempQuota, nextResetDate, tempTokensExpiryDate, serviceEndUtc, edition);

    /// <summary>
    /// 创建登录失败的结果对象
    /// </summary>
    /// <param name="errorMessage">错误描述信息</param>
    /// <returns>登录失败的LoginResult实例</returns>
    public static LoginResult Fail(string errorMessage) =>
        new(false, null, null, errorMessage, 0, 0, 0, 0, 0, null, null, null, 0);
}
