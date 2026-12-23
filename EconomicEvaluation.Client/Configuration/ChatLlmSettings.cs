namespace EconomicEvaluation.Client.Configuration;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using EconomicEvaluation.Client.Services.Logging;

/// <summary>
/// 大语言模型聊天设置主类，存储全局模式选择和基础配置关联
/// </summary>
public sealed class ChatLlmSettings
{
    /// <summary>
    /// 运行模式，默认使用服务端配置(server)，也可选择自定义配置(custom)
    /// </summary>
    public string Mode { get; set; } = "server";
    /// <summary>
    /// 选中的服务端配置ID，仅在server模式下生效
    /// </summary>
    public string? SelectedServerConfigId { get; set; }
    /// <summary>
    /// 选中的自定义提供商名称，仅在custom模式下生效
    /// </summary>
    public string? SelectedCustomProvider { get; set; }
    /// <summary>
    /// 旧版本：选中的自定义配置ID，仅用于迁移兼容，新版本已弃用
    /// </summary>
    public string? SelectedCustomConfigId { get; set; }
    /// <summary>
    /// 旧版本：自定义配置列表，仅用于迁移兼容，新版本已按提供商拆分存储
    /// </summary>
    public List<CustomChatLlmConfig> CustomConfigs { get; set; } = new();
    /// <summary>
    /// 旧版本：单条自定义配置，仅用于迁移兼容，新版本已拆分为独立文件存储
    /// </summary>
    public CustomChatLlmConfig Custom { get; set; } = new();
}

/// <summary>
/// 自定义大语言模型配置类，存储单个服务商的连接和参数配置
/// </summary>
public sealed class CustomChatLlmConfig
{
    /// <summary>
    /// 配置唯一标识ID
    /// </summary>
    public string Id { get; set; } = "";
    /// <summary>
    /// 配置显示名称，默认显示"自定义"
    /// </summary>
    public string Name { get; set; } = "自定义";
    /// <summary>
    /// 服务提供商类型，默认使用OpenAI兼容模式
    /// </summary>
    public string Provider { get; set; } = "OpenAICompatible";
    /// <summary>
    /// API接口基础地址，空值使用提供商默认地址
    /// </summary>
    public string BaseUrl { get; set; } = "";
    /// <summary>
    /// 使用的模型名称，空值使用提供商默认模型
    /// </summary>
    public string Model { get; set; } = "";
    /// <summary>
    /// API访问密钥，用于身份验证
    /// </summary>
    public string ApiKey { get; set; } = "";
    /// <summary>
    /// Dify平台专用：用户标识
    /// </summary>
    public string DifyUser { get; set; } = "";
    /// <summary>
    /// Dify平台专用：会话ID，用于保持对话上下文
    /// </summary>
    public string DifyConversationId { get; set; } = "";
    /// <summary>
    /// Dify工作流专用：请求参数输入键名，默认使用"query"
    /// </summary>
    public string DifyWorkflowInputKey { get; set; } = "query";
    /// <summary>
    /// 是否启用联网搜索功能，增强模型信息获取能力
    /// </summary>
    public bool EnableWebSearch { get; set; }
}

/// <summary>
/// 大语言模型设置存储接口，定义配置的加载、保存和清理操作规范
/// </summary>
public interface IChatLlmSettingsStore
{
    /// <summary>
    /// 加载指定用户的大语言模型设置
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <returns>加载完成并标准化的设置对象</returns>
    ChatLlmSettings Load(string? username);
    /// <summary>
    /// 保存指定用户的大语言模型设置
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="settings">要保存的设置对象</param>
    void Save(string? username, ChatLlmSettings settings);
    /// <summary>
    /// 清除指定用户的所有大语言模型配置文件
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    void Clear(string? username);
    /// <summary>
    /// 加载指定用户指定提供商的自定义配置
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="provider">提供商名称</param>
    /// <returns>加载完成并标准化的自定义配置对象</returns>
    CustomChatLlmConfig LoadCustomConfig(string? username, string provider);
    /// <summary>
    /// 保存指定用户指定提供商的自定义配置
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="provider">提供商名称</param>
    /// <param name="config">要保存的自定义配置对象</param>
    void SaveCustomConfig(string? username, string provider, CustomChatLlmConfig config);
}

/// <summary>
/// 大语言模型设置存储静态代理类，统一管理全局存储实例并转发操作
/// </summary>
public static class ChatLlmSettingsStore
{
    /// <summary>
    /// 当前使用的存储实例，默认使用文件存储实现
    /// </summary>
    public static IChatLlmSettingsStore Current { get; set; } = new FileChatLlmSettingsStore();

    /// <summary>
    /// 转发加载设置请求到当前存储实例
    /// </summary>
    public static ChatLlmSettings Load(string? username)
    {
        return Current.Load(username);
    }

    /// <summary>
    /// 转发保存设置请求到当前存储实例
    /// </summary>
    public static void Save(string? username, ChatLlmSettings settings)
    {
        Current.Save(username, settings);
    }

    /// <summary>
    /// 转发清除配置请求到当前存储实例
    /// </summary>
    public static void Clear(string? username)
    {
        Current.Clear(username);
    }

    /// <summary>
    /// 转发加载自定义配置请求到当前存储实例
    /// </summary>
    public static CustomChatLlmConfig LoadCustomConfig(string? username, string provider)
    {
        return Current.LoadCustomConfig(username, provider);
    }

    /// <summary>
    /// 转发保存自定义配置请求到当前存储实例
    /// </summary>
    public static void SaveCustomConfig(string? username, string provider, CustomChatLlmConfig config)
    {
        Current.SaveCustomConfig(username, provider, config);
    }

    /// <summary>
    /// 标准化主设置对象，补全缺失的默认值，格式化字符串
    /// </summary>
    /// <param name="settings">要标准化的设置对象</param>
    /// <returns>标准化后的设置对象</returns>
    public static ChatLlmSettings Normalize(ChatLlmSettings settings)
    {
        // 自定义提供商为空时，默认使用OpenAI兼容模式，并去除首尾空白字符
        settings.SelectedCustomProvider = string.IsNullOrWhiteSpace(settings.SelectedCustomProvider) ? "OpenAICompatible" : settings.SelectedCustomProvider.Trim();
        return settings;
    }
}

/// <summary>
/// 基于本地文件的大语言模型设置存储实现类，将配置持久化到本地磁盘
/// </summary>
internal sealed class FileChatLlmSettingsStore : IChatLlmSettingsStore
{
    /// <summary>
    /// 精简版主设置类，仅存储必要的核心配置，减少文件体积
    /// </summary>
    private sealed class ChatLlmSettingsSlim
    {
        /// <summary>
        /// 运行模式，和主设置保持一致
        /// </summary>
        public string Mode { get; set; } = "server";
        /// <summary>
        /// 选中的服务端配置ID，和主设置保持一致
        /// </summary>
        public string? SelectedServerConfigId { get; set; }
        /// <summary>
        /// 选中的自定义提供商名称，和主设置保持一致
        /// </summary>
        public string? SelectedCustomProvider { get; set; }
    }

    /// <summary>
    /// 从本地文件加载指定用户的大语言模型设置
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <returns>加载完成并标准化的设置对象</returns>
    public ChatLlmSettings Load(string? username)
    {
        try
        {
            // 获取配置文件的完整路径
            var path = GetFilePath(username);
            // 文件不存在时返回全新的默认设置
            if (!File.Exists(path))
                return ChatLlmSettingsStore.Normalize(new ChatLlmSettings());

            // 读取文件内容并反序列化为设置对象，不区分JSON属性名大小写
            var json = File.ReadAllText(path);
            var obj = JsonSerializer.Deserialize<ChatLlmSettings>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new ChatLlmSettings();
            // 执行旧版本配置迁移，将旧格式的自定义配置转换为新的按提供商存储格式
            MigrateLegacyCustomConfigs(username, obj);
            // 标准化设置对象
            var normalized = ChatLlmSettingsStore.Normalize(obj);
            // 清空旧版本遗留的配置字段，避免占用内存
            normalized.CustomConfigs = new List<CustomChatLlmConfig>();
            normalized.Custom = new CustomChatLlmConfig();
            normalized.SelectedCustomConfigId = null;
            return normalized;
        }
        catch (Exception ex)
        {
            // 记录加载失败日志后返回全新的默认设置，保证程序可用性
            ClientLogger.Warn("chat.settings.load_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username },
                category: "config");
            return ChatLlmSettingsStore.Normalize(new ChatLlmSettings());
        }
    }

    /// <summary>
    /// 将指定用户的大语言模型设置保存到本地文件
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="settings">要保存的设置对象</param>
    public void Save(string? username, ChatLlmSettings settings)
    {
        try
        {
            // 获取配置文件的完整路径
            var path = GetFilePath(username);
            // 确保存储目录存在，不存在则创建
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 创建精简版设置对象，仅存储必要核心配置
            var slim = new ChatLlmSettingsSlim
            {
                Mode = settings.Mode ?? "server",
                SelectedServerConfigId = settings.SelectedServerConfigId,
                SelectedCustomProvider = string.IsNullOrWhiteSpace(settings.SelectedCustomProvider) ? "OpenAICompatible" : settings.SelectedCustomProvider.Trim()
            };
            // 序列化为格式化JSON并写入文件
            var json = JsonSerializer.Serialize(slim, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            // 记录保存失败日志，避免保存失败影响程序运行
            ClientLogger.Warn("chat.settings.save_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username },
                category: "config");
        }
    }

    /// <summary>
    /// 删除指定用户的所有大语言模型配置文件
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    public void Clear(string? username)
    {
        try
        {
            // 获取用户配置目录路径
            var dir = Path.GetDirectoryName(GetFilePath(username));
            // 目录存在时，删除所有自定义配置文件
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                foreach (var f in Directory.GetFiles(dir, "chat-llm.custom.*.json"))
                {
                    try { File.Delete(f); } catch { }
                }
            }
            // 删除主配置文件
            var path = GetFilePath(username);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            ClientLogger.Warn("chat.settings.clear_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username },
                category: "config");
        }
    }

    /// <summary>
    /// 从本地文件加载指定用户指定提供商的自定义配置
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="provider">提供商名称</param>
    /// <returns>加载完成并标准化的自定义配置对象</returns>
    public CustomChatLlmConfig LoadCustomConfig(string? username, string provider)
    {
        try
        {
            // 获取自定义配置文件的完整路径
            var path = GetCustomFilePath(username, provider);
            // 文件不存在时返回全新的默认配置
            if (!File.Exists(path))
                return NormalizeCustom(new CustomChatLlmConfig { Provider = provider ?? "OpenAICompatible" });
            // 读取文件内容并反序列化为配置对象，不区分JSON属性名大小写
            var json = File.ReadAllText(path);
            var obj = JsonSerializer.Deserialize<CustomChatLlmConfig>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new CustomChatLlmConfig();
            // 配置中提供商为空时，使用传入的提供商名称补全
            if (string.IsNullOrWhiteSpace(obj.Provider))
                obj.Provider = provider ?? "OpenAICompatible";
            // 标准化配置对象并返回
            return NormalizeCustom(obj);
        }
        catch (Exception ex)
        {
            // 记录加载失败日志后返回全新的默认配置
            ClientLogger.Warn("chat.settings.load_custom_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username, ["provider"] = provider ?? "OpenAICompatible" },
                category: "config");
            return NormalizeCustom(new CustomChatLlmConfig { Provider = provider ?? "OpenAICompatible" });
        }
    }

    /// <summary>
    /// 将指定用户指定提供商的自定义配置保存到本地文件
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="provider">提供商名称</param>
    /// <param name="config">要保存的自定义配置对象</param>
    public void SaveCustomConfig(string? username, string provider, CustomChatLlmConfig config)
    {
        try
        {
            // 获取自定义配置文件的完整路径
            var path = GetCustomFilePath(username, provider);
            // 确保存储目录存在，不存在则创建
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // 补全配置中的提供商名称，传入的提供商优先级高于配置内置的
            config.Provider = string.IsNullOrWhiteSpace(provider) ? (config.Provider ?? "OpenAICompatible") : provider.Trim();
            // 序列化为格式化JSON并写入文件
            var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            ClientLogger.Warn("chat.settings.save_custom_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username, ["provider"] = provider ?? "OpenAICompatible" },
                category: "config");
        }
    }

    /// <summary>
    /// 生成主配置文件的完整本地路径
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户</param>
    /// <returns>主配置文件的完整路径</returns>
    private static string GetFilePath(string? username)
    {
        // 用户名处理为空或无效时使用"default"作为用户名，对用户名进行文件名合法性清理
        var safeUser = string.IsNullOrWhiteSpace(username) ? "default" : SanitizeFileName(username);
        // 获取系统本地应用数据存储根目录
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // 拼接生成完整路径：%LOCALAPPDATA%/EconomicEvaluation/[用户名]/chat-llm.json
        return Path.Combine(root, "EconomicEvaluation", safeUser, "chat-llm.json");
    }

    /// <summary>
    /// 生成自定义配置文件的完整本地路径
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户</param>
    /// <param name="provider">提供商名称</param>
    /// <returns>自定义配置文件的完整路径</returns>
    private static string GetCustomFilePath(string? username, string provider)
    {
        // 用户名处理为空或无效时使用"default"作为用户名，对用户名进行文件名合法性清理
        var safeUser = string.IsNullOrWhiteSpace(username) ? "default" : SanitizeFileName(username);
        // 获取系统本地应用数据存储根目录
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // 对提供商名称进行文件名合法性清理，转换为小写
        var safeProvider = SanitizeFileName((provider ?? "OpenAICompatible").Trim().ToLowerInvariant());
        // 清理后提供商名称为空时，默认使用"openai"
        if (string.IsNullOrWhiteSpace(safeProvider))
            safeProvider = "openai";
        // 拼接生成完整路径：%LOCALAPPDATA%/EconomicEvaluation/[用户名]/chat-llm.custom.[提供商名].json
        return Path.Combine(root, "EconomicEvaluation", safeUser, $"chat-llm.custom.{safeProvider}.json");
    }

    /// <summary>
    /// 迁移旧版本的自定义配置，将存储在主配置中的旧格式配置转换为新的独立文件存储格式
    /// </summary>
    /// <param name="username">用户名，空值使用默认用户配置</param>
    /// <param name="settings">加载的主设置对象，包含旧版本的配置数据</param>
    private void MigrateLegacyCustomConfigs(string? username, ChatLlmSettings settings)
    {
        // 获取主配置中的旧版自定义配置列表，列表为空时创建空列表
        var legacy = settings.CustomConfigs ?? new List<CustomChatLlmConfig>();
        // 旧列表为空但存在单条自定义配置时，将单条配置加入迁移列表
        if (legacy.Count == 0 && settings.Custom is not null)
            legacy = new List<CustomChatLlmConfig> { settings.Custom };

        // 有需要迁移的配置时执行迁移
        if (legacy.Count > 0)
        {
            // 遍历所有旧配置，逐个保存为新格式的独立文件
            foreach (var cfg in legacy)
            {
                // 获取配置的提供商名称，为空时默认使用OpenAI兼容模式
                var provider = string.IsNullOrWhiteSpace(cfg.Provider) ? "OpenAICompatible" : cfg.Provider.Trim();
                // 获取新格式文件路径，文件不存在时才执行保存，避免覆盖已有新配置
                var path = GetCustomFilePath(username, provider);
                if (!File.Exists(path))
                    SaveCustomConfig(username, provider, NormalizeCustom(cfg));
            }

            // 未选中自定义提供商时，根据旧版选中的配置ID匹配对应提供商，补全选中的提供商名称
            if (string.IsNullOrWhiteSpace(settings.SelectedCustomProvider))
            {
                // 先按旧版选中的配置ID匹配，匹配失败则使用列表中第一个配置的提供商
                var selected = legacy.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Id) && string.Equals(c.Id, settings.SelectedCustomConfigId, StringComparison.OrdinalIgnoreCase))
                               ?? legacy.FirstOrDefault();
                settings.SelectedCustomProvider = string.IsNullOrWhiteSpace(selected?.Provider) ? "OpenAICompatible" : selected!.Provider.Trim();
            }
        }

        // 最后再次补全选中的自定义提供商名称，确保不会为空
        settings.SelectedCustomProvider = string.IsNullOrWhiteSpace(settings.SelectedCustomProvider) ? "OpenAICompatible" : settings.SelectedCustomProvider.Trim();
    }

    /// <summary>
    /// 标准化自定义配置对象，补全所有缺失的默认值，清理默认厂商的默认配置参数
    /// </summary>
    /// <param name="cfg">要标准化的自定义配置对象</param>
    /// <returns>标准化后的自定义配置对象</returns>
    private static CustomChatLlmConfig NormalizeCustom(CustomChatLlmConfig cfg)
    {
        // 补全所有字符串类型字段的默认值，去除首尾空白字符
        cfg.Id ??= "";
        cfg.Name ??= "自定义";
        cfg.Provider = string.IsNullOrWhiteSpace(cfg.Provider) ? "OpenAICompatible" : cfg.Provider.Trim();
        cfg.BaseUrl ??= "";
        cfg.Model ??= "";
        cfg.ApiKey ??= "";
        cfg.DifyUser ??= "";
        cfg.DifyConversationId ??= "";
        cfg.DifyWorkflowInputKey = string.IsNullOrWhiteSpace(cfg.DifyWorkflowInputKey) ? "query" : cfg.DifyWorkflowInputKey;

        // 获取当前配置的提供商和API密钥，API密钥为空时清理默认厂商的默认配置
        var provider = cfg.Provider;
        var apiKey = cfg.ApiKey.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var baseUrl = cfg.BaseUrl.Trim();
            var model = cfg.Model.Trim();

            // 通义千问默认配置：使用官方默认地址和模型时，清空地址和模型，使用程序内置默认值
            if (string.Equals(provider, "Qwen", StringComparison.OrdinalIgnoreCase)
                && string.Equals(baseUrl, "https://dashscope.aliyuncs.com/compatible-mode", StringComparison.OrdinalIgnoreCase)
                && string.Equals(model, "qwen-plus", StringComparison.OrdinalIgnoreCase))
            {
                cfg.BaseUrl = "";
                cfg.Model = "";
            }

            // DeepSeek默认配置：使用官方默认地址和模型时，清空地址和模型，使用程序内置默认值
            if (string.Equals(provider, "DeepSeek", StringComparison.OrdinalIgnoreCase)
                && string.Equals(baseUrl, "https://api.deepseek.com", StringComparison.OrdinalIgnoreCase)
                && string.Equals(model, "deepseek-chat", StringComparison.OrdinalIgnoreCase))
            {
                cfg.BaseUrl = "";
                cfg.Model = "";
            }

            // Dify平台默认配置：使用官方默认地址时，清空地址，使用程序内置默认值
            if ((string.Equals(provider, "DifyChat", StringComparison.OrdinalIgnoreCase) || string.Equals(provider, "DifyWorkflow", StringComparison.OrdinalIgnoreCase))
                && string.Equals(baseUrl, "https://api.dify.ai", StringComparison.OrdinalIgnoreCase))
            {
                cfg.BaseUrl = "";
            }
        }

        return cfg;
    }

    /// <summary>
    /// 清理文件名中的非法字符，将所有非法字符替换为下划线，避免文件创建失败
    /// </summary>
    /// <param name="name">原始文件名或目录名</param>
    /// <returns>清理后的合法文件名</returns>
    private static string SanitizeFileName(string name)
    {
        // 遍历所有Windows文件名非法字符，逐个替换为下划线
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        // 去除首尾空白字符后返回
        return name.Trim();
    }
    
}
