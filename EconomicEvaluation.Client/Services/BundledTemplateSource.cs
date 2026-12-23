using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace EconomicEvaluation.Client.Services;

/// <summary>
/// 社区版内置模板源（本地文件）。
/// </summary>
/// <remarks>
/// 社区版仅使用随客户端打包的内置计算模板（冻结快照），不接入 Agent 服务、
/// 不接收 Agent 后续模板更新。本类从客户端输出目录下的 <c>Templates/ServerTemplate</c>
/// 读取系统模板（TemplateList.json 及其引用的公式/文档/工作流/提示词文件）。
/// 内置模板对社区版为只读。
/// </remarks>
public static class BundledTemplateSource
{
    /// <summary>
    /// 内置模板目录名（相对应用基目录）。
    /// </summary>
    private const string BundledTemplateDirName = "Templates";
    private const string ServerTemplateSubDir = "ServerTemplate";

    /// <summary>
    /// 解析内置模板目录的物理路径。优先应用基目录，回退当前工作目录。
    /// 浏览器（WASM）环境不支持本地文件系统，返回 null（回退服务端模板源）。
    /// </summary>
    /// <returns>目录绝对路径；不存在或不支持时返回 null。</returns>
    public static string? ResolveTemplateDirectory()
    {
        // 浏览器（WASM）环境无本地文件系统，内置模板源不可用
        if (OperatingSystem.IsBrowser())
            return null;

        string[] candidates;
        try
        {
            candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, BundledTemplateDirName, ServerTemplateSubDir),
                Path.Combine(Environment.CurrentDirectory, BundledTemplateDirName, ServerTemplateSubDir),
            };
        }
        catch
        {
            return null;
        }

        foreach (var dir in candidates)
        {
            try
            {
                if (Directory.Exists(dir))
                    return dir;
            }
            catch
            {
                // 平台不支持文件系统操作时视为不可用
                return null;
            }
        }
        return null;
    }

    /// <summary>
    /// 内置模板源是否可用（目录存在且包含 TemplateList.json）。
    /// </summary>
    public static bool IsAvailable
    {
        get
        {
            var dir = ResolveTemplateDirectory();
            return dir != null && File.Exists(Path.Combine(dir, "TemplateList.json"));
        }
    }

    /// <summary>
    /// 从内置 TemplateList.json 解析项目类型与模板列表（与服务端 /templates/template-lists 响应结构一致）。
    /// </summary>
    /// <returns>(projectTypes, templatesByProjectType)；模板字符串格式为 "名称|说明|评价类型"。</returns>
    public static (List<string> ProjectTypes, Dictionary<string, List<string>> TemplatesByProjectType) LoadTemplateLists()
    {
        var projectTypes = new List<string>();
        var templatesByProjectType = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        var dir = ResolveTemplateDirectory();
        if (dir == null)
            return (projectTypes, templatesByProjectType);

        var listPath = Path.Combine(dir, "TemplateList.json");
        if (!File.Exists(listPath))
            return (projectTypes, templatesByProjectType);

        var root = JsonNode.Parse(File.ReadAllText(listPath))?.AsObject();
        if (root == null)
            return (projectTypes, templatesByProjectType);

        if (root["项目模板"] is not JsonObject projectTemplates)
            return (projectTypes, templatesByProjectType);

        foreach (var typeKv in projectTemplates)
        {
            var projectType = typeKv.Key;
            if (string.IsNullOrWhiteSpace(projectType))
                continue;
            if (typeKv.Value is not JsonObject templatesObj)
                continue;

            var list = new List<string>();
            foreach (var t in templatesObj)
            {
                var templateName = t.Key;
                if (string.IsNullOrWhiteSpace(templateName))
                    continue;

                var desc = templatesObj[templateName]?["模板说明"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(desc))
                    continue;

                var evalType = templatesObj[templateName]?["评价类型"]?.ToString();
                // 与服务端一致：存在评价类型时作为第三段追加
                list.Add(string.IsNullOrWhiteSpace(evalType)
                    ? $"{templateName}|{desc}"
                    : $"{templateName}|{desc}|{evalType}");
            }

            if (list.Count > 0)
            {
                projectTypes.Add(projectType);
                templatesByProjectType[projectType] = list;
            }
        }

        return (projectTypes, templatesByProjectType);
    }

    /// <summary>
    /// 从内置模板加载指定项目类型/模板名称的模板详情（与服务端 /templates/template-details 响应结构一致）。
    /// </summary>
    /// <returns>包含 formulaTemplate/documentTemplate/chatWorkflow/defaultPrompt 的 JsonObject；未找到返回 null。</returns>
    public static JsonObject? LoadTemplateDetails(string projectType, string templateName)
    {
        var dir = ResolveTemplateDirectory();
        if (dir == null)
            return null;

        var listPath = Path.Combine(dir, "TemplateList.json");
        if (!File.Exists(listPath))
            return null;

        var root = JsonNode.Parse(File.ReadAllText(listPath))?.AsObject();
        var entry = root?["项目模板"]?[projectType]?[templateName] as JsonObject;
        if (entry == null)
            return null;

        string? ReadText(string? key)
        {
            var rel = entry[key]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(rel))
                return null;
            // 去除 "./" 前缀并拼接目录
            var fileName = rel.StartsWith("./", StringComparison.Ordinal) ? rel[2..] : rel;
            var path = Path.Combine(dir, fileName.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        static JsonNode? ParseJson(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            try { return JsonNode.Parse(text); }
            catch { return null; }
        }

        var formulaJson = ReadText("计算公式模板");
        var documentText = ReadText("文档模板");
        var chatWorkflowJson = ReadText("chat提示工作流");
        var defaultPromptJson = ReadText("default_prompt");

        return new JsonObject
        {
            ["formulaTemplate"] = ParseJson(formulaJson),
            ["documentTemplate"] = documentText,
            ["chatWorkflow"] = ParseJson(chatWorkflowJson),
            ["defaultPrompt"] = ParseJson(defaultPromptJson),
        };
    }

    /// <summary>
    /// 从内置模板加载新项目信息模板（与服务端 /templates/new-project-info-template 响应一致）。
    /// </summary>
    public static JsonObject? LoadNewProjectInfoTemplate()
    {
        var dir = ResolveTemplateDirectory();
        if (dir == null)
            return null;

        // 优先读取 TemplateList.json 中记录的"新建项目信息模版"路径，回退默认文件名
        var fileName = "NewProjetcInfoTemplate.json";
        var listPath = Path.Combine(dir, "TemplateList.json");
        if (File.Exists(listPath))
        {
            var root = JsonNode.Parse(File.ReadAllText(listPath))?.AsObject();
            var rel = root?["新建项目信息模版"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(rel))
                fileName = rel.StartsWith("./", StringComparison.Ordinal) ? rel[2..] : rel;
        }

        var path = Path.Combine(dir, fileName.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
            return null;

        return JsonNode.Parse(File.ReadAllText(path))?.AsObject();
    }
}