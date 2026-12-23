using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace EconomicEvaluation.Client.Models;

public static class EconomicIndicatorCalculator
{
    /// <summary>
    /// 计算净现值（NPV），将未来各期现金流按照贴现率折现到当前时刻的累计价值
    /// </summary>
    /// <param name="cashFlows">各期现金流序列，索引0代表第0期（当前时刻）的现金流，后续索引依次对应第1、2...期的现金流</param>
    /// <param name="discountRate">贴现率，用于计算资金的时间价值，必须大于-1以避免除以零或负数分母的问题</param>
    /// <returns>计算得到的净现值结果</returns>
    /// <exception cref="ArgumentOutOfRangeException">当贴现率小于等于-1时抛出参数异常</exception>
    public static double CalculateNetPresentValue(IReadOnlyList<double> cashFlows, double discountRate)
    {
        // 如果现金流序列为空，直接返回0，无任何资金流动的情况下净现值为0
        if (cashFlows.Count == 0)
            return 0;
        // 校验贴现率合法性：贴现率必须大于-1，否则1+discountRate会小于等于0，导致幂运算分母无效
        if (discountRate <= -1)
            throw new ArgumentOutOfRangeException(nameof(discountRate), "discountRate must be > -1.");

        // 初始化净现值总和，用于累加各期折现后的现金流
        var sum = 0d;
        // 遍历每一期的现金流，逐期计算现值并累加
        for (var t = 0; t < cashFlows.Count; t++)
        {
            // 第t期现金流的现值计算公式：当期现金流 / (1+贴现率)^t
            // t=0时，分母为1，当前时刻的现金流不需要折现，直接计入总和
            sum += cashFlows[t] / Math.Pow(1 + discountRate, t);
        }
        // 返回累计计算得到的总净现值
        return sum;
    }

    /// <summary>
    /// 计算每期折现后的现金流，将各期现金流按照贴现率分别折现到当前时刻
    /// </summary>
    /// <param name="cashFlows">各期现金流序列，索引0代表第0期（当前时刻）的现金流，后续索引依次对应第1、2...期的现金流</param>
    /// <param name="discountRate">贴现率，用于计算资金的时间价值，必须大于-1以避免除以零或负数分母的问题</param>
    /// <returns>返回与输入现金流长度相同的数组，每个元素为对应期数折现后的现金流</returns>
    /// <exception cref="ArgumentOutOfRangeException">当贴现率小于等于-1时抛出参数异常</exception>
    public static IReadOnlyList<double> CalculateDiscountedCashFlows(IReadOnlyList<double> cashFlows, double discountRate)
    {
        // 如果输入的现金流序列为空，直接返回空数组，无任何资金流动时无折现结果
        if (cashFlows.Count == 0)
            return Array.Empty<double>();
        // 校验贴现率合法性：贴现率必须大于-1，否则1+discountRate会小于等于0，导致幂运算分母无效
        if (discountRate <= -1)
            throw new ArgumentOutOfRangeException(nameof(discountRate), "discountRate must be > -1.");

        // 创建与输入现金流长度相同的数组，用于存储每期折现后的结果
        var arr = new double[cashFlows.Count];
        // 遍历每一期的现金流，逐期计算现值
        for (var t = 0; t < cashFlows.Count; t++)
        {
            // 第t期现金流的现值计算公式：当期现金流 / (1+贴现率)^t
            // t=0时，分母为1，当前时刻的现金流不需要折现，直接存入数组
            arr[t] = cashFlows[t] / Math.Pow(1 + discountRate, t);
        }
        // 返回存储了所有期折现后现金流的数组
        return arr;
    }

    /// <summary>
    /// 计算累计折现现金流，返回各期期末的累计折现后价值，用于直观展示资金随时间的累计变化
    /// </summary>
    /// <param name="cashFlows">各期现金流序列，索引0代表第0期（当前时刻）的现金流，后续索引依次对应第1、2...期的现金流</param>
    /// <param name="discountRate">贴现率，用于计算资金的时间价值，必须大于-1以避免除以零或负数分母的问题</param>
    /// <returns>返回与输入现金流长度相同的数组，每个元素为对应期数期末的累计折现现金流</returns>
    public static IReadOnlyList<double> CalculateCumulativeDiscountedCashFlows(IReadOnlyList<double> cashFlows, double discountRate)
    {
        // 如果输入的现金流序列为空，直接返回空数组，无任何资金流动时无累计结果
        if (cashFlows.Count == 0)
            return Array.Empty<double>();

        // 先调用折现现金流计算方法，获取每期单独折现后的现金流结果
        var discounted = CalculateDiscountedCashFlows(cashFlows, discountRate);
        // 创建与折现现金流数组长度相同的数组，用于存储累计值
        var cum = new double[discounted.Count];
        // 初始化累加器，用于从第一期开始逐步累加折现后的现金流
        var acc = 0d;
        // 遍历每一期的折现后现金流，累加计算累计值
        for (var i = 0; i < discounted.Count; i++)
        {
            // 将当前期的折现现金流加入累加器
            acc += discounted[i];
            // 将当前的累加结果存入累计数组的对应位置，记录该期期末的累计值
            cum[i] = acc;
        }
        // 返回存储了所有期累计折现现金流的数组
        return cum;
    }

    /// <summary>
    /// 尝试计算动态投资回收期（折现回收期），即累计折现现金流由负转正的时间点
    /// </summary>
    /// <param name="cashFlows">各期现金流序列，索引0为第0期（当前），后续索引对应第1、2...期</param>
    /// <param name="discountRate">贴现率，需大于-1以保证计算合法</param>
    /// <param name="paybackPeriod">输出的动态回收期，计算失败时为0</param>
    /// <returns>成功计算出回收期返回true，输入无效或始终无法收回成本返回false</returns>
    public static bool TryCalculateDynamicPaybackPeriod(IReadOnlyList<double> cashFlows, double discountRate, out double paybackPeriod)
    {
        // 初始化回收期为默认值0
        paybackPeriod = 0;
        // 如果现金流序列为空，输入无效，返回失败
        if (cashFlows.Count == 0)
            return false;
        // 校验贴现率合法性，贴现率必须大于-1，否则返回失败
        if (discountRate <= -1)
            return false;

        // 调用累计折现现金流计算方法，获取各期期末的累计折现值
        var cum = CalculateCumulativeDiscountedCashFlows(cashFlows, discountRate);
        // 如果累计折现现金流数组为空，计算失败，返回false
        if (cum.Count == 0)
            return false;
        // 如果第0期（当前）的累计折现现金流已经大于等于0，说明初始时刻就已收回成本
        if (cum[0] >= 0)
        {
            // 回收期为0，直接返回成功
            paybackPeriod = 0;
            return true;
        }

        // 从第1期开始遍历所有累计折现现金流，寻找累计值由负转正的时间点
        for (var t = 1; t < cum.Count; t++)
        {
            // 如果当前期的累计折现现金流仍为负，说明还未收回成本，继续遍历下一期
            if (cum[t] < 0)
                continue;

            // 获取前一期期末的累计折现现金流（负值）
            var prev = cum[t - 1];
            // 获取当前期期末的累计折现现金流（正值）
            var curr = cum[t];
            // 处理边界情况：如果前后两期的累计值几乎相等，避免除以零，直接返回整期数
            if (Math.Abs(curr - prev) < 1e-12)
            {
                paybackPeriod = t;
                return true;
            }

            // 线性插值计算在当前期内收回成本的具体时间点：(0 - 前一期累计值)/(当前累计值-前一期累计值)
            var frac = (0 - prev) / (curr - prev);
            // 回收期=前一期的期数 + 插值得到的当期内比例，将比例限制在0-1之间保证逻辑合法
            paybackPeriod = (t - 1) + Math.Clamp(frac, 0, 1);
            return true;
        }

        // 遍历完所有期后累计折现现金流仍未转正，说明始终无法收回成本，返回失败
        return false;
    }

    /// <summary>
    /// 尝试计算内部收益率（IRR），即使净现值为0的贴现率，采用二分法求解
    /// </summary>
    /// <param name="cashFlows">各期现金流序列，索引0为第0期（当前），后续索引对应第1、2...期</param>
    /// <param name="irr">输出的内部收益率，计算失败时为0</param>
    /// <param name="lowerBound">二分法求解的下限，默认接近-1的合法值</param>
    /// <param name="upperBound">二分法求解的上限，默认初始值为10</param>
    /// <param name="maxIterations">最大迭代次数，默认200次保证收敛</param>
    /// <param name="tolerance">收敛精度，默认1e-10满足计算精度要求</param>
    /// <returns>成功计算出IRR返回true，输入无效或无法求解返回false</returns>
    public static bool TryCalculateInternalRateOfReturn(
        IReadOnlyList<double> cashFlows,
        out double irr,
        double lowerBound = -0.999999999,
        double upperBound = 10,
        int maxIterations = 200,
        double tolerance = 1e-10)
    {
        // 初始化内部收益率为默认值0
        irr = 0;
        // 如果现金流序列为空，输入无效，返回失败
        if (cashFlows.Count == 0)
            return false;
        // 校验上下限合法性：必须都大于-1，且上限必须大于下限，否则返回失败
        if (lowerBound <= -1 || upperBound <= -1 || upperBound <= lowerBound)
            return false;

        // 定义局部函数，输入贴现率r，返回对应现金流的净现值，简化后续调用
        double Npv(double r) => CalculateNetPresentValue(cashFlows, r);

        // 二分法的左端点（初始下限）
        var a = lowerBound;
        // 二分法的右端点（初始上限）
        var b = upperBound;
        // 计算左端点对应的净现值
        var fa = Npv(a);
        // 计算右端点对应的净现值
        var fb = Npv(b);

        // 扩展区间计数器，初始为0
        var expandCount = 0;
        // 如果左右端点的净现值符号相同（说明根不在当前区间内），且未超过最大扩展次数、上限未超过阈值
        while (Math.Sign(fa) == Math.Sign(fb) && expandCount < 60 && b < 1e12)
        {
            // 将上限翻倍，扩大求解区间
            b *= 2;
            // 重新计算新上限对应的净现值
            fb = Npv(b);
            // 扩展次数加1
            expandCount++;
        }

        // 如果任意一个净现值是无效值（非数值或无穷大），返回失败
        if (double.IsNaN(fa) || double.IsNaN(fb) || double.IsInfinity(fa) || double.IsInfinity(fb))
            return false;
        // 扩展区间后左右端点的净现值符号仍相同，说明区间内没有根，无法求解，返回失败
        if (Math.Sign(fa) == Math.Sign(fb))
            return false;

        // 开始二分法迭代，最多迭代maxIterations次
        for (var i = 0; i < maxIterations; i++)
        {
            // 计算当前区间的中点
            var mid = (a + b) / 2;
            // 计算中点对应的净现值
            var fm = Npv(mid);
            // 如果中点的净现值是无效值，返回失败
            if (double.IsNaN(fm) || double.IsInfinity(fm))
                return false;

            // 满足收敛条件：中点净现值的绝对值小于精度，或区间长度小于精度，认为已找到解
            if (Math.Abs(fm) <= tolerance || Math.Abs(b - a) <= tolerance)
            {
                // 将中点作为内部收益率输出
                irr = mid;
                return true;
            }

            // 如果左端点净现值和中点净现值符号相同，说明根在右半区间，更新左端点为中点
            if (Math.Sign(fa) == Math.Sign(fm))
            {
                a = mid;
                fa = fm;
            }
            // 否则根在左半区间，更新右端点为中点
            else
            {
                b = mid;
                fb = fm;
            }
        }

        // 迭代次数用完仍未完全收敛，将区间中点作为近似解输出，返回成功
        irr = (a + b) / 2;
        return true;
    }

    /// <summary>
    /// 尝试计算效益成本比（BCR），即总收益现值与总成本现值的比值，用于评估项目的投入产出效率
    /// </summary>
    /// <param name="benefits">各期效益流序列，索引0代表第0期（当前时刻）的效益，后续索引依次对应第1、2...期的效益</param>
    /// <param name="costs">各期成本流序列，长度需与效益流一致，对应各期的成本支出</param>
    /// <param name="discountRate">贴现率，用于计算资金的时间价值，必须大于-1以避免除以零或负数分母的问题</param>
    /// <param name="ratio">输出的效益成本比，计算失败时为0</param>
    /// <returns>成功计算出效费比返回true，输入无效或总成本现值接近零时返回false</returns>
    public static bool TryCalculateBenefitCostRatio(IReadOnlyList<double> benefits, IReadOnlyList<double> costs, double discountRate, out double ratio)
    {
        // 初始化效费比默认值为0
        ratio = 0;
        // 如果效益流或成本流为空，输入无效，返回失败
        if (benefits.Count == 0 || costs.Count == 0)
            return false;
        // 校验效益流与成本流长度必须一致，否则无法逐期匹配计算，返回失败
        if (benefits.Count != costs.Count)
            return false;
        // 校验贴现率合法性，贴现率必须大于-1，否则折现公式分母无效，返回失败
        if (discountRate <= -1)
            return false;

        // 初始化总收益现值，用于累加各期折现后的效益
        var pvBenefits = 0d;
        // 初始化总成本现值，用于累加各期折现后的成本
        var pvCosts = 0d;

        // 遍历每一期的效益和成本，逐期折现并累加
        for (var t = 0; t < benefits.Count; t++)
        {
            // 计算第t期的折现分母：(1+贴现率)^t，t=0时分母为1，当前时刻的资金无需折现
            var d = Math.Pow(1 + discountRate, t);
            // 将当期效益折现后累加到总收益现值中
            pvBenefits += benefits[t] / d;
            // 将当期成本折现后累加到总成本现值中
            pvCosts += costs[t] / d;
        }

        // 校验总成本现值的绝对值是否接近零，避免除以零的计算错误
        if (Math.Abs(pvCosts) < 1e-12)
            return false;

        // 计算效费比：总收益现值除以总成本现值，比值大于1说明项目收益超过成本
        ratio = pvBenefits / pvCosts;
        // 计算成功，返回true
        return true;
    }

    /// <summary>
    /// 计算项目的全套核心经济评价指标，整合净现值、动态回收期、内部收益率、效费比等关键指标
    /// </summary>
    /// <param name="project">项目文档对象，包含项目的所有原始数据和 sheet 信息</param>
    /// <param name="yearKeys">按顺序排列的年份标识列表，用于从项目文档中按年份读取对应数据</param>
    /// <param name="discountRate">贴现率，用于所有需要折现的指标计算，必须大于-1</param>
    /// <param name="indicators">输出的指标集合，以键值对形式存储所有计算完成的经济指标</param>
    /// <param name="cashFlowItemName">现金流数据在项目文档中的字段名称，默认值为"现金流"</param>
    /// <returns>成功计算所有核心指标返回true，输入数据无效或关键指标计算失败返回false</returns>
    public static bool TryComputeEconomicIndicators(
        ProjectDocument project,
        IReadOnlyList<string> yearKeys,
        double discountRate,
        out JsonObject indicators,
        string cashFlowItemName = "现金流")
    {
        // 初始化输出的指标对象，用于存储所有计算结果
        indicators = new JsonObject();
        // 如果年份列表为空，无法读取任何时序数据，返回失败
        if (yearKeys.Count == 0)
            return false;

        // 从项目文档中读取指定字段的现金流时序数据，读取失败则返回失败
        var cashFlows = TryReadEconomicSheetSeries(project, yearKeys, cashFlowItemName);
        if (cashFlows == null)
            return false;

        // 计算净现值（NPV），并将结果存入指标集合，键名为"累计净现值"
        var npv = CalculateNetPresentValue(cashFlows, discountRate);
        indicators["累计净现值"] = npv;

        // 尝试计算动态投资回收期，计算成功则存入数值，失败则存入"<>"标识无效值
        if (TryCalculateDynamicPaybackPeriod(cashFlows, discountRate, out var payback))
            indicators["动态回收期"] = payback;
        else
            indicators["动态回收期"] = "<>";

        // 尝试计算内部收益率（IRR），计算成功则存入数值，失败则存入"<>"标识无效值
        if (TryCalculateInternalRateOfReturn(cashFlows, out var irr))
            indicators["内部收益率(IRR)"] = irr;
        else
            indicators["内部收益率(IRR)"] = "<>";

        // 分别从项目文档中读取效益、运营费用、投资成本的时序数据
        var benefits = TryReadSectionTotalSeries(project, "效益", yearKeys);
        var costs = TryReadSectionTotalSeries(project, "费用", yearKeys);
        var invests = TryReadSectionTotalSeries(project, "投资成本", yearKeys);

        // 校验三类核心数据都成功读取，才能计算效费比
        if (benefits != null && costs != null && invests != null)
        {
            // 创建总成本数组，将每年的运营费用和投资成本相加，得到各期的总成本
            var totalCosts = new double[yearKeys.Count];
            for (var i = 0; i < yearKeys.Count; i++)
                totalCosts[i] = costs[i] + invests[i];

            // 尝试计算效费比（BCR），计算成功则存入数值，失败则存入"<>"标识无效值
            if (TryCalculateBenefitCostRatio(benefits, totalCosts, discountRate, out var bcr))
                indicators["效费比"] = bcr;
            else
                indicators["效费比"] = "<>";
        }
        else
        {
            // 核心数据读取失败，效费比无法计算，存入"<>"标识无效值
            indicators["效费比"] = "<>";
        }

        // 所有指标计算流程执行完成，返回true
        return true;
    }

    /// <summary>
    /// 尝试从项目文档中读取指定经济项的年度时序数据，转换为double数组
    /// </summary>
    /// <param name="project">项目文档对象，包含所有原始数据</param>
    /// <param name="yearKeys">按顺序排列的年份标识列表，用于按年份读取对应数据</param>
    /// <param name="itemName">要读取的经济项名称，如"现金流"</param>
    /// <returns>成功读取返回按年份顺序排列的数值列表，读取失败返回null</returns>
    public static IReadOnlyList<double>? TryReadEconomicSheetSeries(ProjectDocument project, IReadOnlyList<string> yearKeys, string itemName)
    {
        // 先尝试获取"经济分析表"下的"经济流量"节点，如果不存在则尝试获取整个"经济分析表"节点
        var sheet = ProjectResult.TryGetItem(project, "经济分析表", "经济流量") ?? ProjectResult.TryGetSection(project, "经济分析表");
        // 如果两种方式都无法获取到目标节点，返回null表示读取失败
        if (sheet == null)
            return null;

        // 初始化存储按年份组织的数据节点对象
        JsonObject? byYear = null;
        // 第一种结构：当前sheet节点下直接存在指定项的年度数据节点
        if (sheet[itemName] is JsonObject direct)
            byYear = direct;
        // 第二种结构：当前sheet节点下存在"经济流量"节点，该节点下再嵌套指定项的年度数据节点
        else if (sheet["经济流量"] is JsonObject flow && flow[itemName] is JsonObject nested)
            byYear = nested;

        // 两种结构都无法匹配到有效数据节点，返回null
        if (byYear == null)
            return null;

        // 创建预分配容量的列表，存储转换后的年度数值
        var list = new List<double>(yearKeys.Count);
        // 遍历所有年份标识，依次读取每个年份的数值
        foreach (var y in yearKeys)
        {
            // 尝试将当前年份的节点转换为double数值，转换失败则整个方法返回null
            if (!TryGetDouble(byYear[y], out var v))
                return null;
            // 转换成功，将数值添加到列表中
            list.Add(v);
        }
        // 所有年份数据读取成功，返回数值列表
        return list;
    }

    /// <summary>
    /// 尝试从项目文档的指定分类下，读取该分类"合计"节点的年度时序数据，转换为double数组
    /// </summary>
    /// <param name="project">项目文档对象，包含所有原始数据</param>
    /// <param name="sectionName">要读取的分类名称，如"效益"、"费用"</param>
    /// <param name="yearKeys">按顺序排列的年份标识列表，用于按年份读取对应数据</param>
    /// <returns>成功读取返回按年份顺序排列的数值列表，读取失败返回null</returns>
    public static IReadOnlyList<double>? TryReadSectionTotalSeries(ProjectDocument project, string sectionName, IReadOnlyList<string> yearKeys)
    {
        // 尝试从项目文档中获取指定名称的分类节点
        var sec = ProjectResult.TryGetSection(project, sectionName);
        // 无法获取到指定分类节点，返回null
        if (sec == null)
            return null;
        // 分类节点下不存在"合计"年度数据节点，返回null
        if (sec["合计"] is not JsonObject total)
            return null;

        // 创建与年份列表长度相同的数组，存储转换后的年度数值
        var list = new double[yearKeys.Count];
        // 遍历所有年份索引，依次读取每个年份的数值
        for (var i = 0; i < yearKeys.Count; i++)
        {
            // 获取当前索引对应的年份标识
            var y = yearKeys[i];
            // 尝试从"合计"节点中获取当前年份对应的数据节点
            if (total.TryGetPropertyValue(y, out var node))
            {
                // 数据节点存在，尝试转换为double数值，转换失败则整个方法返回null
                if (!TryGetDouble(node, out list[i]))
                    return null;
            }
            else
            {
                // 当前年份不存在数据节点，默认填充0
                list[i] = 0;
            }
        }
        // 所有年份数据处理完成，返回数值数组
        return list;
    }

    /// <summary>
    /// 尝试将任意JsonNode转换为double数值，支持多种数据类型和字符串格式的转换
    /// </summary>
    /// <param name="node">要转换的Json节点</param>
    /// <param name="value">转换后的double数值，转换失败时为0</param>
    /// <returns>转换成功返回true，转换失败返回false</returns>
    private static bool TryGetDouble(JsonNode? node, out double value)
    {
        // 初始化输出数值为默认值0
        value = 0;
        // 输入节点为null，直接返回转换失败
        if (node == null)
            return false;

        // 如果节点是JsonValue类型（可直接解析值的节点）
        if (node is JsonValue val)
        {
            // 优先尝试直接解析为double，解析成功则返回true
            if (val.TryGetValue<double>(out value))
                return true;
            // 尝试解析为int类型，解析成功则转换为double后返回true
            if (val.TryGetValue<int>(out var i))
            {
                value = i;
                return true;
            }
            // 尝试解析为long类型，解析成功则转换为double后返回true
            if (val.TryGetValue<long>(out var l))
            {
                value = l;
                return true;
            }
        }

        // 非JsonValue类型或数值解析失败，转为字符串处理，先去除首尾空白字符
        var s = (node.ToString() ?? "").Trim();
        // 字符串为"<>"（项目中表示无效值的标识），返回转换失败
        if (s == "<>")
            return false;
        // 尝试直接解析字符串为double，解析成功则返回true
        if (double.TryParse(s, out value))
            return true;

        // 去除字符串中的所有逗号（处理带千位分隔符的数字格式），再次尝试解析
        s = s.Replace(",", "");
        return double.TryParse(s, out value);
    }
}
