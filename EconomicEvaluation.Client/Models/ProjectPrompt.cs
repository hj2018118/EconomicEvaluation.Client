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
    public JsonObject Root { get; }
    public string? SourceFileName { get; set; }
    private const string RemovableFlagKey = "可删除";

    public JsonObject? TryGetComputedObject(string name)
    {
        var key = (name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(key))
            return null;
        if (Root[ProjectResultKey] is JsonObject projectResult && projectResult[key] is JsonObject projObj)
            return projObj;
        return null;
    }

    private const string ProjectResultKey = "项目结果";

    private JsonObject EnsureComputedObject(string name)
    {
        var key = (name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("节点名称不能为空。");
        if (Root[ProjectResultKey] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            Root[ProjectResultKey] = projectResult;
        }
        if (projectResult[key] is JsonObject obj)
            return obj;
        obj = new JsonObject();
        projectResult[key] = obj;
        return obj;
    }

    private static bool IsIgnoredSectionChildKey(string? key)
    {
        var k = (key ?? "").Trim();
        return string.Equals(k, "合计", StringComparison.OrdinalIgnoreCase)
               || string.Equals(k, "prompt", StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> GetSectionItemNames(string section)
    {
        var sec = RequireObject(section);
        return sec.Select(kvp => kvp.Key)
            .Where(k => !IsIgnoredSectionChildKey(k))
            .ToList();
    }

    public IReadOnlyList<string> GetYears(string section, string itemName)
    {
        var item = RequireItem(section, itemName);
        var param = RequireObject(item, "参数", $"{section}.{itemName}.参数");
        return param.Select(kvp => kvp.Key).ToList();
    }

    public IReadOnlyList<string> GetParameterNames(string section, string itemName)
    {
        var years = GetYears(section, itemName);
       if (years.Count == 0)
            return Array.Empty<string>();
        var item = RequireItem(section, itemName);
        var param = RequireObject(item, "参数", $"{section}.{itemName}.参数");
        var firstYear = years[0];
        if (param[firstYear] is not JsonObject yearObj)
            return Array.Empty<string>();
        return yearObj.Select(kvp => kvp.Key).ToList();
    }

    public IReadOnlyList<string> GetUnits(string section, string itemName)
    {
        var secName = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();

        if (TryGetComputedObject(secName) is JsonObject sec)
        {
            if (sec[it] is JsonObject item)
            {
                if (item["单位"] is JsonArray unitArray)
                {
                    return unitArray.Select(u => EmptyIfPlaceholder(u?.ToString())).ToList();
                }
            }
        }

        if (TryGetObject(secName) is JsonObject secSrc)
        {
            if (secSrc[it] is JsonObject itemSrc)
            {
                if (itemSrc["单位"] is JsonArray unitArray)
                {
                    return unitArray.Select(u => EmptyIfPlaceholder(u?.ToString())).ToList();
                }
            }
        }

        return Array.Empty<string>();
    }

    public string GetUnit(string section, string itemName, int paramIndex)
    {
        var units = GetUnits(section, itemName);
        if (paramIndex >= 0 && paramIndex < units.Count)
        {
            return units[paramIndex];
        }
        return "";
    }

    public int GetParamIndex(string section, string itemName, string paramName)
    {
        var secName = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();
        var pName = (paramName ?? "").Trim();

        if (TryGetComputedObject(secName) is JsonObject sec)
        {
            if (sec[it] is JsonObject item)
            {
                if (item["参数"] is JsonObject paramByYear)
                {
                    foreach (var yearKvp in paramByYear)
                    {
                        if (yearKvp.Value is JsonObject yearObj)
                        {
                            int index = 0;
                            foreach (var kv in yearObj)
                            {
                                var p = (kv.Key ?? "").Trim();
                                if (string.Equals(p, pName, StringComparison.Ordinal))
                                {
                                    return index;
                                }
                                index++;
                            }
                            break;
                        }
                    }
                }
            }
        }

        if (TryGetObject(secName) is JsonObject secSrc)
        {
            if (secSrc[it] is JsonObject itemSrc)
            {
                if (itemSrc["参数"] is JsonObject paramByYear)
                {
                    foreach (var yearKvp in paramByYear)
                    {
                        if (yearKvp.Value is JsonObject yearObj)
                        {
                            int index = 0;
                            foreach (var kv in yearObj)
                            {
                                var p = (kv.Key ?? "").Trim();
                                if (string.Equals(p, pName, StringComparison.Ordinal))
                                {
                                    return index;
                                }
                                index++;
                            }
                            break;
                        }
                    }
                }
            }
        }

        return -1;
    }

    public IReadOnlyDictionary<string, string> GetParameters(string section, string itemName, string year)
    {
        var item = RequireItem(section, itemName);
        var param = RequireObject(item, "参数", $"{section}.{itemName}.参数");
        if (param[year] is not JsonObject yearObj)
            return new Dictionary<string, string>();

        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in yearObj)
        {
            var p = (kv.Key ?? "").Trim();
            if (string.IsNullOrWhiteSpace(p))
                continue;
            if (TryGetEffectiveByYearParamValue(section, itemName, year, p, out var v))
                dict[p] = EmptyIfPlaceholder(v);
            else
                dict[p] = EmptyIfPlaceholder(kv.Value?.ToString());
        }
        return dict;
    }

    public bool TrySetParameter(string section, string itemName, string year, string parameterName, string value)
    {
        var sec = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();
        var y = (year ?? "").Trim();
        var p = (parameterName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return false;

        SetManualByYearParamValue(sec, it, y, p, value);
        return true;
    }

    public string? GetItemFormula(string section, string itemName)
    {
        var item = RequireItem(section, itemName);
        return EmptyIfPlaceholder(item["计算公式"]?.ToString());
    }

    public bool TrySetItemFormula(string section, string itemName, string formula)
    {
        var item = RequireItem(section, itemName);
        item["计算公式"] = formula ?? "";
        return true;
    }

    public string GetItemResult(string section, string itemName, string year)
    {
        var sec = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();
        var y = (year ?? "").Trim();

        if (TryGetComputedObject(sec) is JsonObject computedSec
            && computedSec[it] is JsonObject computedItem
            && computedItem["计算结果"] is JsonObject computedResults)
        {
            foreach (var yy in YearKeyVariants(y))
            {
                var v = EmptyIfPlaceholder(computedResults[yy]?.ToString());
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
        }

        var item = RequireItem(sec, it);
        var results = RequireObject(item, "计算结果", $"{sec}.{it}.计算结果");
        return EmptyIfPlaceholder(results[y]?.ToString());
    }

    public string GetSectionTotal(string section, string year)
    {
        var secName = (section ?? "").Trim();
        var y = (year ?? "").Trim();

        if (TryGetComputedObject(secName) is JsonObject computedSec
            && computedSec["合计"] is JsonObject computedTotal)
        {
            foreach (var yy in YearKeyVariants(y))
            {
                var v = EmptyIfPlaceholder(computedTotal[yy]?.ToString());
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
        }

        var sec = RequireObject(secName);
        if (sec["合计"] is not JsonObject total)
            return "";
        return EmptyIfPlaceholder(total[y]?.ToString());
    }

    public IReadOnlyList<string> GetYearsLoose(string section, string itemName)
    {
        if (TryGetObject(section) is not JsonObject sec)
            return Array.Empty<string>();
        if (sec[itemName] is not JsonObject item)
            return Array.Empty<string>();
        if (item["参数"] is JsonObject paramByYear)
            return paramByYear.Select(kvp => kvp.Key).ToList();
        if (item["计算结果"] is JsonObject resultByYear)
            return resultByYear.Select(kvp => kvp.Key).ToList();
        return Array.Empty<string>();
    }

    public IReadOnlyList<string> GetChatYears()
    {
        TryGetEffectiveProjectInfoValue("项目起始时间", out var beginRaw);
        TryGetEffectiveProjectInfoValue("项目计算期", out var totalRaw);
        var beginYear = TryParseInt(beginRaw) ?? 0;
        var totalYears = TryParseInt(totalRaw) ?? 0;
        if (beginYear > 0 && totalYears > 0)
            return Enumerable.Range(beginYear, totalYears).Select(y => y + "年").ToList();

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (TryGetObject(section) is not JsonObject sec)
                continue;

            if (sec["合计"] is JsonObject total)
            {
                foreach (var kvp in total)
                    keys.Add(kvp.Key);
            }

            foreach (var itemKvp in sec)
            {
                if (IsIgnoredSectionChildKey(itemKvp.Key))
                    continue;
                if (itemKvp.Value is not JsonObject item)
                    continue;
                if (item["参数"] is JsonObject paramByYear)
                {
                    foreach (var kvp in paramByYear)
                        keys.Add(kvp.Key);
                }
                if (item["计算结果"] is JsonObject resultByYear)
                {
                    foreach (var kvp in resultByYear)
                        keys.Add(kvp.Key);
                }
            }
        }

        var econ = TryGetComputedObject("经济分析表");
        if (econ?["经济流量"]?["现金流"] is JsonObject cashFlow)
        {
            foreach (var kvp in cashFlow)
                keys.Add(kvp.Key);
        }
        if (econ?["经济流量"]?["净现值"] is JsonObject npv)
        {
            foreach (var kvp in npv)
                keys.Add(kvp.Key);
        }
        if (econ?["经济流量"]?["累计净现值"] is JsonObject cumNpv)
        {
            foreach (var kvp in cumNpv)
                keys.Add(kvp.Key);
        }

        return keys
            .Select(ToDisplayYearKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => TryExtractYearNumber(s, out var n) ? n : int.MaxValue)
            .ThenBy(s => s, StringComparer.Ordinal)
            .ToList();
    }

    public IReadOnlyList<string> GetSectionYearsForChat(string section)
    {
        var baseSec = TryGetObject(section) as JsonObject;
        var computedSec = TryGetComputedObject(section) as JsonObject;
        var sec = computedSec ?? baseSec;
        if (sec is null)
            return Array.Empty<string>();

        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (sec["合计"] is JsonObject total)
        {
            foreach (var kvp in total)
                keys.Add(kvp.Key);
        }

        foreach (var itemKvp in sec)
        {
            if (IsIgnoredSectionChildKey(itemKvp.Key))
                continue;
            if (itemKvp.Value is not JsonObject item)
                continue;
            if (item["参数"] is JsonObject paramByYear)
            {
                foreach (var kvp in paramByYear)
                    keys.Add(kvp.Key);
            }
            if (item["计算结果"] is JsonObject resultByYear)
            {
                foreach (var kvp in resultByYear)
                    keys.Add(kvp.Key);
            }
        }

        return SortYearKeys(keys);
    }

    public IReadOnlyList<string> GetEconomicsFlowYearsForChat()
    {
        var econ = TryGetComputedObject("经济分析表");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (econ?["经济流量"]?["现金流"] is JsonObject cashFlow)
        {
            foreach (var kvp in cashFlow)
                keys.Add(kvp.Key);
        }
        if (econ?["经济流量"]?["净现值"] is JsonObject npv)
        {
            foreach (var kvp in npv)
                keys.Add(kvp.Key);
        }
        if (econ?["经济流量"]?["累计净现值"] is JsonObject cumNpv)
        {
            foreach (var kvp in cumNpv)
                keys.Add(kvp.Key);
        }
        return SortYearKeys(keys);
    }

    public IReadOnlyList<string> GetCostBenefitTableYearsForChat()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var y in GetSectionYearsForChat("投资成本"))
            keys.Add(y);
        foreach (var y in GetSectionYearsForChat("费用"))
            keys.Add(y);
        foreach (var y in GetSectionYearsForChat("效益"))
            keys.Add(y);
        foreach (var y in GetEconomicsFlowYearsForChat())
            keys.Add(y);
        return SortYearKeys(keys);
    }

    public IReadOnlyList<string> GetEconomicsTableYearsForChat()
    {
        return GetCostBenefitTableYearsForChat();
    }

    public string GetItemDisplayValue(string section, string itemName, string year)
    {
        var secName = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();
        var y = (year ?? "").Trim();

        if (TryGetComputedObject(secName) is JsonObject computedSec && computedSec[it] is JsonObject computedItem)
        {
            if (computedItem["计算结果"] is JsonObject results)
            {
                foreach (var yy in YearKeyVariants(y))
                {
                    var v = SafeGetValueFromNode(results[yy]);
                    if (!string.IsNullOrWhiteSpace(v))
                        return v;
                }
            }
        }

        if (TryGetObject(secName) is not JsonObject sec)
            return "";
        if (sec[it] is not JsonObject item)
            return "";

        if (item["参数"] is JsonObject paramByYear)
        {
            foreach (var yy in YearKeyVariants(y))
            {
                if (paramByYear[yy] is JsonObject yearObj)
                {
                    if (yearObj.ContainsKey("值"))
                    {
                        var raw = SafeGetValueFromNode(yearObj["值"]);
                        if (TryGetEffectiveByYearParamValue(secName, it, yy, "值", out var eff))
                            raw = EmptyIfPlaceholder(eff);
                        return raw;
                    }
                    if (yearObj.Count == 1)
                    {
                        var only = yearObj.First();
                        var raw = SafeGetValueFromNode(only.Value);
                        if (TryGetEffectiveByYearParamValue(secName, it, yy, only.Key, out var eff))
                            raw = EmptyIfPlaceholder(eff);
                        return raw;
                    }
                    return "";
                }

                var node = paramByYear[yy];
                if (node is JsonObject yearObj2)
                {
                    if (yearObj2.ContainsKey("值"))
                    {
                        if (TryGetEffectiveByYearParamValue(secName, it, yy, "值", out var eff))
                            return EmptyIfPlaceholder(eff);
                        return SafeGetValueFromNode(yearObj2["值"]);
                    }
                    if (yearObj2.Count == 1)
                    {
                        var only = yearObj2.First();
                        if (TryGetEffectiveByYearParamValue(secName, it, yy, only.Key, out var eff))
                            return EmptyIfPlaceholder(eff);
                        return SafeGetValueFromNode(only.Value);
                    }
                    return "";
                }
                if (node is not null)
                    return SafeGetValueFromNode(node);
            }
        }

        return "";
    }

    public string GetSectionTotalDisplay(string section, string year)
    {
        var secName = (section ?? "").Trim();
        var y = (year ?? "").Trim();

        if (TryGetComputedObject(secName) is JsonObject computedSec && computedSec["合计"] is JsonObject computedTotal)
        {
            foreach (var yy in YearKeyVariants(y))
            {
                var v = SafeGetValueFromNode(computedTotal[yy]);
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
        }

        if (TryGetObject(secName) is not JsonObject sec)
            return "";

        if (sec["合计"] is JsonObject total)
        {
            foreach (var yy in YearKeyVariants(y))
            {
                var v = SafeGetValueFromNode(total[yy]);
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
        }

        var sum = 0d;
        var any = false;
        foreach (var item in GetSectionItemNames(section))
        {
            var v = GetItemDisplayValue(section, item, year);
            if (TryParseNumber(v, out var n))
            {
                sum += n;
                any = true;
            }
        }

        return any ? FormatNumber(sum) : "";
    }

    public void AddItem(string section, string itemName)
    {
        var sec = RequireObject(section);
        if (sec.ContainsKey(itemName))
            throw new InvalidOperationException($"已存在同名项目：{section}.{itemName}");

        var years = GuessSectionYears(section);
        var paramObj = new JsonObject();
        var resultObj = new JsonObject();
        foreach (var y in years)
        {
            var p = new JsonObject { ["值"] = "<>" };
            paramObj[y] = p;
            resultObj[y] = "<>";
        }

        var newItem = new JsonObject
        {
            ["参数"] = paramObj,
            ["单位"] = new JsonArray(""),
            ["计算公式"] = "",
            ["计算结果"] = resultObj,
            [RemovableFlagKey] = true
        };

        sec[itemName] = newItem;

        EnsureSectionTotal(section, years);

        SyncItemToProjectResult(section, itemName, newItem);
    }

    public bool IsItemRemovable(string section, string itemName)
    {
        var sec = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it))
            return false;

        return HasRemovableFlag(TryGetObject(sec)?[it])
               || HasRemovableFlag(TryGetComputedObject(sec)?[it])
               || it.StartsWith("自定义_", StringComparison.Ordinal);
    }

    private static bool HasRemovableFlag(JsonNode? node)
    {
        if (node is not JsonObject obj)
            return false;

        var flagNode = obj[RemovableFlagKey];
        if (flagNode is null)
            return false;

        if (flagNode is JsonValue jsonValue && jsonValue.TryGetValue<bool>(out var boolValue))
            return boolValue;

        var raw = (flagNode.ToString() ?? "").Trim();
        return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "1";
    }

    private void SyncItemToProjectResult(string section, string itemName, JsonObject itemData)
    {
        if (Root[ProjectResultKey] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            Root[ProjectResultKey] = projectResult;
        }

        if (projectResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            projectResult[section] = resultSection;
        }

        var filteredItem = new JsonObject();
        foreach (var subItem in itemData)
        {
            var subItemName = subItem.Key.ToString();
            if (subItemName != "计算公式" && subItemName != "prompt")
            {
                filteredItem[subItemName] = subItem.Value?.DeepClone();
            }
        }

        resultSection[itemName] = filteredItem;
    }

    public void SyncParameterToProjectResult(string section, string itemName, string year, string parameterName, string? value)
    {
        var sec = (section ?? "").Trim();
        var it = (itemName ?? "").Trim();
        var p = (parameterName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) || string.IsNullOrWhiteSpace(p))
            return;

        var y = ResolveExistingYearKey(sec, it, year);
        if (string.IsNullOrWhiteSpace(y))
            return;

        if (TryGetObject(sec)?[it] is JsonObject baseItem)
            SyncItemToProjectResult(sec, it, baseItem);

        if (Root[ProjectResultKey] is not JsonObject projectResult)
            return;
        if (projectResult[sec] is not JsonObject resultSection)
            return;

        var resultItem = resultSection[it] as JsonObject;
        if (resultItem == null)
        {
            resultItem = new JsonObject();
            resultSection[it] = resultItem;
        }

        var byYear = resultItem["参数"] as JsonObject ?? new JsonObject();
        resultItem["参数"] = byYear;

        var yearObj = byYear[y] as JsonObject ?? new JsonObject();
        byYear[y] = yearObj;

        var finalValue = (value ?? "").Trim();
        yearObj[p] = string.IsNullOrWhiteSpace(finalValue) ? "<>" : finalValue;
    }

    private void SyncSectionToProjectResult(string sectionName, JsonObject sectionData)
    {
        if (Root[ProjectResultKey] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            Root[ProjectResultKey] = projectResult;
        }

        projectResult[sectionName] = sectionData.DeepClone();
    }

    private static IEnumerable<string> YearKeyVariants(string year)
    {
        var y = (year ?? "").Trim();
        if (string.IsNullOrEmpty(y))
            yield break;
        yield return y;
        if (y.EndsWith("年", StringComparison.Ordinal))
            yield return y[..^1];
        else
            yield return y + "年";
    }

    private static string ToDisplayYearKey(string raw)
    {
        var s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s))
            return "";
        if (s.EndsWith("年", StringComparison.Ordinal))
            return s;
        if (TryExtractYearNumber(s, out var n) && string.Equals(s, n.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            return s + "年";
        return s;
    }

    private static bool TryExtractYearNumber(string s, out int year)
    {
        year = 0;
        if (string.IsNullOrWhiteSpace(s))
            return false;
        var m = Regex.Match(s, "\\d+");
        if (!m.Success)
            return false;
        return int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out year);
    }

    private static IReadOnlyList<string> SortYearKeys(IEnumerable<string> keys)
    {
        return keys
            .Select(ToDisplayYearKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => TryExtractYearNumber(s, out var n) ? n : int.MaxValue)
            .ThenBy(s => s, StringComparer.Ordinal)
            .ToList();
    }

    public void RemoveItem(string section, string itemName)
    {
        if (!IsItemRemovable(section, itemName))
            return;

        var sec = RequireObject(section);
        if (!sec.Remove(itemName))
            return;

        RemoveItemFromProjectResult(section, itemName);
    }

    private void RemoveItemFromProjectResult(string section, string itemName)
    {
        if (Root[ProjectResultKey] is not JsonObject projectResult)
            return;

        if (projectResult[section] is not JsonObject resultSection)
            return;

        resultSection.Remove(itemName);
    }

    public void RecalculateAll()
    {
        _projectResultSnapshotForRecalculate = (Root[ProjectResultKey] as JsonObject)?.DeepClone() as JsonObject;
        try
        {
            RecalculateSection("投资成本");
            RecalculateSection("费用");
            RecalculateSection("效益");
            RecalculateEconomicsAndIndicators();
            RecalculateSensitivity();
        }
        finally
        {
            _projectResultSnapshotForRecalculate = null;
        }
    }

    public void RecalculateSection(string section)
    {
        var secName = (section ?? "").Trim();
        if (TryGetObject(secName) is not JsonObject baseSec)
            return;

        // 在清空重建前记录"项目结果"中该章节各条目已存在的(年份, 参数)组合。
        // 注意 EnsureComputedObject 返回的就是"项目结果"章节节点，Clear 之后再读取将为空，
        // 因此必须在 Clear 之前捕获；重建时一并保留这些组合，避免仅存在于
        // 填充数据/项目结果的参数行在重算后从表格消失
        var existingResultPairs = new Dictionary<string, List<(string Year, string Param, string OldValue)>>(StringComparer.Ordinal);
        if (TryGetComputedObject(secName) is JsonObject existingSec)
        {
            foreach (var existingItemKvp in existingSec)
            {
                if (existingItemKvp.Value is not JsonObject existingItem)
                    continue;
                if (existingItem["参数"] is not JsonObject existingParams)
                    continue;
                var pairs = new List<(string Year, string Param, string OldValue)>();
                foreach (var yKvp in existingParams)
                {
                    if (yKvp.Value is not JsonObject existingYearObj)
                        continue;
                    foreach (var pKvp in existingYearObj)
                    {
                        var p = (pKvp.Key ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(p))
                            continue;
                        pairs.Add(((yKvp.Key ?? "").Trim(), p, (existingYearObj[p]?.ToString() ?? "").Trim()));
                    }
                }
                existingResultPairs[(existingItemKvp.Key ?? "").Trim()] = pairs;
            }
        }

        var outputSec = EnsureComputedObject(secName);
        outputSec.Clear();

        var itemNames = baseSec.Select(kvp => kvp.Key).Where(k => !IsIgnoredSectionChildKey(k)).ToList();
        var years = GuessSectionYears(secName);

        foreach (var name in itemNames)
        {
            if (baseSec[name] is not JsonObject baseItem)
                continue;
            if (baseItem["参数"] is not JsonObject paramByYear)
                continue;

            var extraResultPairs = existingResultPairs.TryGetValue(name, out var capturedPairs)
                ? capturedPairs
                : new List<(string Year, string Param, string OldValue)>();

            var outputItem = new JsonObject();
            outputSec[name] = outputItem;

            var results = outputItem["计算结果"] as JsonObject ?? new JsonObject();
            outputItem["计算结果"] = results;

            if (baseItem["单位"] is JsonArray units)
            {
                outputItem["单位"] = units.DeepClone() as JsonArray ?? new JsonArray();
            }

            var formula = (baseItem["计算公式"]?.ToString() ?? "").Trim();
            foreach (var year in paramByYear.Select(k => k.Key).ToList())
            {
                var vars = new Dictionary<string, double>(StringComparer.Ordinal);
                if (paramByYear[year] is JsonObject paramObj)
                {
                    foreach (var p in paramObj)
                    {
                        var paramName = (p.Key ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(paramName))
                            continue;

                        var raw = SafeGetValueFromNode(p.Value);
                        if (TryGetEffectiveByYearParamValue(secName, name, year, paramName, out var eff))
                            raw = EmptyIfPlaceholder(eff);
                        vars[paramName] = TryParseNumber(raw, out var v) ? v : 0;
                    }
                }

                if (string.IsNullOrWhiteSpace(formula))
                {
                    results[year] = "<>";
                    continue;
                }

                if (FormulaEvaluator.TryEvaluate(formula, vars, out var result))
                    results[year] = FormatNumber(result);
                else
                    results[year] = "<>";
            }

            if (true)
            {
                var outputParams = outputItem["参数"] as JsonObject ?? new JsonObject();
                outputItem["参数"] = outputParams;

                foreach (var year in paramByYear.Select(k => k.Key).ToList())
                {
                    if (paramByYear[year] is not JsonObject paramObj)
                        continue;

                    var yearObj = outputParams[year] as JsonObject ?? new JsonObject();
                    outputParams[year] = yearObj;

                    foreach (var p in paramObj)
                    {
                        var paramName = (p.Key ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(paramName))
                            continue;

                        var raw = p.Value?.ToString();
                        if (TryGetEffectiveByYearParamValue(secName, name, year, paramName, out var eff))
                            raw = eff;

                        var finalValue = (raw ?? "").Trim();
                        yearObj[paramName] = string.IsNullOrWhiteSpace(finalValue) || finalValue == "<>" ? "<>" : finalValue;
                    }
                }

                // 补齐仅存在于"项目结果"中的参数组合：生效值查询依次回落到步骤/手工编辑/基础数据/重算前快照；
                // 若均未命中（如无快照的直接重算，旧值已随章节清空），则退回捕获的旧显示值，保证参数行不消失
                foreach (var (extraYear, extraParam, extraOld) in extraResultPairs)
                {
                    if (string.IsNullOrWhiteSpace(extraYear))
                        continue;
                    if (outputParams[extraYear] is not JsonObject extraYearObj)
                    {
                        extraYearObj = new JsonObject();
                        outputParams[extraYear] = extraYearObj;
                    }
                    if (extraYearObj.ContainsKey(extraParam))
                        continue;
                    var extraFinal = TryGetEffectiveByYearParamValue(secName, name, extraYear, extraParam, out var extraEff)
                        ? (extraEff ?? "").Trim()
                        : extraOld;
                    extraYearObj[extraParam] = string.IsNullOrWhiteSpace(extraFinal) || extraFinal == "<>" ? "<>" : extraFinal;
                }
            }

            SyncItemToProjectResult(secName, name, outputItem);
        }

        JsonObject totalObj = new JsonObject();
        outputSec["合计"] = totalObj;

        foreach (var year in years)
        {
            double sum = 0;
            foreach (var name in itemNames)
            {
                if (outputSec[name] is not JsonObject item)
                    continue;
                if (TryGetItemAggregateValue(item, year, out var v))
                    sum += v;
            }
            if (string.Equals(secName, "效益", StringComparison.OrdinalIgnoreCase) && sum < 0)
                sum = 0;
            totalObj[year] = FormatNumber(sum);
        }

        SyncItemToProjectResult(secName, "合计", totalObj);
    }

    private bool TryGetItemAggregateValue(JsonObject item, string year, out double value)
    {
        value = 0;
        foreach (var yy in YearKeyVariants(year))
        {
            if (item["计算结果"] is JsonObject res && TryParseNumber(res[yy]?.ToString(), out value))
                return true;

            if (item["参数"] is not JsonObject paramByYear || paramByYear[yy] is not JsonObject yearObj)
                continue;

            if (yearObj.ContainsKey("值") && TryParseNumber(yearObj["值"]?.ToString(), out value))
                return true;

            if (yearObj.Count == 1 && TryParseNumber(yearObj.First().Value?.ToString(), out value))
                return true;
        }

        return false;
    }

    private JsonObject RequireItem(string section, string itemName)
    {
        var sec = RequireObject(section);
        if (sec[itemName] is JsonObject obj)
            return obj;
        throw new InvalidOperationException($"缺少或无效的节点：{section}.{itemName}");
    }

    private static JsonObject RequireObject(JsonObject parent, string key, string name)
    {
        if (parent[key] is JsonObject obj)
            return obj;
        throw new InvalidOperationException($"缺少或无效的节点：{name}");
    }

    private IReadOnlyList<string> GuessSectionYears(string section)
    {
        if (TryGetObject(section) is not JsonObject sec)
            return Array.Empty<string>();

        foreach (var kvp in sec)
        {
            if (IsIgnoredSectionChildKey(kvp.Key))
                continue;
            if (kvp.Value is not JsonObject item)
                continue;
            if (item["参数"] is not JsonObject paramByYear)
                continue;
            var years = paramByYear.Select(p => p.Key).ToList();
            if (years.Count > 0)
                return years;
        }

        return Array.Empty<string>();
    }

    private void EnsureSectionTotal(string section, IReadOnlyList<string> years)
    {
        var sec = RequireObject(section);
        if (sec["合计"] is not JsonObject total)
        {
            total = new JsonObject();
            sec["合计"] = total;
        }
        foreach (var y in years)
        {
            if (!total.ContainsKey(y))
                total[y] = "<>";
        }
    }

    private void RecalculateEconomicsAndIndicators()
    {
        TryGetEffectiveProjectInfoValue("项目起始时间", out var beginRaw);
        TryGetEffectiveProjectInfoValue("项目计算期", out var totalRaw);
        var beginYear = TryParseInt(beginRaw) ?? 0;
        var totalYears = TryParseInt(totalRaw) ?? 0;

        if (beginYear <= 0 || totalYears <= 0)
            return;

        var years = Enumerable.Range(beginYear, totalYears).Select(y => y + "年").ToList();

        var invest = TryGetComputedObject("投资成本");
        var cost = TryGetComputedObject("费用");
        var benefit = TryGetComputedObject("效益");

        var r = ParseRate(GetBenchmarkRateRawEffective());

        var useFill = HasFillContainer();
        var economics = EnsureComputedObject("经济分析表");
        economics.Clear();

        FillEconomicsSection(economics, "投资成本", invest, years);
        FillEconomicsSection(economics, "费用", cost, years);
        FillEconomicsSection(economics, "效益", benefit, years);

        EnsureEconomicsFlowRows(economics, years, out var cashFlowRow, out var npvRow, out var cumNpvRow);

        var cashflows = new List<double>();
        var discountedCashflows = new List<double>();
        var cum = 0d;

        for (var i = 0; i < years.Count; i++)
        {
            var y = years[i];
            var inv = ParseSectionTotal(invest, y);
            var c = ParseSectionTotal(cost, y);
            var b = ParseSectionTotal(benefit, y);
            var cf = b - c - inv;
            cashflows.Add(cf);
            var disc = cf / Math.Pow(1 + r, i);
            discountedCashflows.Add(disc);
            cum += disc;
            cashFlowRow[y] = FormatNumber(cf);
            // 净现值 = 当年现金流单独折现，不做累计
            npvRow[y] = FormatNumber(disc);
            // 累计净现值 = 净现值逐年累加
            cumNpvRow[y] = FormatNumber(cum);
        }

        var indicators = useFill ? EnsureComputedObject("经济指标") : (TryGetObject("经济指标") ?? new JsonObject());
        if (useFill)
            indicators.Clear();
        else
            Root["经济指标"] = indicators;

        indicators["累计净现值"] = double.Parse(FormatNumber(cum)) <= 0 ? "" : FormatNumber(cum);
        indicators["动态回收期"] = TryComputeDiscountedPaybackPeriod(discountedCashflows, beginYear, out var pb) ? pb : "";

        var pvBenefit = 0d;
        var pvCost = 0d;
        for (var i = 0; i < years.Count; i++)
        {
            var y = years[i];
            var discDen = Math.Pow(1 + r, i);
            var inv = ParseSectionTotal(invest, y) / discDen;
            var c = ParseSectionTotal(cost, y) / discDen;
            var b = ParseSectionTotal(benefit, y) / discDen;
            pvBenefit += b;
            pvCost += (c + inv);
        }
        indicators["效费比"] = pvCost <= 0 ? "" : FormatNumber(pvBenefit / pvCost);

        indicators["内部收益率(IRR)"] = TryComputeIrr(cashflows, out var irr) ? FormatNumber(irr * 100) : "";
        indicators.Remove("计算结果");

        SyncSectionToProjectResult("经济分析表", economics);
        SyncSectionToProjectResult("经济指标", indicators);
    }

    private void RecalculateSensitivity()
    {
        TryGetEffectiveProjectInfoValue("项目起始时间", out var beginRaw);
        TryGetEffectiveProjectInfoValue("项目计算期", out var totalRaw);
        var beginYear = TryParseInt(beginRaw) ?? 0;
        var totalYears = TryParseInt(totalRaw) ?? 0;
        if (beginYear <= 0 || totalYears <= 0)
            return;

        var years = Enumerable.Range(beginYear, totalYears).Select(y => y + "年").ToList();
        var r = ParseRate(GetBenchmarkRateRawEffective());

        var invest = TryGetComputedObject("投资成本");
        var cost = TryGetComputedObject("费用");
        var benefit = TryGetComputedObject("效益");

        var matrix = EnsureComputedObject("敏感性分析");
        matrix.Clear();

        var factors = new[] { -0.2, -0.1, 0.0, 0.1, 0.2 };
        foreach (var bf in factors)
        {
            var rowKey = FormatPercent(bf) + "(效益)";
            var rowObj = matrix[rowKey] as JsonObject ?? new JsonObject();
            matrix[rowKey] = rowObj;

            foreach (var cf in factors)
            {
                var colKey = FormatPercent(cf) + "(费用)";
                var cell = rowObj[colKey] as JsonObject ?? new JsonObject();
                rowObj[colKey] = cell;

                var cashflows = new List<double>();
                var cum = 0d;
                var discounted = new List<double>();
                var pvBenefit = 0d;
                var pvCost = 0d;

                for (var i = 0; i < years.Count; i++)
                {
                    var y = years[i];
                    var inv = ParseSectionTotal(invest, y);
                    var c = ParseSectionTotal(cost, y);
                    var b = ParseSectionTotal(benefit, y);
                    b *= (1 + bf);
                    inv *= (1 + cf);
                    c *= (1 + cf);

                    var cfv = b - c - inv;
                    cashflows.Add(cfv);
                    var disc = cfv / Math.Pow(1 + r, i);
                    discounted.Add(disc);
                    cum += disc;

                    pvBenefit += b / Math.Pow(1 + r, i);
                    pvCost += (c + inv) / Math.Pow(1 + r, i);
                }

                cell["累积净现值"] = FormatNumber(cum);
                cell["动态回收期"] = TryComputeDiscountedPaybackPeriod(discounted, beginYear, out var pb) ? pb : "";
                cell["效费比"] = pvCost <= 0 ? "<>" : FormatNumber(pvBenefit / pvCost);
                cell["内部收益率(IRR)"] = TryComputeIrr(cashflows, out var irr) ? FormatNumber(irr * 100) : "<>";
                cell.Remove("计算结果");
            }
        }

        SyncSectionToProjectResult("敏感性分析", matrix);
    }

    private static void FillEconomicsSection(JsonObject economics, string sectionName, JsonObject? section, IReadOnlyList<string> years)
    {
        var secObj = economics[sectionName] as JsonObject ?? new JsonObject();
        economics[sectionName] = secObj;

        if (section is null)
            return;

        static string PickYearValue(JsonObject byYear, string year)
        {
            foreach (var y in YearKeyVariants(year))
            {
                var node = byYear[y];
                if (node is null)
                    continue;
                var s = (node.ToString() ?? "").Trim();
                if (string.IsNullOrWhiteSpace(s) || string.Equals(s, "<>", StringComparison.Ordinal))
                    continue;
                return s;
            }
            return "<>";
        }

        foreach (var item in section)
        {
            if (IsIgnoredSectionChildKey(item.Key))
                continue;
            if (item.Value is not JsonObject itemObj)
                continue;
            var row = secObj[item.Key] as JsonObject ?? new JsonObject();
            secObj[item.Key] = row;

            if (string.Equals(item.Key, "合计", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var y in years)
                    row[y] = section["合计"] is JsonObject total ? PickYearValue(total, y) : "<>";
                continue;
            }

            if (itemObj["计算结果"] is not JsonObject res)
                continue;
            foreach (var y in years)
                row[y] = PickYearValue(res, y);
        }
    }

    private static void EnsureEconomicsFlowRows(JsonObject economics, IReadOnlyList<string> years, out JsonObject cashFlowRow, out JsonObject npvRow, out JsonObject cumNpvRow)
    {
        var flow = economics["经济流量"] as JsonObject ?? new JsonObject();
        economics["经济流量"] = flow;

        cashFlowRow = flow["现金流"] as JsonObject ?? new JsonObject();
        npvRow = flow["净现值"] as JsonObject ?? new JsonObject();
        cumNpvRow = flow["累计净现值"] as JsonObject ?? new JsonObject();
        flow["现金流"] = cashFlowRow;
        flow["净现值"] = npvRow;
        flow["累计净现值"] = cumNpvRow;

        foreach (var y in years)
        {
            if (!cashFlowRow.ContainsKey(y))
                cashFlowRow[y] = "<>";
            if (!npvRow.ContainsKey(y))
                npvRow[y] = "<>";
            if (!cumNpvRow.ContainsKey(y))
                cumNpvRow[y] = "<>";
        }
    }

    private static bool TryParseNumber(string? raw, out double value)
    {
        return FormulaNumberParser.TryParseNumber(raw, out value);
    }

    private static double ParseRate(string? raw)
    {
        if (TryParseNumber(raw, out var v))
        {
            if (v > 1.5)
                return v / 100.0;
            return Math.Max(-0.9, v);
        }
        return 0;
    }

    private string? GetBenchmarkRateRawEffective()
    {
        foreach (var k in new[]
                 {
                     "基准折现率",
                     "基准折现率（%）",
                     "基准折现率(%)",
                     "折现率",
                     "折现率（%）",
                     "折现率(%)",
                     "贴现率（%）",
                     "贴现率(%)",
                     "贴现率"
                 })
        {
            if (!TryGetEffectiveProjectInfoValue(k, out var v))
                continue;
            var s = (v ?? "").Trim();
            if (string.IsNullOrWhiteSpace(s) || string.Equals(s, "<>", StringComparison.Ordinal))
                continue;
            return s;
        }
        return null;
    }

    private static int? TryParseInt(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(s) || s == "<>")
            return null;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            return v;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.CurrentCulture, out v))
            return v;
        return null;
    }

    private static double ParseSectionTotal(JsonObject? section, string year)
    {
        if (section is null)
            return 0;
        if (section["合计"] is not JsonObject total)
            return 0;
        foreach (var y in YearKeyVariants(year))
        {
            if (TryParseNumber(total[y]?.ToString(), out var v))
                return v;
        }
        return 0;
    }

    private static string FormatNumber(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return "<>";
        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private static string FormatPercent(double v)
    {
        var p = (int)Math.Round(v * 100, MidpointRounding.AwayFromZero);
        return (p >= 0 ? p.ToString(CultureInfo.InvariantCulture) : p.ToString(CultureInfo.InvariantCulture)) + "%";
    }

    private static bool TryComputeDiscountedPaybackPeriod(IReadOnlyList<double> discountedCashflows, int beginYear, out string text)
    {
        text = "";
        var cum = 0d;
        for (var i = 0; i < discountedCashflows.Count; i++)
        {
            var prev = cum;
            cum += discountedCashflows[i];
            if (cum >= 0)
            {
                if (i == 0)
                {
                    text = "";
                    return true;
                }
                if (discountedCashflows[i] == 0)
                {
                    text = (i + 1).ToString("0.00", CultureInfo.InvariantCulture);
                    return true;
                }
                var frac = (0 - prev) / discountedCashflows[i];
                var t = i + frac;
                if (t < 1)
                    t = 1;
                text = t.ToString("0.00", CultureInfo.InvariantCulture);
                return true;
            }
        }
        return false;
    }

    private static bool TryComputeIrr(IReadOnlyList<double> cashflows, out double irr)
    {
        irr = 0;
        if (cashflows.Count == 0)
            return false;

        double Npv(double rate)
        {
            var sum = 0d;
            for (var i = 0; i < cashflows.Count; i++)
                sum += cashflows[i] / Math.Pow(1 + rate, i);
            return sum;
        }

        var lo = -0.9;
        var hi = 2.0;
        var fLo = Npv(lo);
        var fHi = Npv(hi);
        if (double.IsNaN(fLo) || double.IsNaN(fHi) || double.IsInfinity(fLo) || double.IsInfinity(fHi))
            return false;
        if (Math.Sign(fLo) == Math.Sign(fHi))
            return false;

        for (var iter = 0; iter < 80; iter++)
        {
            var mid = (lo + hi) / 2.0;
            var fMid = Npv(mid);
            if (Math.Abs(fMid) < 1e-8)
            {
                irr = mid;
                return true;
            }
            if (Math.Sign(fLo) == Math.Sign(fMid))
            {
                lo = mid;
                fLo = fMid;
            }
            else
            {
                hi = mid;
                fHi = fMid;
            }
        }

        irr = (lo + hi) / 2.0;
        return true;
    }

    private const string ResultNodeKey = "项目结果";

    public JsonObject GetProjectResultNode()
    {
        if (Root[ResultNodeKey] is JsonObject resultNode)
            return resultNode;

        resultNode = new JsonObject();
        Root[ResultNodeKey] = resultNode;
        return resultNode;
    }

    public void FillProjectResult(string resultKey, Dictionary<string, object?> values)
    {
        var resultNode = GetProjectResultNode();

        if (resultNode[resultKey] is not JsonObject targetObj)
            return;

        foreach (var kvp in values)
        {
            FillProjectResultWithNestedStructure(targetObj, kvp.Key, kvp.Value, allowCreateItem: false);
        }
    }

    public void FillProjectResult(string resultKey, string key, object? value)
    {
        FillProjectResult(resultKey, new Dictionary<string, object?> { [key] = value });
    }

    /// <summary>
    /// 将键值写入项目结果节点。allowCreateItem=false 时（chat 填数路径）：
    /// 仅更新已存在的条目，不新建条目/年份节点，避免凭空生成年份列。
    /// </summary>
    private void FillProjectResultWithNestedStructure(JsonObject targetObj, string itemKey, object? value, bool allowCreateItem = true)
    {
        if (value == null)
            return;

        if (value is JsonObject or JsonArray)
        {
            if (!allowCreateItem)
                return;
            var node = (JsonNode)value;
            targetObj[itemKey] = node.Parent == null ? node.DeepClone() : JsonNode.Parse(node.ToJsonString())!;
            return;
        }

        if (value is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<double>(out var numFromJson))
            {
                FillNumericResult(targetObj, itemKey, numFromJson, allowCreateItem);
                return;
            }

            if (jsonValue.TryGetValue<string>(out var strFromJson))
            {
                if (allowCreateItem)
                    targetObj[itemKey] = strFromJson;
                return;
            }
        }

        string stringValue;
        switch (value)
        {
            case JsonNode jsonNode:
                stringValue = jsonNode.ToString();
                break;
            case string str:
                stringValue = str;
                break;
            case IConvertible convertible:
                stringValue = convertible.ToString();
                break;
            default:
                stringValue = value.ToString() ?? "";
                break;
        }

        if (!double.TryParse(stringValue, out var numValue))
        {
            if (allowCreateItem)
                targetObj[itemKey] = stringValue;
            return;
        }

        FillNumericResult(targetObj, itemKey, numValue, allowCreateItem);
    }

    /// <summary>
    /// 数值写入项目结果条目。allowCreateItem=false 时（chat 填数路径）：
    /// 条目不存在则忽略；年份沿用条目自身已有的年份键，不按项目信息重建，
    /// 因此不会新增/删除年份列，也不会改写其他条目。
    /// </summary>
    private void FillNumericResult(JsonObject targetObj, string itemKey, double numValue, bool allowCreateItem = true)
    {
        JsonObject itemObj;
        if (targetObj[itemKey] is JsonObject existingItem)
        {
            itemObj = existingItem;
        }
        else
        {
            if (!allowCreateItem)
                return;
            itemObj = new JsonObject();
            targetObj[itemKey] = itemObj;
        }

        var years = allowCreateItem
            ? GetAvailableYears()
            : GetExistingResultYears(itemObj);
        if (years.Count == 0)
            return;

        JsonObject calcResult;
        if (itemObj["计算结果"] is JsonObject existingCalc)
        {
            calcResult = existingCalc;
        }
        else
        {
            if (!allowCreateItem)
                return;
            calcResult = new JsonObject();
            itemObj["计算结果"] = calcResult;
        }

        foreach (var year in years)
        {
            calcResult[year] = numValue.ToString();
        }

        JsonObject paramObj;
        if (itemObj["参数"] is JsonObject existingParam)
        {
            paramObj = existingParam;
        }
        else
        {
            if (!allowCreateItem)
                return;
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        foreach (var year in years)
        {
            JsonObject yearObj;
            if (paramObj[year] is JsonObject existingYear)
            {
                yearObj = existingYear;
            }
            else
            {
                if (!allowCreateItem)
                    continue;
                yearObj = new JsonObject();
                paramObj[year] = yearObj;
            }
            yearObj["值"] = numValue.ToString();
        }
    }

    /// <summary>
    /// 取条目自身已有的年份键（参数与计算结果的并集），保持原有顺序、不做补全。
    /// </summary>
    private static List<string> GetExistingResultYears(JsonObject itemObj)
    {
        var years = new List<string>();

        foreach (var container in new[] { itemObj["参数"] as JsonObject, itemObj["计算结果"] as JsonObject })
        {
            if (container is null)
                continue;
            foreach (var kvp in container)
            {
                var year = (kvp.Key ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(year) && !years.Contains(year, StringComparer.Ordinal))
                    years.Add(year);
            }
        }

        return years;
    }

    private List<string> GetAvailableYears()
    {
        var years = new List<string>();

        if (Root["项目信息"] is JsonObject info)
        {
            if (int.TryParse(info["项目起始时间"]?.ToString(), out int startYear) &&
                int.TryParse(info["项目计算期"]?.ToString(), out int duration))
            {
                for (int i = 0; i < duration; i++)
                {
                    years.Add($"{startYear + i}年");
                }
            }
            else if (int.TryParse(info["项目起始时间"]?.ToString(), out startYear) &&
                     int.TryParse(info["项目持续时间"]?.ToString(), out duration))
            {
                for (int i = 0; i < duration; i++)
                {
                    years.Add($"{startYear + i}年");
                }
            }
        }

        if (years.Count == 0)
        {
            foreach (var section in new[] { "投资成本", "费用", "效益" })
            {
                if (Root[section] is JsonObject sectionObj)
                {
                    foreach (var itemEntry in sectionObj)
                    {
                        if (itemEntry.Value is JsonObject item)
                        {
                            if (item["参数"] is JsonObject param)
                            {
                                foreach (var yearKvp in param)
                                {
                                    var year = yearKvp.Key;
                                    if (!years.Contains(year))
                                    {
                                        years.Add(year);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        if (years.Count == 0 && Root["项目结果"] is JsonObject projectResult)
        {
            foreach (var sectionKvp in projectResult)
            {
                if (sectionKvp.Value is JsonObject sectionObj)
                {
                    foreach (var itemEntry in sectionObj)
                    {
                        if (itemEntry.Value is JsonObject item)
                        {
                            if (item["计算结果"] is JsonObject calcResult)
                            {
                                foreach (var yearKvp in calcResult)
                                {
                                    var year = yearKvp.Key;
                                    if (!years.Contains(year))
                                    {
                                        years.Add(year);
                                    }
                                }
                            }
                            else if (item["参数"] is JsonObject param)
                            {
                                foreach (var yearKvp in param)
                                {
                                    var year = yearKvp.Key;
                                    if (!years.Contains(year))
                                    {
                                        years.Add(year);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return years.OrderBy(y =>
        {
            if (int.TryParse(y.Replace("年", ""), out var yearNum))
                return yearNum;
            return int.MaxValue;
        }).ToList();
    }

  
    private JsonNode? FindNodeByKey(JsonNode? node, string key)
    {
        if (node is JsonObject obj)
        {
            if (obj.ContainsKey(key))
                return obj;

            foreach (var kvp in obj)
            {
                var found = FindNodeByKey(kvp.Value, key);
                if (found != null)
                    return found;
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var item in arr)
            {
                var found = FindNodeByKey(item, key);
                if (found != null)
                    return found;
            }
        }

        return null;
    }
}


