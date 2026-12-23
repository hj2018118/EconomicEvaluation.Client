using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;

namespace EconomicEvaluation.Client.Models;

// 项目结果处理静态类，提供项目评估结果的查询、计算和格式化功能
public static class ProjectResult
{
    // 条件编译特性：仅在DEBUG模式下保留此方法的调用
    [Conditional("DEBUG")]
    // 私有调试追踪方法：输出调试信息到控制台
    private static void Trace(string message)
    {
        // 将追踪消息写入调试输出流
        Debug.WriteLine(message);
    }

    // 重新计算项目所有指标并同步更新结果
    public static void RecalculateAndSync(ProjectDocument project)
    {
        // 输出调试日志，记录方法调用流程
        Trace("[ProjectResult] RecalculateAndSync -> ProjectDocument.RecalculateAll()");
        // 执行项目文档的全量重算核心方法
        project.RecalculateAll();
    }

    // 尝试获取项目结果的根节点（JSON对象）
    public static JsonObject? TryGetResultRoot(ProjectDocument project)
    {
        // 从项目文档的根节点中尝试获取"项目结果"字段并转换为JsonObject类型
        var root = project.Root["项目结果"] as JsonObject;
        // 根据root是否为空输出不同的调试日志，记录根节点获取状态
        Trace(root == null ? "[ProjectResult] 项目结果: <null>" : $"[ProjectResult] 项目结果: ok (keys={root.Count})");
        // 返回获取到的项目结果根节点，可能为null
        return root;
    }

    // 尝试从项目结果中获取指定章节的JSON对象
    public static JsonObject? TryGetSection(ProjectDocument project, string section)
    {
        // 处理输入的章节名称，null转空字符串后去除首尾空白字符
        var sec = (section ?? "").Trim();
        // 校验处理后的章节名称是否为空，空则直接返回null
        if (string.IsNullOrWhiteSpace(sec))
            return null;
        // 先获取项目结果根节点，再从根节点中提取指定章节的JsonObject
        var obj = TryGetResultRoot(project)?[sec] as JsonObject;
        // 根据章节对象是否为空输出调试日志，记录章节获取状态
        Trace(obj == null ? $"[ProjectResult] 项目结果/{sec}: <null>" : $"[ProjectResult] 项目结果/{sec}: ok (keys={obj.Count})");
        // 返回获取到的章节JSON对象，可能为null
        return obj;
    }

    // 尝试从指定章节中获取指定项目的JSON对象
    public static JsonObject? TryGetItem(ProjectDocument project, string section, string itemName)
    {
        // 处理输入的项目名称，null转空字符串后去除首尾空白字符
        var it = (itemName ?? "").Trim();
        // 项目名称为空则直接返回null
        // 校验处理后的项目名称是否为空，空则直接返回null
        if (string.IsNullOrWhiteSpace(it))
            return null;
        // 先获取指定章节的JSON对象，再从章节中提取指定项目的JsonObject
        var item = TryGetSection(project, section)?[it] as JsonObject;
        // 根据项目对象是否为空输出调试日志，记录项目获取状态
        Trace(item == null ? $"[ProjectResult] 项目结果/{section}/{it}: <null>" : $"[ProjectResult] 项目结果/{section}/{it}: ok (keys={item.Count})");
        // 返回获取到的项目JSON对象，可能为null
        return item;
    }

    // 获取指定章节下所有有效项目的名称列表
    public static IReadOnlyList<string> GetItemNames(ProjectDocument project, string section)
    {
        // 调用TryGetSection方法尝试获取指定章节的JSON对象
        var sec = TryGetSection(project, section);
        // 章节不存在则返回空数组
        // 若章节对象为null，直接返回空的字符串数组
        if (sec == null)
            return Array.Empty<string>();

        // 遍历章节的所有键值对，处理键名后过滤空值和需要忽略的键，最终转换为列表返回
        return sec.Select(kvp => (kvp.Key ?? "").Trim())
            .Where(k => !string.IsNullOrWhiteSpace(k) && !IsIgnoredSectionChildKey(k))
            .ToList();
    }

    // 获取指定章节下所有参数涉及的年份列表（标准化为"XX年"格式）
    public static IReadOnlyList<string> GetYearsByParam(ProjectDocument project, string section)
    {
        // 调用TryGetSection方法尝试获取指定章节的JSON对象
        var sec = TryGetSection(project, section);
        // 章节不存在则返回空数组
        // 若章节对象为null，直接返回空的字符串数组
        if (sec == null)
            return Array.Empty<string>();

        // 初始化字符串哈希集合，指定字符串比较器为序号比较，自动去重
        var keys = new HashSet<string>(StringComparer.Ordinal);
        // 遍历章节下所有项目
        // 遍历章节中的所有键值对（即所有项目）
        foreach (var itemKvp in sec)
        {
            // 跳过需要忽略的键（如"合计"、"prompt"）
            // 若当前键是需要忽略的系统键，跳过本次循环
            if (IsIgnoredSectionChildKey(itemKvp.Key))
                continue;
            // 若当前项目的值不是JsonObject类型，跳过本次循环
            if (itemKvp.Value is not JsonObject item)
                continue;
            // 若当前项目不存在"参数"子节点，跳过本次循环
            if (item["参数"] is not JsonObject byYear)
                continue;
            // 遍历参数下所有年份键，标准化后加入哈希集合
            // 遍历参数节点下的所有年份键，处理后将标准化的年份添加到哈希集合
            foreach (var y in byYear.Select(k => (k.Key ?? "").Trim()).Where(k => !string.IsNullOrWhiteSpace(k)))
                keys.Add(ToDisplayYearKey(y));
        }

        // 调用SortYearKeys方法对年份集合进行排序，返回排序后的只读列表
        return SortYearKeys(keys);
    }

    // 获取指定章节下所有涉及的年份列表（包含合计节点、所有项目的参数和计算结果中的年份）
    public static IReadOnlyList<string> GetSectionYears(ProjectDocument project, string section)
    {
        // 尝试获取指定章节的JSON对象
        var sec = TryGetSection(project, section);
        // 章节不存在则直接返回空数组
        if (sec == null)
            return Array.Empty<string>();

        // 使用哈希集合存储年份，自动去重，采用序号比较器保证字符串比较的准确性
        var keys = new HashSet<string>(StringComparer.Ordinal);
        // 如果章节存在"合计"节点，将合计节点下的所有年份键加入集合
        if (sec["合计"] is JsonObject total)
        {
            // 遍历合计节点的所有键值对，将年份键添加到哈希集合
            foreach (var kvp in total)
                keys.Add(kvp.Key);
        }

        // 遍历章节下的所有节点（包含所有项目节点）
        foreach (var itemKvp in sec)
        {
            // 跳过需要忽略的系统键（如"合计"、"prompt"）
            if (IsIgnoredSectionChildKey(itemKvp.Key))
                continue;
            // 当前节点的值不是JsonObject类型，跳过本次循环
            if (itemKvp.Value is not JsonObject item)
                continue;

            // 如果当前项目存在"参数"节点，将参数节点下的所有年份键加入集合
            if (item["参数"] is JsonObject paramByYear)
            {
                // 遍历参数节点的所有键值对，将年份键添加到哈希集合
                foreach (var kvp in paramByYear)
                    keys.Add(kvp.Key);
            }

            // 如果当前项目存在"计算结果"节点，将计算结果节点下的所有年份键加入集合
            if (item["计算结果"] is JsonObject resultByYear)
            {
                // 遍历计算结果节点的所有键值对，将年份键添加到哈希集合
                foreach (var kvp in resultByYear)
                    keys.Add(kvp.Key);
            }
        }

        // 对收集到的所有年份进行排序，返回排序后的只读列表
        return SortYearKeys(keys);
    }

    // 获取项目中所有核心章节涉及的全部年份列表（合并投资成本、费用、效益三个章节的年份）
    public static IReadOnlyList<string> GetAllYears(ProjectDocument project)
    {
        // 使用哈希集合存储年份，自动去重，采用序号比较器保证字符串比较的准确性
        var keys = new HashSet<string>(StringComparer.Ordinal);
        // 将"投资成本"章节的所有年份添加到集合
        foreach (var y in GetSectionYears(project, "投资成本")) keys.Add(y);
        // 将"费用"章节的所有年份添加到集合
        foreach (var y in GetSectionYears(project, "费用")) keys.Add(y);
        // 将"效益"章节的所有年份添加到集合
        foreach (var y in GetSectionYears(project, "效益")) keys.Add(y);
        // 对合并后的所有年份进行排序，返回排序后的只读列表
        return SortYearKeys(keys);
    }

    // 获取指定项目下所有参数的名称列表
    public static IReadOnlyList<string> GetParameterNames(ProjectDocument project, string section, string itemName)
    {
        // 尝试获取指定项目的JSON对象
        var item = TryGetItem(project, section, itemName);
        // 项目不存在则返回空数组
        if (item == null)
            return Array.Empty<string>();

        // 项目中不存在"参数"节点则返回空数组
        if (item["参数"] is not JsonObject byYear)
            return Array.Empty<string>();

        // 遍历参数下所有年份节点，返回第一个年份节点的所有参数名称
        foreach (var yearEntry in byYear)
        {
            if (yearEntry.Value is JsonObject yearObj)
            {
                return yearObj.Select(kvp => (kvp.Key ?? "").Trim())
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .ToList();
            }
        }

        // 未找到任何年份节点则返回空数组
        return Array.Empty<string>();
    }

    // 获取指定项目在指定年份的所有参数键值对
    public static IReadOnlyDictionary<string, string> GetParameters(ProjectDocument project, string section, string itemName, string year)
    {
        // 尝试获取指定项目的JSON对象
        var item = TryGetItem(project, section, itemName);
        // 项目不存在则返回空字典
        if (item == null)
            return new Dictionary<string, string>();

        // 项目中不存在"参数"节点则返回空字典
        if (item["参数"] is not JsonObject byYear)
        {
            Trace($"[ProjectResult] miss: 项目结果/{section}/{itemName}/参数");
            return new Dictionary<string, string>();
        }

        // 尝试年份的所有可能格式（带"年"和不带"年"）
        foreach (var yy in YearKeyVariants(year))
        {
            // 当前年份格式不存在则跳过
            if (byYear[yy] is not JsonObject yearObj)
            {
                Trace($"[ProjectResult] miss: 项目结果/{section}/{itemName}/参数/{yy}");
                continue;
            }

            // 构建参数字典，存储参数名和对应的显示值
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kvp in yearObj)
            {
                var p = (kvp.Key ?? "").Trim();
                // 跳过空参数名
                if (string.IsNullOrWhiteSpace(p))
                    continue;
                var v = GetNodeDisplayValue(kvp.Value);
                dict[p] = v;
                Trace($"[ProjectResult] hit: 项目结果/{section}/{itemName}/参数/{yy}/{p} -> '{v}' (nodeType={kvp.Value?.GetType().Name ?? "null"})");
            }
            // 返回当前年份的参数字典
            return dict;
        }

        // 所有年份格式都不匹配则返回空字典
        return new Dictionary<string, string>();
    }

    // 获取指定项目在指定年份的计算结果值
    public static string GetItemResultValue(ProjectDocument project, string section, string itemName, string year)
    {
        // 尝试获取指定项目的JSON对象
        var item = TryGetItem(project, section, itemName);
        // 项目不存在则返回空字符串
        if (item == null)
            return "";

        // 项目中不存在"计算结果"节点则返回空字符串
        if (item["计算结果"] is not JsonObject resultByYear)
            return "";

        // 尝试年份的所有可能格式（带"年"和不带"年"）
        foreach (var yy in YearKeyVariants(year))
        {
            // 获取当前年份的结果显示值，非空则返回
            var v = GetNodeDisplayValue(resultByYear[yy]);
            if (!string.IsNullOrWhiteSpace(v))
                return v;
        }

        // 所有年份格式都不匹配则返回空字符串
        return "";
    }

    // 获取指定项目在指定年份的显示值（优先取计算结果，无结果则取参数值）
    public static string GetItemDisplayValue(ProjectDocument project, string section, string itemName, string year)
    {
        // 先尝试获取计算结果
        var result = GetItemResultValue(project, section, itemName, year);
        // 计算结果非空则直接返回
        if (!string.IsNullOrWhiteSpace(result))
            return result;

        // 计算结果为空，尝试获取指定项目的JSON对象
        var item = TryGetItem(project, section, itemName);
        // 项目不存在则返回空字符串
        if (item == null)
            return "";

        // 项目中不存在"参数"节点则返回空字符串
        if (item["参数"] is not JsonObject byYear)
            return "";

        // 尝试年份的所有可能格式（带"年"和不带"年"）
        foreach (var yy in YearKeyVariants(year))
        {
            // 当前年份格式不存在则跳过
            if (byYear[yy] is not JsonObject yearObj)
            {
                if (byYear[yy] is not null)
                    return GetNodeDisplayValue(byYear[yy]);
                continue;
            }

            // 年份对象包含"值"键则返回该值的显示格式
            if (yearObj.ContainsKey("值"))
                return GetNodeDisplayValue(yearObj["值"]);

            // 年份对象只有一个键值对则返回该值的显示格式
            if (yearObj.Count == 1)
                return GetNodeDisplayValue(yearObj.First().Value);
        }

        // 所有情况都不匹配则返回空字符串
        return "";
    }

    // 获取指定项目的单位列表
    public static IReadOnlyList<string> GetUnits(ProjectDocument project, string section, string itemName)
    {
        // 尝试获取指定项目的JSON对象
        var item = TryGetItem(project, section, itemName);
        // 项目不存在则返回空数组
        if (item == null)
            return Array.Empty<string>();

        // 项目中不存在"单位"数组节点则返回空数组
        if (item["单位"] is not JsonArray arr)
            return Array.Empty<string>();

        // 处理数组中所有单位值，标准化后返回列表
        return arr.Select(n => NormalizeDisplayValue(n?.ToString())).ToList();
    }

    // 获取指定章节在指定年份的合计显示值（优先取节点自带合计，无则自动累加计算）
    public static string GetSectionTotalDisplay(ProjectDocument project, string section, string year)
    {
        // 预处理章节名称：空值转空字符串并去除首尾空白
        var secName = (section ?? "").Trim();
        // 章节名称为空则返回空字符串
        if (string.IsNullOrWhiteSpace(secName))
            return "";

        // 尝试获取指定章节的JSON对象
        var sec = TryGetSection(project, secName);
        // 章节不存在则返回空字符串
        if (sec == null)
            return "";

        // 章节中存在"合计"节点则尝试获取其值
        if (sec["合计"] is JsonObject total)
        {
            // 尝试年份的所有可能格式（带"年"和不带"年"）
            foreach (var yy in YearKeyVariants(year))
            {
                var v = GetNodeDisplayValue(total[yy]);
                // 合计值非空则直接返回
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
        }

        // 节点自带合计不存在或无值，手动累加所有项目的计算结果
        var sum = 0d;
        var any = false; // 标记是否存在可累加的有效数值
        // 遍历章节下所有有效项目
        foreach (var item in GetItemNames(project, secName))
        {
            // 获取当前项目在指定年份的计算结果
            var v = GetItemResultValue(project, secName, item, year);
            // 尝试将结果转换为数字，成功则累加
            if (TryParseNumber(v, out var n))
            {
                sum += n;
                any = true;
            }
        }

        // 没有任何有效数值则返回空字符串
        if (!any)
            return "";

        // 效益章节的合计值不允许为负，小于0则置为0
        if (string.Equals(secName, "效益", StringComparison.OrdinalIgnoreCase) && sum < 0)
            sum = 0;

        // 将累加结果格式化后返回
        return FormatNumber(sum);
    }

    // 通过显示值计算指定章节的合计值（优先使用节点自带合计，无则累加所有项目的显示值）
    public static string GetSectionTotalDisplayByDisplayValue(ProjectDocument project, string section, string year)
    {
        // 处理输入的章节名称：空值转换为空字符串后去除首尾空白字符
        var secName = (section ?? "").Trim();
        // 处理输入的年份字符串：空值转换为空字符串后去除首尾空白字符
        var y = (year ?? "").Trim();
        // 若处理后的章节名称为空，直接返回空字符串
        if (string.IsNullOrWhiteSpace(secName))
            return "";

        // 尝试获取指定章节的JSON对象
        var sec = TryGetSection(project, secName);
        // 若章节对象不存在，直接返回空字符串
        if (sec == null)
            return "";

        // 若章节中存在"合计"节点，尝试读取该节点下对应年份的数值
        if (sec["合计"] is JsonObject total)
        {
            // 遍历年份的所有可能格式（带"年"和不带"年"），尝试匹配节点中的键
            foreach (var yy in YearKeyVariants(y))
            {
                // 获取当前年份格式对应的节点显示值
                var v = GetNodeDisplayValue(total[yy]);
                // 若获取到的数值非空，直接返回该合计值
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
        }

        // 初始化累加总和为0，标记是否存在可累加的有效数值
        var sum = 0d;
        var any = false;
        // 遍历章节下所有有效项目的名称列表
        foreach (var item in GetItemNames(project, secName))
        {
            // 获取当前项目在指定年份的显示值（优先取计算结果，无结果则取参数值）
            var v = GetItemDisplayValue(project, secName, item, y);
            // 尝试将显示值解析为数字，解析成功则累加到总和中
            if (TryParseNumber(v, out var n))
            {
                sum += n;
                // 标记存在有效数值，至少有一个项目被累加
                any = true;
            }
        }

        // 若存在有效累加值，格式化后返回；否则返回空字符串
        return any ? FormatNumber(sum) : "";
    }

    // 生成年份的所有可能格式（原格式、带"年"后缀/不带"年"后缀）
    private static IEnumerable<string> YearKeyVariants(string year)
    {
        // 预处理年份字符串：空值转空字符串并去除首尾空白
        var y = (year ?? "").Trim();
        // 年份为空则终止迭代
        if (string.IsNullOrWhiteSpace(y))
            yield break;

        // 首先返回原始年份字符串
        yield return y;
        // 如果原年份以"年"结尾，返回去掉"年"的版本；否则返回添加"年"的版本
        if (y.EndsWith("年", StringComparison.Ordinal))
            yield return y[..^1];
        else
            yield return y + "年";
    }

    // 获取Json节点的标准显示值
    private static string GetNodeDisplayValue(JsonNode? node)
    {
        // 节点为null则返回空字符串
        if (node is null)
            return "";

        if (node is JsonValue jsonValue)
        {
            // 尝试获取字符串类型值，标准化后返回
            if (jsonValue.TryGetValue<string>(out var s))
                return NormalizeDisplayValue(s);

            // 尝试获取32位整数类型值，转换为字符串返回
            if (jsonValue.TryGetValue<int>(out var i))
                return i.ToString(CultureInfo.InvariantCulture);

            // 尝试获取64位长整数类型值，转换为字符串返回
            if (jsonValue.TryGetValue<long>(out var l))
                return l.ToString(CultureInfo.InvariantCulture);

            // 尝试获取双精度浮点类型值，格式化后保留足够精度返回
            if (jsonValue.TryGetValue<double>(out var d))
                return d.ToString("0.###############", CultureInfo.InvariantCulture);

            // 尝试获取十进制小数类型值，转换为字符串返回
            if (jsonValue.TryGetValue<decimal>(out var m))
                return m.ToString(CultureInfo.InvariantCulture);

            // 尝试获取布尔类型值，转换为小写字符串返回
            if (jsonValue.TryGetValue<bool>(out var b))
                return b ? "true" : "false";

            // 尝试获取JsonElement类型值，根据值类型处理返回
            if (jsonValue.TryGetValue<JsonElement>(out var el))
            {
                // 字符串类型则标准化后返回
                if (el.ValueKind == JsonValueKind.String)
                    return NormalizeDisplayValue(el.GetString());
                // 数字类型则返回原始文本
                if (el.ValueKind == JsonValueKind.Number)
                    return el.GetRawText();
                // 布尔真返回"true"
                if (el.ValueKind == JsonValueKind.True)
                    return "true";
                // 布尔假返回"false"
                if (el.ValueKind == JsonValueKind.False)
                    return "false";
                // 空值返回空字符串
                if (el.ValueKind == JsonValueKind.Null)
                    return "";
                // 其他类型标准化后返回
                return NormalizeDisplayValue(el.GetRawText());
            }

            // 所有匹配失败，将jsonValue自身字符串标准化后返回
            return NormalizeDisplayValue(jsonValue.ToString());
        }

        // 节点是JsonObject的情况处理
        if (node is JsonObject jsonObj)
        {
            // 对象包含"值"键则返回该值的标准化格式
            if (jsonObj.ContainsKey("值"))
                return NormalizeDisplayValue(jsonObj["值"]?.ToString());

            // 对象只有一个键值对则返回该值的标准化格式
            if (jsonObj.Count == 1)
                return NormalizeDisplayValue(jsonObj.First().Value?.ToString());

            // 其他情况返回空字符串
            Trace($"[ProjectResult] node(JsonObject) ignored (keys={jsonObj.Count}): {string.Join(",", jsonObj.Select(k => k.Key))}");
            return "";
        }

        // 普通节点直接返回字符串的标准化格式
        return NormalizeDisplayValue(node.ToString());
    }

    // 标准化显示值，处理空值和特殊标记
    private static string NormalizeDisplayValue(string? value)
    {
        // 处理空值：如果输入为null则转换为空字符串，同时去除首尾空白字符
        var text = (value ?? "").Trim();
        // 如果处理后的字符串中包含转义字符'\\'，则调用解码函数处理转义序列，再次去除首尾空白
        if (text.Contains('\\'))
            text = DecodeEscapedString(text).Trim();
        // 如果最终文本是特殊标记"<>"则返回空字符串，否则返回原文本
        return text == "<>" ? "" : text;
    }

    // 解码字符串中的转义序列，处理Unicode转义、常见控制字符和普通转义
    private static string DecodeEscapedString(string s)
    {
        // 输入为空字符串，或者不包含任何转义字符'\\'，直接返回原字符串
        if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0)
            return s;

        // 初始化StringBuilder，容量与原字符串一致，避免内存重分配，用于构建解码后的字符串
        var sb = new StringBuilder(s.Length);
        // 遍历原字符串的每个字符，索引i记录当前处理位置
        for (int i = 0; i < s.Length; i++)
        {
            // 获取当前索引的字符
            var ch = s[i];
            // 如果当前字符是转义符'\\'，且后一个字符存在（未超出字符串长度）
            if (ch == '\\' && i + 1 < s.Length)
            {
                // 获取转义符后的下一个字符，用于判断转义类型
                var next = s[i + 1];
                // 如果转义符后是'u'，且后续还有4个字符（完整的\uXXXX格式需要5个字符位置）
                if (next == 'u' && i + 5 < s.Length)
                {
                    // 提取\u后面的4位十六进制字符串
                    var hex = s.Substring(i + 2, 4);
                    // 尝试将十六进制字符串解析为整数编码，使用 invariant 文化保证解析一致性
                    if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                    {
                        // 将编码转换为对应字符并添加到结果字符串
                        sb.Append((char)code);
                        // 索引跳过转义序列的总长度（\uXXXX共5个字符）
                        i += 5;
                        // 继续处理下一个字符
                        continue;
                    }
                }

                // 处理换行符转义：\n转换为真实的换行符'\n'，索引加1跳过转义符，继续下一轮循环
                if (next == 'n') { sb.Append('\n'); i++; continue; }
                // 处理回车符转义：\r转换为真实的回车符'\r'
                if (next == 'r') { sb.Append('\r'); i++; continue; }
                // 处理制表符转义：\t转换为真实的制表符'\t'
                if (next == 't') { sb.Append('\t'); i++; continue; }
                // 处理反斜杠自身转义：\\转换为单个'\\'
                if (next == '\\') { sb.Append('\\'); i++; continue; }
                // 处理双引号转义：\"转换为单个双引号'"'
                if (next == '"') { sb.Append('\"'); i++; continue; }
            }

            // 非转义字符，或未匹配到已知转义序列的字符，直接添加到结果字符串
            sb.Append(ch);
        }
        // 返回构建完成的解码后字符串
        return sb.ToString();
    }

    // 判断是否为需要忽略的子节点键（如合计、prompt）
    private static bool IsIgnoredSectionChildKey(string? key)
    {
        // 预处理键名：空值转空字符串并去除首尾空白
        var k = (key ?? "").Trim();
        // 匹配"合计"或"prompt"（不区分大小写）则返回true
        return string.Equals(k, "合计", StringComparison.OrdinalIgnoreCase)
               || string.Equals(k, "prompt", StringComparison.OrdinalIgnoreCase);
    }

    // 将原始年份键转换为标准显示格式（统一添加"年"后缀）
    private static string ToDisplayYearKey(string raw)
    {
        // 预处理输入字符串：空值转空字符串并去除首尾空白
        var s = (raw ?? "").Trim();
        // 输入为空则返回空字符串
        if (string.IsNullOrEmpty(s))
            return "";
        // 已经以"年"结尾则直接返回原字符串
        if (s.EndsWith("年", StringComparison.Ordinal))
            return s;
        // 是纯数字年份则添加"年"后缀后返回
        if (TryExtractYearNumber(s, out var n) && string.Equals(s, n.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            return s + "年";
        // 其他情况直接返回原字符串
        return s;
    }

    // 尝试从字符串中提取年份数字
    private static bool TryExtractYearNumber(string s, out int year)
    {
        // 初始化年份为0
        year = 0;
        // 输入为空则返回失败
        if (string.IsNullOrWhiteSpace(s))
            return false;
        // 提取字符串中所有数字字符
        var digits = new string(s.Where(char.IsDigit).ToArray());
        // 数字字符串为空则返回失败
        if (string.IsNullOrWhiteSpace(digits))
            return false;
        // 尝试将数字字符串解析为整数，返回解析结果
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out year);
    }

    // 对年份键列表进行排序（按年份数字升序，数字相同则按字符串排序）
    private static IReadOnlyList<string> SortYearKeys(IEnumerable<string> keys)
    {
        // 处理所有年份键，过滤空值，去重，排序后返回列表
        return keys
            .Select(ToDisplayYearKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => TryExtractYearNumber(s, out var n) ? n : int.MaxValue)
            .ThenBy(s => s, StringComparer.Ordinal)
            .ToList();
    }

    // 尝试将字符串解析为数字（支持 invariant 和当前文化两种格式）
    private static bool TryParseNumber(string? raw, out double value)
    {
        // 初始化输出数值为0
        value = 0;
        // 预处理输入：将null转换为空字符串，并去除首尾空白字符
        var s = (raw ?? "").Trim();
        // 如果处理后的字符串为空，或是特殊空标记"<>"，直接返回解析失败
        if (string.IsNullOrWhiteSpace(s) || s == "<>")
            return false;

        // 检查字符串是否以百分号结尾，处理百分比格式的数值
        if (s.EndsWith("%", StringComparison.Ordinal))
        {
            // 去除末尾的百分号，再次去除首尾空白，得到纯数字部分
            var core = s[..^1].Trim();
            // 先尝试用固定区域性（不变文化）解析数字，解析成功则转换为小数（除以100）返回
            if (double.TryParse(core, NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
            {
                value = p / 100.0;
                return true;
            }
            // 固定区域性解析失败，尝试用当前系统区域性解析，同样转换为小数返回
            if (double.TryParse(core, NumberStyles.Float, CultureInfo.CurrentCulture, out p))
            {
                value = p / 100.0;
                return true;
            }
            // 两种格式都解析失败，返回解析失败
            return false;
        }

        // 非百分比格式，先尝试用固定区域性解析普通数字
        // 固定区域性解析失败则尝试用当前系统区域性解析，任意一个成功则返回true
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               || double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    // 将数字格式化为标准显示字符串（保留最多四位小数）
    private static string FormatNumber(double value)
    {
        // 非有限数值（NaN、无穷大）返回特殊标记"<>"
        if (double.IsNaN(value) || double.IsInfinity(value))
            return "<>";
        // 普通数值格式化为保留最多四位小数的字符串
        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }
}
