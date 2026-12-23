using System;

namespace EconomicEvaluation.Client.Services;

/// <summary>
/// 产品版本枚举（客户端同构定义，命名与服务端/门户/管理端保持一致）。
/// 历史说明：原"个人版"（编码 1）已合并入专业版，解析时编码 1 与名称 "Personal" 均兼容映射为专业版。
/// </summary>
public enum ProductEdition
{
    /// <summary>社区版。</summary>
    Community = 0,

    /// <summary>专业版（原个人版编码 1 已合并入本版本）。</summary>
    Professional = 2,

    /// <summary>企业版。</summary>
    Enterprise = 3
}

/// <summary>
/// 功能能力位（客户端同构定义）。
/// </summary>
public enum ProductFeature
{
    /// <summary>AI 对话/自动填充（Chat）。</summary>
    Chat,

    /// <summary>用户自定义模板（写操作）。</summary>
    TemplateWrite,

    /// <summary>文档生成（评价文档/报告生成）。</summary>
    DocumentGeneration,

    /// <summary>模型配置（获取/管理服务端模型配置）。</summary>
    ModelConfig,

    /// <summary>是否需要服务端授权（登录 + 有效服务期）。</summary>
    RequiresServerAuth
}

/// <summary>
/// 版本能力矩阵（客户端同构定义，与服务端 EditionFeatures 保持一致）。
/// </summary>
public static class EditionFeatures
{
    /// <summary>
    /// 判断指定版本是否具备某项功能能力。
    /// </summary>
    public static bool Has(ProductEdition edition, ProductFeature feature) => feature switch
    {
        // Chat：专业版与企业版开放
        ProductFeature.Chat => edition is ProductEdition.Professional or ProductEdition.Enterprise,

        // 模板自定义（写操作）：仅企业版开放
        ProductFeature.TemplateWrite => edition == ProductEdition.Enterprise,

        // 文档生成：社区版不开放，专业版与企业版开放
        ProductFeature.DocumentGeneration => edition is ProductEdition.Professional or ProductEdition.Enterprise,

        // 模型配置：社区版不开放，专业版与企业版开放
        ProductFeature.ModelConfig => edition is ProductEdition.Professional or ProductEdition.Enterprise,

        // 需要服务端授权：专业版/企业版需要；社区版不需要
        ProductFeature.RequiresServerAuth => edition is ProductEdition.Professional or ProductEdition.Enterprise,

        _ => false
    };

    /// <summary>
    /// 尝试将原始值解析为 <see cref="ProductEdition"/>。无法识别或为空时回退为社区版。
    /// 历史兼容：编码 1 与名称 "Personal"（个人版）映射为专业版。
    /// </summary>
    public static ProductEdition ParseOrDefault(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ProductEdition.Community;

        var text = value.Trim();
        if (string.Equals(text, "Personal", StringComparison.OrdinalIgnoreCase))
            return ProductEdition.Professional; // 历史兼容：个人版已合并入专业版
        if (int.TryParse(text, out var numeric))
        {
            return numeric switch
            {
                0 => ProductEdition.Community,
                1 => ProductEdition.Professional, // 历史兼容：个人版已合并入专业版
                2 => ProductEdition.Professional,
                3 => ProductEdition.Enterprise,
                _ => ProductEdition.Community,
            };
        }

        return Enum.TryParse<ProductEdition>(text, ignoreCase: true, out var parsed) ? parsed : ProductEdition.Community;
    }
}

/// <summary>
/// 版本功能门禁服务（客户端静态单例，与现有代码风格一致，无需 DI 注册）。
/// </summary>
/// <remarks>
/// 职责：
/// <list type="bullet">
/// <item>确定当前 edition 与可用能力（社区版读本地配置；其余版本读登录后下发的 edition）。</item>
/// <item>为 UI 层提供能力查询入口（Chat 入口、模板自定义 UI 显隐）。</item>
/// <item>暴露 <see cref="EditionChanged"/> 事件，供版本切换后 UI 实时刷新。</item>
/// </list>
/// edition 的唯一权威来源是服务端；客户端缓存仅用于 UI 显隐，最终门禁以服务端为准。
/// </remarks>
public static class EditionFeatureService
{
    private static ProductEdition _current = ProductEdition.Community;
    private static bool _initialized;

    /// <summary>
    /// 版本变更事件。版本切换（管理员/支付升级/授权兑换/过期回退）后触发，UI 订阅后重算能力显隐。
    /// </summary>
    public static event Action<ProductEdition>? EditionChanged;

    /// <summary>
    /// 会话变更事件。登录成功（含启动时自动登录、后台会话刷新）或登出后触发，
    /// UI 订阅后刷新账户菜单状态、tokens 入口显隐等与会话相关的外观。
    /// </summary>
    public static event Action? SessionChanged;

    /// <summary>
    /// 当前产品版本。
    /// </summary>
    /// <remarks>
    /// 优先使用登录后下发的 edition（<see cref="SetFromLogin"/>）；
    /// 未登录（社区版离线场景）时回退到本地配置的 edition（<see cref="Configuration.ConfigManager.Settings.Edition"/>）。
    /// </remarks>
    public static ProductEdition Current
    {
        get
        {
            if (!_initialized)
            {
                _current = EditionFeatures.ParseOrDefault(Configuration.ConfigManager.Settings.Edition);
                _initialized = true;
            }
            return _current;
        }
    }

    /// <summary>
    /// 判断指定功能能力在当前版本下是否可用。
    /// </summary>
    public static bool IsEnabled(ProductFeature feature) => EditionFeatures.Has(Current, feature);

    /// <summary>
    /// 当前版本是否开放 Chat 功能。
    /// </summary>
    public static bool IsChatEnabled => IsEnabled(ProductFeature.Chat);

    /// <summary>
    /// 当前版本是否开放模板自定义（写操作）。
    /// </summary>
    public static bool IsTemplateWriteEnabled => IsEnabled(ProductFeature.TemplateWrite);

    /// <summary>
    /// 当前版本是否开放文档生成。
    /// </summary>
    public static bool IsDocumentGenerationEnabled => IsEnabled(ProductFeature.DocumentGeneration);

    /// <summary>
    /// 当前版本是否开放模型配置。
    /// </summary>
    public static bool IsModelConfigEnabled => IsEnabled(ProductFeature.ModelConfig);

    /// <summary>
    /// 当前版本是否需要服务端授权（登录）。
    /// </summary>
    public static bool RequiresServerAuth => IsEnabled(ProductFeature.RequiresServerAuth);

    /// <summary>
    /// 由登录流程调用，写入服务端下发的 edition 并触发变更事件。
    /// </summary>
    /// <param name="edition">服务端下发的产品版本。</param>
    public static void SetFromLogin(ProductEdition edition)
    {
        var changed = _current != edition || !_initialized;
        _current = edition;
        _initialized = true;
        if (changed)
            EditionChanged?.Invoke(edition);
        // 登录/会话刷新后通知 UI 刷新账户相关外观（登录菜单状态、tokens 显隐等）
        SessionChanged?.Invoke();
    }

    /// <summary>
    /// 由登录流程调用，写入服务端下发的 edition（原始值，便于直接透传登录响应字段）。
    /// </summary>
    public static void SetFromLogin(string? rawEdition) => SetFromLogin(EditionFeatures.ParseOrDefault(rawEdition));

    /// <summary>
    /// 由登录流程调用，写入服务端下发的 edition（数字编码 0/2/3，历史值 1 兼容映射为专业版）。
    /// </summary>
    public static void SetFromLogin(int editionCode) => SetFromLogin(EditionFeatures.ParseOrDefault(editionCode.ToString()));

    /// <summary>
    /// 重置为本地配置的默认版本（登出/会话清除时调用）。
    /// </summary>
    public static void Reset()
    {
        _initialized = false;
        var previous = _current;
        _current = ProductEdition.Community;
        if (previous != _current)
            EditionChanged?.Invoke(_current);
        // 登出后通知 UI 刷新账户相关外观
        SessionChanged?.Invoke();
    }
}