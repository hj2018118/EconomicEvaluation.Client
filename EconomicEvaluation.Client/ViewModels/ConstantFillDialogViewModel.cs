using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EconomicEvaluation.Client.ViewModels;

public partial class ConstantFillDialogViewModel : FillDialogViewModel
{
    [ObservableProperty]
    private string _fillValue = "0";

    public ConstantFillDialogViewModel(List<string> yearsList, string currentYear) 
        : base(yearsList, currentYear)
    {
    }

    protected override bool ValidateInput()
    {
        HideValidationError();
        
        if (string.IsNullOrWhiteSpace(FillValue))
        {
            ShowValidationError("请输入填充值");
            return false;
        }
        
        if (!IsValidNumber(FillValue))
        {
            ShowValidationError("请输入有效的数值（支持正负小数，最多8位小数）");
            return false;
        }
        
        return true;
    }

    public double GetFillValue()
    {
        if (double.TryParse(FillValue, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        return 0;
    }
}
