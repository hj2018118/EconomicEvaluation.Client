using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace EconomicEvaluation.Client.ViewModels;

// 文档聊天调整模式枚举，定义当前支持的文档编辑模式
public enum DocumentChatAdjustMode
{
    Free = 0,               // 自由模式：用户可输入任意自定义指令编辑文档
    OptimizeSelection = 1,  // 选中文本优化：仅优化文档中用户选中的特定文本内容
    FillMissingSections = 2,// 补全缺失章节：对照模板补齐当前文档中缺失的章节内容
    NormalizeFormat = 3     // 格式规范化：统一文档的标题、列表、表格等格式规范
}

/// <summary>
/// 文档视图模型类，负责处理文档编辑、AI生成、交互命令等核心业务逻辑
/// 继承自ViewModelBase，使用CommunityToolkit.Mvvm实现MVVM架构
/// </summary>
public partial class DocumentViewModel : ViewModelBase
{
    private const int DocumentPromptTokenBudget = 20000;

    public Func<Task>? SaveProjectRequested { get; set; }

    // 当前文档的完整Markdown内容，绑定到界面显示
    [ObservableProperty]
    private string _currentMarkdown = "";

    // 用户在文档中选中的文本内容，用于选中文本优化场景
    [ObservableProperty]
    private string _selectedText = "";

    // 标记是否正在生成/更新文档，用于控制加载状态、禁用交互
    [ObservableProperty]
    private bool _isGenerating;

    // 标记当前是否是渲染后视图（true为预览模式，false为Markdown源码编辑模式）
    [ObservableProperty]
    private bool _isRenderedView = true;

    // 标记视图模型是否已完成初始化，防止重复初始化或未就绪时的操作
    [ObservableProperty]
    private bool _initialized;

    // 用户在聊天输入框中输入的文本内容，绑定到输入框控件
    [ObservableProperty]
    private string _inputText = "";

    // 当前选中的文档调整模式，默认使用自由模式
    [ObservableProperty]
    private DocumentChatAdjustMode _selectedAdjustMode = DocumentChatAdjustMode.Free;

    // 项目结构示例的JSON字符串内容，加载后存储在此处供提示词使用
    [ObservableProperty]
    private string _exampleProjectSchemaJson = "";

    // 项目结构示例文件的本地路径，记录文件来源，null表示未加载外部文件
    [ObservableProperty]
    private string? _exampleProjectSchemaPath;

    // 聊天消息集合，存储所有用户和系统的交互消息，绑定到聊天列表界面
    public ObservableCollection<DocumentChatMessage> Messages { get; } = new();

    // 文档业务模型实例，封装核心的文档生成、更新逻辑
    private readonly DocumentModel _model;
    // 项目持久化服务实例，负责处理项目文件的保存、加载等磁盘操作
    private readonly ProjectPersistenceService _projectPersistenceService = new();
    // 当前打开的项目文档实例，存储项目的所有原始数据和结果，null表示未打开项目
    private ProjectDocument? _project;

    // 非流式的AI聊天完成请求委托，由上层宿主注入，实现UI层和模型层解耦
    public Func<string, Task<string>>? ChatCompletionRequested
    {
        get => _model.ChatCompletionRequested;
        set => _model.ChatCompletionRequested = value;
    }

    // 流式的AI聊天完成请求委托，支持逐字返回结果，提升用户体验，同样由上层注入
    public Func<string, Action<string>, Task>? StreamChatCompletionRequested
    {
        get => _model.StreamChatCompletionRequested;
        set => _model.StreamChatCompletionRequested = value;
    }

    // 复制请求事件，触发时通知宿主执行文本复制操作，实现界面交互解耦
    public event Action? CopyRequested;
    // 选择示例结构文件请求事件，触发时通知宿主打开文件选择器，供用户选择示例JSON文件
    public event Action? SelectExampleSchemaFileRequested;

    // 复制命令，绑定到界面的复制按钮，执行文档文本复制操作
    public IRelayCommand CopyCommand { get; }
    // 发送选中内容到AI命令，绑定到优化选中文本的操作按钮，触发选中文本优化流程
    public IAsyncRelayCommand SendToChatCommand { get; }
    // 切换视图命令，绑定到视图切换按钮，在预览模式和源码编辑模式间切换
    public IRelayCommand ToggleViewCommand { get; }
    // 发送聊天消息命令，绑定到聊天输入框的发送按钮，触发用户指令的处理流程
    public IAsyncRelayCommand SendMessageCommand { get; }
    // 生成文档命令，绑定到文档页面的“生成”按钮，由用户显式触发生成
    public IAsyncRelayCommand GenerateDocumentCommand { get; }
    // 保存文档命令，绑定到保存按钮，将当前文档写入项目文件持久化到磁盘
    public IAsyncRelayCommand SaveDocumentCommand { get; }
    // 设置调整模式命令，绑定到模式选择按钮，切换当前的文档编辑模式
    public IRelayCommand<DocumentChatAdjustMode> SetAdjustModeCommand { get; }
    // 查看示例结构命令，绑定到查看示例按钮，在聊天界面展示项目结构示例内容
    public IRelayCommand ViewExampleSchemaCommand { get; }
    // 选择示例文件命令，绑定到选择文件按钮，触发选择示例结构文件的流程
    public IRelayCommand SelectExampleSchemaFileCommand { get; }

    public DocumentViewModel()
    {
        // 初始化文档模型实例，负责文档生成、更新等核心业务逻辑
        _model = new DocumentModel();
        // 订阅模型的Markdown更新事件，当模型更新文档内容时触发UI更新
        _model.MarkdownUpdated += OnModelMarkdownUpdated;
        // 订阅模型的消息添加事件，当模型需要新增聊天消息时触发UI消息列表更新
        _model.MessageAdded += OnModelMessageAdded;

        // 初始化复制命令，绑定到执行复制操作的方法ExecuteCopy
        CopyCommand = new RelayCommand(ExecuteCopy);
        // 初始化发送选中内容到AI的异步命令，绑定到执行选中文本优化的方法ExecuteSendToChatAsync
        SendToChatCommand = new AsyncRelayCommand(ExecuteSendToChatAsync);
        // 初始化视图切换命令，绑定到切换预览/编辑模式的方法ToggleView
        ToggleViewCommand = new RelayCommand(ToggleView);
        // 初始化发送聊天消息的异步命令，绑定到处理用户聊天输入的方法SendMessageAsync
        SendMessageCommand = new AsyncRelayCommand(SendMessageAsync);
        // 初始化生成文档的异步命令，绑定到用户点击生成按钮的方法GenerateDocumentAsync
        GenerateDocumentCommand = new AsyncRelayCommand(GenerateDocumentAsync);
        // 初始化保存文档的异步命令，绑定到将文档写入磁盘的方法SaveDocumentAsync
        SaveDocumentCommand = new AsyncRelayCommand(SaveDocumentAsync);
        // 初始化设置调整模式的命令，支持传入模式参数，绑定到切换编辑模式的方法SetAdjustMode
        SetAdjustModeCommand = new RelayCommand<DocumentChatAdjustMode>(SetAdjustMode);
        // 初始化查看示例结构的命令，绑定到在聊天区展示项目结构示例的方法ViewExampleSchema
        ViewExampleSchemaCommand = new RelayCommand(ViewExampleSchema);
        // 初始化选择示例文件的命令，绑定到触发文件选择器的方法RequestSelectExampleSchemaFile
        SelectExampleSchemaFileCommand = new RelayCommand(RequestSelectExampleSchemaFile);
    }

    private void OnModelMarkdownUpdated(string markdown)
    {
        CurrentMarkdown = markdown;
    }

    private void OnModelMessageAdded(string message, bool isUser)
    {
        AddMessage(message, isUser);
    }

    partial void OnCurrentMarkdownChanged(string value)
    {
        if (_project is null)
            return;
        WriteDocumentToProjectResult(_project, value ?? "");
    }

    partial void OnSelectedAdjustModeChanged(DocumentChatAdjustMode value)
    {
        AddSystemMessage($"已切换调整模式：{GetAdjustModeDisplayName(value)}");
    }

    public void SetProject(object? project)
    {
        _project = project as ProjectDocument;
        _model.Reset();
        _ = EnsureInitializedAsync();
    }

    private async Task EnsureInitializedAsync()
    {
        if (_model.Initialized)
            return;
        if (_project is null)
        {
            CurrentMarkdown = "请先打开项目文件，再生成文档。";
            _model.Initialized = true;
            Initialized = true;
            return;
        }
        if (ChatCompletionRequested is null && StreamChatCompletionRequested is null)
        {
            CurrentMarkdown = "未配置模型调用。";
            _model.Initialized = true;
            Initialized = true;
            return;
        }

        _model.Initialized = true;
        Initialized = true;
        
        var existingDoc = TryGetDocumentFromProjectResult(_project);
        if (!string.IsNullOrWhiteSpace(existingDoc))
        {
            CurrentMarkdown = existingDoc;
        }
        else
        {
            CurrentMarkdown = "文档尚未生成，请点击“生成”按钮开始生成。";
        }
    }

    private async Task GenerateDocumentAsync()
    {
        if (_project is null)
        {
            AddSystemMessage("请先打开项目文件。");
            return;
        }
        if (ChatCompletionRequested is null && StreamChatCompletionRequested is null)
        {
            AddSystemMessage("未配置模型调用。");
            return;
        }

        await GenerateInitialDocumentAsync().ConfigureAwait(false);
    }

    private async Task GenerateInitialDocumentAsync()
    {
        if (_project is null)
            return;

        if (_project.Root["项目结果"] is not JsonObject)
        {
            AddSystemMessage("项目结果节点为空，无法生成项目计算表格。请先完成计算或检查项目文件结构。");
            return;
        }

        var template = TryGetDocumentTemplateFromProject(_project);
        if (string.IsNullOrWhiteSpace(template))
        {
            AddSystemMessage("当前项目缺少：项目信息/文档模版。请在项目文件中配置后再生成文档。");
            return;
        }

#if DEBUG
        DebugPrintTemplateSource(_project, template);
#endif
        var prompt = ProjectMarkdown.BuildDocumentGeneratePrompt(_project, template, DocumentPromptTokenBudget);

#if DEBUG
        DebugPrintPrompt("Document.Generate", prompt);
#endif
        await _model.GenerateDocumentAsync(prompt).ConfigureAwait(false);
    }

    public async Task UpdateDocumentAsync(string instruction)
    {
        if (_project is null)
            return;

        var prompt = ProjectMarkdown.BuildDocumentUpdatePrompt(_project, CurrentMarkdown ?? "", instruction ?? "", DocumentPromptTokenBudget);

#if DEBUG
        DebugPrintPrompt("Document.Update", prompt);
#endif
        await _model.UpdateDocumentAsync(prompt).ConfigureAwait(false);
    }

    private void ExecuteCopy()
    {
        CopyRequested?.Invoke();
    }

    private async Task ExecuteSendToChatAsync()
    {
        if (_project is null)
            return;
        if (ChatCompletionRequested is null && StreamChatCompletionRequested is null)
            return;

        var selected = (SelectedText ?? "").Trim();
        if (string.IsNullOrWhiteSpace(selected))
        {
            AddSystemMessage("请先在左侧选中需要优化的文本。");
            return;
        }

        var oldMode = SelectedAdjustMode;
        SelectedAdjustMode = DocumentChatAdjustMode.OptimizeSelection;
        var instruction = BuildInstruction("");
        AddMessage("优化选中文本", true);
        await UpdateDocumentAsync(instruction).ConfigureAwait(false);
        SelectedAdjustMode = oldMode;
    }

    private void ToggleView()
    {
        IsRenderedView = !IsRenderedView;
    }

    private async Task SendMessageAsync()
    {
        if (_project is null)
        {
            AddSystemMessage("请先打开项目文件。");
            return;
        }
        if (ChatCompletionRequested is null && StreamChatCompletionRequested is null)
        {
            AddSystemMessage("未配置模型调用。");
            return;
        }

        var text = (InputText ?? "").Trim();
        if (SelectedAdjustMode != DocumentChatAdjustMode.OptimizeSelection && string.IsNullOrWhiteSpace(text))
            return;

        if (SelectedAdjustMode == DocumentChatAdjustMode.OptimizeSelection && string.IsNullOrWhiteSpace((SelectedText ?? "").Trim()))
        {
            AddSystemMessage("请先在左侧选中需要优化的文本。");
            return;
        }

        AddMessage(GetUserMessageForDisplay(text), true);
        InputText = "";

        var instruction = BuildInstruction(text);
        await UpdateDocumentAsync(instruction).ConfigureAwait(false);
    }

    private void SetAdjustMode(DocumentChatAdjustMode mode)
    {
        SelectedAdjustMode = mode;
    }

    private void ViewExampleSchema()
    {
        if (string.IsNullOrWhiteSpace(ExampleProjectSchemaJson))
        {
            AddSystemMessage("未加载项目结构示例。");
            return;
        }

        var text = ExampleProjectSchemaJson;
        if (text.Length > 3000)
            text = text.Substring(0, 3000) + "\n...(已截断)";

        AddSystemMessage($"项目文件结构示例：\n```json\n{text}\n```");
    }

    private void RequestSelectExampleSchemaFile()
    {
        SelectExampleSchemaFileRequested?.Invoke();
    }

    public void LoadExampleSchemaFromFile(string filePath)
    {
        var path = (filePath ?? "").Trim();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            AddSystemMessage("示例文件不存在。");
            return;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            ExampleProjectSchemaPath = path;
            ExampleProjectSchemaJson = FormatJsonIfPossible(json);
            AddSystemMessage($"已加载项目结构示例：{path}");
        }
        catch (Exception ex)
        {
            AddSystemMessage($"加载示例失败：{ex.Message}");
        }
    }

    public void LoadExampleSchemaFromJson(string json, string? displayName = null)
    {
        var raw = json ?? "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            AddSystemMessage("示例文件为空。");
            return;
        }

        ExampleProjectSchemaPath = (displayName ?? "").Trim();
        ExampleProjectSchemaJson = FormatJsonIfPossible(raw);
        AddSystemMessage(string.IsNullOrWhiteSpace(ExampleProjectSchemaPath)
            ? "已加载项目结构示例。"
            : $"已加载项目结构示例：{ExampleProjectSchemaPath}");
    }

    private static string? TryGetDocumentTemplateFromProject(ProjectDocument project)
    {
        try
        {
            if (project.Root["项目信息"] is JsonObject info && info["文档模版"] is not null)
                return info["文档模版"]?.ToString();
        }
        catch
        {
        }
        return null;
    }

    private static string? TryGetDocumentFromProjectResult(ProjectDocument project)
    {
        try
        {
            if (project.Root["项目结果"] is JsonObject projectResult && projectResult["文档"] is not null)
                return projectResult["文档"]?.ToString();
        }
        catch
        {
        }
        return null;
    }

    private static void WriteDocumentToProjectResult(ProjectDocument project, string markdown)
    {
        if (project.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            project.Root["项目结果"] = projectResult;
        }
        projectResult["文档"] = markdown ?? "";
    }

    private void AddMessage(string content, bool isUser)
    {
        Messages.Add(new DocumentChatMessage(content ?? "", isUser, DateTime.Now));
    }

    private void AddSystemMessage(string content)
    {
        AddMessage(content, false);
    }

    private string BuildInstruction(string userText)
    {
        var input = (userText ?? "").Trim();
        switch (SelectedAdjustMode)
        {
            case DocumentChatAdjustMode.OptimizeSelection:
                return new StringBuilder()
                    .AppendLine("请在不改变文档其它部分的前提下，只优化并替换以下选中内容。")
                    .AppendLine("选中内容：")
                    .AppendLine("```md")
                    .AppendLine((SelectedText ?? "").Trim())
                    .AppendLine("```")
                    .AppendLine()
                    .AppendLine(string.IsNullOrWhiteSpace(input) ? "补充要求：无" : $"补充要求：{input}")
                    .ToString();

            case DocumentChatAdjustMode.FillMissingSections:
                {
                    var template = _project is null ? "" : (TryGetDocumentTemplateFromProject(_project) ?? "");
                    if (string.IsNullOrWhiteSpace(template))
                        return "当前项目缺少：项目信息/文档模版，无法执行“补全缺失章节”。请先在项目文件中配置文档模版。";
                    return new StringBuilder()
                        .AppendLine("请对照以下文档模板骨架，补齐当前文档缺失的章节与小节；已存在内容保持不删减。")
                        .AppendLine("模板骨架：")
                        .AppendLine("```md")
                        .AppendLine(template.Trim())
                        .AppendLine("```")
                        .AppendLine()
                        .AppendLine(string.IsNullOrWhiteSpace(input) ? "补充要求：无" : $"补充要求：{input}")
                        .ToString();
                }

            case DocumentChatAdjustMode.NormalizeFormat:
                return new StringBuilder()
                    .AppendLine("请在不改变内容含义与数据的前提下，仅做格式规范化：")
                    .AppendLine("- 统一标题层级与编号")
                    .AppendLine("- 统一列表/段落缩进与换行")
                    .AppendLine("- 统一表格对齐与分隔符")
                    .AppendLine("- 删除多余空行，但保留必要的可读性间距")
                    .AppendLine()
                    .AppendLine(string.IsNullOrWhiteSpace(input) ? "补充要求：无" : $"补充要求：{input}")
                    .ToString();

            default:
                return input;
        }
    }

    private string GetUserMessageForDisplay(string input)
    {
        if (!string.IsNullOrWhiteSpace(input))
            return input;

        return SelectedAdjustMode switch
        {
            DocumentChatAdjustMode.OptimizeSelection => "优化选中文本",
            DocumentChatAdjustMode.FillMissingSections => "补全缺失章节",
            DocumentChatAdjustMode.NormalizeFormat => "格式规范化",
            _ => ""
        };
    }

    private static string GetAdjustModeDisplayName(DocumentChatAdjustMode mode)
    {
        return mode switch
        {
            DocumentChatAdjustMode.Free => "自由指令",
            DocumentChatAdjustMode.OptimizeSelection => "优化选中文本",
            DocumentChatAdjustMode.FillMissingSections => "补全缺失章节",
            DocumentChatAdjustMode.NormalizeFormat => "格式规范化",
            _ => mode.ToString()
        };
    }

    private static string FormatJsonIfPossible(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
                return json;
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return json;
        }
    }

#if DEBUG
    private static void DebugPrintPrompt(string tag, string prompt)
    {
        try
        {
            var p = prompt ?? "";
            Debug.WriteLine($"[{tag}] promptChars={p.Length}, promptTokens~={TokenEstimator.EstimateTokens(p)}");
            const int chunkSize = 3000;
            for (var i = 0; i < p.Length; i += chunkSize)
            {
                var len = Math.Min(chunkSize, p.Length - i);
                Debug.WriteLine(p.Substring(i, len));
            }
            Debug.WriteLine($"[{tag}] end");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[{tag}] DebugPrintPrompt failed: {ex.GetType().Name} {ex.Message}");
        }
    }

    private static void DebugPrintTemplateSource(ProjectDocument project, string template)
    {
        try
        {
            var p = template ?? "";
            var hit = p.Contains("填写说明", StringComparison.OrdinalIgnoreCase) || p.Contains("prompt", StringComparison.OrdinalIgnoreCase);
            Debug.WriteLine($"[Document.Template] sourceFile={project.SourceFileName}, chars={p.Length}, tokens~={TokenEstimator.EstimateTokens(p)}, containsFillInstruction={hit}");
            var idx = p.IndexOf("填写说明", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var start = Math.Max(0, idx - 200);
                var len = Math.Min(p.Length - start, 600);
                Debug.WriteLine("[Document.Template] snippet:");
                Debug.WriteLine(p.Substring(start, len));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Document.Template] DebugPrintTemplateSource failed: {ex.GetType().Name} {ex.Message}");
        }
    }
#endif
}

public sealed class DocumentChatMessage
{
    public string Content { get; }
    public bool IsUser { get; }
    public DateTime Timestamp { get; }

    public DocumentChatMessage(string content, bool isUser, DateTime timestamp)
    {
        Content = content;
        IsUser = isUser;
        Timestamp = timestamp;
    }
}
