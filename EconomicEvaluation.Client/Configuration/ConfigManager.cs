namespace EconomicEvaluation.Client.Configuration;

using System;
using System.IO;
using System.Xml;

public static class ConfigManager
{
    // 定义延迟初始化的配置实例，只有第一次访问时才会调用LoadSettings加载配置
    private static readonly Lazy<ConfigSettings> _settings = new Lazy<ConfigSettings>(LoadSettings);
    // 用于存储XML格式的配置覆写字符串，允许外部传入自定义配置覆盖本地文件
    private static string? _settingsXmlOverride;

    // 对外暴露的配置属性，访问时会触发延迟加载，获取配置实例
    public static ConfigSettings Settings => _settings.Value;

    // 提供给外部设置XML配置的方法，用于覆写默认加载的配置
    public static void SetSettingsXml(string? xml)
    {
        // 如果传入的XML为空或全是空白字符，直接返回不做处理
        if (string.IsNullOrWhiteSpace(xml))
            return;
        // 如果配置已经被初始化过（_settings.Value已被访问），则不能再修改，直接返回
        if (_settings.IsValueCreated)
            return;

        // 保存传入的XML配置覆写，后续加载配置时会优先使用
        _settingsXmlOverride = xml;
    }

    // 加载配置的核心方法，由Lazy<T>的延迟初始化机制调用
    private static ConfigSettings LoadSettings()
    {
        // 先创建一个默认的配置实例，所有属性使用ConfigSettings中定义的默认值
        var settings = new ConfigSettings();

        // 如果存在外部传入的XML配置覆写，优先使用这个配置
        if (!string.IsNullOrWhiteSpace(_settingsXmlOverride))
        {
            // 尝试解析XML字符串并将配置应用到settings对象
            TryLoadFromXml(settings, _settingsXmlOverride);
            // 解析完成后直接返回配置，不再加载本地文件
            return settings;
        }

        // 如果当前运行环境是浏览器（WASM环境），不读取本地文件，直接返回默认配置
        if (OperatingSystem.IsBrowser())
        {
            return settings;
        }

        // 定义所有可能存放配置文件的路径，按优先级排序，先找到的会被使用
        var possiblePaths = new[]
        {
            // 应用程序根目录下的Configuration文件夹中的配置文件
            Path.Combine(AppContext.BaseDirectory, "Configuration", "economic_evaluation.config"),
            // 应用程序根目录下直接存放的配置文件
            Path.Combine(AppContext.BaseDirectory, "economic_evaluation.config"),
            // 当前执行程序集所在目录下的Configuration文件夹中的配置文件，获取不到程序集路径时 fallback 到应用根目录
            Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory, "Configuration", "economic_evaluation.config"),
            // 当前工作目录下的Configuration文件夹中的配置文件
            Path.Combine(Environment.CurrentDirectory, "Configuration", "economic_evaluation.config"),
            // 应用程序根目录下的Config文件夹中的配置文件
            Path.Combine(AppContext.BaseDirectory, "Config", "economic_evaluation.config"),
            // 当前执行程序集所在目录下的Config文件夹中的配置文件，获取不到程序集路径时 fallback 到应用根目录
            Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory, "Config", "economic_evaluation.config"),
            // 当前工作目录下的Config文件夹中的配置文件
            Path.Combine(Environment.CurrentDirectory, "Config", "economic_evaluation.config")
        };

        // 用于存储最终找到的有效配置文件路径，初始化为null表示未找到
        string? configPath = null;
        // 遍历所有可能的路径，按顺序检查文件是否存在
        foreach (var path in possiblePaths)
        {
            if (File.Exists(path))
            {
                // 找到第一个存在的配置文件，记录路径并跳出循环
                configPath = path;
                break;
            }
        }

        // 如果所有路径都没找到配置文件，直接返回默认配置
        if (configPath == null)
        {
            return ApplyRuntimeOverrides(settings);
        }

        try
        {
            // 创建XML文档对象，加载找到的配置文件
            var doc = new XmlDocument();
            doc.Load(configPath);

            // 将XML文档中的配置解析并应用到settings对象
            ApplyFromXmlDocument(settings, doc);
        }
        // 捕获加载或解析配置文件过程中出现的任何异常，忽略错误保证程序能继续运行
        catch
        {
        }

        // 返回最终的配置对象
        return ApplyRuntimeOverrides(settings);
    }

    /// <summary>
    /// 运行时环境变量覆盖：优先级最高（晚于 config 文件读取后应用）。
    /// Agent OS 部署时用于把桌面端 ServerBaseUrl 统一指向反向代理入口
    /// （例如 http://host/ee-api），无需修改装机内配置。
    /// 浏览器（WASM）与 XML 覆写路径不经过此处。
    /// </summary>
    /// <param name="settings">待应用覆盖的配置实例</param>
    /// <returns>应用覆盖后的配置实例</returns>
    private static ConfigSettings ApplyRuntimeOverrides(ConfigSettings settings)
    {
        var envServerBaseUrl = Environment.GetEnvironmentVariable("ECONOMIC_EVALUATION_SERVER_BASE_URL");
        if (!string.IsNullOrWhiteSpace(envServerBaseUrl))
        {
            settings.ServerBaseUrl = envServerBaseUrl.Trim();
        }

        return settings;
    }

    /// <summary>
    /// 尝试从XML字符串中加载配置并应用到settings对象
    /// </summary>
    /// <param name="settings">配置实例，用于存储解析后的配置值</param>
    /// <param name="xml">包含配置信息的XML字符串</param>
    private static void TryLoadFromXml(ConfigSettings settings, string xml)
    {
        // 包裹在try-catch中，防止XML解析失败导致程序崩溃
        try
        {
            // 创建XML文档对象
            var doc = new XmlDocument();
            // 加载传入的XML字符串到文档对象中
            doc.LoadXml(xml);
            // 调用通用的XML解析方法，将文档中的配置应用到settings实例
            ApplyFromXmlDocument(settings, doc);
        }
        // 捕获所有异常，静默处理保证主程序正常运行
        catch
        {
        }
    }

    /// <summary>
    /// 从XML文档对象中解析appSettings节点的配置，并应用到settings实例
    /// </summary>
    /// <param name="settings">配置实例，用于存储解析后的配置值</param>
    /// <param name="doc">已加载的XML文档对象</param>
    private static void ApplyFromXmlDocument(ConfigSettings settings, XmlDocument doc)
    {
        // 使用XPath查询文档中所有路径下的appSettings节点，获取配置根节点
        var appSettings = doc.SelectSingleNode("//appSettings");
        // 如果没有找到appSettings节点，直接返回不做任何处理
        if (appSettings == null)
        {
            return;
        }

        // 遍历appSettings节点下的所有子节点，处理每个配置项
        foreach (XmlNode node in appSettings.ChildNodes)
        {
            // 跳过非元素节点，以及节点名称不是"add"的节点，只处理标准的add配置项
            if (node.NodeType != XmlNodeType.Element || node.Name != "add")
            {
                continue;
            }

            // 从节点属性中提取key和value的值，使用空条件运算符避免空引用异常
            var key = node.Attributes?["key"]?.Value;
            var value = node.Attributes?["value"]?.Value;

            // 如果key为空或空白，或者value为null，跳过这个无效的配置项
            if (string.IsNullOrWhiteSpace(key) || value == null)
            {
                continue;
            }

            // 根据key的值匹配对应的配置属性，将解析后的值写入settings实例
            switch (key)
            {
                // 服务器基础URL配置，直接赋值字符串
                case "ServerBaseUrl":
                    settings.ServerBaseUrl = value;
                    break;
                // 登录接口路径配置，直接赋值字符串
                case "LoginPath":
                    settings.LoginPath = value;
                    break;
                // 令牌获取接口路径配置，直接赋值字符串
                case "TokensPath":
                    settings.TokensPath = value;
                    break;
                // 请求超时秒数配置，尝试解析为整数，解析成功才赋值
                case "RequestTimeoutSeconds":
                    if (int.TryParse(value, out var timeout))
                    {
                        settings.RequestTimeoutSeconds = timeout;
                    }
                    break;
                // 帮助网站URL配置，直接赋值字符串
                case "HelpWebsiteUrl":
                    settings.HelpWebsiteUrl = value;
                    break;
                // 模板文件根路径配置，直接赋值字符串
                case "TemplatesPath":
                    settings.TemplatesPath = value;
                    break;
                // 新项目信息模板路径配置，直接赋值字符串
                case "NewProjectInfoTemplatePath":
                    settings.NewProjectInfoTemplatePath = value;
                    break;
                // 所有模板汇总路径配置，直接赋值字符串
                case "AllTemplatePath":
                    settings.AllTemplatePath = value;
                    break;
                // 项目保存路径配置，直接赋值字符串
                case "SaveProjectPath":
                    settings.SaveProjectPath = value;
                    break;
                // 最大提示令牌数配置，尝试解析为整数，解析成功才赋值
                case "MaxPromptTokens":
                    if (int.TryParse(value, out var maxTokens))
                    {
                        settings.MaxPromptTokens = maxTokens;
                    }
                    break;
                // 大语言模型供应商列表接口路径配置，直接赋值字符串
                case "LlmProvidersPath":
                    settings.LlmProvidersPath = value;
                    break;
                // 大语言模型连接测试接口路径配置，直接赋值字符串
                case "LlmTestConnectionPath":
                    settings.LlmTestConnectionPath = value;
                    break;
                // 大语言模型聊天完成接口路径配置，直接赋值字符串
                case "LlmChatCompletionPath":
                    settings.LlmChatCompletionPath = value;
                    break;
                // 大语言模型聊天流接口路径配置，直接赋值字符串
                case "LlmChatStreamPath":
                    settings.LlmChatStreamPath = value;
                    break;
                // 默认大语言模型供应商ID配置，直接赋值字符串
                case "LlmDefaultProviderId":
                    settings.LlmDefaultProviderId = value;
                    break;
                // 客户端日志启用状态配置，尝试解析为布尔值，解析成功才赋值
                case "ClientLogEnabled":
                    if (bool.TryParse(value, out var logEnabled))
                        settings.ClientLogEnabled = logEnabled;
                    break;
                // 客户端日志上传接口路径配置，直接赋值字符串
                case "ClientLogIngestPath":
                    settings.ClientLogIngestPath = value;
                    break;
                // 客户端日志单个文件最大字节数配置，尝试解析为整数，解析成功才赋值
                case "ClientLogMaxFileBytes":
                    if (int.TryParse(value, out var maxFileBytes))
                        settings.ClientLogMaxFileBytes = maxFileBytes;
                    break;
                // 客户端日志最大保留文件数配置，尝试解析为整数，解析成功才赋值
                case "ClientLogMaxFileCount":
                    if (int.TryParse(value, out var maxFileCount))
                        settings.ClientLogMaxFileCount = maxFileCount;
                    break;
                // 客户端日志上传启用状态配置，尝试解析为布尔值，解析成功才赋值
                case "ClientLogUploadEnabled":
                    if (bool.TryParse(value, out var uploadEnabled))
                        settings.ClientLogUploadEnabled = uploadEnabled;
                    break;
                // 客户端日志上传批次大小配置，尝试解析为整数，解析成功才赋值
                case "ClientLogUploadBatchSize":
                    if (int.TryParse(value, out var uploadBatchSize))
                        settings.ClientLogUploadBatchSize = uploadBatchSize;
                    break;
                // 产品版本配置（社区版离线场景使用），直接赋值字符串
                case "Edition":
                    settings.Edition = value;
                    break;
            }
        }
    }
}

/// <summary>
/// 存储所有应用程序配置的强类型设置类，密封类防止继承
/// </summary>
public sealed class ConfigSettings
{
    /// <summary>
    /// 服务器API的基础URL地址
    /// </summary>
    public string? ServerBaseUrl { get; set; }
    /// <summary>
    /// 用户登录接口的相对路径
    /// </summary>
    public string? LoginPath { get; set; }
    /// <summary>
    /// 获取身份令牌接口的相对路径
    /// </summary>
    public string? TokensPath { get; set; }
    /// <summary>
    /// HTTP请求的超时时间，单位为秒
    /// </summary>
    public int RequestTimeoutSeconds { get; set; }
    /// <summary>
    /// 帮助文档网站的URL地址
    /// </summary>
    public string? HelpWebsiteUrl { get; set; }
    /// <summary>
    /// 模板文件存放的根路径
    /// </summary>
    public string? TemplatesPath { get; set; }
    /// <summary>
    /// 新项目信息模板文件的路径
    /// </summary>
    public string? NewProjectInfoTemplatePath { get; set; }
    /// <summary>
    /// 所有模板汇总文件的路径
    /// </summary>
    public string? AllTemplatePath { get; set; }
    /// <summary>
    /// 项目文件保存的根路径
    /// </summary>
    public string? SaveProjectPath { get; set; }
    /// <summary>
    /// 大语言模型请求允许的最大提示令牌数量
    /// </summary>
    public int MaxPromptTokens { get; set; }
    /// <summary>
    /// 获取大语言模型供应商列表接口的相对路径
    /// </summary>
    public string? LlmProvidersPath { get; set; }
    /// <summary>
    /// 测试大语言模型连接可用性接口的相对路径
    /// </summary>
    public string? LlmTestConnectionPath { get; set; }
    /// <summary>
    /// 大语言模型聊天完成（非流式）接口的相对路径
    /// </summary>
    public string? LlmChatCompletionPath { get; set; }
    /// <summary>
    /// 大语言模型聊天流式输出接口的相对路径
    /// </summary>
    public string? LlmChatStreamPath { get; set; }
    /// <summary>
    /// 默认使用的大语言模型供应商唯一标识
    /// </summary>
    public string? LlmDefaultProviderId { get; set; }

    /// <summary>
    /// 是否启用客户端本地日志记录，默认值：true
    /// </summary>
    public bool ClientLogEnabled { get; set; } = true;
    /// <summary>
    /// 客户端日志上传接口的相对路径，默认值："/api/client-logs"
    /// </summary>
    public string? ClientLogIngestPath { get; set; } = "/api/client-logs";
    /// <summary>
    /// 单个客户端日志文件允许的最大字节数，默认值：10MB（10*1024*1024）
    /// </summary>
    public int ClientLogMaxFileBytes { get; set; } = 10 * 1024 * 1024;
    /// <summary>
    /// 客户端日志文件最多保留的数量，超出后会删除最早的文件，默认值：20
    /// </summary>
    public int ClientLogMaxFileCount { get; set; } = 20;
    /// <summary>
    /// 是否启用客户端日志自动上传到服务器，浏览器环境默认开启，默认值：当前是否为浏览器运行环境
    /// </summary>
    public bool ClientLogUploadEnabled { get; set; } = OperatingSystem.IsBrowser();
    /// <summary>
    /// 每次批量上传日志的最大条目数量，默认值：20
    /// </summary>
    public int ClientLogUploadBatchSize { get; set; } = 20;

    /// <summary>
    /// 产品版本（0=社区版，2=专业版，3=企业版；历史值 1=个人版 兼容映射为专业版）。
    /// 社区版离线场景使用本地配置；个人/专业/企业版以服务端登录下发的 edition 为准。
    /// 默认社区版。
    /// </summary>
    public string? Edition { get; set; } = "Community";
}
