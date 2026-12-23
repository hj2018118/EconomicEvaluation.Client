using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EconomicEvaluation.Client.ViewModels;

public partial class GeometricFillDialogViewModel : FillDialogViewModel
{
    [ObservableProperty]
    private string _startValue = "0";

    [ObservableProperty]
    private string _ratio = "1";

    public GeometricFillDialogViewModel(List<string> yearsList, string currentYear) 
        : base(yearsList, currentYear)
    {
    }

    protected override bool ValidateInput()
    {
        HideValidationError();
        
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
        
        if (string.IsNullOrWhiteSpace(Ratio))
        {
            ShowValidationError("请输入公比");
            return false;
        }
        
        if (!IsValidNumber(Ratio))
        {
            ShowValidationError("公比格式不正确（支持正负小数，最多8位小数）");
            return false;
        }
        
        return true;
    }

    public double GetStartValue()
    {
        if (double.TryParse(StartValue, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        return 0;
    }

    public double GetRatio()
    {
        if (double.TryParse(Ratio, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }
        return 1;
    }
}
