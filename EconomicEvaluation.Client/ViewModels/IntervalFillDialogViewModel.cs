using System.Collections.Generic;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.ViewModels;

/// <summary>
/// 等间隔/间断填充所采用的数列类型
/// </summary>
public enum IntervalSkipMode
{
    /// <summary>等差数列：每个年份在起始值基础上累加公差</summary>
    Arithmetic,
    /// <summary>等比数列：每个年份在起始值基础上乘以公比</summary>
    Geometric
}

public partial class IntervalFillDialogViewModel : FillDialogViewModel
{
    // 数列类型的两个可选项文本，供ComboBox绑定
    public const string ArithmeticOption = "等差数列";
    public const string GeometricOption = "等比数列";

    // 起始方式的两个可选项文本，供ComboBox绑定
    public const string FillFirstOption = "先填后跳";
    public const string SkipFirstOption = "先跳后填";

    // 每轮填写的单元格个数（例如填4个）
    [ObservableProperty]
    private string _fillCount = "4";

    // 间隔：两个填写组之间跳过的单元格个数（例如间隔1个）
    [ObservableProperty]
    private string _skipCount = "1";

    // 序列起始值，默认取当前单元格已有值
    [ObservableProperty]
    private string _startValue = "0";

    // 等差数列的公差 / 等比数列的公比，根据所选数列类型决定含义
    [ObservableProperty]
    private string _stepValue = "1";

    // 数列类型的可选列表
    [ObservableProperty]
    private List<string> _skipModes = new() { ArithmeticOption, GeometricOption };

    // 当前选中的数列类型，默认等差数列
    [ObservableProperty]
    private string _selectedSkipMode = ArithmeticOption;

    // 起始方式的可选列表
    [ObservableProperty]
    private List<string> _fillStartModes = new() { FillFirstOption, SkipFirstOption };

    // 当前选中的起始方式，默认先填后跳
    [ObservableProperty]
    private string _selectedFillStart = FillFirstOption;

    public IntervalFillDialogViewModel(List<string> yearsList, string currentYear,
        ProjectDocument project, string sectionName, string itemName, string parameterName)
        : base(yearsList, currentYear)
    {
        LoadCurrentValues(project, sectionName, itemName, parameterName);
    }

    // 加载当前单元格已有值作为起始值的默认输入
    private void LoadCurrentValues(ProjectDocument project, string sectionName, string itemName, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(sectionName) || string.IsNullOrWhiteSpace(itemName) || string.IsNullOrWhiteSpace(parameterName))
            return;
        if (string.IsNullOrEmpty(StartYear)) return;

        // 以起始年对应单元格的已有值作为起始值的默认输入
        var paramValues = project.GetParameters(sectionName, itemName, StartYear);
        if (paramValues.TryGetValue(parameterName, out var valStr) && !string.IsNullOrWhiteSpace(valStr))
        {
            StartValue = valStr;
        }
    }

    // 将选中的数列类型文本转换为枚举
    public IntervalSkipMode GetSkipMode()
    {
        return SelectedSkipMode switch
        {
            GeometricOption => IntervalSkipMode.Geometric,
            _ => IntervalSkipMode.Arithmetic
        };
    }

    // 是否先跳后填（true表示先跳过M个再填N个；false表示先填N个再跳M个）
    public bool GetSkipFirst()
    {
        return SelectedFillStart == SkipFirstOption;
    }

    protected override bool ValidateInput()
    {
        HideValidationError();

        // 填写个数必须为正整数
        if (!int.TryParse(FillCount, out var fill) || fill < 1)
        {
            ShowValidationError("填写个数必须是大于0的整数");
            return false;
        }

        // 间隔必须为非负整数
        if (!int.TryParse(SkipCount, out var skip) || skip < 0)
        {
            ShowValidationError("间隔必须是大于等于0的整数");
            return false;
        }

        // 起始值必须是合法数字
        if (string.IsNullOrWhiteSpace(StartValue))
        {
            ShowValidationError("请输入起始值");
            return false;
        }
        if (!IsValidNumber(StartValue))
        {
            ShowValidationError("起始值格式不正确（支持正负小数，最多8位小数）");
            return false;
        }

        // 数列在所有年份上按公差/公比连续推算，因此公差/公比必须为合法数字
        if (string.IsNullOrWhiteSpace(StepValue))
        {
            ShowValidationError("请输入公差/公比");
            return false;
        }
        if (!IsValidNumber(StepValue))
        {
            ShowValidationError("公差/公比格式不正确（支持正负小数，最多8位小数）");
            return false;
        }

        return true;
    }

    public int GetFillCount()
    {
        return int.TryParse(FillCount, out var v) && v >= 1 ? v : 4;
    }

    public int GetSkipCount()
    {
        return int.TryParse(SkipCount, out var v) && v >= 0 ? v : 1;
    }

    public double GetStartValue()
    {
        if (double.TryParse(StartValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        return 0;
    }

    public double GetStepValue()
    {
        if (double.TryParse(StepValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        return 1;
    }
}