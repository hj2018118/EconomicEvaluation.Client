using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace EconomicEvaluation.Client.Models;

public sealed partial class ProjectDocument
{
    private const string InfoKey = "项目信息";
    private const string FillContainerKey = "填充数据";
    private const string FillSchemaVersionKey = "schemaVersion";
    private const string FillStepsKey = "steps";
    private const string FillResultKey = "result";
    private const string ManualEditStepKey = "手工编辑";

    private JsonObject? _projectResultSnapshotForRecalculate;

    private ProjectDocument(JsonObject root)
    {
        Root = root;
    }

    public static ProjectDocument Parse(string json, string? sourceFileName = null)
    {
        var node = JsonNode.Parse(
            json,
            nodeOptions: null,
            documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        if (node is not JsonObject obj)
            throw new InvalidOperationException("项目 JSON 根节点无效");
        var doc = new ProjectDocument(obj) { SourceFileName = sourceFileName };
        doc.EnsureCustomItemsAreRemovable();
        return doc;
    }

    public string ToJsonString(bool indented = true)
    {
        return Root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = indented,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    public JsonObject RequireObject(string name)
    {
        if (Root[name] is JsonObject obj)
            return obj;
        throw new InvalidOperationException($"缺少或无效的节点：{name}");
    }

    public JsonObject? TryGetObject(string name)
    {
        return Root[name] as JsonObject;
    }

    public IReadOnlyList<string> GetItemPromptLines(string section, string itemName)
    {
        var secName = (section ?? "").Trim();
        var itName = (itemName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(secName) || string.IsNullOrWhiteSpace(itName))
            return Array.Empty<string>();
        if (TryGetObject(secName) is not JsonObject sec)
            return Array.Empty<string>();
        if (sec[itName] is not JsonObject item)
            return Array.Empty<string>();
        if (item["prompt"] is not JsonArray arr)
            return Array.Empty<string>();

        var list = new List<string>();
        foreach (var n in arr)
        {
            var s = (n?.ToString() ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(s))
                list.Add(s);
        }
        return list;
    }

    private static string EmptyIfPlaceholder(string? raw)
    {
        var t = (raw ?? "").Trim();
        return t == "<>" ? "" : t;
    }

    private static string SafeGetValueFromNode(JsonNode? node)
    {
        if (node is null)
            return "";
        
        if (node is JsonObject jsonObj)
        {
            if (jsonObj.ContainsKey("值"))
                return EmptyIfPlaceholder(jsonObj["值"]?.ToString());
            
            if (jsonObj.Count == 1)
            {
                var first = jsonObj.First();
                return EmptyIfPlaceholder(first.Value?.ToString());
            }
            
            return "";
        }
        
        return EmptyIfPlaceholder(node.ToString());
    }

    private JsonObject? TryGetInfoObject()
    {
        return Root[InfoKey] as JsonObject;
    }

    private JsonObject EnsureInfoObject()
    {
        if (Root[InfoKey] is JsonObject info)
            return info;
        info = new JsonObject();
        Root[InfoKey] = info;
        return info;
    }

    public bool HasFillContainer()
    {
        return TryGetInfoObject()?[FillContainerKey] is JsonObject;
    }

    private JsonObject? TryGetFillContainer()
    {
        return TryGetInfoObject()?[FillContainerKey] as JsonObject;
    }

    private JsonObject EnsureFillContainer()
    {
        var info = EnsureInfoObject();
        if (info[FillContainerKey] is JsonObject fill)
            return fill;
        fill = new JsonObject
        {
            [FillSchemaVersionKey] = 1,
            [FillStepsKey] = new JsonObject(),
            [FillResultKey] = new JsonObject()
        };
        info[FillContainerKey] = fill;
        return fill;
    }

    private JsonObject EnsureManualEditContainer()
    {
        if (Root[ManualEditStepKey] is JsonObject manual)
        {
            if (manual["values"] is not JsonObject)
                manual["values"] = new JsonObject();
            manual["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return manual;
        }

        manual = new JsonObject
        {
            ["title"] = "手工编辑",
            ["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["values"] = new JsonObject()
        };
        Root[ManualEditStepKey] = manual;
        return manual;
    }

    private static string MakeWorkflowStepKey(int stepIndex)
    {
        return "step_" + (stepIndex + 1).ToString(CultureInfo.InvariantCulture);
    }

    private JsonObject EnsureFillSteps(JsonObject fill)
    {
        if (fill[FillStepsKey] is JsonObject steps)
            return steps;
        steps = new JsonObject();
        fill[FillStepsKey] = steps;
        return steps;
    }

    private JsonObject EnsureFillResult(JsonObject fill)
    {
        if (fill[FillResultKey] is JsonObject result)
            return result;
        result = new JsonObject();
        fill[FillResultKey] = result;
        return result;
    }

    private static bool TryParseWorkflowStepKey(string key, out int index)
    {
        index = -1;
        var k = (key ?? "").Trim();
        if (!k.StartsWith("step_", StringComparison.Ordinal))
            return false;
        var raw = k["step_".Length..];
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            return false;
        if (n <= 0)
            return false;
        index = n - 1;
        return true;
    }

    private IEnumerable<string> EnumerateStepKeysInApplyOrder()
    {
        var fill = TryGetFillContainer();
        if (fill is null)
            yield break;
        if (fill[FillStepsKey] is not JsonObject steps)
            yield break;

        var all = steps.Select(kvp => (kvp.Key ?? "").Trim()).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        var workflow = new List<(int index, string key)>();
        var other = new List<string>();
        foreach (var k in all)
        {
            if (TryParseWorkflowStepKey(k, out var idx))
            {
                workflow.Add((idx, k));
                continue;
            }
        }

        foreach (var k in workflow.OrderBy(x => x.index).Select(x => x.key))
            yield return k;
        foreach (var k in other.OrderBy(x => x, StringComparer.Ordinal))
            yield return k;
    }

    private JsonObject EnsureStepContainer(JsonObject steps, string stepKey, string title)
    {
        if (steps[stepKey] is JsonObject step)
        {
            if (step["values"] is not JsonObject)
                step["values"] = new JsonObject();
            if (string.IsNullOrWhiteSpace(step["title"]?.ToString()) && !string.IsNullOrWhiteSpace(title))
                step["title"] = title;
            step["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return step;
        }

        step = new JsonObject
        {
            ["title"] = title ?? "",
            ["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["values"] = new JsonObject()
        };
        steps[stepKey] = step;
        return step;
    }

    public void SetWorkflowStepProjectInfoValue(int stepIndex, string title, string key, string value)
    {
        var k = (key ?? "").Trim();
        if (string.IsNullOrWhiteSpace(k))
            return;

        var fill = EnsureFillContainer();
        var steps = EnsureFillSteps(fill);
        var stepKey = MakeWorkflowStepKey(stepIndex);
        var step = EnsureStepContainer(steps, stepKey, title);

        var values = step["values"] as JsonObject ?? new JsonObject();
        step["values"] = values;
        if (values[InfoKey] is not JsonObject info)
        {
            info = new JsonObject();
            values[InfoKey] = info;
        }
        info[k] = value ?? "";
    }

    public void SetWorkflowStepByYearParamValue(int stepIndex, string title, string section, string item, string year, string param, string value)
    {
        var sec = (section ?? "").Trim();
        var it = (item ?? "").Trim();
        var y = (year ?? "").Trim();
        var p = (param ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return;

        var fill = EnsureFillContainer();
        var steps = EnsureFillSteps(fill);
        var stepKey = MakeWorkflowStepKey(stepIndex);
        var step = EnsureStepContainer(steps, stepKey, title);

        var values = step["values"] as JsonObject ?? new JsonObject();
        step["values"] = values;
        if (values[sec] is not JsonObject secObj)
        {
            secObj = new JsonObject();
            values[sec] = secObj;
        }
        if (secObj[it] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            secObj[it] = itemObj;
        }
        if (itemObj["参数"] is not JsonObject byYear)
        {
            byYear = new JsonObject();
            itemObj["参数"] = byYear;
        }
        if (byYear[y] is not JsonObject yearObj)
        {
            yearObj = new JsonObject();
            byYear[y] = yearObj;
        }
        yearObj[p] = value ?? "";
    }

    public void SetManualProjectInfoValue(string key, string value)
    {
        var k = (key ?? "").Trim();
        if (string.IsNullOrWhiteSpace(k))
            return;

        var manual = EnsureManualEditContainer();

        var values = manual["values"] as JsonObject ?? new JsonObject();
        manual["values"] = values;
        if (values[InfoKey] is not JsonObject info)
        {
            info = new JsonObject();
            values[InfoKey] = info;
        }
        info[k] = value ?? "";
    }

    public void SetManualByYearParamValue(string section, string item, string year, string param, string value)
    {
        var sec = (section ?? "").Trim();
        var it = (item ?? "").Trim();
        var y = ResolveExistingYearKey(sec, it, year);
        var p = (param ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return;

        var manual = EnsureManualEditContainer();

        var values = manual["values"] as JsonObject ?? new JsonObject();
        manual["values"] = values;
        if (values[sec] is not JsonObject secObj)
        {
            secObj = new JsonObject();
            values[sec] = secObj;
        }
        if (secObj[it] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            secObj[it] = itemObj;
        }
        if (itemObj["参数"] is not JsonObject byYear)
        {
            byYear = new JsonObject();
            itemObj["参数"] = byYear;
        }
        if (byYear[y] is not JsonObject yearObj)
        {
            yearObj = new JsonObject();
            byYear[y] = yearObj;
        }
        yearObj[p] = value ?? "";
    }

    private string ResolveExistingYearKey(string section, string item, string year)
    {
        var y = (year ?? "").Trim();
        if (string.IsNullOrWhiteSpace(section) || string.IsNullOrWhiteSpace(item) || string.IsNullOrWhiteSpace(y))
            return y;

        foreach (var yy in YearKeyVariants(y))
        {
            if (Root[section]?[item]?["参数"]?[yy] is not null)
                return yy;
            if (Root[ProjectResultKey]?[section]?[item]?["参数"]?[yy] is not null)
                return yy;
        }

        return y;
    }

    public bool TryGetEffectiveProjectInfoValue(string key, out string value)
    {
        value = "";
        var k = (key ?? "").Trim();
        if (string.IsNullOrWhiteSpace(k))
            return false;

        var found = false;
        string? last = null;
        var fill = TryGetFillContainer();
        if (fill?[FillStepsKey] is JsonObject steps)
        {
            foreach (var stepKey in EnumerateStepKeysInApplyOrder())
            {
                if (steps[stepKey] is not JsonObject step)
                    continue;
                if (step["values"] is not JsonObject values)
                    continue;
                if (values[InfoKey] is not JsonObject info)
                    continue;
                if (!info.ContainsKey(k))
                    continue;
                var stepVal = (info[k]?.ToString() ?? "").Trim();
                // 空值不屏蔽更高层级（手工编辑/基础项目信息）的值
                if (stepVal.Length == 0)
                    continue;
                last = stepVal;
                found = true;
            }
        }

        if (Root[ManualEditStepKey] is JsonObject manual)
        {
            if (manual["values"] is JsonObject values)
            {
                if (values[InfoKey] is JsonObject info)
                {
                    if (info.ContainsKey(k))
                    {
                        last = (info[k]?.ToString() ?? "").Trim();
                        found = true;
                    }
                }
            }
        }

        if (found)
        {
            value = (last ?? "").Trim();
            return true;
        }

        var baseInfo = TryGetInfoObject();
        if (baseInfo is null || !baseInfo.ContainsKey(k))
            return false;
        value = (baseInfo[k]?.ToString() ?? "").Trim();
        return true;
    }

    public bool TryGetEffectiveByYearParamValue(string section, string item, string year, string param, out string value)
    {
        value = "";
        var sec = (section ?? "").Trim();
        var it = (item ?? "").Trim();
        var y = (year ?? "").Trim();
        var p = (param ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return false;

        var found = false;
        string? last = null;
        var fill = TryGetFillContainer();
        if (fill?[FillStepsKey] is JsonObject steps)
        {
            foreach (var stepKey in EnumerateStepKeysInApplyOrder())
            {
                if (steps[stepKey] is not JsonObject step)
                    continue;
                if (step["values"] is not JsonObject values)
                    continue;
                if (values[sec] is not JsonObject secObj)
                    continue;
                if (secObj[it] is not JsonObject itemObj)
                    continue;
                if (itemObj["参数"] is not JsonObject byYear)
                    continue;
                foreach (var yy in YearKeyVariants(y))
                {
                    if (byYear[yy] is not JsonObject yearObj)
                        continue;
                    if (!yearObj.ContainsKey(p))
                        continue;
                    var stepVal = (yearObj[p]?.ToString() ?? "").Trim();
                    // 空值不屏蔽更高层级（手工编辑/基础数据）的值，与项目信息取值语义保持一致；
                    // 工作流表单保存时会把未填写年份以空串写入步骤数据，若不过滤会误清已有数值
                    if (stepVal.Length == 0)
                        continue;
                    last = stepVal;
                    found = true;
                }
            }
        }

        if (Root[ManualEditStepKey] is JsonObject manual)
        {
            if (manual["values"] is JsonObject values)
            {
                if (values[sec] is JsonObject secObj)
                {
                    if (secObj[it] is JsonObject itemObj)
                    {
                        if (itemObj["参数"] is JsonObject byYear)
                        {
                            foreach (var yy in YearKeyVariants(y))
                            {
                                if (byYear[yy] is not JsonObject yearObj)
                                    continue;
                                if (yearObj.ContainsKey(p))
                                {
                                    last = yearObj[p]?.ToString();
                                    found = true;
                                }
                            }
                        }
                    }
                }
            }
        }

        if (found)
        {
            value = NormalizeEscapedText((last ?? "").Trim());
            return true;
        }

        foreach (var yy in YearKeyVariants(y))
        {
            var node = Root[sec]?[it]?["参数"]?[yy]?[p];
            if (node is not null)
            {
                var t = NormalizeEscapedText((node.ToString() ?? "").Trim());
                if (!string.IsNullOrWhiteSpace(t) && t != "<>")
                {
                    value = t;
                    return true;
                }
            }
        }

        foreach (var yy in YearKeyVariants(y))
        {
            JsonNode? resultRoot = _projectResultSnapshotForRecalculate ?? Root[ProjectResultKey];
            var node = resultRoot?[sec]?[it]?["参数"]?[yy]?[p];
            if (node is not null)
            {
                value = NormalizeEscapedText((node.ToString() ?? "").Trim());
                return true;
            }
        }

        return false;
    }

    private static string NormalizeEscapedText(string s)
    {
        var t = (s ?? "").Trim();
        if (string.IsNullOrWhiteSpace(t))
            return "";
        if (t.Contains('\\'))
            t = DecodeEscapedString(t).Trim();
        return t;
    }

    private static string DecodeEscapedString(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0)
            return s;

        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch == '\\' && i + 1 < s.Length)
            {
                var next = s[i + 1];
                if (next == 'u' && i + 5 < s.Length)
                {
                    var hex = s.Substring(i + 2, 4);
                    if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                    {
                        sb.Append((char)code);
                        i += 5;
                        continue;
                    }
                }

                if (next == 'n') { sb.Append('\n'); i++; continue; }
                if (next == 'r') { sb.Append('\r'); i++; continue; }
                if (next == 't') { sb.Append('\t'); i++; continue; }
                if (next == '\\') { sb.Append('\\'); i++; continue; }
                if (next == '"') { sb.Append('\"'); i++; continue; }
            }

            sb.Append(ch);
        }
        return sb.ToString();
    }

    public bool IsParamFilledByWorkflow(string section, string item, string year, string param)
    {
        var sec = (section ?? "").Trim();
        var it = (item ?? "").Trim();
        var y = (year ?? "").Trim();
        var p = (param ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return false;

        var fill = TryGetFillContainer();
        if (fill?[FillStepsKey] is not JsonObject steps)
            return false;

        foreach (var stepEntry in steps)
        {
            if (stepEntry.Value is not JsonObject step)
                continue;
            if (step["values"] is not JsonObject values)
                continue;
            if (values[sec] is not JsonObject secObj)
                continue;
            if (secObj[it] is not JsonObject itemObj)
                continue;
            if (itemObj["参数"] is not JsonObject byYear)
                continue;
            if (byYear[y] is not JsonObject yearObj)
                continue;
            if (yearObj.ContainsKey(p))
                return true;
        }

        return false;
    }

    public bool IsParamFilledByChat(string section, string item, string year, string param)
    {
        var sec = (section ?? "").Trim();
        var it = (item ?? "").Trim();
        var y = (year ?? "").Trim();
        var p = (param ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return false;

        if (Root[ManualEditStepKey] is not JsonObject manualStep)
            return false;
        if (manualStep["values"] is not JsonObject values)
            return false;
        if (values[sec] is not JsonObject secObj)
            return false;
        if (secObj[it] is not JsonObject itemObj)
            return false;
        if (itemObj["参数"] is not JsonObject byYear)
            return false;
        if (byYear[y] is not JsonObject yearObj)
            return false;

        return yearObj.ContainsKey(p);
    }

    public int CountChatFilledParams()
    {
        var count = 0;
        var sections = new[] { "投资成本", "费用", "效益" };
        foreach (var section in sections)
        {
            if (Root[section] is not JsonObject secObj)
                continue;

            foreach (var itemEntry in secObj)
            {
                var itemName = (itemEntry.Key ?? "").Trim();
                if (string.IsNullOrWhiteSpace(itemName))
                    continue;

                if (itemEntry.Value is not JsonObject itemObj)
                    continue;

                if (itemObj["参数"] is not JsonObject paramsObj)
                    continue;

                foreach (var yearEntry in paramsObj)
                {
                    var year = (yearEntry.Key ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(year))
                        continue;

                    if (yearEntry.Value is not JsonObject yearObj)
                        continue;

                    foreach (var paramEntry in yearObj)
                    {
                        var paramName = (paramEntry.Key ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(paramName))
                            continue;

                        if (IsParamFilledByChat(section, itemName, year, paramName))
                            count++;
                    }
                }
            }
        }

        return count;
    }

    public void ReplaceNonWorkflowParamsWithPlaceholder()
    {
        var sections = new[] { "投资成本", "费用", "效益" };
        foreach (var section in sections)
        {
            if (Root[section] is not JsonObject secObj)
                continue;

            foreach (var itemEntry in secObj)
            {
                var itemName = (itemEntry.Key ?? "").Trim();
                if (string.IsNullOrWhiteSpace(itemName))
                    continue;

                if (itemEntry.Value is not JsonObject itemObj)
                    continue;

                if (itemObj["参数"] is not JsonObject paramsObj)
                    continue;

                foreach (var yearEntry in paramsObj)
                {
                    var year = (yearEntry.Key ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(year))
                        continue;

                    if (yearEntry.Value is not JsonObject yearObj)
                        continue;

                    var paramsToReplace = new List<string>();
                    foreach (var paramEntry in yearObj)
                    {
                        var paramName = (paramEntry.Key ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(paramName))
                            continue;

                        var currentValue = (paramEntry.Value?.ToString() ?? "").Trim();
                        if (!string.IsNullOrWhiteSpace(currentValue) && !string.Equals(currentValue, "<>", StringComparison.Ordinal))
                        {
                            paramsToReplace.Add(paramName);
                        }
                    }

                    foreach (var paramName in paramsToReplace)
                    {
                        yearObj[paramName] = "<>";
                    }
                }
            }
        }
    }

}

