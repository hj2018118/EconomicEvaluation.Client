using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using EconomicEvaluation.Client.ViewModels;
using EconomicEvaluation.Client.Views;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

namespace EconomicEvaluation.Client;

public partial class DocumentView : UserControl
{
    private object? _project;
    private DocumentViewModel _viewModel;

    private TextBlock? _tableTitleText;
    private ContentControl? _tableContent;
    private ScrollViewer? _messagesScroll;
    private StackPanel? _messagesPanel;
    private Button? _sendButton;
    private TextBox? _inputBox;
    private Button? _attachButton;
    private Border? _attachmentContainer;
    private Button? _attachmentToggleButton;
    private Button? _clearAttachmentButton;
    private StackPanel? _attachmentListPanel;
    private MarkdownEditor? _rawContentEditor;
    private MarkdownRenderer? _renderedContentControl;

    public Func<string, Task<string>>? ChatCompletionRequested
    {
        get => _viewModel.ChatCompletionRequested;
        set => _viewModel.ChatCompletionRequested = value;
    }

    public Func<string, Action<string>, Task>? StreamChatCompletionRequested
    {
        get => _viewModel.StreamChatCompletionRequested;
        set => _viewModel.StreamChatCompletionRequested = value;
    }

    public DocumentView()
    {
        AvaloniaXamlLoader.Load(this);
        _viewModel = DataContext as DocumentViewModel ?? new DocumentViewModel();

        _viewModel.SelectExampleSchemaFileRequested += OnSelectExampleSchemaFileRequested;
        
        InitializeControls();
        SetupEventHandlers();

        _viewModel.Messages.CollectionChanged += OnMessagesCollectionChanged;
    }

    private void InitializeControls()
    {
        _tableTitleText = this.FindControl<TextBlock>("TableTitleText");
        _tableContent = this.FindControl<ContentControl>("TableContent");
        _messagesScroll = this.FindControl<ScrollViewer>("MessagesScroll");
        _messagesPanel = this.FindControl<StackPanel>("MessagesPanel");
        _sendButton = this.FindControl<Button>("SendButton");
        _inputBox = this.FindControl<TextBox>("InputBox");
        _attachButton = this.FindControl<Button>("AttachButton");
        _attachmentContainer = this.FindControl<Border>("AttachmentContainer");
        _attachmentToggleButton = this.FindControl<Button>("AttachmentToggleButton");
        _clearAttachmentButton = this.FindControl<Button>("ClearAttachmentButton");
        _attachmentListPanel = this.FindControl<StackPanel>("AttachmentListPanel");
        _rawContentEditor = this.FindControl<MarkdownEditor>("RawContentEditor");
        _renderedContentControl = this.FindControl<MarkdownRenderer>("RenderedContentControl");
    }

    private void SetupEventHandlers()
    {
        if (_sendButton != null)
            _sendButton.Click += OnSendClick;
        
        if (_inputBox != null)
            _inputBox.KeyDown += OnInputKeyDown;
        
        if (_attachButton != null)
            _attachButton.Click += OnAttachClick;
            
        if (_attachmentToggleButton != null)
            _attachmentToggleButton.Click += OnAttachmentToggleClick;
            
        if (_clearAttachmentButton != null)
            _clearAttachmentButton.Click += OnClearAttachmentClick;
    }

    public void SetProject(object? project)
    {
        _project = project;
        _viewModel.SetProject(project);
    }

    private void OnSendClick(object? sender, RoutedEventArgs e)
    {
        _ = SendMessageFromUiAsync().ConfigureAwait(true);
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _ = SendMessageFromUiAsync().ConfigureAwait(true);
            e.Handled = true;
        }
    }

    private void OnAttachClick(object? sender, RoutedEventArgs e)
    {
        if (_attachButton?.ContextMenu != null)
            _attachButton.ContextMenu.Open(_attachButton);
    }

    private void OnAttachmentToggleClick(object? sender, RoutedEventArgs e)
    {
        if (_attachmentToggleButton != null && _attachmentListPanel != null)
        {
            var isExpanded = _attachmentListPanel.IsVisible;
            _attachmentListPanel.IsVisible = !isExpanded;
            _attachmentToggleButton.Content = isExpanded ? "展开" : "收起";
        }
    }

    private void OnClearAttachmentClick(object? sender, RoutedEventArgs e)
    {
        if (_attachmentListPanel != null)
        {
            _attachmentListPanel.Children.Clear();
            _attachmentContainer!.IsVisible = false;
        }
    }

    private async Task SendMessageFromUiAsync()
    {
        if (_viewModel.SendMessageCommand.CanExecute(null))
            await _viewModel.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private void OnMessagesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() => _messagesScroll?.ScrollToEnd());
    }

    private async void OnSelectExampleSchemaFileRequested()
    {
        if (OperatingSystem.IsBrowser())
        {
            var picked = await TryPickTextFileFromBrowserAsync("application/json,.json").ConfigureAwait(true);
            if (picked is not null)
                _viewModel.LoadExampleSchemaFromJson(picked.Value.Content, picked.Value.Name);
            return;
        }

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is null || !topLevel.StorageProvider.CanOpen)
        {
            _viewModel.Messages.Add(new DocumentChatMessage("当前平台不支持文件选择。", false, DateTime.Now));
            return;
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "选择项目结构示例文件",
            AllowMultiple = false,
            FileTypeFilter = new Avalonia.Platform.Storage.FilePickerFileType[]
            {
                new Avalonia.Platform.Storage.FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } },
                Avalonia.Platform.Storage.FilePickerFileTypes.All
            }
        });

        var file = System.Linq.Enumerable.FirstOrDefault(files);
        if (file is null)
            return;

        string json;
        await using (var stream = await file.OpenReadAsync().ConfigureAwait(true))
        using (var reader = new System.IO.StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            json = await reader.ReadToEndAsync().ConfigureAwait(true);

        _viewModel.LoadExampleSchemaFromJson(json, file.Name);
    }

    private readonly record struct PickedTextFile(string Name, string Content);

    private async Task<PickedTextFile?> TryPickTextFileFromBrowserAsync(string accept)
    {
        try
        {
            if (!BrowserShowPickOverlay(accept, "选择文件"))
                return null;

            var waitedMs = 0;
            while (BrowserPeekPickedTextFileResult() is null)
            {
                await Task.Delay(50).ConfigureAwait(true);
                waitedMs += 50;
                if (waitedMs >= 30_000)
                {
                    BrowserHidePickOverlay();
                    var lastErrorTimeout = BrowserGetLastError();
                    _viewModel.Messages.Add(new DocumentChatMessage($"无法打开文件选择器，可能被浏览器拦截。{(string.IsNullOrWhiteSpace(lastErrorTimeout) ? "" : $"原因：{lastErrorTimeout}")}", false, DateTime.Now));
                    return null;
                }
            }

            var json = BrowserTakePickedTextFileResult();
            if (json == "" || string.IsNullOrWhiteSpace(json))
                return null;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("name", out var nameEl) || !root.TryGetProperty("content", out var contentEl))
                return null;

            var name = nameEl.GetString() ?? "";
            var content = contentEl.GetString() ?? "";
            if (string.IsNullOrWhiteSpace(name))
                return null;

            return new PickedTextFile(name, content);
        }
        catch
        {
            return null;
        }
    }

#if BROWSER
    [JSImport("globalThis.EconomicEvaluationFilePicker_showOverlay")]
    private static partial bool BrowserShowPickOverlay(string accept, string buttonText);

    [JSImport("globalThis.EconomicEvaluationFilePicker_hideOverlay")]
    private static partial void BrowserHidePickOverlay();

    [JSImport("globalThis.EconomicEvaluationFilePicker_peekResult")]
    private static partial string? BrowserPeekPickedTextFileResult();

    [JSImport("globalThis.EconomicEvaluationFilePicker_takeResult")]
    private static partial string? BrowserTakePickedTextFileResult();

    [JSImport("globalThis.EconomicEvaluationCredentials_getLastError")]
    private static partial string? BrowserGetLastError();
#else
    private static bool BrowserShowPickOverlay(string accept, string buttonText) => false;
    private static void BrowserHidePickOverlay()
    {
    }
    private static string? BrowserPeekPickedTextFileResult() => null;
    private static string? BrowserTakePickedTextFileResult() => null;
    private static string? BrowserGetLastError() => null;
#endif
}

