using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace EconomicEvaluation.Client.ViewModels;

public partial class DocumentModel : ViewModelBase
{
    [ObservableProperty]
    private string _currentDocumentMarkdown = "";

    [ObservableProperty]
    private bool _isGenerating;

    [ObservableProperty]
    private bool _initialized;

    public Func<string, Task<string>>? ChatCompletionRequested { get; set; }
    public Func<string, Action<string>, Task>? StreamChatCompletionRequested { get; set; }

    public event Action<string>? MarkdownUpdated;
    public event Action<string, bool>? MessageAdded;

    public void Reset()
    {
        Initialized = false;
        CurrentDocumentMarkdown = "";
    }

    public async Task GenerateDocumentAsync(string prompt)
    {
        IsGenerating = true;
        MessageAdded?.Invoke("正在生成文档…", false);
        MarkdownUpdated?.Invoke("");

        try
        {
            if (StreamChatCompletionRequested is not null)
            {
                var sb = new System.Text.StringBuilder();
                await StreamChatCompletionRequested(prompt, delta =>
                {
                    sb.Append(delta);
                    CurrentDocumentMarkdown = sb.ToString().Trim();
                    MarkdownUpdated?.Invoke(CurrentDocumentMarkdown);
                }).ConfigureAwait(true);
            }
            else if (ChatCompletionRequested is not null)
            {
                string reply = await ChatCompletionRequested(prompt).ConfigureAwait(true);
                CurrentDocumentMarkdown = (reply ?? "").Trim();
                MarkdownUpdated?.Invoke(CurrentDocumentMarkdown);
            }

            if (!string.IsNullOrWhiteSpace(CurrentDocumentMarkdown) && !CurrentDocumentMarkdown.StartsWith("生成失败"))
                MessageAdded?.Invoke("文档已生成。可在右侧继续对话修改，模型将返回“更新后的完整 Markdown”。", false);
        }
        catch (Exception ex)
        {
            CurrentDocumentMarkdown = $"生成失败：{ex.GetType().Name} {ex.Message}";
            MarkdownUpdated?.Invoke(CurrentDocumentMarkdown);
        }
        finally
        {
            IsGenerating = false;
        }
    }

    public async Task UpdateDocumentAsync(string prompt)
    {
        IsGenerating = true;

        try
        {
            if (StreamChatCompletionRequested is not null)
            {
                var sb = new System.Text.StringBuilder();
                await StreamChatCompletionRequested(prompt, delta =>
                {
                    sb.Append(delta);
                    CurrentDocumentMarkdown = sb.ToString().Trim();
                    MarkdownUpdated?.Invoke(CurrentDocumentMarkdown);
                }).ConfigureAwait(true);
            }
            else if (ChatCompletionRequested is not null)
            {
                string reply = await ChatCompletionRequested(prompt).ConfigureAwait(true);
                CurrentDocumentMarkdown = (reply ?? "").Trim();
                MarkdownUpdated?.Invoke(CurrentDocumentMarkdown);
            }
        }
        catch (Exception ex)
        {
            CurrentDocumentMarkdown = $"修改失败：{ex.GetType().Name} {ex.Message}";
            MarkdownUpdated?.Invoke(CurrentDocumentMarkdown);
        }
        finally
        {
            IsGenerating = false;
        }
    }
}