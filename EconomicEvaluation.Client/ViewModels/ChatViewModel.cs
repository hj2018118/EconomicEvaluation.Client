using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Services;
using EconomicEvaluation.Client.Services.Logging;

namespace EconomicEvaluation.Client.ViewModels;

public partial class ChatViewModel : ViewModelBase
{
    private static bool UseEmoji => true;

    private readonly ProjectDocument _projectDocument;
    private readonly AutoFillService _autoFillService;
    private readonly ChatFillService _chatFillService;
    private readonly WorkflowFillService _workflowFillService;
    private readonly ParameterValidationService _parameterValidationService;
    private readonly ProjectPersistenceService? _projectPersistenceService;
    private readonly Action? _reloadTables;
    private readonly Action<string>? _onError;
    private readonly Action<string>? _onMessage;
    private readonly Func<string, Action<string>?, Task<string>>? _sendToLLM;
    private readonly Func<List<(string Role, string Content)>, Action<string>?, Task<string>>? _sendChatStream;
    private readonly string _sessionId = Guid.NewGuid().ToString("N");

    // 对话历史（仅User/Assistant），随请求发送，上限20条
    private readonly List<(string Role, string Content)> _history = new();
    private const int HistoryMaxEntries = 20;

    [ObservableProperty]
    private string _userInput = "";

    [ObservableProperty]
    private bool _isProcessing;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _canAutoFill;

    [ObservableProperty]
    private bool _isAutoFilling;

    [ObservableProperty]
    private string _autoFillProgress = "";

    public ObservableCollection<ChatMessage> Messages { get; } = new();

    public ObservableCollection<string> LogFiles { get; } = new();

    public ChatViewModel(
        ProjectDocument projectDocument,
        AutoFillService autoFillService,
        ChatFillService chatFillService,
        WorkflowFillService workflowFillService,
        ParameterValidationService validationService,
        ProjectPersistenceService? projectPersistenceService = null,
        Action? reloadTables = null,
        Func<string, Action<string>?, Task<string>>? sendToLLM = null,
        Func<List<(string Role, string Content)>, Action<string>?, Task<string>>? sendChatStream = null,
        Action<string>? onError = null,
        Action<string>? onMessage = null)
    {
        _projectDocument = projectDocument;
        _autoFillService = autoFillService;
        _chatFillService = chatFillService;
        _workflowFillService = workflowFillService;
        _parameterValidationService = validationService;
        _projectPersistenceService = projectPersistenceService;
        _reloadTables = reloadTables;
        _sendToLLM = sendToLLM;
        _sendChatStream = sendChatStream;
        _onError = onError;
        _onMessage = onMessage;

        Initialize();
    }

    private void Initialize()
    {
        AddSystemMessage("欢迎使用经济评价助手。您可以通过Chat对话修改项目结果中的数据值（不修改key），或使用自动填充功能进行批量计算。");
        UpdateCanAutoFill();
    }

    private void UpdateCanAutoFill()
    {
        CanAutoFill = _workflowFillService.GetFilledParameters().Count > 0;
    }

    public void AddUserMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        void Add()
        {
            Messages.Add(new ChatMessage
            {
                Type = MessageType.User,
                Content = message,
                Timestamp = DateTime.Now
            });

            ClientLogger.Info(
                "chat.user_message",
                message: null,
                data: new JsonObject
                {
                    ["content"] = message
                },
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));

            UserInput = "";
        }

        if (Dispatcher.UIThread.CheckAccess())
            Add();
        else
            Dispatcher.UIThread.Post(Add);
    }

    public void AddAssistantMessage(string message)
    {
        void Add()
        {
            Messages.Add(new ChatMessage
            {
                Type = MessageType.Assistant,
                Content = message,
                Timestamp = DateTime.Now
            });

            ClientLogger.Info(
                "chat.assistant_message",
                message: null,
                data: new JsonObject
                {
                    ["content"] = message
                },
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
        }

        if (Dispatcher.UIThread.CheckAccess())
            Add();
        else
            Dispatcher.UIThread.Post(Add);
    }

    public void AddSystemMessage(string message)
    {
        void Add()
        {
            Messages.Add(new ChatMessage
            {
                Type = MessageType.System,
                Content = message,
                Timestamp = DateTime.Now
            });

            ClientLogger.Info(
                "chat.system_message",
                message: null,
                data: new JsonObject
                {
                    ["content"] = message
                },
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
        }

        if (Dispatcher.UIThread.CheckAccess())
            Add();
        else
            Dispatcher.UIThread.Post(Add);
    }

    /// <summary>
    /// 添加一条空的助手消息用于流式渲染，返回该消息对象（Content 可观察，UI 绑定自动刷新）。
    /// </summary>
    private ChatMessage BeginStreamingAssistant()
    {
        var message = new ChatMessage
        {
            Type = MessageType.Assistant,
            Content = "",
            Timestamp = DateTime.Now,
            IsGenerating = true
        };

        void Add() => Messages.Add(message);

        if (Dispatcher.UIThread.CheckAccess())
            Add();
        else
            Dispatcher.UIThread.Post(Add);

        return message;
    }

    private void AddHistory(string role, string content)
    {
        _history.Add((role, content));
        while (_history.Count > HistoryMaxEntries)
            _history.RemoveAt(0);
    }

    /// <summary>
    /// 发送聊天消息：系统提示词（含项目上下文）+ 对话历史 + 当前消息，流式渲染助手回复，
    /// 完成后解析并应用其中的参数修改。
    /// </summary>
    /// <param name="attachmentContext">附件上下文文本（拼入发给LLM的用户消息，不展示于界面）</param>
    public async Task SendMessageAsync(string? attachmentContext = null)
    {
        var message = UserInput.Trim();
        if (string.IsNullOrEmpty(message))
            return;

        // 创建项目意图：当前无项目时给出引导，不调用LLM
        if (ChatProjectFlow.IsCreateProjectIntent(message) && ChatProjectFlow.CurrentProjectDocument == null)
        {
            AddUserMessage(message);
            AddAssistantMessage("如需创建新项目，请使用菜单中的『创建项目』功能；打开已有项目后可通过对话直接修改数据。");
            return;
        }

        if (_sendChatStream == null)
        {
            AddAssistantMessage("LLM服务未配置，请先在设置中配置大语言模型。");
            return;
        }

        AddUserMessage(string.IsNullOrWhiteSpace(attachmentContext) ? message : $"{message}（已添加附件文件）");
        IsProcessing = true;
        StatusText = "正在处理...";

        var streamingMessage = BeginStreamingAssistant();
        var streamLock = new object();
        var streamBuffer = new StringBuilder();
        var flushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };

        void FlushBuffer()
        {
            string pending;
            lock (streamLock)
            {
                if (streamBuffer.Length == 0)
                    return;
                pending = streamBuffer.ToString();
                streamBuffer.Clear();
            }
            if (pending.Length > 0)
                streamingMessage.Content += pending;
        }

        flushTimer.Tick += (_, _) => FlushBuffer();
        flushTimer.Start();

        try
        {
            ClientLogger.Info(
                "chat.send.start",
                data: new JsonObject
                {
                    ["length"] = message.Length
                },
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));

            // 组装消息：系统提示词 + 对话历史 + 当前用户消息（含附件上下文）
            var messages = new List<(string Role, string Content)>
            {
                ("system", _chatFillService.BuildChatSystemPrompt())
            };
            foreach (var (role, content) in _history)
                messages.Add((role, content));

            var userContent = message;
            if (!string.IsNullOrWhiteSpace(attachmentContext))
                userContent = $"{message}\n\n{attachmentContext}";
            messages.Add(("user", userContent));

            var aiResponse = await _sendChatStream(messages, chunk =>
            {
                lock (streamLock)
                {
                    streamBuffer.Append(chunk);
                }
            });

            flushTimer.Stop();
            FlushBuffer();

            if (string.IsNullOrWhiteSpace(aiResponse))
                streamingMessage.Content = "AI未返回有效响应";

            AddHistory("user", message);
            AddHistory("assistant", aiResponse ?? "");

            ClientLogger.Info(
                "chat.assistant_message",
                data: new JsonObject
                {
                    ["content"] = aiResponse ?? ""
                },
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));

            var response = _chatFillService.ParseAndApply(aiResponse ?? "");

            if (response.AppliedModifications.Count > 0)
            {
                var appliedText = $"已成功修改 {response.AppliedModifications.Count} 个参数：\n" +
                                 string.Join("\n", response.AppliedModifications.Select(k => $"• {k}"));
                AddSystemMessage(appliedText);
                Dispatcher.UIThread.Post(() =>
                {
                    _reloadTables?.Invoke();
                    _onMessage?.Invoke("项目结果已更新");
                });
            }

            if (response.RejectedModifications.Count > 0)
            {
                var rejectedText = $"以下修改被拒绝：\n" +
                                  string.Join("\n", response.RejectedModifications.Select(r => $"• {r}"));
                AddSystemMessage(rejectedText);
            }

            ClientLogger.Info(
                "chat.send.done",
                data: new JsonObject
                {
                    ["appliedCount"] = response.AppliedModifications.Count,
                    ["rejectedCount"] = response.RejectedModifications.Count
                },
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
        }
        catch (Exception ex)
        {
            flushTimer.Stop();

            // 保留原有错误文案语义：超时/取消/网络错误分类提示
            var errorText = ex switch
            {
                TaskCanceledException => "LLM响应超时，请重试",
                OperationCanceledException => "操作已取消",
                HttpRequestException httpEx => $"网络请求失败: {httpEx.Message}。请检查网络连接和LLM服务是否可用",
                InvalidOperationException => ex.Message,
                _ => $"发生错误：{ex.Message}"
            };

            streamingMessage.Content = errorText;
            _onError?.Invoke(errorText);

            ClientLogger.Error(
                "chat.send.error",
                ex,
                message: ex.Message,
                category: "chat",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
        }
        finally
        {
            flushTimer.Stop();
            streamingMessage.IsGenerating = false;
            IsProcessing = false;
            StatusText = "";
        }
    }

    public async Task AutoFillAsync(bool skipCheck = false)
    {
        if (_sendToLLM == null)
        {
            AddSystemMessage("LLM服务未配置，无法执行自动填充。");
            return;
        }

        if (!skipCheck && !CanAutoFill)
        {
            AddSystemMessage("请先在工作流中填写必要的参数后再执行自动填充。");
            return;
        }

        IsAutoFilling = true;
        AutoFillProgress = "正在准备数据...";
        StatusText = "正在自动填充...";

        try
        {
            ClientLogger.Info(
                "autofill.start",
                data: new JsonObject
                {
                    ["skipCheck"] = skipCheck,
                    ["canAutoFill"] = CanAutoFill
                },
                category: "autofill",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));

            AddSystemMessage(UseEmoji ? "🔄 正在进行自动填充，请稍候..." : "正在进行自动填充，请稍候...");

            _autoFillService.OnProgressUpdate += OnAutoFillProgress;

            var result = await _autoFillService.ExecuteAsync(async prompt =>
            {
                AutoFillProgress = "正在调用大模型...";
                var llmResponse = await _sendToLLM(prompt, null);
                var jsonOnly = AutoFillService.ExtractJsonOnly(llmResponse);
                if (!string.IsNullOrWhiteSpace(jsonOnly))
                {
                    Dispatcher.UIThread.Post(() => AddAssistantMessage(jsonOnly));
                }
                return string.IsNullOrWhiteSpace(jsonOnly) ? llmResponse : jsonOnly;
            }, includeExistingAutoFillValues: false);

            if (result.IsSuccess && result.Results != null)
            {
                var successText = UseEmoji
                    ? $"✅ 自动填充完成！\n成功填充: {result.Results.Count} 个节点"
                    : $"自动填充完成！\n成功填充: {result.Results.Count} 个节点";
                AddSystemMessage(successText);
                if (_projectPersistenceService != null)
                {
                    try
                    {
                        await _projectPersistenceService.SaveIfPossibleAsync(_projectDocument);
                        AddSystemMessage(UseEmoji ? "💾 已自动保存到当前项目文件。" : "已自动保存到当前项目文件。");
                    }
                    catch (Exception ex)
                    {
                        AddSystemMessage(UseEmoji ? $"⚠️ 自动保存失败：{ex.Message}" : $"自动保存失败：{ex.Message}");
                    }
                }

                Dispatcher.UIThread.Post(() =>
                {
                    _reloadTables?.Invoke();
                    _onMessage?.Invoke("自动填充完成，项目结果已更新");
                });

                ClientLogger.Info(
                    "autofill.success",
                    data: new JsonObject
                    {
                        ["resultCount"] = result.Results.Count
                    },
                    category: "autofill",
                    sessionId: _sessionId,
                    username: UserSession.Username,
                    projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
            }
            else
            {
                AddSystemMessage(UseEmoji ? $"❌ 自动填充失败：{result.ErrorMessage ?? "未知错误"}" : $"自动填充失败：{result.ErrorMessage ?? "未知错误"}");
                Dispatcher.UIThread.Post(() => _onError?.Invoke(result.ErrorMessage ?? "自动填充失败"));

                ClientLogger.Warn(
                    "autofill.failed",
                    data: new JsonObject
                    {
                        ["error"] = result.ErrorMessage
                    },
                    category: "autofill",
                    sessionId: _sessionId,
                    username: UserSession.Username,
                    projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
            }
        }
        catch (Exception ex)
        {
            AddSystemMessage(UseEmoji ? $"❌ 自动填充发生错误：{ex.Message}" : $"自动填充发生错误：{ex.Message}");
            Dispatcher.UIThread.Post(() => _onError?.Invoke(ex.Message));

            ClientLogger.Error(
                "autofill.error",
                ex,
                message: ex.Message,
                category: "autofill",
                sessionId: _sessionId,
                username: UserSession.Username,
                projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
        }
        finally
        {
            _autoFillService.OnProgressUpdate -= OnAutoFillProgress;
            Dispatcher.UIThread.Post(() =>
            {
                IsAutoFilling = false;
                AutoFillProgress = "";
                StatusText = "";
            });
        }
    }
    
    private void OnAutoFillProgress(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            AutoFillProgress = message;
            AddSystemMessage(UseEmoji ? $"⏳ {message}" : message);
        });
    }
    
    public void AddProgressPanel(int investmentCostProgress, int costProgress, int benefitProgress, string currentItem)
    {
        var progressBar = new StringBuilder();
        if (UseEmoji)
        {
            progressBar.AppendLine("\n📊 投资成本    " + GenerateProgressBar(investmentCostProgress));
            progressBar.AppendLine("💵 费用        " + GenerateProgressBar(costProgress));
            progressBar.AppendLine("💰 效益        " + GenerateProgressBar(benefitProgress));
            progressBar.AppendLine($"⏳ 当前处理: {currentItem}");
        }
        else
        {
            progressBar.AppendLine("\n投资成本    " + GenerateProgressBar(investmentCostProgress));
            progressBar.AppendLine("费用        " + GenerateProgressBar(costProgress));
            progressBar.AppendLine("效益        " + GenerateProgressBar(benefitProgress));
            progressBar.AppendLine($"当前处理: {currentItem}");
        }
        
        AddSystemMessage(progressBar.ToString());
    }
    
    private string GenerateProgressBar(int percentage)
    {
        const int totalBlocks = 14;
        int filledBlocks = (int)(percentage / (100.0 / totalBlocks));
        string bar = new string('█', filledBlocks) + new string('░', totalBlocks - filledBlocks);
        return $"{bar} {percentage}%";
    }

    public void ClearMessages()
    {
        void Clear()
        {
            Messages.Clear();
            _history.Clear();
            Initialize();
        }

        if (Dispatcher.UIThread.CheckAccess())
            Clear();
        else
            Dispatcher.UIThread.Post(Clear);
    }

    public void LoadLogFiles()
    {
        LogFiles.Clear();
        try
        {
            var logDir = EconomicEvaluation.Client.Services.RuntimeOutputPaths.GetAutoFillLogsDirectory(_projectDocument);
            if (System.IO.Directory.Exists(logDir))
            {
                var files = System.IO.Directory.GetFiles(logDir, "prompt_chunks_*.json")
                    .OrderByDescending(f => f)
                    .Take(20);

                foreach (var file in files)
                {
                    var fileName = System.IO.Path.GetFileName(file);
                    LogFiles.Add(fileName);
                }
            }

            if (LogFiles.Count == 0)
            {
                LogFiles.Add("暂无日志文件");
            }
        }
        catch (Exception ex)
        {
            LogFiles.Clear();
            LogFiles.Add($"加载失败: {ex.Message}");
        }
    }

    public async Task<string?> LoadLogFileContentAsync(string fileName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName == "暂无日志文件")
                return null;

            var logDir = EconomicEvaluation.Client.Services.RuntimeOutputPaths.GetAutoFillLogsDirectory(_projectDocument);
            var filePath = System.IO.Path.Combine(logDir, fileName);

            if (!System.IO.File.Exists(filePath))
                return null;

            var content = await System.IO.File.ReadAllTextAsync(filePath);
            return FormatLogContent(content);
        }
        catch (Exception ex)
        {
            return $"加载失败: {ex.Message}";
        }
    }

    private string FormatLogContent(string content)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(content))
                return "日志内容为空";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== 自动填充执行日志 ===");
            sb.AppendLine();

            using var doc = System.Text.Json.JsonDocument.Parse(content);
            var root = doc.RootElement;

            if (root.TryGetProperty("executionTime", out var timeEl))
                sb.AppendLine($"执行时间: {timeEl.GetString()}");

            if (root.TryGetProperty("projectName", out var nameEl))
                sb.AppendLine($"项目名称: {nameEl.GetString()}");

            if (root.TryGetProperty("totalChunks", out var chunksEl))
                sb.AppendLine($"分块数量: {chunksEl.GetInt32()}");

            if (root.TryGetProperty("status", out var statusEl))
                sb.AppendLine($"执行状态: {statusEl.GetString()}");

            sb.AppendLine();

            if (root.TryGetProperty("chunks", out var chunksArray) && chunksArray.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                sb.AppendLine("--- 分块详情 ---");
                var chunkIndex = 0;
                foreach (var chunk in chunksArray.EnumerateArray())
                {
                    chunkIndex++;
                    sb.AppendLine($"\n【分块 {chunkIndex}】");

                    if (chunk.TryGetProperty("years", out var yearsEl))
                    {
                        var years = new List<string>();
                        foreach (var year in yearsEl.EnumerateArray())
                        {
                            years.Add(year.GetString() ?? "");
                        }
                        sb.AppendLine($"年份: {string.Join(", ", years)}");
                    }

                    if (chunk.TryGetProperty("tokens", out var tokensEl))
                        sb.AppendLine($"Token数: {tokensEl.GetInt32()}");

                    if (chunk.TryGetProperty("llmResponse", out var responseEl))
                    {
                        var response = responseEl.GetString();
                        if (!string.IsNullOrWhiteSpace(response))
                        {
                            sb.AppendLine($"LLM响应: {response.Substring(0, Math.Min(200, response.Length))}...");
                        }
                    }
                }
            }

            if (root.TryGetProperty("finalResult", out var finalEl))
            {
                sb.AppendLine("\n--- 最终结果 ---");
                sb.AppendLine(System.Text.Json.JsonSerializer.Serialize(
                    System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(finalEl.GetRawText()),
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }

            return sb.ToString();
        }
        catch
        {
            return content;
        }
    }

    public Dictionary<string, object> GetProjectResultData()
    {
        var result = new Dictionary<string, object>();
        var resultNode = _projectDocument.GetProjectResultNode();

        foreach (var kvp in resultNode)
        {
            result[kvp.Key] = kvp.Value ?? "";
        }

        return result;
    }

    public void RefreshAutoFillState()
    {
        UpdateCanAutoFill();
    }
}

public class ChatMessage : ViewModelBase
{
    private MessageType _type;
    private string _content = "";
    private DateTime _timestamp;
    private bool _isExpanded = true;

    public MessageType Type
    {
        get => _type;
        set => SetProperty(ref _type, value);
    }

    public string Content
    {
        get => _content;
        set => SetProperty(ref _content, value);
    }

    public DateTime Timestamp
    {
        get => _timestamp;
        set => SetProperty(ref _timestamp, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>是否正在流式生成中（用于显示「AI 正在生成…」运行提示）</summary>
    public bool IsGenerating
    {
        get => _isGenerating;
        set => SetProperty(ref _isGenerating, value);
    }

    private bool _isGenerating;

    public string TypeIcon => OperatingSystem.IsBrowser()
        ? Type switch
        {
            MessageType.User => "U",
            MessageType.Assistant => "A",
            MessageType.System => "i",
            _ => ""
        }
        : Type switch
        {
            MessageType.User => "👤",
            MessageType.Assistant => "🤖",
            MessageType.System => "ℹ️",
            _ => "💬"
        };

    public string TypeColor => Type switch
    {
        MessageType.User => "#0078D4",
        MessageType.Assistant => "#107C10",
        MessageType.System => "#FF8C00",
        _ => "#333333"
    };
}

public enum MessageType
{
    User,
    Assistant,
    System
}
