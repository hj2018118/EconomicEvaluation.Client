using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using EconomicEvaluation.Client.Models;


namespace EconomicEvaluation.Client.ViewModels;

public partial class ChatTableViewModel : ObservableObject
{
    private readonly ProjectDocument? _project;

    [ObservableProperty]
    private ObservableCollection<TableViewModel> _tables = new();

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    public ChatTableViewModel(ProjectDocument? project)
    {
        _project = project;
    }

    public void LoadData()
    {
#if DEBUG
        var sw = System.Diagnostics.Stopwatch.StartNew();
#endif
        Tables.Clear();
        IsLoading = true;
        ErrorMessage = string.Empty;

        try
        {
            if (_project == null)
            {
                ErrorMessage = "未加载项目数据";
                return;
            }

            LoadInvestmentCostTable();
            LoadCostTable();
            LoadBenefitTable();
            LoadEconomicTable();
            LoadSensitivityAnalysisTable();
        }
        catch (System.Exception ex)
        {
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
#if DEBUG
            sw.Stop();
            System.Diagnostics.Debug.WriteLine($"[Perf] ChatTableViewModel.LoadData {sw.ElapsedMilliseconds} ms, tables={Tables.Count}");
#endif
        }
    }

    private void LoadInvestmentCostTable()
    {
        var table = new TableViewModel();
        table.Title = "投资成本";
        
        var years = GetYearsFromProjectResult("投资成本");
        if (years.Count == 0) return;

        table.Headers.Add("项目/年度");
        foreach (var year in years)
            table.Headers.Add(year);

        var items = ProjectResult.GetItemNames(_project, "投资成本");
        foreach (var item in items)
            AddItemSummaryRow(table, "投资成本", item, years, "");

        var totalRow = new TableRow { IsTotal = true };
        totalRow.Cells.Add("合计");
        for (int i = 0; i < years.Count; i++)
        {
            totalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, "投资成本", years[i])));
        }
        table.Rows.Add(totalRow);

        Tables.Add(table);

        foreach (var item in items)
            AddItemDetailTable("投资成本", item, years);
    }

    private void LoadCostTable()
    {
        var table = new TableViewModel();
        table.Title = "费用";
        
        var years = GetYearsFromProjectResult("费用");
        if (years.Count == 0) return;

        table.Headers.Add("项目/年度");
        foreach (var year in years)
            table.Headers.Add(year);

        var items = ProjectResult.GetItemNames(_project, "费用");
        foreach (var item in items)
            AddItemSummaryRow(table, "费用", item, years, "");

        var totalRow = new TableRow { IsTotal = true };
        totalRow.Cells.Add("合计");
        for (int i = 0; i < years.Count; i++)
        {
            totalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, "费用", years[i])));
        }
        table.Rows.Add(totalRow);

        Tables.Add(table);

        foreach (var item in items)
            AddItemDetailTable("费用", item, years);
    }

    private void LoadBenefitTable()
    {
        var table = new TableViewModel();
        table.Title = "效益";
        
        var years = GetYearsFromProjectResult("效益");
        if (years.Count == 0) return;

        table.Headers.Add("项目/年度");
        foreach (var year in years)
            table.Headers.Add(year);

        var items = ProjectResult.GetItemNames(_project, "效益");
        foreach (var item in items)
            AddItemSummaryRow(table, "效益", item, years, "");

        var totalRow = new TableRow { IsTotal = true };
        totalRow.Cells.Add("合计");
        for (int i = 0; i < years.Count; i++)
        {
            totalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, "效益", years[i])));
        }
        table.Rows.Add(totalRow);

        Tables.Add(table);

        foreach (var item in items)
            AddItemDetailTable("效益", item, years);
    }

    private void LoadCostBenefitCombinedTable()
    {
        var table = new TableViewModel();
        table.Title = "成本、费用及效益表";

        var years = GetAllYears();
        if (years.Count == 0) return;

        table.Headers.Add("项目/年度");
        foreach (var year in years)
            table.Headers.Add(year);

        var investTotalRow = new TableRow();
        investTotalRow.Cells.Add("投资成本合计");
        for (int i = 0; i < years.Count; i++)
        {
            investTotalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, "投资成本", years[i])));
        }
        table.Rows.Add(investTotalRow);

        var costTotalRow = new TableRow();
        costTotalRow.Cells.Add("费用合计");
        for (int i = 0; i < years.Count; i++)
        {
            costTotalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, "费用", years[i])));
        }
        table.Rows.Add(costTotalRow);

        var benefitTotalRow = new TableRow();
        benefitTotalRow.Cells.Add("效益合计");
        for (int i = 0; i < years.Count; i++)
        {
            benefitTotalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, "效益", years[i])));
        }
        table.Rows.Add(benefitTotalRow);

        Tables.Add(table);
    }

    private void LoadEconomicTable()
    {
        var table = new TableViewModel();
        table.Title = "经济表";

        var years = GetAllYears();
        if (years.Count == 0) return;

        table.Headers.Add("项目/年度");
        foreach (var year in years)
            table.Headers.Add(year);

        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            var sectionTitleRow = new TableRow();
            sectionTitleRow.Cells.Add(section);
            for (int i = 0; i < years.Count; i++)
                sectionTitleRow.Cells.Add("");
            table.Rows.Add(sectionTitleRow);

            var items = ProjectResult.GetItemNames(_project, section);
            foreach (var item in items)
                AddItemSummaryRow(table, section, item, years, "  ");

            var totalRow = new TableRow { IsTotal = true };
            totalRow.Cells.Add(section + "合计");
            for (int i = 0; i < years.Count; i++)
            {
                totalRow.Cells.Add(EmptyIfPlaceholder(ProjectResult.GetSectionTotalDisplay(_project, section, years[i])));
            }
            table.Rows.Add(totalRow);
        }

        var econ = ProjectResult.TryGetSection(_project, "经济分析表");
        if (econ != null)
        {
            var econTitleRow = new TableRow();
            econTitleRow.Cells.Add("经济流量");
            for (int i = 0; i < years.Count; i++)
                econTitleRow.Cells.Add("");
            table.Rows.Add(econTitleRow);

            var cashFlowRow = new TableRow();
            cashFlowRow.Cells.Add("  现金流");
            for (int i = 0; i < years.Count; i++)
            {
                cashFlowRow.Cells.Add(EmptyIfPlaceholder(econ["经济流量"]?["现金流"]?[years[i]]?.ToString() ??
                                                         econ["经济流量"]?["现金流"]?[AltYearKey(years[i])]?.ToString() ?? ""));
            }
            table.Rows.Add(cashFlowRow);

            var npvRow = new TableRow();
            npvRow.Cells.Add("  净现值");
            for (int i = 0; i < years.Count; i++)
            {
                npvRow.Cells.Add(EmptyIfPlaceholder(econ["经济流量"]?["净现值"]?[years[i]]?.ToString() ??
                                                    econ["经济流量"]?["净现值"]?[AltYearKey(years[i])]?.ToString() ?? ""));
            }
            table.Rows.Add(npvRow);

            var cumNpvRow = new TableRow();
            cumNpvRow.Cells.Add("  累计净现值");
            for (int i = 0; i < years.Count; i++)
            {
                cumNpvRow.Cells.Add(EmptyIfPlaceholder(econ["经济流量"]?["累计净现值"]?[years[i]]?.ToString() ??
                                                       econ["经济流量"]?["累计净现值"]?[AltYearKey(years[i])]?.ToString() ?? ""));
            }
            table.Rows.Add(cumNpvRow);
        }

        Tables.Add(table);
        LoadEconomicIndicatorTable();
    }

    private void LoadEconomicIndicatorTable()
    {
        var table = new TableViewModel();
        table.Title = "经济指标";

        table.Headers.Add("指标名称");
        table.Headers.Add("数值");

        var indicators = ProjectResult.TryGetSection(_project, "经济指标");
        if (indicators == null)
        {
            indicators = _project.TryGetObject("经济指标");
        }

        if (indicators != null)
        {
            AddTableRow(table, "累计净现值", EmptyIfPlaceholder(SafeGetNodeValue(indicators["累计净现值"])));
            AddTableRow(table, "动态回收期", EmptyIfPlaceholder(SafeGetNodeValue(indicators["动态回收期"])));
            AddTableRow(table, "内部收益率(IRR)", EmptyIfPlaceholder(SafeGetNodeValue(indicators["内部收益率(IRR)"])));
            AddTableRow(table, "效费比", EmptyIfPlaceholder(SafeGetNodeValue(indicators["效费比"])));
        }
        else
        {
            AddTableRow(table, "累计净现值", "");
            AddTableRow(table, "动态回收期", "");
            AddTableRow(table, "内部收益率(IRR)", "");
            AddTableRow(table, "效费比", "");
        }

        Tables.Add(table);
    }

    private void LoadSensitivityAnalysisTable()
    {
        var table = new TableViewModel();
        table.Title = "敏感性分析表";

        var matrix = ProjectResult.TryGetSection(_project, "敏感性分析");
        if (matrix == null)
        {
            matrix = _project.TryGetComputedObject("敏感性分析");
        }

        if (matrix == null) return;

        var factors = new[] { "-20%", "-10%", "0%", "10%", "20%" };

        table.Headers.Add("效益\\费用");
        foreach (var factor in factors)
            table.Headers.Add(factor);

        foreach (var bf in factors)
        {
            var row = new TableRow();
            row.Cells.Add(bf);
            foreach (var cf in factors)
            {
                var cell = matrix?[bf + "(效益)"]?[cf + "(费用)"] as JsonObject;
                var npv = SafeGetNodeValue(cell?["累积净现值"]) ?? SafeGetNodeValue(cell?["累计净现值"]) ?? "";
                var irr = SafeGetNodeValue(cell?["内部收益率(IRR)"]) ?? SafeGetNodeValue(cell?["折现率"]) ?? "";
                var pb = SafeGetNodeValue(cell?["动态回收期"]) ?? "";
                var bc = SafeGetNodeValue(cell?["效费比"]) ?? "";

                var npvDisplay = EmptyIfPlaceholder(npv);
                var irrDisplay = EmptyIfPlaceholder(irr);
                var pbDisplay = EmptyIfPlaceholder(pb);
                var bcDisplay = EmptyIfPlaceholder(bc);

                var displayValue = string.IsNullOrEmpty(npvDisplay) && string.IsNullOrEmpty(irrDisplay) &&
                                   string.IsNullOrEmpty(pbDisplay) && string.IsNullOrEmpty(bcDisplay)
                    ? "" : $"NPV:{npvDisplay}\nIRR:{irrDisplay}\n回收期:{pbDisplay}\n效费比:{bcDisplay}";
                row.Cells.Add(displayValue);
            }
            table.Rows.Add(row);
        }

        Tables.Add(table);
    }

    private List<string> GetYearsFromProjectResult(string section)
    {
        return ProjectResult.GetYearsByParam(_project, section).ToList();
    }

    private List<string> GetAllYears()
    {
        var years = new HashSet<string>(StringComparer.Ordinal);
        foreach (var y in ProjectResult.GetYearsByParam(_project, "投资成本")) years.Add(y);
        foreach (var y in ProjectResult.GetYearsByParam(_project, "费用")) years.Add(y);
        foreach (var y in ProjectResult.GetYearsByParam(_project, "效益")) years.Add(y);
        return years.OrderBy(y =>
        {
            if (int.TryParse(y.Replace("年", ""), out var yearNum))
                return yearNum;
            return int.MaxValue;
        }).ToList();
    }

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

    private static string EmptyIfPlaceholder(string? raw)
    {
        var t = (raw ?? "").Trim();
        return t == "<>" ? "" : t;
    }

    private static string AltYearKey(string y)
    {
        var s = (y ?? "").Trim();
        if (string.IsNullOrEmpty(s))
            return s;
        if (s.EndsWith("年"))
            return s[..^1];
        return s + "年";
    }

    private static string SafeGetNodeValue(JsonNode? node)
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

    private string GetValueFromProjectResult(string section, string itemName, string year)
    {
        if (_project == null)
            return "";

        return ProjectResult.GetItemDisplayValue(_project, section, itemName, year);
    }

    private void AddItemSummaryRow(TableViewModel table, string section, string itemName, IReadOnlyList<string> years, string itemPrefix)
    {
        if (_project == null)
            return;

        var row = new TableRow();
        row.Cells.Add(itemPrefix + GetDisplayItemName(itemName));
        for (int i = 0; i < years.Count; i++)
        {
            var value = GetValueFromProjectResult(section, itemName, years[i]);
            row.Cells.Add(EmptyIfPlaceholder(value));
        }
        table.Rows.Add(row);
    }

    private void AddItemDetailTable(string section, string itemName, IReadOnlyList<string> years)
    {
        if (_project == null)
            return;

        var table = new TableViewModel();
        table.Title = section + "-" + GetDisplayItemName(itemName);

        table.Headers.Add("项目/年度");
        foreach (var year in years)
            table.Headers.Add(year);

        var resultRow = new TableRow();
        resultRow.Cells.Add("计算结果");
        for (int i = 0; i < years.Count; i++)
            resultRow.Cells.Add(EmptyIfPlaceholder(GetValueFromProjectResult(section, itemName, years[i])));
        table.Rows.Add(resultRow);

        var paramNames = ProjectResult.GetParameterNames(_project, section, itemName);
        if (paramNames.Count > 0)
        {
            var byYear = years.Select(y => ProjectResult.GetParameters(_project, section, itemName, y)).ToList();
            foreach (var p in paramNames)
            {
                var row = new TableRow();
                row.Cells.Add(p);
                for (int i = 0; i < years.Count; i++)
                {
                    var dict = byYear[i];
                    dict.TryGetValue(p, out var v);
                    row.Cells.Add(EmptyIfPlaceholder(v));
                }
                table.Rows.Add(row);
            }
        }

        Tables.Add(table);
    }

    private static void AddTableRow(TableViewModel table, params string[] cells)
    {
        var row = new TableRow();
        foreach (var cell in cells)
        {
            row.Cells.Add(cell);
        }
        table.Rows.Add(row);
    }
}
