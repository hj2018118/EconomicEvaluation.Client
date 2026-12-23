using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.ViewModels;

public partial class WorkflowTableCellContextMenuViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _fieldName = string.Empty;

    [ObservableProperty]
    private string _year = string.Empty;

    [ObservableProperty]
    private List<string> _yearsList = new();

    private ProjectDocument? _project;
    private WorkflowFieldViewModel? _field;
    private Action? _refreshTableAction;

    public WorkflowTableCellContextMenuViewModel()
    {
    }

    public void Initialize(ProjectDocument project, WorkflowFieldViewModel field, 
        string year, List<string> yearsList, Action refreshTableAction)
    {
        _project = project;
        _field = field;
        FieldName = field.Name;
        Year = year;
        YearsList = yearsList;
        _refreshTableAction = refreshTableAction;
    }

    [RelayCommand]
    private async Task OpenConstantFillDialog()
    {
        if (_project == null || _field == null) return;

        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        var vm = new ConstantFillDialogViewModel(YearsList, Year);
        var dialog = new ConstantFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyConstantFill(vm.GetFillValue(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    [RelayCommand]
    private async Task OpenArithmeticFillDialog()
    {
        if (_project == null || _field == null) return;

        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        var vm = new ArithmeticFillDialogViewModel(YearsList, Year);
        var dialog = new ArithmeticFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyArithmeticFill(vm.GetStartValue(), vm.GetDifference(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    [RelayCommand]
    private async Task OpenGeometricFillDialog()
    {
        if (_project == null || _field == null) return;

        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        var vm = new GeometricFillDialogViewModel(YearsList, Year);
        var dialog = new GeometricFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyGeometricFill(vm.GetStartValue(), vm.GetRatio(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    [RelayCommand]
    private async Task OpenInterpolationFillDialog()
    {
        if (_project == null || _field == null) return;

        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        var vm = new InterpolationFillDialogViewModel(YearsList, Year, _project, "", "", FieldName);
        var dialog = new InterpolationFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyInterpolationFill(vm.GetStartValue(), vm.GetEndValue(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    private Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow;
        }
        if (Application.Current?.ApplicationLifetime is ISingleViewApplicationLifetime singleViewLifetime)
        {
            var top = TopLevel.GetTopLevel(singleViewLifetime.MainView);
            if (top is Window win)
                return win;
        }
        return null;
    }

    private void ApplyConstantFill(double fillValue, string startYear, string endYear, bool roundToInteger)
    {
        if (_field == null) return;

        if (_field.YearlyValues == null)
        {
            _field.YearlyValues = new Dictionary<string, string>();
        }

        foreach (var year in YearsList)
        {
            if (!_field.YearlyValues.ContainsKey(year))
            {
                _field.YearlyValues[year] = "";
            }
        }

        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (YearsList.Any() && YearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        var startIndex = YearsList.IndexOf(searchStartYear);
        var endIndex = YearsList.IndexOf(searchEndYear);
        if (startIndex < 0 || endIndex < 0) return;

        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);

        var updatedValues = new Dictionary<string, string>(_field.YearlyValues);
        for (int i = minIndex; i <= maxIndex; i++)
        {
            var year = YearsList[i];
            var formattedValue = FormatValue(fillValue, roundToInteger);
            updatedValues[year] = formattedValue;
        }

        _field.YearlyValues = updatedValues;
        _refreshTableAction?.Invoke();
    }

    private void ApplyArithmeticFill(double startValue, double difference, string startYear, string endYear, bool roundToInteger)
    {
        if (_field == null) return;

        if (_field.YearlyValues == null)
        {
            _field.YearlyValues = new Dictionary<string, string>();
        }

        foreach (var year in YearsList)
        {
            if (!_field.YearlyValues.ContainsKey(year))
            {
                _field.YearlyValues[year] = "";
            }
        }

        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (YearsList.Any() && YearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        var startIndex = YearsList.IndexOf(searchStartYear);
        var endIndex = YearsList.IndexOf(searchEndYear);
        if (startIndex < 0 || endIndex < 0) return;

        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);

        var currentValue = startValue;
        var step = startIndex <= endIndex ? difference : -difference;

        var updatedValues = new Dictionary<string, string>(_field.YearlyValues);
        for (int i = minIndex; i <= maxIndex; i++)
        {
            var year = YearsList[i];
            var formattedValue = FormatValue(currentValue, roundToInteger);
            updatedValues[year] = formattedValue;
            currentValue += step;
        }

        _field.YearlyValues = updatedValues;
        _refreshTableAction?.Invoke();
    }

    private void ApplyGeometricFill(double startValue, double ratio, string startYear, string endYear, bool roundToInteger)
    {
        if (_field == null) return;

        if (_field.YearlyValues == null)
        {
            _field.YearlyValues = new Dictionary<string, string>();
        }

        foreach (var year in YearsList)
        {
            if (!_field.YearlyValues.ContainsKey(year))
            {
                _field.YearlyValues[year] = "";
            }
        }

        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (YearsList.Any() && YearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        var startIndex = YearsList.IndexOf(searchStartYear);
        var endIndex = YearsList.IndexOf(searchEndYear);
        if (startIndex < 0 || endIndex < 0) return;

        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);

        var currentValue = startValue;
        var ratioToUse = startIndex <= endIndex ? ratio : (ratio != 0 ? 1 / ratio : 1);

        var updatedValues = new Dictionary<string, string>(_field.YearlyValues);
        for (int i = minIndex; i <= maxIndex; i++)
        {
            var year = YearsList[i];
            var formattedValue = FormatValue(currentValue, roundToInteger);
            updatedValues[year] = formattedValue;
            currentValue *= ratioToUse;
        }

        _field.YearlyValues = updatedValues;
        _refreshTableAction?.Invoke();
    }

    private void ApplyInterpolationFill(double startValue, double endValue, string startYear, string endYear, bool roundToInteger)
    {
        if (_field == null) return;

        if (_field.YearlyValues == null)
        {
            _field.YearlyValues = new Dictionary<string, string>();
        }

        foreach (var year in YearsList)
        {
            if (!_field.YearlyValues.ContainsKey(year))
            {
                _field.YearlyValues[year] = "";
            }
        }

        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (YearsList.Any() && YearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        var startIndex = YearsList.IndexOf(searchStartYear);
        var endIndex = YearsList.IndexOf(searchEndYear);
        if (startIndex < 0 || endIndex < 0) return;

        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);
        var steps = maxIndex - minIndex;

        if (steps <= 0) return;

        var startVal = startIndex <= endIndex ? startValue : endValue;
        var endVal = startIndex <= endIndex ? endValue : startValue;
        var increment = (endVal - startVal) / steps;

        var updatedValues = new Dictionary<string, string>(_field.YearlyValues);
        for (int i = 0; i <= steps; i++)
        {
            var value = startVal + increment * i;
            var formattedValue = FormatValue(value, roundToInteger);
            updatedValues[YearsList[minIndex + i]] = formattedValue;
        }

        _field.YearlyValues = updatedValues;
        _refreshTableAction?.Invoke();
    }

    private string FormatValue(double value, bool roundToInteger)
    {
        if (roundToInteger)
        {
            return Math.Round(value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            return Math.Round(value, 3).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
