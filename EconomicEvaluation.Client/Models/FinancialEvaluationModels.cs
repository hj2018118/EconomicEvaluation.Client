using System.Collections.Generic;

namespace EconomicEvaluation.Client.Models;

/// <summary>
/// 项目财务评价输入数据（客户端本地计算载体，字段口径与 EconomicEvaluation.Server 对应）
/// </summary>
public class ProjectFinancialData
{
    /// <summary>项目计算期（年）</summary>
    public int ProjectLife { get; set; }

    /// <summary>投资期（年）</summary>
    public int InvestmentPeriod { get; set; }

    /// <summary>折现率（%），如 8 表示 8%</summary>
    public double DiscountRate { get; set; }

    /// <summary>年度现金流量列表</summary>
    public List<AnnualCashFlow> CashFlows { get; set; } = new();
}

/// <summary>
/// 单年现金流量
/// </summary>
public class AnnualCashFlow
{
    /// <summary>年份序号（从1开始）</summary>
    public int Year { get; set; }

    /// <summary>当年费用（万元），包括投资成本、维护费用等</summary>
    public double Costs { get; set; }

    /// <summary>当年效益（万元），包括运营成本降低、时间节约、事故减少等</summary>
    public double Benefits { get; set; }

    /// <summary>净现金流量 = 效益 - 费用</summary>
    public double NetCashFlow => Benefits - Costs;
}

/// <summary>
/// 财务评价计算结果
/// </summary>
public class FinancialEvaluationResult
{
    /// <summary>经济净现值 ENPV（万元）</summary>
    public double ENPV { get; set; }

    /// <summary>经济内部收益率 EIRR（%）</summary>
    public double EIRR { get; set; }

    /// <summary>效益费用比 B/C</summary>
    public double BenefitCostRatio { get; set; }

    /// <summary>投资回收期（年）</summary>
    public double PaybackPeriod { get; set; }

    /// <summary>项目是否经济可行</summary>
    public bool IsFeasible { get; set; }

    /// <summary>使用的折现率（%）</summary>
    public double DiscountRate { get; set; }

    /// <summary>年度现金流量明细</summary>
    public List<AnnualCashFlow> CashFlows { get; set; } = new();

    /// <summary>评价结论描述</summary>
    public string Conclusion { get; set; } = string.Empty;
}

/// <summary>
/// 敏感性分析结果
/// </summary>
public class SensitivityResult
{
    /// <summary>折现率变动百分比（如 -10 表示降低10%）</summary>
    public double Variation { get; set; }

    /// <summary>实际使用的折现率（%）</summary>
    public double DiscountRate { get; set; }

    /// <summary>经济净现值</summary>
    public double ENPV { get; set; }

    /// <summary>经济内部收益率（%）</summary>
    public double EIRR { get; set; }

    /// <summary>效益费用比</summary>
    public double BenefitCostRatio { get; set; }

    /// <summary>是否可行</summary>
    public bool IsFeasible { get; set; }
}