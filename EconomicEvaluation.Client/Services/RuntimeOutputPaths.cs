using System;
using System.IO;
using System.Linq;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.Services;

internal static class RuntimeOutputPaths
{
    private static readonly Lazy<string> _root = new(ChooseRootDirectory);

    public static string RootDirectory => _root.Value;

    public static string GetAutoFillLogsDirectory(ProjectDocument? projectDocument)
        => CombineAndEnsure("Logs", "AutoFill", GetProjectKey(projectDocument));

    public static string GetPromptsTempDirectory(ProjectDocument? projectDocument)
        => CombineAndEnsure("temp", "prompts", GetProjectKey(projectDocument));

    public static string GetClientLogsDirectory(string? projectKey = null)
        => string.IsNullOrWhiteSpace(projectKey)
            ? CombineAndEnsure("Logs", "Client")
            : CombineAndEnsure("Logs", "Client", SanitizeFileName(projectKey));

    public static string GetClientLogsDirectory(ProjectDocument? projectDocument)
        => CombineAndEnsure("Logs", "Client", GetProjectKey(projectDocument));

    private static string ChooseRootDirectory()
    {
        if (!OperatingSystem.IsBrowser())
        {
            var localAppData = (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                var root = Path.Combine(localAppData, "EconomicEvaluation");
                if (TryEnsureDirectory(Path.Combine(root, "Logs")))
                    return root;
            }
        }

        var baseDir = (AppContext.BaseDirectory ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(baseDir) && TryEnsureDirectory(Path.Combine(baseDir, "Logs")))
            return baseDir;

        var current = (Environment.CurrentDirectory ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(current) && TryEnsureDirectory(Path.Combine(current, "Logs")))
            return current;

        var tempRoot = Path.Combine(Path.GetTempPath(), "EconomicEvaluation");
        Directory.CreateDirectory(tempRoot);
        return tempRoot;
    }

    private static bool TryEnsureDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string CombineAndEnsure(params string[] subPaths)
    {
        var full = subPaths.Aggregate(RootDirectory, Path.Combine);
        Directory.CreateDirectory(full);
        return full;
    }

    internal static string GetProjectKey(ProjectDocument? projectDocument)
    {
        var fromName = (projectDocument?.Root["项目信息"]?["项目名称"]?.ToString() ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(fromName))
            return SanitizeFileName(fromName);

        var source = (projectDocument?.SourceFileName ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(source))
        {
            var name = Path.GetFileNameWithoutExtension(source);
            if (!string.IsNullOrWhiteSpace(name))
                return SanitizeFileName(name);
        }

        return "project";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        var s = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(s) ? "project" : s;
    }
}

