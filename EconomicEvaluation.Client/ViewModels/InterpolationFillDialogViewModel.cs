using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.ViewModels;

public partial class InterpolationFillDialogViewModel : FillDialogViewModel
{
    // 使用CommunityToolkit.Mvvm的ObservableProperty特性，自动生成可观测的StartValue属性
    // 初始值设为"0"，存储插值计算的起始值（字符串形式便于UI绑定和输入校验）
    [ObservableProperty]
    private string _startValue = "0";

    // 同上，自动生成可观测的EndValue属性，存储插值计算的结束值
    [ObservableProperty]
    private string _endValue = "0";

    // 插值填充对话框ViewModel的构造函数，接收年份列表、当前年份、项目文档及参数定位信息
    // 调用基类构造函数初始化基础配置，然后加载起始年和结束年的现有参数值
    public InterpolationFillDialogViewModel(List<string> yearsList, string currentYear, 
        ProjectDocument project, string sectionName, string itemName, string parameterName) 
        : base(yearsList, currentYear)
    {
        LoadCurrentValues(project, sectionName, itemName, parameterName);
    }

    // 加载起始年和结束年对应参数的当前值，填充到StartValue和EndValue中
    private void LoadCurrentValues(ProjectDocument project, string sectionName, string itemName, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(sectionName) || string.IsNullOrWhiteSpace(itemName) || string.IsNullOrWhiteSpace(parameterName))
            return;

        // 先判断起始年是否有效（非空）
        if (!string.IsNullOrEmpty(StartYear))
        {
            // 从项目文档中获取对应年份、章节、条目下的所有参数
            var startParams = project.GetParameters(sectionName, itemName, StartYear);
            // 尝试获取目标参数的字符串值，如果存在则赋值给StartValue
            if (startParams.TryGetValue(parameterName, out var startValStr))
            {
                StartValue = startValStr;
            }
        }

        // 同上，处理结束年的参数值加载
        if (!string.IsNullOrEmpty(EndYear))
        {
            var endParams = project.GetParameters(sectionName, itemName, EndYear);
            if (endParams.TryGetValue(parameterName, out var endValStr))
            {
                EndValue = endValStr;
            }
        }
    }

    // 重写基类的输入验证方法，校验起始值和结束值的合法性
    protected override bool ValidateInput()
    {
        // 先隐藏之前可能显示的验证错误信息
        HideValidationError();
        
        // 检查起始值是否为空或仅含空白字符
        if (string.IsNullOrWhiteSpace(StartValue))
        {
            // 显示对应的中文错误提示，验证失败返回false
            ShowValidationError("请输入起始值");
            return false;
        }
        
        // 调用通用数字格式校验方法，检查起始值是否符合要求（支持正负小数、最多8位小数）
        if (!IsValidNumber(StartValue))
        {
            ShowValidationError("起始值格式不正确（支持正负小数，最多8位小数）");
            return false;
        }
        
        // 同上，检查结束值是否为空
        if (string.IsNullOrWhiteSpace(EndValue))
        {
            ShowValidationError("请输入结束值");
            return false;
        }
        
        // 检查结束值的数字格式是否合法
        if (!IsValidNumber(EndValue))
        {
            ShowValidationError("结束值格式不正确（支持正负小数，最多8位小数）");
            return false;
        }
        
        // 所有校验通过，返回true
        return true;
    }

    // 将字符串类型的StartValue转换为double类型返回，转换失败时返回0
    public double GetStartValue()
    {
        // 使用 invariant culture 保证跨区域格式的解析正确性，仅解析浮点类型
        if (double.TryParse(StartValue, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        // 解析失败返回默认值0
        return 0;
    }

    // 同上，将字符串类型的EndValue转换为double类型返回，转换失败时返回0
    public double GetEndValue()
    {
        if (double.TryParse(EndValue, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        return 0;
    }
}
