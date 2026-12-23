using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Data;
using Avalonia.Platform.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.Services;
using EconomicEvaluation.Client.Services.Logging;
using EconomicEvaluation.Client.ViewModels;
using System.Text.Json.Nodes;

namespace EconomicEvaluation.Client;

public partial class MathChatView : UserControl
{
    // 工作流视图模型，管理工作流相关的状态和逻辑
    private WorkflowViewModel? _workflowViewModel;
    // 聊天视图模型，管理聊天对话相关的状态和逻辑
    private ChatViewModel? _chatViewModel;
    // 聊天表格视图模型，管理聊天相关数据表格的状态和逻辑
    private ChatTableViewModel? _chatTableViewModel;
    // 当前页面的根视图模型，整合聊天和表格视图模型
    private MathChatPageViewModel? _pageViewModel;
    // 项目文档对象，存储整个项目的所有数据
    private ProjectDocument? _projectDocument;
    // 项目所在的目录路径，用于文件读写操作
    private string _projectDirectory = "";
    // 工作流的JSON配置字符串，定义工作流的步骤和参数
    private string _workflowJson = "";
    // Avalonia存储系统的项目文件对象，用于访问项目文件的元数据
    private Avalonia.Platform.Storage.IStorageFile? _projectFile;
    private Action<Avalonia.Platform.Storage.IStorageFile>? _onProjectFileSelected;
    // 调用大语言模型的委托函数，接收提示词和流式回调，返回模型响应
    private Func<string, Action<string>?, Task<string>>? _sendToLLMFunc;
    // 聊天流式委托：接收角色消息列表与分片回调，返回完整响应
    private Func<List<(string Role, string Content)>, Action<string>?, Task<string>>? _sendChatStreamFunc;
    // 待发送的附件列表（作为对话上下文）
    private readonly List<ChatAttachment> _attachments = new();
    private readonly SemaphoreSlim _saveFileLock = new(1, 1);

    // 错误发生时触发的事件，传递错误信息字符串
    public event Action<string>? OnError;
    // 普通消息发生时触发的事件，传递提示信息字符串
    public event Action<string>? OnMessage;
    // 步骤保存完成时触发的事件，无参数
    public event Action? OnStepSaved;
    
    // 大语言模型调用函数的公共属性，支持外部注入和内部访问
    public Func<string, Action<string>?, Task<string>>? SendToLLMFunc
    {
        get => _sendToLLMFunc;
        set => _sendToLLMFunc = value;
    }

    // MathChatView的构造函数，初始化组件和事件处理
    public MathChatView()
    {
        // 初始化Avalonia的UI组件，加载XAML中定义的界面元素
        InitializeComponent();
        // 配置所有UI事件的处理方法，绑定按钮点击、键盘输入等事件
        SetupEventHandlers();
    }

    public void Initialize(ProjectDocument projectDocument, string projectDirectory, string workflowJson, Avalonia.Platform.Storage.IStorageFile? projectFile = null, Func<string, Action<string>?, Task<string>>? sendToLLM = null, Func<List<(string Role, string Content)>, Action<string>?, Task<string>>? sendChatStream = null, Action<Avalonia.Platform.Storage.IStorageFile>? onProjectFileSelected = null)
    {
        _projectDocument = projectDocument;
        _projectDirectory = projectDirectory;
        _workflowJson = workflowJson;
        _projectFile = projectFile;
        _sendToLLMFunc = sendToLLM;
        _sendChatStreamFunc = sendChatStream;
        _onProjectFileSelected = onProjectFileSelected;
        if (_projectDocument != null && _projectFile != null)
        {
            var filePath = (StoragePathHelper.TryGetLocalPath(_projectFile) ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(filePath))
                _projectDocument.SourceFileName = filePath;
        }
        if (_projectDocument != null && string.IsNullOrWhiteSpace(_projectDocument.SourceFileName))
        {
            var projectName = (_projectDocument.Root["项目信息"]?["项目名称"]?.ToString() ?? "project").Trim();
            if (string.IsNullOrWhiteSpace(projectName))
                projectName = "project";
            var fileName = projectName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? projectName : $"{projectName}.json";
            if (OperatingSystem.IsBrowser())
            {
                _projectDocument.SourceFileName = $"browser://{fileName}";
            }
            else
            {
                var dir = string.IsNullOrWhiteSpace(_projectDirectory) ? Path.GetTempPath() : _projectDirectory;
                _projectDocument.SourceFileName = Path.Combine(dir, fileName);
            }
        }

        InitializeServices();
        InitializeViewModels();
        UpdateUI();
    }

    private void InitializeServices()
    {
        if (_projectDocument == null)
            return;
    }

    private void InitializeViewModels()
    {
        if (_projectDocument == null || string.IsNullOrEmpty(_workflowJson))
            return;

        var validationService = new ParameterValidationService();
        var workflowFillService = new WorkflowFillService(_projectDocument, validationService);
        var autoFillService = new AutoFillService(_projectDocument, workflowFillService);
        var chatFillService = new ChatFillService(_projectDocument, validationService);
        var projectPersistenceService = new ProjectPersistenceService();

        _workflowViewModel = new WorkflowViewModel(
            _projectDocument,
            workflowFillService,
            validationService,
            _workflowJson,
            error => OnError?.Invoke(error),
            () => OnWorkflowCompleted(),
            (title, message) => OnMessage?.Invoke(message),
            () => SaveProjectFile());

        _chatTableViewModel = new ChatTableViewModel(_projectDocument);
        _chatTableViewModel.LoadData();

        _chatViewModel = new ChatViewModel(
            _projectDocument,
            autoFillService,
            chatFillService,
            workflowFillService,
            validationService,
            projectPersistenceService,
            () => _chatTableViewModel?.LoadData(),
            _sendToLLMFunc,
            _sendChatStreamFunc,
            error => OnError?.Invoke(error),
            message => OnMessage?.Invoke(message));
        _pageViewModel = new MathChatPageViewModel(_chatViewModel, _chatTableViewModel);
        DataContext = _pageViewModel;

        WorkflowPanelView?.BindViewModel(_workflowViewModel);
        _workflowViewModel.OnDataFilled += OnWorkflowDataFilled;
        
        // 绑定 ChatViewModel 的 Messages 集合到 UI
        if (_chatViewModel != null)
        {
            _chatViewModel.Messages.CollectionChanged += OnMessagesCollectionChanged;
            _chatViewModel.PropertyChanged += OnChatViewModelPropertyChanged;
            // 立即渲染当前已有的消息
            RenderMessages();
        }
    }

    private void OnWorkflowDataFilled()
    {
        _chatTableViewModel?.LoadData();
    }

    private void UpdateUI()
    {
        WorkflowTabButton.Classes.Remove("chat-secondary");
        WorkflowTabButton.Classes.Add("chat-primary");
        ChatTabButton.Classes.Remove("chat-primary");
        ChatTabButton.Classes.Add("chat-secondary");
    }

    private void SetupEventHandlers()
    {
        SendButton.Click += OnSendClick;
        InputBox.KeyDown += OnInputKeyDown;
        InputBox.TextChanged += OnInputBoxTextChanged;
        AttachButton.Click += OnAttachClick;
        AttachmentToggleButton.Click += OnAttachmentToggleClick;
        ClearAttachmentButton.Click += OnClearAttachmentClick;
    }
    
    private void OnInputBoxTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_chatViewModel != null)
        {
            _chatViewModel.UserInput = InputBox.Text ?? "";
        }
    }

    private async void OnAttachClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider == null)
        {
            OnMessage?.Invoke("当前环境不支持文件选择");
            return;
        }

        try
        {
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择附件文件",
                AllowMultiple = true
            });

            foreach (var file in files)
            {
                _attachments.Add(ChatAttachment.FromStorageFile(file));
            }

            RenderAttachmentList();
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"添加附件失败: {ex.Message}");
        }
    }

    private void OnAttachmentToggleClick(object? sender, RoutedEventArgs e)
    {
        if (AttachmentListPanel == null || AttachmentToggleButton == null)
            return;

        var isExpanded = AttachmentListPanel.IsVisible;
        AttachmentListPanel.IsVisible = !isExpanded;
        AttachmentToggleButton.Content = isExpanded ? "展开" : "收起";
    }

    private void OnClearAttachmentClick(object? sender, RoutedEventArgs e)
    {
        _attachments.Clear();
        RenderAttachmentList();
    }

    private void RenderAttachmentList()
    {
        if (AttachmentListPanel == null || AttachmentContainer == null)
            return;

        AttachmentListPanel.Children.Clear();

        if (_attachments.Count == 0)
        {
            AttachmentContainer.IsVisible = false;
            if (AttachmentHeaderText != null)
                AttachmentHeaderText.Text = "上传文件";
            return;
        }

        AttachmentContainer.IsVisible = true;
        if (AttachmentHeaderText != null)
            AttachmentHeaderText.Text = $"上传文件（{_attachments.Count}）";

        for (var i = 0; i < _attachments.Count; i++)
        {
            var attachment = _attachments[i];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

            var nameText = new TextBlock
            {
                Text = attachment.Name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.Parse("#111827"))
            };
            Grid.SetColumn(nameText, 0);
            row.Children.Add(nameText);

            var removeButton = new Button
            {
                Content = "移除",
                Margin = new Thickness(10, 0, 0, 0)
            };
            removeButton.Classes.Add("chat-secondary");
            Grid.SetColumn(removeButton, 1);
            var index = i;
            removeButton.Click += (_, _) =>
            {
                if (index < _attachments.Count)
                {
                    _attachments.RemoveAt(index);
                    RenderAttachmentList();
                }
            };
            row.Children.Add(removeButton);

            AttachmentListPanel.Children.Add(row);
        }
    }

    /// <summary>
    /// 读取附件文本作为对话上下文：单文件上限50000字符，总计上限100000字符。
    /// </summary>
    private async Task<string?> BuildAttachmentContextAsync()
    {
        if (_attachments.Count == 0)
            return null;

        const int maxPerFile = 50_000;
        const int maxTotal = 100_000;
        var total = 0;
        var sb = new StringBuilder();

        foreach (var attachment in _attachments)
        {
            if (total >= maxTotal)
                break;

            try
            {
                var remaining = Math.Min(maxPerFile, maxTotal - total);
                var text = await attachment.ReadAllTextAsync(remaining);
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                if (sb.Length > 0)
                    sb.AppendLine();
                sb.AppendLine($"【附件：{attachment.Name}】");
                sb.Append(text);
                total += text.Length;
            }
            catch (Exception ex)
            {
                ClientLogger.Warn(
                    "chat.attachment.read_failed",
                    ex.Message,
                    new JsonObject { ["fileName"] = attachment.Name },
                    category: "chat");
            }
        }

        return sb.Length == 0 ? null : sb.ToString();
    }

    private void OnWorkflowTabClick(object? sender, RoutedEventArgs e)
    {
        ShowWorkflowPanel();
    }

    private void OnChatTabClick(object? sender, RoutedEventArgs e)
    {
        ShowChatPanel();
    }

    private void ShowWorkflowPanel()
    {
        WorkflowPanel.IsVisible = true;
        ChatPanel.IsVisible = false;

        WorkflowTabButton.Classes.Remove("chat-secondary");
        WorkflowTabButton.Classes.Add("chat-primary");
        ChatTabButton.Classes.Remove("chat-primary");
        ChatTabButton.Classes.Add("chat-secondary");

        _workflowViewModel?.RefreshWorkflow();
    }

    private void ShowChatPanel()
    {
        WorkflowPanel.IsVisible = false;
        ChatPanel.IsVisible = true;

        ChatTabButton.Classes.Remove("chat-secondary");
        ChatTabButton.Classes.Add("chat-primary");
        WorkflowTabButton.Classes.Remove("chat-primary");
        WorkflowTabButton.Classes.Add("chat-secondary");

        _chatViewModel?.RefreshAutoFillState();
    }

    private void OnSendClick(object? sender, RoutedEventArgs e)
    {
        _ = SendMessageAsync();
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _ = SendMessageAsync();
            e.Handled = true;
        }
    }

    private async Task SendMessageAsync()
    {
        var message = InputBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(message))
            return;

        if (_chatViewModel != null)
        {
            var attachmentContext = await BuildAttachmentContextAsync();
            await _chatViewModel.SendMessageAsync(attachmentContext);

            // 发送后清空附件区
            if (_attachments.Count > 0)
            {
                _attachments.Clear();
                RenderAttachmentList();
            }
        }

        InputBox.Text = "";
    }

    public void StartWorkflow()
    {
        if (_workflowViewModel != null)
        {
            _workflowViewModel.StartWorkflow();
            ShowWorkflowPanel();
        }
    }

    private async void OnWorkflowCompleted()
    {
        await SaveProjectFileAsync();
        _chatViewModel?.RefreshAutoFillState();
        ShowChatPanel();
        OnMessage?.Invoke("工作流已完成，正在执行自动填充...");
        
        await ExecuteAutoFillAsync();
    }
    
    private async Task ExecuteAutoFillAsync()
    {
        if (_chatViewModel == null)
            return;

        try
        {
            _chatViewModel.AddSystemMessage("🔄 正在进行自动填充，请稍候...");
            await _chatViewModel.AutoFillAsync(skipCheck: true);
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"自动填充失败: {ex.Message}");
        }
    }

    

    private async void ShowAutoFillConfirmDialog()
    {
        if (_chatViewModel?.CanAutoFill != true)
        {
            OnMessage?.Invoke("工作流已完成，请查看Chat进行直接对话修改结果");
            return;
        }

        var dialog = new AutoFillConfirmDialog
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is Window mainWindow)
        {
            var result = await dialog.ShowDialog<bool>(mainWindow);
            if (result && _chatViewModel != null)
            {
                await _chatViewModel.AutoFillAsync();
            }
        }
    }

    public void RefreshWorkflow()
    {
        _workflowViewModel?.RefreshWorkflow();
    }

    public void RefreshChat()
    {
        _chatViewModel?.RefreshAutoFillState();
        _chatTableViewModel?.LoadData();
    }

    private void OnMessagesCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        // Add 操作仅增量渲染新消息，其他操作全量重建
        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.NewItems != null)
        {
            if (MessagesPanel == null)
                return;

            foreach (var item in e.NewItems)
            {
                if (item is ChatMessage message)
                {
                    var messageControl = CreateMessageControl(message);
                    if (messageControl != null)
                        MessagesPanel.Children.Add(messageControl);
                }
            }

            ScrollMessagesToEnd();
            return;
        }

        RenderMessages();
    }
    
    private void OnChatViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // 当 ChatViewModel 的属性变化时，更新 UI
        if (_chatViewModel == null)
            return;
        
        if (e.PropertyName == nameof(_chatViewModel.UserInput))
        {
            // 双向绑定处理 - 如果变化不是来自 InputBox，则更新 InputBox
            if (InputBox.Text != _chatViewModel.UserInput)
            {
                InputBox.Text = _chatViewModel.UserInput;
            }
        }
        else if (e.PropertyName == nameof(_chatViewModel.IsProcessing))
        {
            UpdateChatInputState();
        }
        else if (e.PropertyName == nameof(_chatViewModel.IsAutoFilling))
        {
            UpdateChatInputState();
        }
    }

    private void UpdateChatInputState()
    {
        if (_chatViewModel == null)
            return;

        var isBlockingSend = _chatViewModel.IsProcessing || _chatViewModel.IsAutoFilling;
        SendButton.IsEnabled = !isBlockingSend;
        InputBox.IsEnabled = !_chatViewModel.IsProcessing;
        InputBox.IsReadOnly = _chatViewModel.IsAutoFilling;
    }

    private void RenderMessages()
    {
        if (_chatViewModel == null || MessagesPanel == null)
            return;

        MessagesPanel.Children.Clear();

        foreach (var message in _chatViewModel.Messages)
        {
            var messageControl = CreateMessageControl(message);
            if (messageControl != null)
            {
                MessagesPanel.Children.Add(messageControl);
            }
        }

        ScrollMessagesToEnd();
    }

    private void ScrollMessagesToEnd()
    {
        if (MessagesScroll == null)
            return;

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            MessagesScroll.Offset = new Vector(MessagesScroll.Offset.X, double.MaxValue);
        });
    }

    private Control CreateMessageControl(ChatMessage message)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(0, 0, 0, 14)
        };
        row.DataContext = message;

        // 左侧圆形头像
        var avatar = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.Parse(message.Type switch
            {
                MessageType.User => "#3B82F6",
                MessageType.Assistant => "#22C55E",
                _ => "#94A3B8"
            })),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = message.TypeIcon,
                FontSize = 14,
                Foreground = Brushes.White,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            }
        };
        Grid.SetColumn(avatar, 0);
        row.Children.Add(avatar);

        var contentStack = new StackPanel { Spacing = 6 };
        Grid.SetColumn(contentStack, 1);

        // 标题行：角色名 + 时间戳
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var roleText = new TextBlock
        {
            Text = message.Type switch
            {
                MessageType.User => "用户",
                MessageType.Assistant => "AI",
                MessageType.System => "系统",
                _ => "消息"
            },
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse(message.Type switch
            {
                MessageType.User => "#2563EB",
                MessageType.Assistant => "#16A34A",
                MessageType.System => "#64748B",
                _ => "#111827"
            })),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        Grid.SetColumn(roleText, 0);
        header.Children.Add(roleText);

        var timeText = new TextBlock
        {
            Text = message.Timestamp.ToString("HH:mm:ss"),
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        Grid.SetColumn(timeText, 1);
        header.Children.Add(timeText);
        contentStack.Children.Add(header);

        // 白色气泡卡片：按角色区分气泡底色，用户消息蓝底、AI 消息绿底、系统消息白底
        var bubbleTone = message.Type switch
        {
            MessageType.User => ("#DBEAFE", "#BFDBFE"),
            MessageType.Assistant => ("#DCFCE7", "#BBF7D0"),
            _ => ("White", "#E2E8F0")
        };
        var bubble = new Border
        {
            Background = new SolidColorBrush(Color.Parse(bubbleTone.Item1)),
            BorderBrush = new SolidColorBrush(Color.Parse(bubbleTone.Item2)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10)
        };
        var bubbleStack = new StackPanel();
        // 气泡按消息内容自适应宽度，超长内容仍自动换行
        bubble.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;

        var contentText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#111827"))
        };
        contentText.Bind(TextBlock.TextProperty, new Binding("Content") { Mode = BindingMode.OneWay });
        bubbleStack.Children.Add(contentText);

        // 流式运行提示：生成期间显示进度动效与文案，流结束后隐藏
        var hint = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0)
        };
        hint.Bind(IsVisibleProperty, new Binding("IsGenerating") { Mode = BindingMode.OneWay });
        hint.Children.Add(new ProgressBar
        {
            IsIndeterminate = true,
            Width = 120,
            Height = 4,
            Foreground = new SolidColorBrush(Color.Parse("#3B82F6")),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        });
        hint.Children.Add(new TextBlock
        {
            Text = "AI 正在生成…",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        });
        bubbleStack.Children.Add(hint);

        bubble.Child = bubbleStack;
        contentStack.Children.Add(bubble);
        row.Children.Add(contentStack);

        return row;
    }
}
