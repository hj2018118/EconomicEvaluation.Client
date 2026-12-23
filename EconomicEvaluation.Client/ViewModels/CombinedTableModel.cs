using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.ViewModels;

public partial class CostBenefitViewModel : TableViewModel
{
    private List<string> _sortedYears = new();
    private ProjectDocument? _currentProject;

    public CostBenefitViewModel()
    {
        Title = "成本、费用及效益表";
    }

    public void LoadData(ProjectDocument? project)
    {
        _currentProject = project;
        ClearTable();
        
        if (project == null)
        {
            ErrorMessage = "未加载项目数据";
            return;
        }

        try
        {
            IsLoading = true;
            ErrorMessage = string.Empty;

            project.EnsureCustomItemsAreRemovable();

            _sortedYears = project.GetCostBenefitTableYearsForChat().ToList();

            if (_sortedYears.Count == 0)
            {
                ErrorMessage = "暂无可用年度数据";
                return;
            }

            Headers.Clear();
            Headers.Add("项目");
            foreach (var year in _sortedYears)
                Headers.Add(year);

            AddSectionRows(project, "投资成本", _sortedYears);
            AddSectionRows(project, "费用", _sortedYears);
            AddSectionRows(project, "效益", _sortedYears);
        }
        catch (System.Exception ex)
        {
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void AddSectionRows(ProjectDocument project, string section, System.Collections.Generic.List<string> years)
    {
        var itemNames = project.GetSectionItemNames(section);
        var resultSection = ProjectResult.TryGetSection(project, section);
        if (resultSection != null)
        {
            var merged = new HashSet<string>(itemNames, StringComparer.Ordinal);
            foreach (var kvp in resultSection)
            {
                var k = (kvp.Key ?? "").Trim();
                if (string.IsNullOrWhiteSpace(k) || string.Equals(k, "合计", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "prompt", StringComparison.OrdinalIgnoreCase))
                    continue;
                merged.Add(k);
            }
            itemNames = merged.ToList();
        }
        
        foreach (var itemName in itemNames)
        {
            var row = new TableRow { SectionName = section };
            var displayName = itemName.StartsWith("自定义_") ? GetDisplayItemName(itemName) : itemName;
            row.Cells.Add(displayName);
            row.OriginalItemName = itemName;
            foreach (var year in years)
            {
                var value = project.GetItemDisplayValue(section, itemName, year);
                row.Cells.Add(EmptyIfPlaceholder(value));
            }
            Rows.Add(row);
        }

        var totalRow = new TableRow { IsTotal = true, SectionName = section };
        totalRow.Cells.Add(section + "合计");
        foreach (var year in years)
        {
            var total = project.GetSectionTotalDisplay(section, year);
            totalRow.Cells.Add(EmptyIfPlaceholder(total));
        }
        Rows.Add(totalRow);
    }

    private static string AltYearKey(string y)
    {
        var s = (y ?? "").Trim();
        if (string.IsNullOrEmpty(s))
            return s;
        if (s.EndsWith("年", System.StringComparison.Ordinal))
            return s[..^1];
        return s + "年";
    }

    private static string EmptyIfPlaceholder(string? raw)
    {
        var t = (raw ?? "").Trim();
        return t == "<>" ? "" : t;
    }

    public bool CanAddItems => _currentProject != null;

    public bool AddCustomItem(string section, string itemName, out string errorMessage)
    {
        errorMessage = string.Empty;
        
        if (_currentProject == null)
        {
            errorMessage = "未加载项目数据";
            return false;
        }

        var trimmedName = (itemName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            errorMessage = "请输入子项名称";
            return false;
        }

        var existingItems = _currentProject.GetSectionItemNames(section);
        
        foreach (var item in existingItems)
        {
            string displayName = item;
            if (item.StartsWith("自定义_"))
            {
                displayName = GetDisplayItemName(item);
            }
            
            if (displayName.Equals(trimmedName, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = $"该章节下已存在名为 \"{trimmedName}\" 的子项，请修改名称";
                return false;
            }
        }

        var customName = $"自定义_{section}_{GetNextCustomIndex(section)}_{trimmedName}";
        _currentProject.AddItem(section, customName);
        LoadData(_currentProject);
        return true;
    }

    public string GetDisplayItemName(string itemName)
    {
        if (!itemName.StartsWith("自定义_"))
            return itemName;

        var parts = itemName.Split('_');
        if (parts.Length >= 4)
        {
            return string.Join("_", parts, 3, parts.Length - 3);
        }
        return itemName;
    }

    public void RemoveCustomItem(string section, string itemName)
    {
        if (_currentProject == null)
            return;

        if (CanDeleteItem(section, itemName))
        {
            _currentProject.RemoveItem(section, itemName);
            LoadData(_currentProject);
        }
    }

    public bool CanDeleteItem(string? section, string? itemName)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            return false;

        if (_currentProject != null && !string.IsNullOrWhiteSpace(section))
            return _currentProject.IsItemRemovable(section, itemName);

        return itemName.StartsWith("自定义_", StringComparison.Ordinal);
    }

    private int GetNextCustomIndex(string section)
    {
        if (_currentProject == null)
            return 1;

        var items = _currentProject.GetSectionItemNames(section);
        var maxIndex = 0;
        
        foreach (var item in items)
        {
            if (item.StartsWith($"自定义_{section}_"))
            {
                var prefixLen = $"自定义_{section}_".Length;
                var remainder = item[prefixLen..];
                var underscoreIdx = remainder.IndexOf('_');
                if (underscoreIdx > 0 && int.TryParse(remainder[..underscoreIdx], out var index))
                {
                    maxIndex = Math.Max(maxIndex, index);
                }
            }
        }
        
        return maxIndex + 1;
    }

    public void RecalculateAll()
    {
        if (_currentProject != null)
        {
            _currentProject.RecalculateAll();
            LoadData(_currentProject);
        }
    }

    public List<string> GetYears()
    {
        return _sortedYears.ToList();
    }

    public void SaveItemValue(string section, string itemName, string year, string? value)
    {
        if (_currentProject == null)
            return;

        var finalValue = value ?? "";
        _currentProject.TrySetParameter(section, itemName, year, "值", finalValue);
        _currentProject.SyncParameterToProjectResult(section, itemName, year, "值", finalValue);
    }
}

// 经济视图模型分部类，继承自表格视图模型基类
public partial class EconomicViewModel : TableViewModel
{
    // 经济视图模型构造函数
    public EconomicViewModel()
    {
        // 设置页面标题为"经济表"
        Title = "经济表";
    }

    // 获取自定义项的显示名称
    private string GetDisplayItemName(string itemName)
    {
        if (!itemName.StartsWith("自定义_"))
            return itemName;

        var parts = itemName.Split('_');
        if (parts.Length >= 4)
        {
            return string.Join("_", parts, 3, parts.Length - 3);
        }
        return itemName;
    }

    // 加载项目数据到经济表格的方法，接收可空的项目文档对象
    public void LoadData(ProjectDocument? project)
    {
        // 清空表格原有数据
        ClearTable();
        
        // 判断项目对象是否为空，若为空则设置错误信息并返回
        if (project == null)
        {
            ErrorMessage = "未加载项目数据";
            return;
        }

        // 开启异常捕获，处理数据加载过程中的异常
        try
        {
            // 设置加载状态为true，显示加载中
            IsLoading = true;
            // 清空之前的错误信息
            ErrorMessage = string.Empty;

            // 获取经济分析表所需的年度列表并转换为List - 只从项目结果的参数中读取
            var years = new HashSet<string>(StringComparer.Ordinal);
            foreach (var y in ProjectResult.GetYearsByParam(project, "投资成本")) years.Add(y);
            foreach (var y in ProjectResult.GetYearsByParam(project, "费用")) years.Add(y);
            foreach (var y in ProjectResult.GetYearsByParam(project, "效益")) years.Add(y);
            var sortedYears = years.OrderBy(y => {
                if (int.TryParse(y.Replace("年", ""), out var yearNum))
                    return yearNum;
                return int.MaxValue;
            }).ToList();
            if (sortedYears.Count == 0)
            {
                ErrorMessage = "暂无可用年度数据";
                return;
            }

            // 添加表头第一列，用于标识行名称为"项目/年度"
            Headers.Add("项目/年度");
            // 遍历所有年度，将每个年度依次添加为表头列
            foreach (var year in sortedYears)
                Headers.Add(year);

            // 遍历三个核心业务板块：投资成本、费用、效益，分别构建表格行数据
            foreach (var section in new[] { "投资成本", "费用", "效益" })
            {
                // 添加板块标题行，该行年度列无数据，传入空字符串委托
                AddDataRow(BuildRow(section, _ => "", sortedYears));
                // 遍历当前板块下的所有明细项目，为每个项目构建数据行
                foreach (var item in project.GetSectionItemNames(section))
                {
                    var displayName = GetDisplayItemName(item);
                    // 调用BuildRow构建明细行，通过项目方法获取每个年度的显示值
                    AddDataRow(BuildRow(displayName, y => project.GetItemDisplayValue(section, item, y), sortedYears));
                }
                // 添加当前板块的合计行，获取该板块在每个年度的汇总显示值
                AddDataRow(BuildRow(section + "合计", y => project.GetSectionTotalDisplay(section, y), sortedYears));
            }

            var econ = project.TryGetComputedObject("经济分析表");

            string SafeGetNodeValue(JsonNode? node)
            {
                if (node is null)
                    return "";
                if (node is JsonObject jsonObj)
                {
                    if (jsonObj.ContainsKey("值"))
                    {
                        var t = (jsonObj["值"]?.ToString() ?? "").Trim();
                        return t == "<>" ? "" : t;
                    }
                    if (jsonObj.Count == 1)
                    {
                        var first = jsonObj.First();
                        var t = (first.Value?.ToString() ?? "").Trim();
                        return t == "<>" ? "" : t;
                    }
                    return "";
                }
                var raw = (node.ToString() ?? "").Trim();
                return raw == "<>" ? "" : raw;
            }

            AddDataRow(BuildRow("经济流量", _ => "", sortedYears));
            AddDataRow(BuildRow("现金流", y => SafeGetNodeValue(econ?["经济流量"]?["现金流"]?[y]) ??
                                   SafeGetNodeValue(econ?["经济流量"]?["现金流"]?[AltYearKey(y)]) ?? "", sortedYears));
            AddDataRow(BuildRow("净现值", y => SafeGetNodeValue(econ?["经济流量"]?["净现值"]?[y]) ??
                                  SafeGetNodeValue(econ?["经济流量"]?["净现值"]?[AltYearKey(y)]) ?? "", sortedYears));
            AddDataRow(BuildRow("累计净现值", y => SafeGetNodeValue(econ?["经济流量"]?["累计净现值"]?[y]) ??
                                       SafeGetNodeValue(econ?["经济流量"]?["累计净现值"]?[AltYearKey(y)]) ?? "", sortedYears));
        }
        // 捕获数据加载过程中发生的所有异常
        catch (System.Exception ex)
        {
            // 设置错误信息，将异常消息拼接进去，方便排查问题
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
        // 无论加载成功还是失败，都会执行的finally代码块
        finally
        {
            // 将加载状态设置为false，关闭加载动画
            IsLoading = false;
        }
    }

    /// <summary>
    /// 处理年度键格式转换的静态方法，兼容"2024"和"2024年"两种格式
    /// </summary>
    /// <param name="y">输入的原始年度字符串</param>
    /// <returns>转换后的互补格式年度字符串</returns>
    private static string AltYearKey(string y)
    {
        // 处理空值输入并去除首尾空白字符，null值转为空字符串后再做 Trim 处理
        var s = (y ?? "").Trim();
        // 如果处理后的字符串为空，直接返回空字符串，不做后续转换
        if (string.IsNullOrEmpty(s))
            return s;
        // 判断处理后的字符串是否以"年"字结尾，如果是则去掉末尾的"年"字，返回纯数字年份
        if (s.EndsWith("年", System.StringComparison.Ordinal))
            return s[..^1];
        // 如果字符串不以"年"字结尾，在末尾添加"年"字，返回带中文后缀的年份
        return s + "年";
    }

    /// <summary>
    /// 构建表格行数据的通用方法，将行名称和各年度数据拼接为字符串数组
    /// </summary>
    /// <param name="name">当前行的显示名称（如指标名称、项目名称）</param>
    /// <param name="value">根据年度字符串获取对应单元格值的委托方法</param>
    /// <param name="years">当前表格包含的所有年度列表</param>
    /// <returns>拼接完成的行数据字符串数组，可直接添加到表格数据源</returns>
    private string[] BuildRow(string name, System.Func<string, string> value, List<string> years)
    {
        // 初始化行数据列表，第一个元素存入当前行的名称
        var row = new List<string> { name };
        // 遍历所有年度，依次调用取值委托获取每个年度对应的单元格值，添加到行列表中
        foreach (var y in years)
            row.Add(value(y));
        // 将行数据列表转换为数组返回，符合表格数据源的格式要求
        return row.ToArray();
    }
}

public partial class EconomicIndicatorViewModel : TableViewModel
{
    // 财务评价结论文本（含可行性判断），供经济表模块在指标表下方全宽展示
    public string? FinancialConclusionText { get; private set; }

    public EconomicIndicatorViewModel()
    {
        Title = "经济指标";
    }

    public void LoadData(ProjectDocument? project)
    {
        ClearTable();
        FinancialConclusionText = null;

        if (project == null)
        {
            ErrorMessage = "未加载项目数据";
            return;
        }

        try
        {
            IsLoading = true;
            ErrorMessage = string.Empty;

            Headers.Add("指标名称");
            Headers.Add("计算结果");

            // 按项目「评价类型」区分分区标题；财务与国民经济两类项目均仅显示本地计算的指标表
            var evaluationType = (project.TryGetEffectiveProjectInfoValue("评价类型", out var evalRaw) ? evalRaw : "").Trim();
            var sectionTitle = evaluationType == "国民经济评价" ? "国民经济评价" : "财务评价";

            // 追加评价分区（本地计算），构建失败时静默跳过
            AppendFinancialEvaluationSection(project, sectionTitle);
        }
        catch (System.Exception ex)
        {
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    // 追加评价分区：本地计算 ENPV/EIRR/B/C/回收期 四指标并记录结论文本
    private void AppendFinancialEvaluationSection(ProjectDocument project, string sectionTitle)
    {
        try
        {
            if (!FinancialEvaluationCalculator.TryBuildProjectFinancialData(project, out var data, out _))
                return;

            var result = FinancialEvaluationCalculator.Evaluate(data);

            AddDataRow(sectionTitle, "");
            AddDataRow("经济净现值 ENPV（万元）", result.ENPV.ToString("F2"));
            AddDataRow("经济内部收益率 EIRR（%）", result.EIRR.ToString("F2"));
            AddDataRow("效益费用比 B/C", FormatRatio(result.BenefitCostRatio));
            AddDataRow("投资回收期（年）", result.PaybackPeriod.ToString("F1"));

            FinancialConclusionText = result.Conclusion;
        }
        catch
        {
            // 计算失败时不追加分区，保持原指标表可用
        }
    }

    // 效益费用比展示格式化：现值费用为 0 时服务端口径返回 double.MaxValue，展示为 ∞
    private static string FormatRatio(double ratio)
    {
        return ratio >= 1e6 ? "∞" : ratio.ToString("F4");
    }

    private void AddDataRow(string indicatorName, string value)
    {
        var row = new TableRow();
        row.Cells.Add(indicatorName);
        row.Cells.Add(EmptyIfPlaceholder(value));
        Rows.Add(row);
    }

    private static string EmptyIfPlaceholder(string? raw)
    {
        var t = (raw ?? "").Trim();
        return t == "<>" ? "" : t;
    }
}

// 敏感性分析视图模型分部类，继承自表格视图模型基类
public partial class SensitivityViewModel : TableViewModel
{
    // 敏感性分析视图模型构造函数
    public SensitivityViewModel()
    {
        // 设置页面标题为"敏感性分析表"
        Title = "敏感性分析表";
    }

    // 加载项目数据到敏感性分析表格的方法，接收可空的项目文档对象
    public void LoadData(ProjectDocument? project)
    {
        // 清空表格原有数据
        ClearTable();
        
        // 判断项目对象是否为空，若为空则设置错误信息并返回
        if (project == null)
        {
            ErrorMessage = "未加载项目数据";
            return;
        }

        // 开启异常捕获，处理数据加载过程中的异常
        try
        {
            // 设置加载状态为true，显示加载中
            IsLoading = true;
            // 清空之前的错误信息
            ErrorMessage = string.Empty;

            // 定义敏感性分析的变动幅度数组，包含从-20%到+20%的五级变化率
            var factors = new[] { "-20%", "-10%", "0%", "10%", "20%" };

            // 添加表头第一列，行列为效益变动率，列表头为费用变动率，标识交叉分析维度
            Headers.Add("效益\\费用");
            // 遍历所有变动幅度，将每个幅度添加为表头列
            foreach (var factor in factors)
                Headers.Add(factor);

            // 从项目中尝试获取名为"敏感性分析"的计算对象，存储二维分析矩阵数据
            var matrix = project.TryGetComputedObject("敏感性分析");

            // 辅助方法：安全获取数值，避免返回JSON字符串
            string SafeGetSensitivityValue(JsonNode? node)
            {
                if (node is null)
                    return "";
                if (node is JsonObject jsonObj)
                {
                    if (jsonObj.ContainsKey("值"))
                    {
                        var t = (jsonObj["值"]?.ToString() ?? "").Trim();
                        return t == "<>" ? "" : t;
                    }
                    if (jsonObj.Count == 1)
                    {
                        var first = jsonObj.First();
                        var t = (first.Value?.ToString() ?? "").Trim();
                        return t == "<>" ? "" : t;
                    }
                    return "";
                }
                var raw = (node.ToString() ?? "").Trim();
                return raw == "<>" ? "" : raw;
            }

            // 遍历所有效益变动幅度，构建表格行（行代表效益的变动比例）
            foreach (var bf in factors)
            {
                // 初始化行数据列表，第一个元素为当前行的效益变动幅度
                var rowCells = new List<string> { bf };
                // 遍历所有费用变动幅度，构建表格单元格（列代表费用的变动比例）
                foreach (var cf in factors)
                {
                    // 从分析矩阵中获取当前效益+费用组合对应的单元格数据，转换为JSON对象
                    var cell = matrix?[bf + "(效益)"]?[cf + "(费用)"] as System.Text.Json.Nodes.JsonObject;
                    // 获取累积净现值，兼容"累积净现值"和"累计净现值"两种键名，无数据则返回空字符串
                    var npv = SafeGetSensitivityValue(cell?["累积净现值"]) ?? SafeGetSensitivityValue(cell?["累计净现值"]) ?? "";
                    // 获取内部收益率，兼容"内部收益率(IRR)"和"折现率"两种键名，无数据则返回空字符串
                    var irr = SafeGetSensitivityValue(cell?["内部收益率(IRR)"]) ?? SafeGetSensitivityValue(cell?["折现率"]) ?? "";
                    // 获取动态回收期，无数据则返回空字符串
                    var pb = SafeGetSensitivityValue(cell?["动态回收期"]) ?? "";
                    // 获取效费比，无数据则返回空字符串
                    var bc = SafeGetSensitivityValue(cell?["效费比"]) ?? "";
                    // 将四个核心指标拼接为换行显示的字符串，添加到当前行的单元格中，空值不显示
                    var npvDisplay = EmptyIfPlaceholder(npv);
                    var irrDisplay = EmptyIfPlaceholder(irr);
                    var pbDisplay = EmptyIfPlaceholder(pb);
                    var bcDisplay = EmptyIfPlaceholder(bc);
                    var displayValue = string.IsNullOrEmpty(npvDisplay) && string.IsNullOrEmpty(irrDisplay) && 
                                       string.IsNullOrEmpty(pbDisplay) && string.IsNullOrEmpty(bcDisplay) 
                        ? "" : $"NPV:{npvDisplay}\nIRR:{irrDisplay}\n回收期:{pbDisplay}\n效费比:{bcDisplay}";
                    rowCells.Add(displayValue);
                }
                // 将构建完成的当前行数据添加到表格数据源中
                AddDataRow(rowCells.ToArray());
            }
        }
        // 捕获数据加载过程中发生的所有异常
        catch (System.Exception ex)
        {
            // 设置错误信息，将异常消息拼接进去，方便排查问题
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
        // 无论加载成功还是失败，都会执行的finally代码块
        finally
        {
            // 将加载状态设置为false，关闭加载动画
            IsLoading = false;
        }
    }

    private static string EmptyIfPlaceholder(string? raw)
    {
        var t = (raw ?? "").Trim();
        return t == "<>" ? "" : t;
    }
}

// 折现率敏感性分析视图模型分部类，继承自表格视图模型基类
public partial class DiscountRateSensitivityViewModel : TableViewModel
{
    // 敏感性分析结果列表，供折线图控件取数
    public List<SensitivityResult>? SensitivityResults { get; private set; }

    // 折现率敏感性分析视图模型构造函数
    public DiscountRateSensitivityViewModel()
    {
        // 设置页面标题为"折现率敏感性分析"
        Title = "折现率敏感性分析";
    }

    // 加载项目数据到折现率敏感性分析表格的方法，接收可空的项目文档对象
    public void LoadData(ProjectDocument? project)
    {
        // 清空表格原有数据
        ClearTable();
        SensitivityResults = null;

        // 判断项目对象是否为空，若为空则显示错误提示并返回
        if (project == null)
        {
            ErrorMessage = "未加载项目数据";
            return;
        }

        try
        {
            IsLoading = true;
            ErrorMessage = string.Empty;

            // 从项目文档构建财务评价输入，失败时提示错误信息
            if (!FinancialEvaluationCalculator.TryBuildProjectFinancialData(project, out var data, out var error))
            {
                ErrorMessage = error ?? "无法构建财务评价数据";
                return;
            }

            // 本地计算折现率变动 ±10%/±20%/±30% 下的指标变化
            var results = FinancialEvaluationCalculator.AnalyzeSensitivity(data);
            SensitivityResults = results;

            // 添加表头列
            Headers.Add("折现率变动");
            Headers.Add("实际折现率（%）");
            Headers.Add("ENPV（万元）");
            Headers.Add("EIRR（%）");
            Headers.Add("B/C");
            Headers.Add("可行性");

            // 遍历各变动档构建数据行
            foreach (var s in results)
            {
                var row = new TableRow();
                // 基准档（变动为 0）首列追加"（基准）"标记
                row.Cells.Add(Math.Abs(s.Variation) < 0.01 ? "0%（基准）" : FormatVariation(s.Variation));
                row.Cells.Add(s.DiscountRate.ToString("F2"));
                row.Cells.Add(s.ENPV.ToString("F2"));
                row.Cells.Add(s.EIRR.ToString("F2"));
                row.Cells.Add(FormatRatio(s.BenefitCostRatio));
                row.Cells.Add(s.IsFeasible ? "可行" : "不可行");
                Rows.Add(row);
            }
        }
        catch (System.Exception ex)
        {
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
        finally
        {
            // 将加载状态设置为false，关闭加载动画
            IsLoading = false;
        }
    }

    // 折现率变动格式化：+10% / -20%
    private static string FormatVariation(double variation)
    {
        return (variation >= 0 ? "+" : "") + variation.ToString("F0") + "%";
    }

    // 效益费用比展示格式化：现值费用为 0 时展示为 ∞
    private static string FormatRatio(double ratio)
    {
        return ratio >= 1e6 ? "∞" : ratio.ToString("F4");
    }
}
