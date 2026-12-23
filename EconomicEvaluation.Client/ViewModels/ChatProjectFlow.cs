using Avalonia.Platform.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.ViewModels;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.Models;

public sealed class ChatAttachment
{
    private readonly byte[]? _bytes;
    private readonly Func<CancellationToken, Task<Stream>>? _openRead;

    public string Name { get; }

    private ChatAttachment(string name, byte[] bytes)
    {
        Name = name;
        _bytes = bytes;
    }

    private ChatAttachment(string name, Func<CancellationToken, Task<Stream>> openRead)
    {
        Name = name;
        _openRead = openRead;
    }

    public static ChatAttachment FromStorageFile(IStorageFile file)
    {
        if (file is null)
            throw new ArgumentNullException(nameof(file));
        return new ChatAttachment(file.Name, _ => file.OpenReadAsync());
    }

    public static ChatAttachment FromText(string fileName, string content, Encoding? encoding = null)
    {
        var enc = encoding ?? Encoding.UTF8;
        var bytes = enc.GetBytes(content ?? "");
        return new ChatAttachment(fileName, bytes);
    }

    public Task<Stream> OpenReadAsync(CancellationToken ct = default)
    {
        if (_bytes is not null)
            return Task.FromResult<Stream>(new MemoryStream(_bytes, writable: false));
        if (_openRead is not null)
            return _openRead(ct);
        return Task.FromResult<Stream>(new MemoryStream(Array.Empty<byte>(), writable: false));
    }

    public async Task<string> ReadAllTextAsync(int maxChars = 200_000, CancellationToken ct = default)
    {
        await using var stream = await OpenReadAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: false);
        var sb = new StringBuilder();
        var buffer = new char[4096];
        while (sb.Length < maxChars)
        {
            var toRead = Math.Min(buffer.Length, maxChars - sb.Length);
            var read = await reader.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read <= 0)
                break;
            sb.Append(buffer, 0, read);
        }
        return sb.ToString();
    }
}

public sealed class ProjectFileCreatedEventArgs : EventArgs
{
    public string ProjectName { get; }
    public ChatAttachment Attachment { get; }
    public string? SavedPath { get; }

    public ProjectFileCreatedEventArgs(string projectName, ChatAttachment attachment, string? savedPath)
    {
        ProjectName = projectName;
        Attachment = attachment;
        SavedPath = savedPath;
    }
}

public static class ChatProjectFlow
{
    private static readonly Regex CreateProjectRegex = new(@"(创建|新建|生成).{0,6}项目", RegexOptions.Compiled);

    public static event EventHandler<ProjectFileCreatedEventArgs>? ProjectFileCreated;

    public static ChatAttachment? CurrentProjectAttachment { get; private set; }
    public static Dictionary<string, object>? CurrentProjectInfo { get; private set; }
    public static ProjectDocument? CurrentProjectDocument { get; private set; }
    public static string? CurrentProjectSavedPath { get; private set; }

    public static void UpdateCurrentProjectJson(string projectJson, string? fileName = null)
    {
        var name = (fileName ?? CurrentProjectAttachment?.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = "project.json";
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            name += ".json";

        var json = projectJson ?? "";
        CurrentProjectAttachment = ChatAttachment.FromText(name, json);
        CurrentProjectDocument = ProjectDocument.Parse(json);
    }

    public static bool IsCreateProjectIntent(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0)
            return false;
        if (t.Contains("创建项目", StringComparison.OrdinalIgnoreCase) || t.Contains("新建项目", StringComparison.OrdinalIgnoreCase))
            return true;
        return CreateProjectRegex.IsMatch(t);
    }

    public static void NotifyProjectCreated(string projectName, string projectJson, string? savedPath = null)
    {
        var name = (projectName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = "project";
        var fileName = name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name : (name + ".json");

        var attachment = ChatAttachment.FromText(fileName, projectJson ?? "");
        CurrentProjectAttachment = attachment;
        
        // 初始化项目文档
        CurrentProjectDocument = ProjectDocument.Parse(projectJson ?? "");
        CurrentProjectSavedPath = savedPath;
        
        ProjectFileCreated?.Invoke(null, new ProjectFileCreatedEventArgs(name, attachment, savedPath));
    }

    public static void SetProjectInfo(Dictionary<string, object> projectInfo)
    {
        CurrentProjectInfo = projectInfo;
    }

    public static bool ValidateUserPermission()
    {
        // 验证用户权限
        return !string.IsNullOrEmpty(UserSession.Token);
    }
}
