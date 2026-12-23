using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EconomicEvaluation.Client.ViewModels
{
    public partial class ChatModelsInfoModel : ViewModelBase
    {
        public sealed class ServerLlmConfig
        {
            public string Id { get; set; } = "";
            public string ServiceName { get; set; } = "";
            public string Model { get; set; } = "";
        }

        private readonly string _username;
        private readonly ChatLlmSettings _settings;
        private ChatLlmSettings _savedSettings;
        private readonly Dictionary<string, CustomChatLlmConfig> _providerCache = new(StringComparer.OrdinalIgnoreCase);

        public ObservableCollection<string> ModeOptions { get; } = new(new[] { "服务器配置", "自定义配置" });
        
        public ObservableCollection<string> ProviderOptions { get; } = new(new[] { "Dify（对话）", "Dify（工作流）", "DeepSeek", "Qwen", "Ollama", "OpenAI兼容" });

        [ObservableProperty]
        private int _selectedModeIndex;

        [ObservableProperty]
        private string _currentUsingText = "";

        [ObservableProperty]
        private string _statusText = "";

        [ObservableProperty]
        private bool _isServerPanelVisible = true;

        [ObservableProperty]
        private bool _isCustomPanelVisible = false;

        /// <summary>
        /// 是否允许使用服务器配置模式：社区版无服务器模型配置（离线场景），仅保留自定义配置。
        /// </summary>
        public bool IsServerModeAvailable { get; private set; } = true;

        [ObservableProperty]
        private ObservableCollection<ServerLlmConfig> _serverConfigs = new();

        [ObservableProperty]
        private ServerLlmConfig? _selectedServerConfig;

        [ObservableProperty]
        private string _serverDetail = "";

        [ObservableProperty]
        private int _selectedProviderIndex;

        [ObservableProperty]
        private string _providerHint = "";

        [ObservableProperty]
        private string _customBaseUrl = "";

        [ObservableProperty]
        private string _customModel = "";

        [ObservableProperty]
        private string _customApiKey = "";

        [ObservableProperty]
        private string _difyUser = "";

        [ObservableProperty]
        private string _difyConversationId = "";

        [ObservableProperty]
        private string _difyWorkflowInputKey = "query";

        [ObservableProperty]
        private bool _enableWebSearch;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsNotTestingConnection))]
        private bool _isTestingConnection;

        public bool IsNotTestingConnection => !IsTestingConnection;

        [ObservableProperty]
        private string _testResult = "";

        [ObservableProperty]
        private bool _isCustomModelVisible = true;

        [ObservableProperty]
        private bool _isCustomApiKeyVisible = true;

        [ObservableProperty]
        private bool _isDifyUserVisible = false;

        [ObservableProperty]
        private bool _isDifyConversationIdVisible = false;

        [ObservableProperty]
        private bool _isDifyWorkflowInputKeyVisible = false;

        [ObservableProperty]
        private bool _isWebSearchVisible = false;

        private string CurrentProvider => ProviderValue(ProviderOptions[SelectedProviderIndex]);
        private CustomChatLlmConfig CurrentConfig => GetCurrentConfig();

        public ChatModelsInfoModel()
        {
            _username = UserSession.Username;
            _settings = ChatLlmSettingsStore.Load(_username);
            _savedSettings = CloneSettings(_settings);

            // 社区版（含无账号离线场景）：无服务器模型配置信息，仅保留自定义配置
            IsServerModeAvailable = EconomicEvaluation.Client.Services.EditionFeatureService.Current
                != EconomicEvaluation.Client.Services.ProductEdition.Community;
            if (!IsServerModeAvailable && ModeOptions.Contains("服务器配置"))
                ModeOptions.Remove("服务器配置");

            SelectedModeIndex = IsServerModeAvailable &&
                string.Equals(_settings.Mode, "custom", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (!IsServerModeAvailable)
                SelectedModeIndex = 0; // 社区版仅有自定义配置一项
            IsServerPanelVisible = SelectedModeIndex == 0 && IsServerModeAvailable;
            IsCustomPanelVisible = SelectedModeIndex == 1 || !IsServerModeAvailable;
            InitializeCustomProvider();
            LoadCustomConfig();
            ApplyProviderHintAndVisibility();
            UpdateCurrentInUseFromSaved();
            if (IsServerModeAvailable)
                _ = RefreshServerConfigsAsync(showStatus: SelectedModeIndex == 0);
            if (SelectedModeIndex == 1 || !IsServerModeAvailable)
            {
                StatusText = "请填写自定义配置后保存。";
            }
        }

        private static ChatLlmSettings CloneSettings(ChatLlmSettings settings)
        {
            return ChatLlmSettingsStore.Normalize(new ChatLlmSettings
            {
                Mode = settings.Mode,
                SelectedServerConfigId = settings.SelectedServerConfigId,
                SelectedCustomProvider = settings.SelectedCustomProvider
            });
        }

        private void InitializeCustomProvider()
        {
            var currentProvider = string.IsNullOrWhiteSpace(_settings.SelectedCustomProvider) 
                ? "OpenAICompatible" 
                : _settings.SelectedCustomProvider.Trim();
            
            for (int i = 0; i < ProviderOptions.Count; i++)
            {
                if (string.Equals(ProviderValue(ProviderOptions[i]), currentProvider, StringComparison.OrdinalIgnoreCase))
                {
                    SelectedProviderIndex = i;
                    break;
                }
            }
        }

        private CustomChatLlmConfig GetCurrentConfig()
        {
            var provider = CurrentProvider;
            if (_providerCache.TryGetValue(provider, out var cached))
                return cached;
            
            var loaded = ChatLlmSettingsStore.LoadCustomConfig(_username, provider);
            _providerCache[provider] = loaded;
            return loaded;
        }

        private void LoadCustomConfig()
        {
            var cfg = CurrentConfig;
            CustomBaseUrl = cfg.BaseUrl ?? "";
            CustomModel = cfg.Model ?? "";
            CustomApiKey = cfg.ApiKey ?? "";
            DifyUser = cfg.DifyUser ?? "";
            DifyConversationId = cfg.DifyConversationId ?? "";
            DifyWorkflowInputKey = string.IsNullOrWhiteSpace(cfg.DifyWorkflowInputKey) ? "query" : cfg.DifyWorkflowInputKey;
            EnableWebSearch = cfg.EnableWebSearch;
        }

        private void SaveCustomConfig()
        {
            var cfg = CurrentConfig;
            cfg.Provider = CurrentProvider;
            cfg.BaseUrl = CustomBaseUrl;
            cfg.Model = CustomModel;
            cfg.ApiKey = CustomApiKey;
            cfg.DifyUser = DifyUser;
            cfg.DifyConversationId = DifyConversationId;
            cfg.DifyWorkflowInputKey = string.IsNullOrWhiteSpace(DifyWorkflowInputKey) ? "query" : DifyWorkflowInputKey;
            cfg.EnableWebSearch = EnableWebSearch;
            _providerCache[CurrentProvider] = cfg;
        }

        private static string ProviderLabel(string provider)
        {
            var p = (provider ?? "").Trim();
            return p switch
            {
                "DifyChat" => "Dify（对话）",
                "DifyWorkflow" => "Dify（工作流）",
                "DeepSeek" => "DeepSeek",
                "Qwen" => "Qwen",
                "Ollama" => "Ollama",
                _ => "OpenAI兼容"
            };
        }

        private static string ProviderValue(string label)
        {
            var s = (label ?? "").Trim();
            return s switch
            {
                "Dify（对话）" => "DifyChat",
                "Dify（工作流）" => "DifyWorkflow",
                "DeepSeek" => "DeepSeek",
                "Qwen" => "Qwen",
                "Ollama" => "Ollama",
                _ => "OpenAICompatible"
            };
        }

        public void OnModeChanged()
        {
            // 社区版无服务器配置模式，保持自定义面板
            if (!IsServerModeAvailable)
            {
                IsServerPanelVisible = false;
                IsCustomPanelVisible = true;
                TestResult = "";
                StatusText = "请填写自定义配置后保存。";
                return;
            }

            IsServerPanelVisible = SelectedModeIndex == 0;
            IsCustomPanelVisible = SelectedModeIndex == 1;
            TestResult = "";

            if (SelectedModeIndex == 0)
            {
                _ = RefreshServerConfigsAsync();
            }
            else
            {
                StatusText = "请填写自定义配置后保存。";
            }
        }

        public void OnProviderChanged()
        {
            SaveCustomConfig();
            
            var provider = CurrentProvider;
            _settings.SelectedCustomProvider = provider;
            
            LoadCustomConfig();
            ApplyProviderHintAndVisibility();
            TestResult = "";
        }

        private void ApplyProviderHintAndVisibility()
        {
            var provider = CurrentProvider;
            var isDify = provider.StartsWith("Dify", StringComparison.OrdinalIgnoreCase);
            var isOllama = string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase);
            var isOpenAiLike = !isDify && !isOllama;

            IsCustomModelVisible = !isDify;
            IsCustomApiKeyVisible = !isOllama;
            IsDifyUserVisible = isDify;
            IsDifyConversationIdVisible = isDify;
            IsDifyWorkflowInputKeyVisible = string.Equals(provider, "DifyWorkflow", StringComparison.OrdinalIgnoreCase);
            IsWebSearchVisible = string.Equals(provider, "Qwen", StringComparison.OrdinalIgnoreCase);

            ProviderHint = provider switch
            {
                "DifyChat" or "DifyWorkflow" => "Dify：填写 ApiKey；如需工作流，请选择“Dify（工作流）”。",
                "DeepSeek" => "DeepSeek：请填写 BaseUrl、ApiKey、Model（示例：deepseek-chat / deepseek-reasoner）。",
                "Qwen" => "Qwen：请填写 BaseUrl、ApiKey、Model（示例：qwen-plus / qwen-turbo / qwen-max / qwen3.6）；如需内置 Web 搜索可勾选“启用 Web 搜索”。",
                "Ollama" => "Ollama：请填写 BaseUrl、Model（填本地已拉取的模型名）。",
                _ => "OpenAI兼容：请填写 BaseUrl、ApiKey、Model（适用于任意 OpenAI-Compatible 服务）。"
            };
        }

        public void OnServerConfigChanged()
        {
            if (SelectedServerConfig != null)
            {
                _settings.SelectedServerConfigId = SelectedServerConfig.Id;
                var service = string.IsNullOrWhiteSpace(SelectedServerConfig.ServiceName) ? "未命名" : SelectedServerConfig.ServiceName;
                var model = string.IsNullOrWhiteSpace(SelectedServerConfig.Model) ? "未指定" : SelectedServerConfig.Model;
                ServerDetail = $"服务：{service}\n模型：{model}";
            }
            else
            {
                _settings.SelectedServerConfigId = null;
                ServerDetail = "未选择服务器配置。";
            }
            TestResult = "";
        }

        public async Task RefreshServerConfigsAsync(bool showStatus = true)
        {
            // 社区版无服务器模型配置，不请求服务器
            if (!IsServerModeAvailable)
                return;

            if (showStatus)
                StatusText = "正在从服务器加载配置…";
            try
            {
                var list = await FetchServerLlmConfigsAsync();
                ServerConfigs.Clear();
                foreach (var cfg in list)
                {
                    ServerConfigs.Add(cfg);
                }

                ServerLlmConfig? selected = null;
                if (!string.IsNullOrWhiteSpace(_settings.SelectedServerConfigId))
                    selected = ServerConfigs.FirstOrDefault(c => string.Equals(c.Id, _settings.SelectedServerConfigId, StringComparison.OrdinalIgnoreCase));

                if (selected == null && ServerConfigs.Count > 0)
                {
                    selected = ServerConfigs[0];
                    _settings.SelectedServerConfigId = selected.Id;
                }
                SelectedServerConfig = selected;
                OnServerConfigChanged();

                if (showStatus)
                    StatusText = $"已加载 {ServerConfigs.Count} 条服务器配置。";
                if (string.Equals(_savedSettings.Mode, "server", StringComparison.OrdinalIgnoreCase))
                    UpdateCurrentInUseFromSaved();
            }
            catch (Exception ex)
            {
                ClientLogger.Error(
                    "chat.models_info.server_configs_failed",
                    ex,
                    ex.Message,
                    category: "config",
                    username: _username);
                if (showStatus)
                    StatusText = $"加载失败：{ex.Message}";
            }
        }

        public void Save()
        {
            // 社区版仅支持自定义配置
            var isCustom = !IsServerModeAvailable || SelectedModeIndex == 1;
            _settings.Mode = isCustom ? "custom" : "server";

            if (isCustom)
            {
                SaveCustomConfig();
                _settings.SelectedCustomProvider = CurrentProvider;
                ChatLlmSettingsStore.SaveCustomConfig(_username, CurrentProvider, CurrentConfig);
            }
            else if (SelectedServerConfig != null)
            {
                _settings.SelectedServerConfigId = SelectedServerConfig.Id;
            }

            ChatLlmSettingsStore.Save(_username, _settings);
            _savedSettings = CloneSettings(_settings);
            StatusText = "已保存。";
            UpdateCurrentInUseFromSaved();
        }

        private void UpdateCurrentInUseFromSaved()
        {
            if (string.Equals(_savedSettings.Mode, "custom", StringComparison.OrdinalIgnoreCase))
            {
                var provider = string.IsNullOrWhiteSpace(_savedSettings.SelectedCustomProvider)
                    ? "OpenAICompatible"
                    : _savedSettings.SelectedCustomProvider.Trim();
                var cfg = ChatLlmSettingsStore.LoadCustomConfig(_username, provider);
                var label = ProviderLabel(provider);
                var model = string.IsNullOrWhiteSpace(cfg.Model) ? "" : cfg.Model.Trim();
                CurrentUsingText = string.IsNullOrWhiteSpace(model)
                    ? $"当前 Chat 模型：自定义 · {label}"
                    : $"当前 Chat 模型：自定义 · {label} · {model}";
            }
            else if (!string.IsNullOrWhiteSpace(_savedSettings.SelectedServerConfigId))
            {
                var savedId = _savedSettings.SelectedServerConfigId.Trim();
                var cfg = ServerConfigs.FirstOrDefault(c => string.Equals(c.Id, savedId, StringComparison.OrdinalIgnoreCase));
                if (cfg != null)
                {
                    var service = string.IsNullOrWhiteSpace(cfg.ServiceName) ? "未命名" : cfg.ServiceName;
                    var model = string.IsNullOrWhiteSpace(cfg.Model) ? "未指定" : cfg.Model;
                    CurrentUsingText = $"当前 Chat 模型：服务器 · {service} · {model}";
                }
                else
                {
                    CurrentUsingText = $"当前 Chat 模型：服务器 · {savedId}";
                }
            }
            else
            {
                CurrentUsingText = "当前 Chat 模型：未选择";
            }
        }

        public async Task TestConnection()
        {
            if (SelectedModeIndex == 0)
            {
                await TestServerConnection();
            }
            else
            {
                await TestCustomConnection();
            }
        }

        private async Task TestServerConnection()
        {
            IsTestingConnection = true;
            TestResult = "正在测试服务器连接...";
            try
            {
                var settings = ConfigManager.Settings;
                var serverBaseUrl = ServerEndpointResolver.GetServerBaseUrl(settings);
                
                using var http = new HttpClient
                {
                    BaseAddress = new Uri(serverBaseUrl),
                    Timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds <= 0 ? 10 : settings.RequestTimeoutSeconds)
                };

                var providerId = SelectedServerConfig?.Id ?? "";
                var requestBody = new JsonObject
                {
                    ["providerId"] = providerId
                }.ToJsonString(new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                var content = new StringContent(requestBody, Encoding.UTF8, "application/json");
                
                var testConnectionPath = ServerEndpointResolver.NormalizePath(settings.LlmTestConnectionPath, "/LLM/test-connection");
                using var resp = await http.PostAsync(testConnectionPath, content);
                var body = await resp.Content.ReadAsStringAsync();
                
                if (resp.IsSuccessStatusCode)
                {
                    var ok = TryExtractSuccess(body);
                    if (ok == false)
                    {
                        var msg = TryExtractMessage(body) ?? TryExtractPlainText(body) ?? "未知错误";
                        TestResult = $"❌ 服务器连接测试失败：{msg}";
                    }
                    else
                    {
                        TestResult = "✅ 服务器连接测试成功！";
                    }
                }
                else
                {
                    var msg = TryExtractMessage(body) ?? TryExtractPlainText(body) ?? $"{(int)resp.StatusCode} {resp.ReasonPhrase}";
                    TestResult = $"❌ 服务器连接测试失败：{msg}";
                }
            }
            catch (Exception ex)
            {
                TestResult = $"❌ 测试失败：{ex.Message}";
            }
            finally
            {
                IsTestingConnection = false;
            }
        }

        private async Task TestCustomConnection()
        {
            IsTestingConnection = true;
            TestResult = "正在测试自定义配置连接...";
            try
            {
                SaveCustomConfig();
                var cfg = CurrentConfig;
                string baseUrl = cfg.BaseUrl;
                
                if (string.IsNullOrWhiteSpace(baseUrl))
                {
                    baseUrl = cfg.Provider switch
                    {
                        "DifyChat" or "DifyWorkflow" => "https://api.dify.ai",
                        "Qwen" => "https://dashscope.aliyuncs.com/compatible-mode",
                        "DeepSeek" => "https://api.deepseek.com",
                        "Ollama" => "http://localhost:11434",
                        _ => ""
                    };
                }

                if (string.IsNullOrWhiteSpace(baseUrl))
                {
                    TestResult = "❌ 请先填写 BaseUrl";
                    IsTestingConnection = false;
                    return;
                }

                using var http = new HttpClient
                {
                    BaseAddress = new Uri(baseUrl),
                    Timeout = TimeSpan.FromSeconds(ConfigManager.Settings.RequestTimeoutSeconds <= 0 ? 10 : ConfigManager.Settings.RequestTimeoutSeconds)
                };

                http.DefaultRequestHeaders.Add("Authorization", $"Bearer {cfg.ApiKey}");

                string endpoint = cfg.Provider switch
                {
                    "DifyChat" => "v1/chat-messages",
                    "DifyWorkflow" => "v1/workflows/run",
                    "Ollama" => "api/generate",
                    _ => "v1/chat/completions"
                };

                var requestBody = new JsonObject
                {
                    ["model"] = cfg.Model,
                    ["messages"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["role"] = "user",
                            ["content"] = "ping"
                        }
                    },
                    ["max_tokens"] = 10
                };

                var jsonContent = requestBody.ToJsonString(new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                using var resp = await http.PostAsync(endpoint, content);
                var body = await resp.Content.ReadAsStringAsync();

                if (resp.IsSuccessStatusCode)
                {
                    var ok = TryExtractSuccess(body);
                    if (ok == false)
                    {
                        var msg = TryExtractMessage(body) ?? TryExtractPlainText(body) ?? "未知错误";
                        TestResult = $"❌ 连接测试失败：{msg}";
                    }
                    else
                    {
                        TestResult = "✅ 自定义配置连接测试成功！";
                    }
                }
                else
                {
                    var msg = TryExtractMessage(body) ?? TryExtractPlainText(body) ?? $"{(int)resp.StatusCode} {resp.ReasonPhrase}";
                    TestResult = $"❌ 连接测试失败：{msg}";
                }
            }
            catch (Exception ex)
            {
                TestResult = $"❌ 测试失败：{ex.Message}";
            }
            finally
            {
                IsTestingConnection = false;
            }
        }

        private static async Task<IReadOnlyList<ServerLlmConfig>> FetchServerLlmConfigsAsync()
        {
            var settings = ConfigManager.Settings;
            var serverBaseUrl = ServerEndpointResolver.GetServerBaseUrl(settings);
            var llmProvidersPath = ServerEndpointResolver.NormalizePath(settings.LlmProvidersPath, "/LLM/providers");
            var baseUri = new Uri(serverBaseUrl);
            using var http = new HttpClient
            {
                BaseAddress = baseUri,
                Timeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds <= 0 ? 10 : settings.RequestTimeoutSeconds)
            };
            // 模型配置需登录：已登录时携带 Bearer 令牌（服务端按版本门禁校验）
            if (!string.IsNullOrWhiteSpace(UserSession.Token))
                http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {UserSession.Token}");

            using var resp = await http.GetAsync(llmProvidersPath);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                var msg = TryExtractMessage(body) ?? body?.Trim();
                if (string.IsNullOrWhiteSpace(msg))
                    msg = $"{(int)resp.StatusCode} {resp.ReasonPhrase}";
                
                if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    throw new InvalidOperationException("授权错误：请重新登录");
                
                throw new InvalidOperationException($"请求失败（{baseUri}{llmProvidersPath}）：{msg}");
            }

            return ParseServerLlmConfigs(body);
        }

        private static string? TryExtractMessage(string? body)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(body))
                    return null;
                var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return null;

                if (doc.RootElement.TryGetProperty("message", out var msgEl))
                {
                    var message = ReadJsonString(msgEl);
                    if (!string.IsNullOrWhiteSpace(message))
                        return message;
                }

                if (doc.RootElement.TryGetProperty("error", out var errEl))
                {
                    var error = ReadJsonString(errEl);
                    if (!string.IsNullOrWhiteSpace(error))
                        return error;
                }
            }
            catch (Exception ex)
            {
                ClientLogger.Warn("chat.models_info.extract_message_failed", ex.Message, category: "config");
            }
            return null;
        }

        private static string? ReadJsonString(JsonElement element)
        {
            try
            {
                return element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Object when element.TryGetProperty("message", out var nestedMessage) => nestedMessage.GetString(),
                    _ => null
                };
            }
            catch
            {
                return null;
            }
        }

        private static string? TryExtractPlainText(string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return null;

            var text = body.Trim();
            if (text.Length == 0)
                return null;

            return text.Length <= 500 ? text : text.Substring(0, 500);
        }

        private static bool? TryExtractSuccess(string? body)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(body))
                    return null;
                var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return null;
                if (!doc.RootElement.TryGetProperty("success", out var successEl))
                    return null;
                return successEl.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null
                };
            }
            catch (Exception ex)
            {
                ClientLogger.Warn("chat.models_info.extract_success_failed", ex.Message, category: "config");
            }
            return null;
        }

        private static IReadOnlyList<ServerLlmConfig> ParseServerLlmConfigs(string body)
        {
            try
            {
                var doc = JsonDocument.Parse(body);
                var list = new List<ServerLlmConfig>();
                
                // 检查响应是否包含 providers 字段
                JsonElement arrayElement;
                if (doc.RootElement.ValueKind == JsonValueKind.Object && 
                    doc.RootElement.TryGetProperty("providers", out var providersEl))
                {
                    arrayElement = providersEl;
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object && 
                         doc.RootElement.TryGetProperty("data", out var dataEl))
                {
                    arrayElement = dataEl;
                }
                else
                {
                    arrayElement = doc.RootElement;
                }

                if (arrayElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arrayElement.EnumerateArray())
                    {
                        var cfg = new ServerLlmConfig();
                        // 尝试获取 id
                        if (item.TryGetProperty("id", out var idEl))
                            cfg.Id = idEl.GetString() ?? "";
                        else if (item.TryGetProperty("provider", out var providerEl))
                            cfg.Id = providerEl.GetString() ?? "";
                        // 尝试获取服务名/显示名（优先使用 name 字段）
                        if (item.TryGetProperty("name", out var displayNameEl))
                            cfg.ServiceName = displayNameEl.GetString() ?? "";
                        else if (item.TryGetProperty("serviceName", out var nameEl))
                            cfg.ServiceName = nameEl.GetString() ?? "";
                        else if (item.TryGetProperty("provider", out var providerNameEl))
                            cfg.ServiceName = providerNameEl.GetString() ?? "";
                        // 尝试获取模型名
                        if (item.TryGetProperty("model", out var modelEl))
                            cfg.Model = modelEl.GetString() ?? "";
                        else if (item.TryGetProperty("modelName", out var modelNameEl))
                            cfg.Model = modelNameEl.GetString() ?? "";
                        // 如果都没有，使用 id 作为模型名
                        if (string.IsNullOrWhiteSpace(cfg.Model) && !string.IsNullOrWhiteSpace(cfg.Id))
                            cfg.Model = cfg.Id;
                        if (string.IsNullOrWhiteSpace(cfg.ServiceName) && !string.IsNullOrWhiteSpace(cfg.Id))
                            cfg.ServiceName = cfg.Id;
                        
                        list.Add(cfg);
                    }
                }
                return list;
            }
            catch
            {
                return Array.Empty<ServerLlmConfig>();
            }
        }
    }
}
