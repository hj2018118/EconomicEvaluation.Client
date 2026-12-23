using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services;

namespace EconomicEvaluation.Client.ViewModels
{
    internal partial class CreatProModels
    {
        // 存储所有可用的项目类型列表
        private static List<string> _projectTypes = new List<string>();
        // 按项目类型分类存储对应的模板信息字典，键为项目类型，值为该类型下的所有模板信息列表
        private static Dictionary<string, List<TemplateInfo>> _templatesByProjectType = new Dictionary<string, List<TemplateInfo>>();
        // 标记模板数据是否已经成功加载完成
        private static bool _isLoaded = false;
        // 标记模板数据加载过程是否失败
        private static bool _loadFailed = false;
        // 存储加载失败时的错误详细信息，加载成功时为null
        private static string? _loadErrorMessage;
        // 线程锁对象，用于保证多线程环境下静态字段访问的线程安全性
        private static readonly object _lock = new object();
        // 存储异步加载任务的引用，避免重复发起加载请求
        private static Task? _loadTask;

        // 对外公开的项目类型只读属性，返回内部存储的项目类型列表
        public static List<string> ProjectTypes => _projectTypes;
        // 对外公开的加载失败状态只读属性，返回模板加载是否失败
        public static bool IsLoadFailed => _loadFailed;
        // 对外公开的加载错误信息只读属性，返回加载失败的详细错误信息
        public static string? LoadErrorMessage => _loadErrorMessage;

        /// <summary>
        /// 从服务器异步加载模板数据，支持多线程安全的单例加载模式
        /// </summary>
        /// <param name="username">可选参数，当前请求的用户名，用于服务端权限验证</param>
        /// <returns>异步任务对象，等待模板加载完成</returns>
        public static async Task LoadTemplatesFromServerAsync(string? username = null)
        {
            // 快速路径：如果模板已加载完成，直接返回避免加锁开销
            if (_isLoaded)
                return;

            Task? taskToAwait;
            // 线程锁：确保多线程环境下仅创建一个加载任务
            lock (_lock)
            {
                // 二次检查：在加锁后再次验证加载状态，避免重复加载
                if (_isLoaded)
                    return;
                // 如果加载任务尚未创建，则初始化核心加载任务
                if (_loadTask == null)
                {
                    _loadTask = LoadTemplatesFromServerCoreAsync(username);
                }
                // 保存当前任务引用，用于后续等待
                taskToAwait = _loadTask;
            }

            // 等待加载任务完成，ConfigureAwait(false)避免UI线程上下文捕获提升性能
            await taskToAwait.ConfigureAwait(false);
        }

        /// <summary>
        /// 模板加载核心实现方法，负责执行实际的HTTP请求和数据解析
        /// </summary>
        /// <param name="username">请求附带的用户名参数，传递给服务端进行权限校验</param>
        /// <returns>异步任务对象，代表整个加载流程的执行状态</returns>
        private static async Task LoadTemplatesFromServerCoreAsync(string? username)
        {
            try
            {
                // 初始化加载状态，重置失败标记和错误信息
                _loadFailed = false;
                _loadErrorMessage = null;

                // 社区版模板源冻结：仅使用客户端内置模板，不接入 Agent/服务端模板更新
                if (EditionFeatureService.Current == ProductEdition.Community && BundledTemplateSource.IsAvailable)
                {
                    var (localTypes, localTemplates) = BundledTemplateSource.LoadTemplateLists();
                    lock (_lock)
                    {
                        _projectTypes = localTypes;
                        _templatesByProjectType.Clear();
                        foreach (var kvp in localTemplates)
                        {
                            var templates = new List<TemplateInfo>();
                            foreach (var templateStr in kvp.Value)
                            {
                                var parts = templateStr.Split('|');
                                if (parts.Length >= 2)
                                {
                                    templates.Add(new TemplateInfo
                                    {
                                        Name = parts[0],
                                        Description = parts[1],
                                        EvaluationType = parts.Length >= 3 ? parts[2] : string.Empty
                                    });
                                }
                            }
                            _templatesByProjectType[kvp.Key] = templates;
                        }
                        _isLoaded = true;
                    }
                    return;
                }

                // 获取服务端基础URL，从配置文件读取，不存在则使用默认值
                var serverBaseUrl = GetServerBaseUrl();
                // 创建独立的HttpClient实例，设置30秒超时防止无限等待
                using var httpClient = new HttpClient();
                httpClient.Timeout = TimeSpan.FromSeconds(30);

                // 如果用户已登录（存在有效Token），添加Bearer认证头到请求中
                if (!string.IsNullOrWhiteSpace(UserSession.Token))
                {
                    httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", UserSession.Token);
                }

                // 获取模板列表接口的相对路径，拼接完整请求URL
                var templatesPath = GetTemplatesPath();
                // 对用户名进行URL编码，防止特殊字符导致请求格式错误
                var encodedUsername = HttpUtility.UrlEncode(username ?? string.Empty);
                // 发送GET请求获取模板数据，等待响应返回
                var response = await httpClient.GetAsync($"{serverBaseUrl}{templatesPath}?username={encodedUsername}").ConfigureAwait(false);
                // 检查响应状态码，非成功状态（如404、500）则抛出HttpRequestException
                response.EnsureSuccessStatusCode();

                // 读取响应内容为JSON字符串
                var jsonContent = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                // Web 端运行在浏览器裁剪环境时，直接手动解析 JSON 比反序列化私有嵌套类型更稳定。
                var (projectTypes, templatesByProjectType) = ParseTemplateResponse(jsonContent);

                // 加锁更新静态存储的模板数据，保证线程安全
                lock (_lock)
                {
                    // 保存项目类型列表，若返回值为空则初始化空列表
                    _projectTypes = projectTypes;
                    // 清空原有模板分类数据，准备存储新数据
                    _templatesByProjectType.Clear();

                    // 处理按项目类型分类的模板数据，构建强类型的TemplateInfo列表
                    foreach (var kvp in templatesByProjectType)
                    {
                        var templates = new List<TemplateInfo>();
                        // 服务端返回的模板字符串用"|"分隔："模板名|说明"或"模板名|说明|评价类型"
                        foreach (var templateStr in kvp.Value)
                        {
                            var parts = templateStr.Split('|');
                            if (parts.Length >= 2)
                            {
                                templates.Add(new TemplateInfo
                                {
                                    Name = parts[0],
                                    Description = parts[1],
                                    // 第三段为评价类型（国民经济评价/财务评价），缺失时为空字符串
                                    EvaluationType = parts.Length >= 3 ? parts[2] : string.Empty
                                });
                            }
                        }
                        // 将当前项目类型的模板列表存入全局字典
                        _templatesByProjectType[kvp.Key] = templates;
                    }
                    // 标记模板数据加载完成，无论成功失败都会设置此标记
                    _isLoaded = true;
                }
            }
            catch (Exception ex)
            {
                // 捕获加载过程中的所有异常，更新失败状态和错误信息
                lock (_lock)
                {
                    _loadFailed = true;
                    _loadErrorMessage = $"获取模板数据失败: {ex.Message}";
                    // 即使加载失败，也标记加载完成，避免重复发起请求
                    _isLoaded = true;
                }
            }
        }

        /// <summary>
        /// 获取服务端基础地址，优先使用配置文件中的设置，不存在则返回默认本地地址
        /// </summary>
        /// <returns>服务端基础URL字符串</returns>
        private static string GetServerBaseUrl()
        {
            return ServerEndpointResolver.GetServerBaseUrl(ConfigManager.Settings);
        }

        /// <summary>
        /// 获取模板列表接口的相对路径，配置文件不存在则使用默认接口路径
        /// </summary>
        /// <returns>模板接口的相对路径字符串</returns>
        private static string GetTemplatesPath()
        {
            return ServerEndpointResolver.NormalizePath(ConfigManager.Settings.TemplatesPath, "/templates/template-lists");
        }

        private static (List<string> ProjectTypes, Dictionary<string, List<string>> TemplatesByProjectType) ParseTemplateResponse(string jsonContent)
        {
            using var doc = JsonDocument.Parse(jsonContent);
            var root = doc.RootElement;

            var projectTypes = new List<string>();
            if (root.TryGetProperty("projectTypes", out var projectTypesElement) &&
                projectTypesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in projectTypesElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var value = item.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                            projectTypes.Add(value);
                    }
                }
            }

            var templatesByProjectType = new Dictionary<string, List<string>>();
            if (root.TryGetProperty("templatesByProjectType", out var templatesElement) &&
                templatesElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in templatesElement.EnumerateObject())
                {
                    var templates = new List<string>();
                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                var value = item.GetString();
                                if (!string.IsNullOrWhiteSpace(value))
                                    templates.Add(value);
                            }
                        }
                    }

                    templatesByProjectType[property.Name] = templates;
                }
            }

            return (projectTypes, templatesByProjectType);
        }

        /// <summary>
        /// 根据指定的项目类型与评价类型，获取该类型下匹配的模板名称列表
        /// </summary>
        /// <param name="projectType">要查询的项目类型字符串</param>
        /// <param name="evaluationType">评价类型（国民经济评价/财务评价）</param>
        /// <returns>匹配的模板名称列表，无匹配类型则返回空列表</returns>
        public static List<string> GetTemplatesByProjectTypeAndEvaluation(string projectType, string evaluationType)
        {
            if (_templatesByProjectType.TryGetValue(projectType, out var templates))
            {
                // 仅返回评价类型匹配的模板；未标注评价类型的模板（如用户自定义模板）在两种评价类型下均显示
                return templates
                    .Where(t => string.IsNullOrEmpty(t.EvaluationType) || string.Equals(t.EvaluationType, evaluationType, StringComparison.Ordinal))
                    .Select(t => t.Name)
                    .ToList();
            }
            // 未找到对应项目类型时返回空列表，避免调用端空引用异常
            return new List<string>();
        }

        /// <summary>
        /// 根据模板名称查询对应的描述信息，遍历所有项目类型的模板数据进行匹配
        /// </summary>
        /// <param name="templateName">要查询的模板名称</param>
        /// <returns>模板的描述字符串，未找到匹配模板则返回空字符串</returns>
        public static string GetTemplateDescription(string templateName)
        {
            // 遍历所有项目类型的模板列表，查找名称匹配的模板
            foreach (var kvp in _templatesByProjectType)
            {
                var template = kvp.Value.FirstOrDefault(t => t.Name == templateName);
                if (template != null)
                {
                    // 找到匹配模板后直接返回描述
                    return template.Description;
                }
            }
            // 未找到匹配模板时返回空字符串
            return string.Empty;
        }

        /// <summary>
        /// 重置所有模板加载状态和缓存数据，可用于强制重新加载模板
        /// </summary>
        public static void Reset()
        {
            // 加锁重置所有静态状态，保证多线程环境下状态重置的原子性
            lock (_lock)
            {
                _isLoaded = false;
                _loadFailed = false;
                _loadErrorMessage = null;
                _loadTask = null;
                // 清空本地缓存的项目类型和模板数据
                _projectTypes.Clear();
                _templatesByProjectType.Clear();
            }
        }

        /// <summary>
        /// 调用服务端接口创建项目JSON数据，调用前需确保模板已成功加载
        /// </summary>
        /// <param name="projectName">项目名称</param>
        /// <param name="projectTime">项目周期</param>
        /// <param name="projectBuildTime">项目建设周期</param>
        /// <param name="projectBeginTime">项目开始时间</param>
        /// <param name="username">创建项目的用户名</param>
        /// <param name="discountRate">折现率参数</param>
        /// <param name="evaluationType">评价类型（国民经济评价/财务评价）</param>
        /// <param name="projectClasses">项目分类信息</param>
        /// <param name="projectMathTemplate">项目使用的数学模板名称</param>
        /// <param name="ct">取消令牌，用于取消异步操作</param>
        /// <returns>生成的项目JSON字符串</returns>
        /// <exception cref="InvalidOperationException">模板未加载或加载失败时抛出异常</exception>
        public static async Task<string> CreateProjectJsonAsync(
            string projectName,
            string projectTime,
            string projectBuildTime,
            string projectBeginTime,
            string username,
            string discountRate,
            string evaluationType,
            string projectClasses,
            string projectMathTemplate,
            CancellationToken ct = default)
        {
            // 校验模板加载状态，未完成加载时抛出异常提示调用方先加载模板
            if (!_isLoaded)
            {
                throw new InvalidOperationException("模板数据尚未加载，请先调用 LoadTemplatesFromServerAsync 方法。");
            }

            // 校验模板加载是否失败，失败时抛出异常携带详细错误信息
            if (_loadFailed)
            {
                throw new InvalidOperationException($"模板加载失败: {_loadErrorMessage}");
            }

            // 调用底层工具类的服务端创建方法，传递所有参数并等待返回结果
            return await CreatProItems.CreateProjectJsonFromServerAsync(
                projectName,
                projectTime,
                projectBuildTime,
                projectBeginTime,
                username,
                discountRate,
                evaluationType,
                projectClasses,
                projectMathTemplate,
                ct).ConfigureAwait(false);
        }

        /// <summary>
        /// 内部模板信息类，存储单个模板的名称、描述和评价类型等基础信息
        /// </summary>
        private class TemplateInfo
        {
            /// <summary>
            /// 模板的唯一显示名称
            /// </summary>
            public string Name { get; set; } = string.Empty;
            /// <summary>
            /// 模板的详细描述文本，用于前端展示说明
            /// </summary>
            public string Description { get; set; } = string.Empty;
            /// <summary>
            /// 模板的评价类型（国民经济评价/财务评价），未标注时为空字符串
            /// </summary>
            public string EvaluationType { get; set; } = string.Empty;
        }

        /// <summary>
        /// 项目保存请求的序列化模型（当前代码未使用，保留用于未来可能的强类型序列化场景）
        /// </summary>
        private class SaveProjectRequest
        {
            /// <summary>
            /// 要保存的文件名称，映射JSON中的fileName字段
            /// </summary>
            [JsonPropertyName("fileName")]
            public string FileName { get; set; } = string.Empty;

            /// <summary>
            /// 项目文件的内容字符串，映射JSON中的content字段
            /// </summary>
            [JsonPropertyName("content")]
            public string Content { get; set; } = string.Empty;
        }
    }
}
