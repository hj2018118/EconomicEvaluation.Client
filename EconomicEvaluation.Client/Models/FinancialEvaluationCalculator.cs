using System;
using System.Collections.Generic;
using System.Globalization;

namespace EconomicEvaluation.Client.Models;

/// <summary>
/// 财务评价本地计算器：移植服务端 FinancialEvaluationService 算法（参照《公路建设项目经济评价方法与参数》建标[2010]106号），
/// 保证指标口径与原 AdminServer 财务评价页面一致；纯本地计算，离线可用，不发起 HTTP 请求。
/// </summary>
public static class FinancialEvaluationCalculator
{
    // 折现率键名回退清单，与 ProjectPrompt.GetBenchmarkRateRawEffective 保持一致
    private static readonly string[] DiscountRateKeys =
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
    };

    /// <summary>
    /// 执行完整的财务评价计算
    /// </summary>
    public static FinancialEvaluationResult Evaluate(ProjectFinancialData data)
    {
        if (data.CashFlows.Count == 0)
        {
            return new FinancialEvaluationResult
            {
                Conclusion = "无现金流量数据，无法进行评价。"
            };
        }

        // 全零现金流：费用与效益均为零时指标不适用，避免 EIRR 误报 100%
        double totalMagnitude = 0;
        foreach (var cf in data.CashFlows)
        {
            totalMagnitude += Math.Abs(cf.Costs) + Math.Abs(cf.Benefits);
        }
        if (totalMagnitude == 0)
        {
            return new FinancialEvaluationResult
            {
                Conclusion = "无有效现金流数据（费用与效益均为零），经济评价指标不适用。"
            };
        }

        double discountRate = data.DiscountRate / 100.0;

        double enpv = CalculateENPV(data.CashFlows, discountRate);
        double eirr = CalculateEIRR(data.CashFlows);
        double bcRatio = CalculateBenefitCostRatio(data.CashFlows, discountRate);
        double paybackPeriod = CalculatePaybackPeriod(data.CashFlows);

        // 可行性判断：ENPV >= 0 且 EIRR >= 折现率 且 B/C >= 1
        bool isFeasible = enpv >= 0 && eirr >= data.DiscountRate && bcRatio >= 1.0;

        string conclusion = BuildConclusion(enpv, eirr, bcRatio, paybackPeriod, data.DiscountRate, isFeasible);

        return new FinancialEvaluationResult
        {
            ENPV = Math.Round(enpv, 2),
            EIRR = Math.Round(eirr, 2),
            BenefitCostRatio = Math.Round(bcRatio, 4),
            PaybackPeriod = Math.Round(paybackPeriod, 1),
            IsFeasible = isFeasible,
            DiscountRate = data.DiscountRate,
            CashFlows = data.CashFlows,
            Conclusion = conclusion
        };
    }

    /// <summary>
    /// 计算经济净现值 ENPV = Σ (Bt - Ct) / (1 + is)^t
    /// </summary>
    private static double CalculateENPV(IEnumerable<AnnualCashFlow> cashFlows, double discountRate)
    {
        double npv = 0;
        foreach (var cf in cashFlows)
        {
            npv += cf.NetCashFlow / Math.Pow(1 + discountRate, cf.Year);
        }
        return npv;
    }

    /// <summary>
    /// 计算经济内部收益率 EIRR：使 ENPV = 0 的折现率。
    /// 复用 EconomicIndicatorCalculator 的二分法求解器，支持自动扩展求解区间，
    /// 避免 IRR 被错误钳位到 0% 或 100% 边界值。
    /// </summary>
    private static double CalculateEIRR(IEnumerable<AnnualCashFlow> cashFlows)
    {
        // 构造以第 0 期开头的期次序列（第 0 期现金流为 0），使索引与年份 t 对齐
        var flows = new List<double> { 0 };
        foreach (var cf in cashFlows)
        {
            flows.Add(cf.NetCashFlow);
        }

        if (EconomicIndicatorCalculator.TryCalculateInternalRateOfReturn(flows, out var irr))
        {
            return irr * 100; // 转换为百分比
        }

        // 无解（如各期净现金流始终为负）时回退 0
        return 0.0;
    }

    /// <summary>
    /// 计算效益费用比 B/C = Σ Bt/(1+is)^t ÷ Σ Ct/(1+is)^t
    /// </summary>
    private static double CalculateBenefitCostRatio(IEnumerable<AnnualCashFlow> cashFlows, double discountRate)
    {
        double presentBenefits = 0;
        double presentCosts = 0;

        foreach (var cf in cashFlows)
        {
            double discountFactor = Math.Pow(1 + discountRate, cf.Year);
            presentBenefits += cf.Benefits / discountFactor;
            presentCosts += cf.Costs / discountFactor;
        }

        if (presentCosts == 0)
        {
            return presentBenefits > 0 ? double.MaxValue : 0;
        }

        return presentBenefits / presentCosts;
    }

    /// <summary>
    /// 计算投资回收期：净收益抵偿全部投资所需时间。
    /// 累计净现金流量由负转正的当年采用线性插值：
    /// 回收期 = 出现正值的年份数 - 1 + 上一年累计净现金流量的绝对值 / 出现正值年份的净现金流量。
    /// </summary>
    private static double CalculatePaybackPeriod(IEnumerable<AnnualCashFlow> cashFlows)
    {
        double cumulative = 0; // 上一年末累计净现金流量（期初为 0）

        foreach (var cf in cashFlows)
        {
            double previous = cumulative;
            cumulative += cf.NetCashFlow;

            if (cumulative >= 0)
            {
                // 由负转正的当年：期内线性插值得到精确回收期
                if (previous < 0 && cf.NetCashFlow > 0)
                {
                    return (cf.Year - 1) + Math.Abs(previous) / cf.NetCashFlow;
                }

                // 边界情形（如首年累计即非负）：保持整年口径
                return cf.Year;
            }
        }

        // 项目计算期内未收回投资
        double lastYear = 0;
        foreach (var cf in cashFlows)
        {
            lastYear = cf.Year;
        }
        return lastYear + 1;
    }

    /// <summary>
    /// 敏感性分析：计算不同折现率变动（±10%、±20%、±30%）下的指标变化
    /// </summary>
    public static List<SensitivityResult> AnalyzeSensitivity(ProjectFinancialData data)
    {
        var results = new List<SensitivityResult>();
        double baseRate = data.DiscountRate;

        // 测试 ±10%, ±20%, ±30% 的折现率变动
        double[] variations = { -0.3, -0.2, -0.1, 0, 0.1, 0.2, 0.3 };

        foreach (var variation in variations)
        {
            var modifiedData = new ProjectFinancialData
            {
                ProjectLife = data.ProjectLife,
                InvestmentPeriod = data.InvestmentPeriod,
                DiscountRate = Math.Max(0.1, baseRate * (1 + variation)),
                CashFlows = data.CashFlows
            };

            var evalResult = Evaluate(modifiedData);

            results.Add(new SensitivityResult
            {
                Variation = variation * 100,
                DiscountRate = modifiedData.DiscountRate,
                ENPV = evalResult.ENPV,
                EIRR = evalResult.EIRR,
                BenefitCostRatio = evalResult.BenefitCostRatio,
                IsFeasible = evalResult.IsFeasible
            });
        }

        return results;
    }

    /// <summary>
    /// 从项目文档构建财务评价输入（参数提取 + 年度现金流量构建），
    /// 映射规则镜像服务端 ProjectController.BuildFinancialData：
    /// 费用 = 投资期内的投资成本合计 + 各年费用合计；效益 = 投资期之后的效益合计。
    /// </summary>
    public static bool TryBuildProjectFinancialData(ProjectDocument project, out ProjectFinancialData data, out string? error)
    {
        data = new ProjectFinancialData();
        error = null;

        // 提取项目计算期（回退默认 20 年）
        int projectLife = 20;
        if (project.TryGetEffectiveProjectInfoValue("项目计算期", out var lifeRaw) &&
            TryParseInt(lifeRaw, out var life) && life > 0)
        {
            projectLife = life;
        }

        // 提取投资期（回退默认 0 年）
        int investmentPeriod = 0;
        if (project.TryGetEffectiveProjectInfoValue("项目投资期", out var investRaw) &&
            TryParseInt(investRaw, out var invest) && invest >= 0)
        {
            investmentPeriod = invest;
        }

        // 提取折现率（按键名回退清单，回退默认社会折现率 8%）
        double discountRate = 8.0;
        foreach (var key in DiscountRateKeys)
        {
            if (project.TryGetEffectiveProjectInfoValue(key, out var rateRaw) &&
                TryParseDouble(rateRaw, out var rate))
            {
                discountRate = rate;
                break;
            }
        }

        // 提取项目起始年份：仅取项目信息「项目起始时间」，缺失即构建失败（分区静默跳过）
        int beginYear = 0;
        if (project.TryGetEffectiveProjectInfoValue("项目起始时间", out var beginRaw) &&
            TryParseInt(beginRaw, out var begin) && begin > 0)
        {
            beginYear = begin;
        }

        if (beginYear <= 0)
        {
            error = "项目信息不完整（缺少项目起始时间）";
            return false;
        }

        data.ProjectLife = projectLife;
        data.InvestmentPeriod = investmentPeriod;
        data.DiscountRate = discountRate;

        // 构建年度现金流量（年份序号 1..项目计算期，年键 = 项目起始时间 + i - 1）
        for (int i = 1; i <= projectLife; i++)
        {
            string yearKey = (beginYear + i - 1) + "年";

            double inv = ParseTotal(ProjectResult.GetSectionTotalDisplay(project, "投资成本", yearKey));
            double cost = ParseTotal(ProjectResult.GetSectionTotalDisplay(project, "费用", yearKey));
            double ben = ParseTotal(ProjectResult.GetSectionTotalDisplay(project, "效益", yearKey));

            data.CashFlows.Add(new AnnualCashFlow
            {
                Year = i,
                Costs = (i <= investmentPeriod ? inv : 0) + cost,
                Benefits = i > investmentPeriod ? ben : 0
            });
        }

        return true;
    }

    /// <summary>
    /// 构建评价结论（文案与服务端 FinancialEvaluationService.BuildConclusion 逐字一致）
    /// </summary>
    private static string BuildConclusion(double enpv, double eirr, double bcRatio, double paybackPeriod, double discountRate, bool isFeasible)
    {
        string feasibility = isFeasible ? "可行" : "不可行";
        string enpvCheck = enpv >= 0 ? "满足" : "不满足";
        string eirrCheck = eirr >= discountRate ? "满足" : "不满足";
        string bcCheck = bcRatio >= 1 ? "满足" : "不满足";
        // 现值费用为 0 时 B/C 为 double.MaxValue，与表格 FormatRatio 口径一致显示 ∞
        string bcDisplay = bcRatio >= 1e6 ? "∞" : bcRatio.ToString("F4");

        return $"经济净现值 ENPV = {enpv:F2} 万元（判别：ENPV >= 0，{enpvCheck}）；" +
               $"经济内部收益率 EIRR = {eirr:F2}%（对比社会折现率 {discountRate:F2}%，{eirrCheck}）；" +
               $"效益费用比 B/C = {bcDisplay}（判别：B/C >= 1，{bcCheck}）；" +
               $"投资回收期 = {paybackPeriod:F1} 年。" +
               $"结论：项目在国民经济评价口径下{feasibility}。";
    }

    // 章节合计显示值转数值，空值按 0 处理
    private static double ParseTotal(string display)
    {
        return TryParseDouble(display, out var v) ? v : 0;
    }

    private static bool TryParseInt(string? raw, out int value)
    {
        value = 0;
        var s = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(s) || string.Equals(s, "<>", StringComparison.Ordinal))
            return false;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseDouble(string? raw, out double value)
    {
        value = 0;
        var s = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(s) || string.Equals(s, "<>", StringComparison.Ordinal))
            return false;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}