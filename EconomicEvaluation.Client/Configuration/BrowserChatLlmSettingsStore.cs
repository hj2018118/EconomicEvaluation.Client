namespace EconomicEvaluation.Client.Configuration;

#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using EconomicEvaluation.Client.Services.Logging;

// 浏览器环境专用的聊天大语言模型设置存储类，实现了设置存储接口，是partial类的一部分
internal sealed partial class BrowserChatLlmSettingsStore : IChatLlmSettingsStore
{
    // 全局设置存储的键前缀，用于区分不同类型的存储数据，用户基本设置使用该前缀
    private const string SettingsPrefix = "EconomicEvaluation.chatllm.settings:";
    // 自定义配置存储的键前缀，单个自定义大模型配置使用该前缀
    private const string CustomPrefix = "EconomicEvaluation.chatllm.custom:";
    // 自定义提供商列表存储的键前缀，存储所有已创建的自定义提供商名称
    private const string CustomProvidersPrefix = "EconomicEvaluation.chatllm.custom.providers:";

    // 精简版的聊天大语言模型设置类，只存储需要持久化的核心字段，减少存储体积
    private sealed class ChatLlmSettingsSlim
    {
        // 当前使用的模式，默认是服务端模式，可选值包括server（服务端）、custom（自定义）等
        public string Mode { get; set; } = "server";
        // 选中的服务端配置ID，当Mode为server时使用，指向预定义的服务端配置
        public string? SelectedServerConfigId { get; set; }
        // 选中的自定义提供商名称，当Mode为custom时使用，指向用户创建的自定义配置
        public string? SelectedCustomProvider { get; set; }
    }

    // 加载指定用户的聊天大语言模型设置，username为空时使用默认用户的设置
    public ChatLlmSettings Load(string? username)
    {
        try
        {
            // 根据用户名生成对应的设置存储键，确保不同用户的设置相互隔离
            var key = GetSettingsKey(username);
            // 从浏览器存储中读取该键对应的JSON字符串
            var json = StorageGet(key);
            // 如果读取到的JSON为空或空白，说明该用户还没有保存过设置，返回初始化的默认设置
            if (string.IsNullOrWhiteSpace(json))
                return ChatLlmSettingsStore.Normalize(new ChatLlmSettings());

            // 声明精简版设置对象，用于先尝试解析为精简格式（新的存储格式）
            ChatLlmSettingsSlim? slim = null;
            // 声明完整版设置对象，用于兼容旧版本的存储格式，如果精简格式解析失败再尝试
            ChatLlmSettings? full = null;

            try
            {
                // 尝试将JSON反序列化为精简版设置，开启属性名大小写不敏感，避免格式解析失败
                slim = JsonSerializer.Deserialize<ChatLlmSettingsSlim>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch
            {
                // 反序列化失败时捕获异常，不抛出，后续会尝试解析为完整版格式
            }

            // 如果精简版解析失败（slim为null），尝试解析为完整版的旧格式设置
            if (slim is null)
            {
                try
                {
                    // 尝试将JSON反序列化为完整版设置，同样开启属性名大小写不敏感
                    full = JsonSerializer.Deserialize<ChatLlmSettings>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch
                {
                    // 完整版也解析失败时捕获异常，最终会使用全新的默认设置
                }
            }

            // 如果解析到了完整版设置就使用它，否则创建一个全新的默认设置对象
            var settings = full ?? new ChatLlmSettings();
            // 如果成功解析到了精简版设置，将精简版的核心字段赋值到最终的设置对象中
            if (slim is not null)
            {
                // 同步模式，处理null值，默认 fallback 到服务端模式
                settings.Mode = slim.Mode ?? "server";
                // 同步选中的服务端配置ID
                settings.SelectedServerConfigId = slim.SelectedServerConfigId;
                // 同步选中的自定义提供商名称
                settings.SelectedCustomProvider = slim.SelectedCustomProvider;
            }

            // 初始化自定义配置列表，当前实现仅支持单自定义配置，因此清空列表
            settings.CustomConfigs = new List<CustomChatLlmConfig>();
            // 创建新的空自定义配置对象
            settings.Custom = new CustomChatLlmConfig();
            // 清空选中的自定义配置ID，该字段已不再使用
            settings.SelectedCustomConfigId = null;
            // 对设置进行标准化处理，填充默认值，确保所有字段合法，最后返回处理后的设置
            return ChatLlmSettingsStore.Normalize(settings);
        }
        catch (Exception ex)
        {
            // 记录加载失败日志后返回全新的默认设置，避免程序崩溃
            ClientLogger.Warn("chat.settings.load_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username },
                category: "config");
            return ChatLlmSettingsStore.Normalize(new ChatLlmSettings());
        }
    }

    // 保存指定用户的聊天大语言模型设置到浏览器存储中
    public void Save(string? username, ChatLlmSettings settings)
    {
        try
        {
            // 创建精简版设置对象，只保存需要持久化的核心字段，减少存储的数据量
            var slim = new ChatLlmSettingsSlim
            {
                // 保存当前模式，处理null值，默认 fallback 到服务端模式
                Mode = settings.Mode ?? "server",
                // 保存选中的服务端配置ID
                SelectedServerConfigId = settings.SelectedServerConfigId,
                // 保存选中的自定义提供商，处理空值，默认 fallback 到OpenAI兼容模式，同时去除首尾空白
                SelectedCustomProvider = string.IsNullOrWhiteSpace(settings.SelectedCustomProvider) ? "OpenAICompatible" : settings.SelectedCustomProvider.Trim()
            };

            // 将精简版设置序列化为JSON字符串
            var json = JsonSerializer.Serialize(slim);
            // 根据用户名生成存储键，将JSON字符串保存到浏览器存储中
            StorageSet(GetSettingsKey(username), json);
        }
        catch (Exception ex)
        {
            // 记录保存失败日志，不抛出，避免影响主程序运行
            ClientLogger.Warn("chat.settings.save_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username },
                category: "config");
        }
    }

    /// <summary>
    /// 清除指定用户的所有聊天大语言模型相关设置，包括自定义配置和基础设置
    /// </summary>
    /// <param name="username">要清除设置的用户名，null或空字符串代表默认用户</param>
    public void Clear(string? username)
    {
        try
        {
            // 从浏览器存储中获取该用户的所有自定义提供商列表的JSON字符串
            var providersJson = StorageGet(GetCustomProvidersKey(username));
            // 如果获取到的自定义提供商列表不为空，就遍历删除每个提供商的独立配置
            if (!string.IsNullOrWhiteSpace(providersJson))
            {
                try
                {
                    // 尝试将JSON反序列化为字符串列表，存储所有自定义提供商名称，解析失败则返回空列表
                    var providers = JsonSerializer.Deserialize<List<string>>(providersJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<string>();
                    // 遍历每个已记录的自定义提供商名称
                    foreach (var p in providers)
                    {
                        // 标准化提供商名称，空值则 fallback 到默认的OpenAI兼容模式，同时去除首尾空白字符
                        var provider = string.IsNullOrWhiteSpace(p) ? "OpenAICompatible" : p.Trim();
                        // 调用存储删除方法，移除该提供商对应的独立配置数据
                        StorageRemove(GetCustomKey(username, provider));
                    }
                }
                catch
                {
                    // 反序列化或删除过程中发生异常则捕获，不抛出，继续执行后续清除操作
                }
            }

            // 删除存储所有自定义提供商名称的列表数据
            StorageRemove(GetCustomProvidersKey(username));
            // 删除该用户的基础聊天大语言模型设置数据
            StorageRemove(GetSettingsKey(username));
        }
        catch (Exception ex)
        {
            // 记录清除失败日志，任何清除过程中的错误都不会影响主程序运行
            ClientLogger.Warn("chat.settings.clear_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username },
                category: "config");
        }
    }

    /// <summary>
    /// 加载指定用户指定提供商的自定义大语言模型配置
    /// </summary>
    /// <param name="username">要加载配置的用户名，null或空字符串代表默认用户</param>
    /// <param name="provider">要加载的自定义提供商名称，null或空字符串会使用默认的OpenAI兼容模式</param>
    /// <returns>标准化后的自定义大语言模型配置对象</returns>
    public CustomChatLlmConfig LoadCustomConfig(string? username, string provider)
    {
        try
        {
            // 标准化输入的提供商名称，空值则 fallback 到默认的OpenAI兼容模式，同时去除首尾空白
            var normalizedProvider = string.IsNullOrWhiteSpace(provider) ? "OpenAICompatible" : provider.Trim();
            // 从浏览器存储中读取该用户该提供商对应的配置JSON字符串
            var json = StorageGet(GetCustomKey(username, normalizedProvider));
            // 如果读取到的JSON为空或空白，说明该用户还没有保存过该提供商的配置，返回初始化的默认配置
            if (string.IsNullOrWhiteSpace(json))
                return NormalizeCustom(new CustomChatLlmConfig { Provider = normalizedProvider });

            // 尝试将JSON反序列化为自定义配置对象，解析失败则返回空的新配置对象
            var obj = JsonSerializer.Deserialize<CustomChatLlmConfig>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new CustomChatLlmConfig();
            // 如果反序列化得到的配置对象中提供商字段为空，补全为标准化后的提供商名称
            if (string.IsNullOrWhiteSpace(obj.Provider))
                obj.Provider = normalizedProvider;
            // 对配置进行标准化处理，填充所有默认值，确保字段合法，最后返回处理后的配置
            return NormalizeCustom(obj);
        }
        catch (Exception ex)
        {
            // 记录加载失败日志后返回初始化的默认配置，避免程序崩溃
            var normalizedProvider = string.IsNullOrWhiteSpace(provider) ? "OpenAICompatible" : provider.Trim();
            ClientLogger.Warn("chat.settings.load_custom_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username, ["provider"] = normalizedProvider },
                category: "config");
            return NormalizeCustom(new CustomChatLlmConfig { Provider = normalizedProvider });
        }
    }

    /// <summary>
    /// 保存指定用户指定提供商的自定义大语言模型配置到浏览器存储
    /// </summary>
    /// <param name="username">要保存配置的用户名，null或空字符串代表默认用户</param>
    /// <param name="provider">要保存的自定义提供商名称，null或空字符串会从配置对象中读取提供商字段</param>
    /// <param name="config">要保存的自定义大语言模型配置对象</param>
    public void SaveCustomConfig(string? username, string provider, CustomChatLlmConfig config)
    {
        try
        {
            // 标准化输入的提供商名称，如果输入的provider为空，则从配置对象的Provider字段取值，仍为空则fallback到默认值
            var normalizedProvider = string.IsNullOrWhiteSpace(provider) ? (config.Provider ?? "OpenAICompatible") : provider.Trim();
            // 将配置对象的Provider字段统一设置为标准化后的名称，确保存储的提供商名称一致
            config.Provider = string.IsNullOrWhiteSpace(normalizedProvider) ? "OpenAICompatible" : normalizedProvider.Trim();

            // 将自定义配置对象序列化为JSON字符串，准备存储到浏览器
            var json = JsonSerializer.Serialize(config);
            // 调用存储写入方法，将JSON字符串保存到浏览器存储中对应的键下
            StorageSet(GetCustomKey(username, config.Provider), json);

            // 获取存储自定义提供商列表的键
            var providersKey = GetCustomProvidersKey(username);
            // 读取当前已存储的所有自定义提供商列表的JSON字符串
            var providersJson = StorageGet(providersKey);
            // 初始化提供商列表为空列表
            var providers = new List<string>();
            // 如果读取到的提供商列表JSON不为空，尝试反序列化为字符串列表
            if (!string.IsNullOrWhiteSpace(providersJson))
            {
                try
                {
                    // 反序列化JSON为字符串列表，解析失败则返回空列表
                    providers = JsonSerializer.Deserialize<List<string>>(providersJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<string>();
                }
                catch
                {
                    // 反序列化失败时捕获异常，重置提供商列表为空列表
                    providers = new List<string>();
                }
            }

            // 标记当前要保存的提供商是否已经存在于列表中，初始为false
            var exists = false;
            // 遍历已有的提供商列表，检查当前要保存的提供商是否已经存在（忽略大小写匹配）
            foreach (var p in providers)
            {
                if (string.Equals(p, config.Provider, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }

            // 如果当前提供商不在列表中，将其添加到列表并更新存储
            if (!exists)
            {
                providers.Add(config.Provider);
                // 将更新后的提供商列表序列化为JSON字符串，保存回浏览器存储
                StorageSet(providersKey, JsonSerializer.Serialize(providers));
            }
        }
        catch (Exception ex)
        {
            // 记录保存失败日志，不抛出，避免影响主程序运行
            ClientLogger.Warn("chat.settings.save_custom_failed", ex.Message,
                new JsonObject { ["username"] = string.IsNullOrWhiteSpace(username) ? "default" : username, ["provider"] = provider ?? "OpenAICompatible" },
                category: "config");
        }
    }

    /// <summary>
    /// 处理用户名输入，生成安全统一的用户标识，处理空值和空白字符串
    /// </summary>
    /// <param name="username">输入的用户名，可以为空</param>
    /// <returns>标准化后的用户名，空输入会返回"default"，非空输入会去除首尾空白</returns>
    private static string GetSafeUser(string? username)
    {
        // 若输入用户名为空或空白，返回默认用户标识"default"，否则返回去除首尾空白后的用户名
        return string.IsNullOrWhiteSpace(username) ? "default" : username.Trim();
    }

    /// <summary>
    /// 生成用户基础设置存储的键名，拼接设置前缀与安全用户名
    /// </summary>
    /// <param name="username">要生成键的用户名，可以为空</param>
    /// <returns>拼接完成的完整存储键名</returns>
    private static string GetSettingsKey(string? username) => $"{SettingsPrefix}{GetSafeUser(username)}";

    /// <summary>
    /// 生成指定用户指定提供商的自定义配置存储键名，拼接自定义前缀、安全用户名和提供商名称
    /// </summary>
    /// <param name="username">要生成键的用户名，可以为空</param>
    /// <param name="provider">自定义提供商名称，会去除首尾空白</param>
    /// <returns>拼接完成的完整自定义配置存储键名</returns>
    private static string GetCustomKey(string? username, string provider) => $"{CustomPrefix}{GetSafeUser(username)}:{provider.Trim()}";

    /// <summary>
    /// 生成指定用户的自定义提供商列表存储键名，拼接提供商列表前缀与安全用户名
    /// </summary>
    /// <param name="username">要生成键的用户名，可以为空</param>
    /// <returns>拼接完成的完整自定义提供商列表存储键名</returns>
    private static string GetCustomProvidersKey(string? username) => $"{CustomProvidersPrefix}{GetSafeUser(username)}";

    /// <summary>
    /// 标准化自定义大语言模型配置，填充默认值并清理预设的默认配置参数
    /// </summary>
    /// <param name="cfg">需要标准化的自定义配置对象</param>
    /// <returns>完成标准化处理后的配置对象</returns>
    private static CustomChatLlmConfig NormalizeCustom(CustomChatLlmConfig cfg)
    {
        // 若配置ID为空，赋值为空字符串确保不为null
        cfg.Id ??= "";
        // 若配置名称为空，赋值为默认的"自定义"作为显示名称
        cfg.Name ??= "自定义";
        // 标准化提供商字段，空值默认 fallback 到OpenAI兼容模式，同时去除首尾空白
        cfg.Provider = string.IsNullOrWhiteSpace(cfg.Provider) ? "OpenAICompatible" : cfg.Provider.Trim();
        // 若API基础地址为空，赋值为空字符串确保不为null
        cfg.BaseUrl ??= "";
        // 若模型名称为空，赋值为空字符串确保不为null
        cfg.Model ??= "";
        // 若API密钥为空，赋值为空字符串确保不为null
        cfg.ApiKey ??= "";
        // 若Dify平台用户标识为空，赋值为空字符串确保不为null
        cfg.DifyUser ??= "";
        // 若Dify对话ID为空，赋值为空字符串确保不为null
        cfg.DifyConversationId ??= "";
        // 标准化Dify工作流输入键，空值默认使用"query"作为标准输入键
        cfg.DifyWorkflowInputKey = string.IsNullOrWhiteSpace(cfg.DifyWorkflowInputKey) ? "query" : cfg.DifyWorkflowInputKey;

        // 提取配置中的提供商名称，用于后续预设配置匹配
        var provider = cfg.Provider;
        // 提取并清理API密钥的首尾空白，用于判断是否为默认空密钥状态
        var apiKey = (cfg.ApiKey ?? "").Trim();
        // 当API密钥为空时，检查是否是官方预设的默认配置，若是则清理冗余字段
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            // 提取并清理API基础地址的首尾空白，用于预设配置匹配
            var baseUrl = (cfg.BaseUrl ?? "").Trim();
            // 提取并清理模型名称的首尾空白，用于预设配置匹配
            var model = (cfg.Model ?? "").Trim();

            // 匹配通义千问的官方默认配置：提供商为Qwen，默认地址和默认模型
            if (string.Equals(provider, "Qwen", StringComparison.OrdinalIgnoreCase)
                && string.Equals(baseUrl, "https://dashscope.aliyuncs.com/compatible-mode", StringComparison.OrdinalIgnoreCase)
                && string.Equals(model, "qwen-plus", StringComparison.OrdinalIgnoreCase))
            {
                // 匹配成功则清空基础地址和模型，使用系统内置的默认值
                cfg.BaseUrl = "";
                cfg.Model = "";
            }

            // 匹配DeepSeek的官方默认配置：提供商为DeepSeek，默认地址和默认模型
            if (string.Equals(provider, "DeepSeek", StringComparison.OrdinalIgnoreCase)
                && string.Equals(baseUrl, "https://api.deepseek.com", StringComparison.OrdinalIgnoreCase)
                && string.Equals(model, "deepseek-chat", StringComparison.OrdinalIgnoreCase))
            {
                // 匹配成功则清空基础地址和模型，使用系统内置的默认值
                cfg.BaseUrl = "";
                cfg.Model = "";
            }

            // 匹配Dify平台的官方默认配置：提供商为DifyChat或DifyWorkflow，默认官方地址
            if ((string.Equals(provider, "DifyChat", StringComparison.OrdinalIgnoreCase) || string.Equals(provider, "DifyWorkflow", StringComparison.OrdinalIgnoreCase))
                && string.Equals(baseUrl, "https://api.dify.ai", StringComparison.OrdinalIgnoreCase))
            {
                // 匹配成功则清空基础地址，使用系统内置的默认值
                cfg.BaseUrl = "";
            }
        }

        // 返回完成所有标准化处理的配置对象
        return cfg;
    }

// 当编译目标为浏览器环境时，导入JavaScript平台的存储API
#if BROWSER
    /// <summary>
    /// 导入浏览器环境中全局定义的读取存储方法，用于从浏览器本地存储读取数据
    /// </summary>
    /// <param name="key">要读取的存储键名</param>
    /// <returns>读取到的存储值，不存在时返回null</returns>
    [JSImport("globalThis.EconomicEvaluationCredentials_get")]
    private static partial string? StorageGet(string key);

    /// <summary>
    /// 导入浏览器环境中全局定义的写入存储方法，用于将数据写入浏览器本地存储
    /// </summary>
    /// <param name="key">要写入的存储键名</param>
    /// <param name="value">要写入的字符串值</param>
    [JSImport("globalThis.EconomicEvaluationCredentials_set")]
    private static partial void StorageSet(string key, string value);

    /// <summary>
    /// 导入浏览器环境中全局定义的删除存储方法，用于从浏览器本地存储删除指定键的数据
    /// </summary>
    /// <param name="key">要删除的存储键名</param>
    [JSImport("globalThis.EconomicEvaluationCredentials_remove")]
    private static partial void StorageRemove(string key);
#else
    // 非浏览器环境下的空实现，提供与浏览器环境一致的方法签名但不执行实际存储操作
    /// <summary>
    /// 非浏览器环境下的空实现，读取存储方法始终返回null
    /// </summary>
    private static string? StorageGet(string key) => null;
    /// <summary>
    /// 非浏览器环境下的空实现，写入存储方法不执行任何操作
    /// </summary>
    private static void StorageSet(string key, string value)
    {
    }

    /// <summary>
    /// 非浏览器环境下的空实现，删除存储方法不执行任何操作
    /// </summary>
    private static void StorageRemove(string key)
    {
    }
#endif
}
