using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using EconomicEvaluation.Client.Services;

namespace EconomicEvaluation.Client.Models;

public static class ProjectMarkdown
{
    // 获取显示用的项目名称：处理自定义项目的名称提取，去掉前缀保留用户自定义名称
    private static string GetDisplayItemName(string itemName)
    {
        // 如果项目名称不是以"自定义_"开头，直接返回原名称
        if (!itemName.StartsWith("自定义_"))
            return itemName;

        // 按下划线分割项目名称字符串，拆分各部分
        var parts = itemName.Split('_');
        // 拆分后的部分数量>=4时，才从第3位（索引从0开始）开始拼接剩余部分，作为显示名称
        if (parts.Length >= 4)
        {
            return string.Join("_", parts, 3, parts.Length - 3);
        }
        // 不满足拆分条件时返回原名称
        return itemName;
    }

    // 构建项目所有表格的Markdown文本，主入口方法
    public static string BuildProjectTablesMarkdown(ProjectDocument project)
    {
        // 处理单元格文本：空值处理、去除首尾空白，将特殊标记"<>"转为空字符串
        static string Cell(string? s)
        {
            // 处理空输入，转为空字符串后去除首尾空白字符
            var t = (s ?? "").Trim();
            // 如果是特殊标记"<>"，返回空字符串，否则返回处理后的文本
            return t == "<>" ? "" : t;
        }

        // 转义Markdown表格中的竖线|，避免破坏表格结构，替换为转义后的\|
        static string EscapePipe(string s)
        {
            return (s ?? "").Replace("|", "\\|");
        }

        // 通用表格追加方法：将表头和行数据拼接为标准Markdown表格，追加到StringBuilder中
        static void AppendTable(StringBuilder sb, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
        {
            // 拼接表格首行的开头|
            sb.Append('|');
            // 遍历所有表头，依次拼接表头文本
            foreach (var h in headers)
            {
                sb.Append(' ');
                // 转义表头中的竖线，避免破坏表格格式
                sb.Append(EscapePipe(h));
                sb.Append(" |");
            }
            // 首行拼接完成，换行
            sb.AppendLine();

            // 拼接Markdown表格的分隔线行，每个表头对应一个---分隔符
            sb.Append('|');
            foreach (var _ in headers)
                sb.Append(" --- |");
            // 分隔线行拼接完成，换行
            sb.AppendLine();

            // 遍历所有数据行，依次拼接每一行的内容
            foreach (var row in rows)
            {
                // 每行开头添加|
                sb.Append('|');
                // 遍历每个表头对应的列，填充单元格内容
                for (var i = 0; i < headers.Count; i++)
                {
                    // 当前行的列数不足时，填充空字符串
                    var v = i < row.Count ? row[i] : "";
                    sb.Append(' ');
                    // 转义单元格内容中的竖线
                    sb.Append(EscapePipe(v));
                    sb.Append(" |");
                }
                // 当前行拼接完成，换行
                sb.AppendLine();
            }
            // 所有行拼接完成，额外空一行，和后续内容分隔
            sb.AppendLine();
        }

        // 追加行数据表格：从JsonArray格式的行数据中提取表头和内容，生成Markdown表格
        static void AppendRowsTable(StringBuilder sb, JsonArray rows, string title)
        {
            // 初始化表头列表，用于收集所有唯一的键作为表格列
            var headers = new List<string>();
            // 遍历所有json行对象，收集所有出现的键
            foreach (var row in rows)
            {
                // 跳过非JsonObject类型的行数据
                if (row is not JsonObject obj)
                    continue;
                // 遍历当前json对象的所有键值对
                foreach (var kvp in obj)
                {
                    // 处理键名，去除首尾空白
                    var key = (kvp.Key ?? "").Trim();
                    // 跳过空的键名
                    if (string.IsNullOrWhiteSpace(key))
                        continue;
                    // 键名不在表头列表中时，添加到表头
                    if (!headers.Contains(key))
                        headers.Add(key);
                }
            }

            // 没有收集到有效表头时，直接返回，不生成空表格
            if (headers.Count == 0)
                return;

            // 优先将时间相关的列（年度、年份、英文year/Year）放到表格最左侧，统一列顺序
            var preferred = new[] { "年度", "年份", "year", "Year" };
            // 逆序遍历优先列，保证最后处理的"年度"会排在最前面（避免多个优先列时顺序错误）
            foreach (var p in preferred.Reverse())
            {
                // 查找当前优先列在表头中的索引，忽略大小写匹配
                var idx = headers.FindIndex(h => string.Equals(h, p, StringComparison.OrdinalIgnoreCase));
                // 找到且不在第0位时，移动到表头第一位
                if (idx > 0)
                {
                    var h = headers[idx];
                    headers.RemoveAt(idx);
                    headers.Insert(0, h);
                }
            }

            // 初始化表格行数据列表，存储所有行的单元格文本
            var tableRows = new List<IReadOnlyList<string>>();
            // 再次遍历所有json行，生成每一行的单元格数据
            foreach (var row in rows)
            {
                // 跳过非JsonObject类型的行
                if (row is not JsonObject obj)
                    continue;

                // 初始化当前行的单元格列表
                var list = new List<string>();
                // 遍历所有表头，按表头顺序填充单元格
                foreach (var h in headers)
                {
                    // 获取当前键对应的值节点
                    var v = obj[h];
                    // 如果值是JsonObject且包含"值"字段，提取该字段的内容作为单元格值（处理系统自定义的带结构的值）
                    if (v is JsonObject vObj && vObj["值"] is not null)
                        list.Add(Cell(vObj["值"]?.ToString()));
                    else
                        // 普通值直接转为字符串处理
                        list.Add(Cell(v?.ToString()));
                }
                // 将当前行添加到表格行列表
                tableRows.Add(list);
            }

            // 追加表格的四级标题，作为表格的标题
            sb.AppendLine("#### " + title);
            sb.AppendLine();
            // 调用通用表格方法，将表头和行数据生成Markdown表格追加到文本中
            AppendTable(sb, headers, tableRows);
        }

        // 生成年份的替代键：处理带"年"和不带"年"的年份格式，用于跨格式取值
        static string AltYearKey(string y)
        {
            // 处理空输入，直接返回空字符串
            var s = (y ?? "").Trim();
            if (string.IsNullOrEmpty(s))
                return s;
            // 如果原字符串以"年"结尾，去掉"年"返回；否则添加"年"后缀返回
            if (s.EndsWith("年", StringComparison.Ordinal))
                return s[..^1];
            return s + "年";
        }

        // 判断是否是需要忽略的键：过滤掉合计、prompt等不需要展示的键
        static bool IsIgnoredKey(string? key)
        {
            // 处理输入键，去除首尾空白
            var k = (key ?? "").Trim();
            // 匹配"合计"或"prompt"（忽略大小写），是则返回true表示需要忽略
            return string.Equals(k, "合计", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(k, "prompt", StringComparison.OrdinalIgnoreCase);
        }

        // 标准化年份键：统一所有年份的格式，保证带"年"后缀，方便统一处理
        static string NormalizeYearKey(string raw)
        {
            // 处理空输入，返回空字符串
            var y = (raw ?? "").Trim();
            if (string.IsNullOrWhiteSpace(y))
                return "";
            // 已经以"年"结尾的，直接返回原字符串
            if (y.EndsWith("年", StringComparison.Ordinal))
                return y;
            // 全是数字的年份，添加"年"后缀；非纯数字的原字符串返回（处理非数字的特殊年份标识）
            return y.All(char.IsDigit) ? y + "年" : y;
        }

        // 从年份映射的Json对象中提取所有经过标准化处理的年份键
        static IEnumerable<string> GetYearKeysFromYearMap(JsonObject yearMap)
        {
            // 遍历年份映射中的所有键值对
            foreach (var kvp in yearMap)
            {
                // 对原始键名进行标准化处理（统一添加"年"后缀）
                var k = NormalizeYearKey(kvp.Key);
                // 仅返回处理后非空的有效年份键
                if (!string.IsNullOrWhiteSpace(k))
                    yield return k;
            }
        }

        // 对输入的年份键列表进行排序，返回排序后的只读列表
        static IReadOnlyList<string> SortYearKeys(IEnumerable<string> keys)
        {
            // 内部辅助方法：尝试从字符串中提取年份数字，成功返回true
            static bool TryExtractYearNumber(string s, out int year)
            {
                // 初始化年份为0，处理失败时返回
                year = 0;
                // 处理输入字符串，去除首尾空白字符
                var text = (s ?? "").Trim();
                // 空字符串直接返回提取失败
                if (string.IsNullOrWhiteSpace(text))
                    return false;
                // 提取字符串中的所有数字字符，组成纯数字字符串
                var digits = new string(text.Where(char.IsDigit).ToArray());
                // 未提取到任何数字，返回失败
                if (string.IsNullOrWhiteSpace(digits))
                    return false;
                // 尝试将纯数字字符串解析为整数年份，使用固定区域性避免格式问题
                return int.TryParse(digits, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out year);
            }

            // 链式处理年份键：标准化→过滤空值→去重→按年份数字排序→同数字按原字符串排序→转为列表
            return keys
                .Select(NormalizeYearKey)                  // 对所有键执行标准化处理
                .Where(s => !string.IsNullOrWhiteSpace(s)) // 过滤掉空字符串
                .Distinct(StringComparer.Ordinal)         // 去除重复的年份键
                .OrderBy(s => TryExtractYearNumber(s, out var n) ? n : int.MaxValue) // 先按年份数字升序，无法提取的年份排最后
                .ThenBy(s => s, StringComparer.Ordinal)    // 数字相同的情况下按字符串本身排序
                .ToList();                                 // 转为列表返回
        }

        // 尝试将字符串解析为double数值，支持百分比格式，成功返回true
        static bool TryParseDouble(string s, out double value)
        {
            // 初始化数值为0，解析失败时返回
            value = 0;
            // 处理输入字符串，去除首尾空白字符
            var text = (s ?? "").Trim();
            // 空字符串或特殊标记"<>"直接返回解析失败
            if (string.IsNullOrWhiteSpace(text) || text == "<>")
                return false;

            // 处理百分比格式的字符串（以"%"结尾）
            if (text.EndsWith("%", StringComparison.Ordinal))
            {
                // 去除百分号，提取核心数字字符串并去除空白
                var core = text[..^1].Trim();
                // 分别使用固定区域性和当前区域性尝试解析数字，支持不同格式的数字输入
                if (double.TryParse(core, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)
                    || double.TryParse(core, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out p))
                {
                    // 百分比转换为小数（如50%转为0.5）
                    value = p / 100.0;
                    return true;
                }
                // 百分号后的内容无法解析为数字，返回失败
                return false;
            }

            // 处理普通数字格式，同样尝试固定和当前两种区域性解析
            return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)
                   || double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out value);
        }

        // 生成年份键的所有可能变体：用于匹配不同格式的年份键（带"年"后缀和不带"年"后缀的两种格式）
        static IEnumerable<string> YearKeyVariants(string year)
        {
            // 处理输入年份，去除首尾空白字符，空输入直接终止枚举
            var y = (year ?? "").Trim();
            if (string.IsNullOrWhiteSpace(y))
                yield break;
            // 首先返回原输入的年份格式
            yield return y;
            // 如果原字符串以"年"结尾，返回去掉"年"的纯数字年份格式
            if (y.EndsWith("年", StringComparison.Ordinal))
                yield return y[..^1];
            // 否则返回添加"年"后缀的格式，覆盖所有可能的存储格式
            else
                yield return y + "年";
        }

        // 递归提取Json节点的显示值：处理嵌套的JsonObject结构，统一提取最终的单元格文本
        static string NodeDisplayValue(JsonNode? node)
        {
            // 节点为空时直接返回空字符串
            if (node is null)
                return "";

            // 如果当前节点是JsonObject对象，进一步处理内部结构
            if (node is JsonObject obj)
            {
                // 如果对象包含"值"字段，递归提取该字段的节点值（处理系统统一的带结构值格式）
                if (obj["值"] is not null)
                    return NodeDisplayValue(obj["值"]);
                // 如果对象只有一个键值对，直接提取该值的节点值（处理意外的单层嵌套）
                if (obj.Count == 1)
                    return NodeDisplayValue(obj.First().Value);
                // 其他复杂结构无法提取有效显示值，返回空字符串
                return "";
            }

            // 基础类型节点直接转为字符串，调用Cell方法处理空值和特殊标记
            return Cell(node.ToString());
        }

        // 从年份映射对象中提取指定年份的值：自动尝试所有年份格式变体，返回第一个非空有效值
        static string PickYearValue(JsonObject yearMap, string year)
        {
            // 处理输入年份，去除首尾空白，空输入直接返回空字符串
            var y = (year ?? "").Trim();
            if (string.IsNullOrWhiteSpace(y))
                return "";

            // 遍历该年份的所有可能格式变体
            foreach (var yy in YearKeyVariants(y))
            {
                // 从年份映射中获取当前变体对应的节点
                var node = yearMap[yy];
                // 提取节点的显示值
                var v = NodeDisplayValue(node);
                // 如果提取到非空有效值，直接返回该值（优先匹配第一个找到的有效值）
                if (!string.IsNullOrWhiteSpace(v))
                    return v;
            }
            // 所有格式都未找到有效值，返回空字符串
            return "";
        }

        // 尝试从项目中获取"经济分析表"的section节点，作为后续经济数据计算的基础
        var econAnalysis = ProjectResult.TryGetSection(project, "经济分析表");

        // 获取指定section中指定条目、指定年份的单元格值：优先从经济分析表取数，取不到则回退到通用取值方法
        string GetSectionItemValue(string section, string item, string year)
        {
            // 从经济分析表中获取目标section，转换为JsonObject类型（支持空值安全访问）
            var sec = econAnalysis?[section] as JsonObject;
            // 检查section中目标条目是否存在且是包含年份映射的JsonObject
            if (sec?[item] is JsonObject yearMap)
            {
                // 调用PickYearValue尝试从年份映射中匹配到该年份的有效值，自动处理带"年"/不带"年"的格式差异
                var vv = PickYearValue(yearMap, year);
                // 成功提取到非空有效值时直接返回
                if (!string.IsNullOrWhiteSpace(vv))
                    return vv;
            }
            // 经济分析表中无数据时，调用通用的项目条目取值方法获取值并做单元格标准化处理
            return Cell(ProjectResult.GetItemDisplayValue(project, section, item, year));
        }

        // 计算指定section中所有条目在某一年的合计值：支持手动传入条目列表，自动汇总可解析为数值的单元格
        string GetSectionTotalValue(string section, IReadOnlyList<string> itemNames, string year)
        {
            // 从经济分析表中获取目标section，转换为JsonObject类型
            var sec = econAnalysis?[section] as JsonObject;
            // 经济分析表中不存在该section时，调用通用的合计值获取方法并做单元格标准化处理
            if (sec is null)
                return Cell(ProjectResult.GetSectionTotalDisplayByDisplayValue(project, section, year));

            // 初始化待汇总的条目列表为传入的条目集合
            var names = itemNames;
            // 未传入任何条目时，自动从section的所有键中提取有效条目：过滤空值和需要忽略的键（如合计、prompt）
            if (names.Count == 0)
                names = sec.Select(k => (k.Key ?? "").Trim()).Where(k => !string.IsNullOrWhiteSpace(k) && !IsIgnoredKey(k)).ToList();

            // 初始化总和为0，any标记记录是否存在可解析的数值（避免空合计显示0）
            var sum = 0d;
            var any = false;
            // 遍历所有待汇总的条目，累加当前年份的数值
            foreach (var item in names)
            {
                // 获取当前条目当前年份的单元格值
                var v = GetSectionItemValue(section, item, year);
                // 尝试将单元格值解析为double类型（支持百分比格式解析）
                if (TryParseDouble(v, out var n))
                {
                    // 解析成功则累加到总和，标记存在有效数值
                    sum += n;
                    any = true;
                }
            }
            // 存在有效数值时，格式化输出总和（保留最多15位小数，使用固定区域性避免格式问题），无有效数值则返回空字符串
            return any ? sum.ToString("0.###############", System.Globalization.CultureInfo.InvariantCulture) : "";
        }

        // 筛选出有有效数据的年份：过滤掉所有条目和合计都为空的无效年份
        static IReadOnlyList<string> FilterMeaningfulYears(
            IReadOnlyList<string> years,          // 待筛选的所有年份列表
            IReadOnlyList<string> itemNames,     // 所有条目名称列表
            Func<string, string, string> getItemValue, // 获取指定条目在指定年份值的委托
            Func<string, string> getTotalValue) // 获取指定年份合计值的委托
        {
            // 初始化结果列表，存储所有有数据的有效年份
            var list = new List<string>();
            // 遍历每一个待筛选的年份
            foreach (var y in years)
            {
                // 标记当前年份是否存在有效数据，初始化为无数据
                var any = false;
                // 遍历所有条目，检查是否有任何一个条目在当前年份存在有效值
                foreach (var item in itemNames)
                {
                    // 如果当前条目在当前年份的值非空空白，标记当前年份有效并终止遍历
                    if (!string.IsNullOrWhiteSpace(getItemValue(item, y)))
                    {
                        any = true;
                        break;
                    }
                }
                // 如果所有条目都无数据，但当前年份的合计值存在有效值，也标记为有效年份
                if (!any && !string.IsNullOrWhiteSpace(getTotalValue(y)))
                    any = true;

                // 当前年份存在任何有效数据时，添加到结果列表
                if (any)
                    list.Add(y);
            }
            // 返回筛选后的有效年份列表
            return list;
        }

        // 初始化StringBuilder，用于拼接所有Markdown内容
        var sb = new StringBuilder();
        // 添加二级标题：项目计算表，作为所有表格的总标题
        sb.AppendLine("## 项目计算表");
        sb.AppendLine();

        // 初始化章节序号，从1开始递增
        var index = 1;
        // 遍历三个核心章节：投资成本、费用、效益，依次生成各自的Markdown表格
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            // 添加三级标题：格式为"序号、章节名"，保持文档层级统一
            sb.Append("### ");
            sb.Append(index++);
            sb.Append("、");
            sb.AppendLine(section);
            sb.AppendLine();

            // 尝试从项目中获取当前章节的原始数据节点
            var secObj = ProjectResult.TryGetSection(project, section);
            // 标记当前章节是否存在包含详细表格数据（如多行明细）的表格
            var anyRowsTable = false;
            // 如果当前章节存在原始数据，处理其中的明细表格
            if (secObj is not null)
            {
                // 遍历当前章节下的所有条目名称
                foreach (var itemName in ProjectResult.GetItemNames(project, section))
                {
                    // 跳过非JsonObject类型的无效条目节点
                    if (secObj[itemName] is not JsonObject itemObj)
                        continue;
                    // 如果当前条目存在"表格数据"下的rows数组，且数组非空
                    if (itemObj["表格数据"]?["rows"] is JsonArray rowsArr && rowsArr.Count > 0)
                    {
                        // 标记当前章节存在明细表格
                        anyRowsTable = true;
                        // 调用AppendRowsTable方法，将明细数据转换为Markdown表格追加到文本中，使用处理后的显示名称作为表格标题
                        AppendRowsTable(sb, rowsArr, GetDisplayItemName(itemName));
                    }
                }
            }

            // 初始化当前章节的条目名称列表，先从通用接口获取所有条目
            var itemNames = ProjectResult.GetItemNames(project, section).ToList();
            // 使用HashSet存储所有年份，自动去重，避免重复的年份出现在表格列中
            var yearsSet = new HashSet<string>(ProjectResult.GetSectionYears(project, section), StringComparer.Ordinal);
            // 如果经济分析表中存在当前章节的节点，补充年份和条目数据
            if (econAnalysis?[section] is JsonObject econSec)
            {
                // 遍历经济分析表中当前章节的所有键值对
                foreach (var kvp in econSec)
                {
                    // 跳过需要忽略的键（如合计、prompt等系统字段）
                    if (IsIgnoredKey(kvp.Key))
                        continue;
                    // 跳过非JsonObject类型的无效年份映射节点
                    if (kvp.Value is not JsonObject yearMap)
                        continue;
                    // 遍历年份映射中的所有年份键，标准化后添加到年份集合中
                    foreach (var y in GetYearKeysFromYearMap(yearMap))
                        yearsSet.Add(y);
                }

                // 如果通用接口未获取到任何条目，从经济分析表的节点中提取有效条目名称
                if (itemNames.Count == 0)
                    itemNames = econSec.Select(k => (k.Key ?? "").Trim()).Where(k => !string.IsNullOrWhiteSpace(k) && !IsIgnoredKey(k)).ToList();
            }

            // 对收集到的所有年份进行排序，生成有序的年份列表
            var years = SortYearKeys(yearsSet).ToList();
            // 调用FilterMeaningfulYears方法，过滤掉无任何有效数据的年份
            years = FilterMeaningfulYears(
                years,
                itemNames,
                (item, y) => GetSectionItemValue(section, item, y), // 传入获取条目值的委托
                y => GetSectionTotalValue(section, itemNames, y)).ToList(); // 传入获取合计值的委托
            // 如果筛选后存在有效年份，生成年度汇总表格
            if (years.Count > 0)
            {
                // 初始化表头列表，首列为"条目/年度"，后续依次添加所有有效年份作为列
                var headers = new List<string> { "条目/年度" };
                headers.AddRange(years);

                // 初始化表格行数据列表，存储所有条目的年度数据
                var rows = new List<IReadOnlyList<string>>();
                // 遍历所有条目，生成每个条目的数据行
                foreach (var item in itemNames)
                {
                    // 获取处理后的条目显示名称（去掉自定义前缀等）
                    var displayName = GetDisplayItemName(item);
                    // 初始化当前行，首列为条目名称
                    var row = new List<string> { displayName };
                    // 遍历所有有效年份，依次添加当前条目在该年份的值
                    foreach (var y in years)
                        row.Add(GetSectionItemValue(section, item, y));
                    // 将当前行添加到表格行列表
                    rows.Add(row);
                }

                // 生成合计行，首列为"合计"
                var total = new List<string> { "合计" };
                // 遍历所有有效年份，依次添加当前章节在该年份的合计值
                foreach (var y in years)
                    total.Add(GetSectionTotalValue(section, itemNames, y));
                // 将合计行添加到表格行列表末尾
                rows.Add(total);

                // 调用通用AppendTable方法，将表头和行数据转换为标准Markdown表格追加到文本中
                AppendTable(sb, headers, rows);
            }
            // 如果没有有效年份，且当前章节也没有任何明细表格，输出"暂无可用年度"的提示
            else if (!anyRowsTable)
            {
                sb.AppendLine("暂无可用年度。");
                sb.AppendLine();
            }

            // 当前章节内容结束，添加分割线和空行，与下一个章节分隔
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        // 添加下一个三级标题：成本、费用及效益汇总表
        sb.Append("### ");
        sb.Append(index++);
        sb.AppendLine("、成本、费用及效益表");
        sb.AppendLine();
        {
            // 获取项目中所有的年份列表
            var years = ProjectResult.GetAllYears(project).ToList();
            // 如果没有任何年份，输出提示文本
            if (years.Count == 0)
            {
                sb.AppendLine("暂无可用年度。");
                sb.AppendLine();
            }
            else
            {
                // 初始化表头，首列为"指标/年度"，后续添加所有年份
                var headers = new List<string> { "指标/年度" };
                headers.AddRange(years);

                // 初始化表格行，添加三个核心章节的合计行：投资成本合计、费用合计、效益合计
                var rows = new List<IReadOnlyList<string>>
                {
                    BuildRow("投资成本合计", y => GetSectionTotalValue("投资成本", ProjectResult.GetItemNames(project, "投资成本"), y), years),
                    BuildRow("费用合计", y => GetSectionTotalValue("费用", ProjectResult.GetItemNames(project, "费用"), y), years),
                    BuildRow("效益合计", y => GetSectionTotalValue("效益", ProjectResult.GetItemNames(project, "效益"), y), years)
                };

                // 将汇总表转换为Markdown表格追加到文本中
                AppendTable(sb, headers, rows);
            }
        }

        // 分割线分隔，添加下一个三级标题：经济表
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append("### ");
        sb.Append(index++);
        // 此处原代码为无意义的丢弃操作，保留原有逻辑：调用Cell方法处理项目名称但不使用返回值
        _ = Cell(project.TryGetObject("项目信息")?["项目名称"]?.ToString() ?? "<>");
        sb.Append("、经济表");
        sb.AppendLine();
        sb.AppendLine();
        {
            // 初始化年份集合，收集所有相关章节的年份
            var years = new HashSet<string>(StringComparer.Ordinal);
            // 从投资成本、费用、效益三个章节分别获取年份并添加到集合中
            foreach (var y in ProjectResult.GetYearsByParam(project, "投资成本")) years.Add(y);
            foreach (var y in ProjectResult.GetYearsByParam(project, "费用")) years.Add(y);
            foreach (var y in ProjectResult.GetYearsByParam(project, "效益")) years.Add(y);
            // 对收集到的年份进行排序，按年份数字升序排列，无法解析的年份排在最后
            var sortedYears = years.OrderBy(y =>
            {
                if (int.TryParse(y.Replace("年", ""), out var yearNum))
                    return yearNum;
                return int.MaxValue;
            }).ToList();

            // 如果没有有效年份，输出提示文本
            if (sortedYears.Count == 0)
            {
                sb.AppendLine("暂无可用年度数据。");
                sb.AppendLine();
            }
            else
            {
                // 初始化表头，首列为"项目/年度"，后续添加所有排序后的年份
                var headers = new List<string> { "项目/年度" };
                headers.AddRange(sortedYears);

                // 初始化表格行数据列表
                var rows = new List<IReadOnlyList<string>>();

                // 遍历三个核心章节，依次生成每个章节的所有数据行
                foreach (var section in new[] { "投资成本", "费用", "效益" })
                {
                    // 先添加章节名称作为分隔行，该行列值为空
                    rows.Add(BuildRow(section, _ => "", sortedYears));

                    // 初始化当前章节的条目名称列表
                    var itemNames = new List<string>();
                    // 尝试从项目原始节点中提取当前章节的有效条目名称
                    if (project.TryGetObject(section) is JsonObject srcSec)
                    {
                        itemNames = srcSec.Select(k => (k.Key ?? "").Trim())
                            .Where(k => !string.IsNullOrWhiteSpace(k) && !IsIgnoredKey(k))
                            .ToList();
                    }
                    // 如果原始节点未提取到条目，尝试从经济分析表的节点中提取
                    if (itemNames.Count == 0 && econAnalysis?[section] is JsonObject econSec)
                    {
                        itemNames = econSec.Select(k => (k.Key ?? "").Trim())
                            .Where(k => !string.IsNullOrWhiteSpace(k) && !IsIgnoredKey(k))
                            .ToList();
                    }

                    // 遍历所有条目，生成每个条目的数据行
                    foreach (var item in itemNames)
                    {
                        // 获取处理后的条目显示名称
                        var displayName = GetDisplayItemName(item);
                        // 调用BuildRow生成当前条目的数据行，添加到行列表中
                        rows.Add(BuildRow(displayName, y => project.GetItemDisplayValue(section, item, y), sortedYears));
                    }
                    // 添加当前章节的合计行，标记章节结束
                    rows.Add(BuildRow(section + "合计", y => project.GetSectionTotalDisplay(section, y), sortedYears));
                }

                // 获取经济分析表的计算结果节点
                var econ = project.TryGetComputedObject("经济分析表");
                // 添加"经济流量"作为分隔行
                rows.Add(BuildRow("经济流量", _ => "", sortedYears));
                // 添加现金流行，从经济分析表中提取现金流数据
                rows.Add(BuildRow("现金流", y => econ?["经济流量"]?["现金流"] is JsonObject cash ? PickYearValue(cash, y) : "", sortedYears));
                // 添加净现值行，从经济分析表中提取净现值数据
                rows.Add(BuildRow("净现值", y => econ?["经济流量"]?["净现值"] is JsonObject npv ? PickYearValue(npv, y) : "", sortedYears));
                // 添加累计净现值行，从经济分析表中提取累计净现值数据
                rows.Add(BuildRow("累计净现值", y => econ?["经济流量"]?["累计净现值"] is JsonObject cumNpv ? PickYearValue(cumNpv, y) : "", sortedYears));

                // 将经济表转换为Markdown表格追加到文本中
                AppendTable(sb, headers, rows);
            }
        }

        // 分割线分隔，添加下一个三级标题：经济指标
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        sb.Append("### ");
        sb.Append(index++);
        sb.AppendLine("、经济指标");
        sb.AppendLine();
        {
            // 尝试获取经济指标节点和经济分析表节点
            var ind = ProjectResult.TryGetSection(project, "经济指标");
            var econ = ProjectResult.TryGetSection(project, "经济分析表");
            // 获取项目所有的年份列表
            var econYears = ProjectResult.GetAllYears(project).ToList();

            // 内部辅助方法：从多个候选键中尝试获取第一个非空的指标值，兼容不同的键名写法
            string Pick(params string[] keys)
            {
                // 优先从经济指标节点中查找，按传入的键顺序依次尝试
                if (ind is not null)
                {
                    foreach (var k in keys)
                    {
                        var v = Cell(ind[k]?.ToString() ?? "<>");
                        if (!string.IsNullOrWhiteSpace(v))
                            return v;
                    }
                }
                // 经济指标节点未找到时，尝试从经济分析表的累计净现值节点中查找
                foreach (var k in keys)
                {
                    var v = Cell(econ?["经济流量"]?["累计净现值"]?[k]?.ToString() ?? "<>");
                    if (!string.IsNullOrWhiteSpace(v))
                        return v;
                }
                // 如果仍未找到，尝试获取最后一个年份的值，兼容年份格式差异（带年/不带年）
                if (econYears.Count > 0)
                {
                    var last = econYears[^1];
                    var v = Cell(econ?["经济流量"]?["累计净现值"]?[last]?.ToString()
                                 ?? econ?["经济流量"]?["累计净现值"]?[AltYearKey(last)]?.ToString()
                                 ?? "<>");
                    if (!string.IsNullOrWhiteSpace(v))
                        return v;
                }
                // 所有尝试都失败，返回空字符串
                return "";
            }

            // 初始化经济指标表的表头：指标名称、指标数值
            var headers = new List<string> { "指标", "数值" };
            // 初始化表格行，添加核心经济指标：累计净现值、动态回收期、内部收益率、效费比
            var rows = new List<IReadOnlyList<string>>
            {
                new List<string> { "累计净现值(万元)", Pick("累计净现值", "累积净现值") },
                new List<string> { "动态回收期(年)", ind is null ? "" : Cell(ind["动态回收期"]?.ToString() ?? "<>") },
                new List<string> { "内部收益率(IRR,%)", ind is null ? "" : Cell((ind["内部收益率(IRR)"] ?? ind["折现率"])?.ToString() ?? "<>") },
                new List<string> { "效费比", ind is null ? "" : Cell(ind["效费比"]?.ToString() ?? "<>") }
            };
            // 将经济指标表转换为Markdown表格追加到文本中
            AppendTable(sb, headers, rows);
        }

        // 分割线分隔，添加最后一个三级标题：敏感性分析表
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append("### ");
        sb.Append(index++);
        sb.AppendLine("、敏感性分析表");
        sb.AppendLine();
        {
            // 定义敏感性分析的变化幅度因子：-20%到20%的五种场景
            var factors = new[] { "-20%", "-10%", "0%", "10%", "20%" };
            // 初始化表头，首列为"效益\费用"，后续添加所有变化幅度作为列
            var headers = new List<string> { "效益\\费用" };
            headers.AddRange(factors);

            // 初始化表格行数据列表
            var rows = new List<IReadOnlyList<string>>();
            // 遍历效益的变化幅度，生成每一行的数据
            foreach (var bf in factors)
            {
                // 初始化当前行，首列为当前效益的变化幅度
                var row = new List<string> { bf };
                // 遍历费用的变化幅度，生成当前行中每个列的单元格内容
                foreach (var cf in factors)
                {
                    // 获取敏感性分析的矩阵节点
                    var matrix = ProjectResult.TryGetSection(project, "敏感性分析");
                    // 获取当前效益+费用组合下的单元格节点
                    var cell = matrix?[bf + "(效益)"]?[cf + "(费用)"] as JsonObject;
                    // 提取单元格中的净现值，兼容"累积净现值"和"累计净现值"两种键名
                    var npv = Cell(cell?["累积净现值"]?.ToString() ?? cell?["累计净现值"]?.ToString() ?? "<>");
                    // 提取内部收益率，兼容"内部收益率(IRR)"和"折现率"两种键名
                    var irr = Cell((cell?["内部收益率(IRR)"] ?? cell?["折现率"])?.ToString() ?? "<>");
                    // 提取动态回收期
                    var pb = Cell(cell?["动态回收期"]?.ToString() ?? "<>");
                    // 提取效费比
                    var bc = Cell(cell?["效费比"]?.ToString() ?? "<>");
                    // 将所有指标用HTML换行符<br>拼接，作为当前单元格的内容，支持Markdown换行
                    row.Add($"累积净现值:{npv}<br>内部收益率(IRR):{irr}<br>动态回收期:{pb}<br>效费比:{bc}");
                }
                // 将当前行添加到行列表中
                rows.Add(row);
            }

            // 将敏感性分析表转换为Markdown表格追加到文本中
            AppendTable(sb, headers, rows);
        }

        // 所有表格生成完成，添加最后一个分割线，返回拼接好的所有Markdown文本
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        return sb.ToString();

        // 内部辅助方法：构建单行表格数据，首列为行名称，后续列为每个年份对应的值
        static IReadOnlyList<string> BuildRow(string name, Func<string, string> value, IReadOnlyList<string> years)
        {
            // 初始化当前行，首列为传入的行名称
            var row = new List<string> { name };
            // 遍历所有年份，调用value委托获取当前年份的值，添加到行中
            foreach (var y in years)
                row.Add(value(y));
            // 返回构建好的行数据
            return row;
        }
    }

    /// <summary>
    /// 构建文档生成的提示词：用于首次生成完整报告，传入项目数据、模板框架和token预算，生成符合大模型要求的提示文本
    /// </summary>
    /// <param name="project">当前项目的文档对象，包含所有项目计算数据</param>
    /// <param name="template">用户提供的Markdown模板骨架，作为报告生成的基础结构</param>
    /// <param name="tokenBudget">分配给当前提示词的总token限额，避免超出大模型上下文长度</param>
    /// <returns>拼接完成的完整提示词字符串，可直接传入大模型生成报告</returns>
    public static string BuildDocumentGeneratePrompt(ProjectDocument project, string template, int tokenBudget)
    {
        // 初始化StringBuilder，开始拼接提示词的基础角色和要求部分
        var sb = new StringBuilder()
            // 定义大模型的角色定位：工程经济评价报告的专业生成助手
            .AppendLine("你是工程经济评价报告生成助手。")
            // 明确输出格式要求：仅输出Markdown文本，禁止额外解释或对话内容
            .AppendLine("请严格输出 Markdown 文本，不要输出多余解释。")
            .AppendLine()
            // 标注后续内容的作用：用户提供的文档模板骨架，作为生成报告的结构参考
            .AppendLine("文档模板（Markdown骨架）：")
            // 用Markdown代码块包裹模板内容，避免与提示词自身的Markdown语法冲突
            .AppendLine("```md")
            // 处理模板空值，去除首尾空白后拼接，避免空模板出现多余空行
            .AppendLine((template ?? "").Trim())
            .AppendLine("```")
            .AppendLine();

        // 计算当前已拼接的基础提示词的token消耗量，用于后续分配表格内容的token额度
        var baseTokens = TokenEstimator.EstimateTokens(sb.ToString());
        // 计算分配给项目表格数据的token预算：预留500token给结尾提示，表格最低保障2000token
        var tablesBudget = Math.Max(2000, tokenBudget - baseTokens - 500);
        // 调用核心表格生成方法，生成包含所有项目计算数据的完整Markdown表格文本
        var fullTables = BuildProjectTablesMarkdown(project);
        // 对过长的表格文本做截断处理，确保总token不超过预算，截断时添加提示后缀说明
        var tablesForPrompt = TrimToTokenLimit(fullTables.Trim(), tablesBudget, "...(表格过长已截断，可在对话中指定需要的表格/年份继续补充)");

        // 拼接项目计算表格部分的提示词，标注表格内容的作用
        sb.AppendLine("项目计算表格（Markdown）：")
            // 同样用代码块包裹表格数据，避免语法冲突
            .AppendLine("```md")
            .AppendLine(tablesForPrompt)
            .AppendLine("```")
            .AppendLine();

        // 最后添加生成要求，明确大模型需要基于模板结构和表格数据生成完整报告
        sb.AppendLine("请基于模板结构与项目表格数据，生成完整报告。");
        // 返回拼接完成的所有提示词文本
        return sb.ToString();
    }

    /// <summary>
    /// 构建文档更新的提示词：用于修改已生成的报告，传入当前文档、修改指令和token预算，生成编辑提示
    /// </summary>
    /// <param name="project">当前项目的文档对象，包含最新的项目计算数据</param>
    /// <param name="currentMarkdown">用户已生成的当前完整Markdown报告文本</param>
    /// <param name="instruction">用户提出的具体修改要求，作为大模型的编辑依据</param>
    /// <param name="tokenBudget">分配给当前提示词的总token限额，避免超出大模型上下文长度</param>
    /// <returns>拼接完成的编辑提示词字符串，可直接传入大模型更新报告</returns>
    public static string BuildDocumentUpdatePrompt(ProjectDocument project, string currentMarkdown, string instruction, int tokenBudget)
    {
        // 先对当前文档做压缩处理，合并多余空行，减少不必要的token消耗
        var currentDoc = CompactMarkdownForPrompt((currentMarkdown ?? "").Trim());

        // 初始化StringBuilder，开始拼接编辑提示词的基础角色和要求部分
        var sb = new StringBuilder()
            // 定义大模型的角色定位：工程经济评价报告的专业编辑助手
            .AppendLine("你是工程经济评价报告编辑助手。")
            // 明确输出要求：必须返回完整的更新后全文，不能仅输出修改片段，禁止多余解释
            .AppendLine("请严格输出，更新后的完整 Markdown 文档全文，不要输出多余解释。")
            .AppendLine()
            // 标注后续内容的作用：当前需要修改的完整文档文本
            .AppendLine("当前文档：")
            // 用代码块包裹当前文档，避免语法冲突
            .AppendLine("```md")
            .AppendLine(currentDoc)
            .AppendLine("```")
            .AppendLine();

        // 计算基础提示词（角色、当前文档等固定内容）的token消耗量
        var baseTokens = TokenEstimator.EstimateTokens(sb.ToString());
        // 计算用户修改指令所占用的token数量
        var instructionTokens = TokenEstimator.EstimateTokens(instruction ?? "");
        // 计算剩余可分配给项目表格的token预算：预留800token做缓冲，不出现负数额度
        var tablesBudget = Math.Max(0, tokenBudget - baseTokens - instructionTokens - 800);
        // 仅当表格预算足够支撑2000token时才拼接表格内容，避免浪费额度
        if (tablesBudget >= 2000)
        {
            // 生成最新的完整项目计算表格文本，供大模型修改时参考最新数据
            var fullTables = BuildProjectTablesMarkdown(project);
            // 对过长的表格做截断处理，添加截断提示后缀
            var tablesForPrompt = TrimToTokenLimit(fullTables.Trim(), tablesBudget, "...(表格过长已截断)");
            // 拼接项目表格内容到提示词中
            sb.AppendLine("项目计算表格（Markdown）：")
              .AppendLine("```md")
              .AppendLine(tablesForPrompt)
              .AppendLine("```")
              .AppendLine();
        }

        // 拼接用户的修改要求，作为大模型执行编辑操作的核心依据
        sb.AppendLine("修改要求：");
        sb.AppendLine(instruction ?? "");
        // 返回拼接完成的所有编辑提示词文本
        return sb.ToString();
    }

    /// <summary>
    /// 文本截断工具方法：将输入文本按行截断到指定token限额内，末尾添加自定义后缀说明
    /// </summary>
    /// <param name="text">需要截断的原始文本，通常是过长的表格内容</param>
    /// <param name="maxTokens">允许使用的最大token数量，超出部分会被截断</param>
    /// <param name="suffix">截断后添加的提示后缀，用于告知用户文本被截断的原因</param>
    /// <returns>截断后符合token要求的文本，包含末尾的提示后缀</returns>
    private static string TrimToTokenLimit(string text, int maxTokens, string suffix)
    {
        // 空值安全处理：如果输入文本为空，直接转换为空字符串
        var t = text ?? "";
        // 极限情况处理：如果最大token限额小于等于0，直接返回后缀（无任何内容可保留）
        if (maxTokens <= 0)
            return suffix ?? "";
        // 如果原始文本的token数量已经在限额内，直接返回完整文本，无需截断
        if (TokenEstimator.EstimateTokens(t) <= maxTokens)
            return t;

        // 统一换行符格式：将Windows的\r\n转换为通用的\n，避免换行符处理异常
        var lines = t.Replace("\r\n", "\n").Split('\n');
        // 初始化StringBuilder，用于拼接截断后保留的文本内容
        var sb = new StringBuilder();
        // 逐行遍历原始文本的所有行，尝试将每一行添加到保留列表中
        foreach (var line in lines)
        {
            // 模拟添加当前行后的完整文本，用于计算新增后的token消耗量
            var candidate = sb.Length == 0 ? line : sb.ToString() + "\n" + line;
            // 如果添加当前行后超出token限额，立即终止遍历，不再添加后续行
            if (TokenEstimator.EstimateTokens(candidate) > maxTokens)
                break;
            // 如果不是第一行，先添加换行符分隔不同行
            if (sb.Length > 0)
                sb.Append('\n');
            // 添加当前行到保留的文本中
            sb.Append(line);
        }

        // 如果后缀不为空，将后缀添加到保留文本的末尾
        if (!string.IsNullOrWhiteSpace(suffix))
        {
            // 如果已有保留内容，先添加换行符，避免后缀和最后一行内容连在一起
            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append(suffix);
        }
        // 返回最终的截断文本
        return sb.ToString();
    }

    /// <summary>
    /// Markdown压缩工具方法：清理输入Markdown文本中的多余空行，减少不必要的token消耗
    /// </summary>
    /// <param name="markdown">需要压缩的原始Markdown文本，通常是用户已生成的完整报告</param>
    /// <returns>压缩后的Markdown文本，连续空行最多保留1个，其他多余空行全部删除</returns>
    private static string CompactMarkdownForPrompt(string markdown)
    {
        // 空值安全处理+统一换行符格式：将所有换行符转换为\n，避免跨平台问题
        var s = (markdown ?? "").Replace("\r\n", "\n");
        // 按换行符分割所有行，逐行处理
        var lines = s.Split('\n');
        // 初始化StringBuilder，用于拼接压缩后的文本
        var sb = new StringBuilder();
        // 计数器：记录当前连续出现的空行数量，用于控制空行保留数量
        var blank = 0;
        // 遍历所有原始行，执行压缩逻辑
        foreach (var raw in lines)
        {
            // 仅去除当前行的末尾空白，保留行首缩进（避免破坏Markdown的列表、引用等格式）
            var line = (raw ?? "").TrimEnd();
            // 判断当前行是否为空行（仅包含空白字符）
            if (string.IsNullOrWhiteSpace(line))
            {
                // 空行计数器加1
                blank++;
                // 如果连续空行超过1个，直接跳过当前空行，不添加到结果中
               if (blank > 1)
                    continue;
                // 如果是第一个空行，且已有内容，添加一个换行符保留一个空行
                if (sb.Length > 0)
                    sb.Append('\n');
                continue;
            }
            // 当前行不是空行，重置空行计数器
            blank = 0;
            // 如果不是第一行，先添加换行符分隔不同行
            if (sb.Length > 0)
                sb.Append('\n');
            // 添加当前行到压缩后的文本中
            sb.Append(line);
        }
        // 返回压缩完成的Markdown文本
        return sb.ToString();
    }
}
