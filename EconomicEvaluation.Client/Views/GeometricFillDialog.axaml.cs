using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class GeometricFillDialog : Window
{
    public GeometricFillDialog()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        
        var startValueTextBox = this.FindControl<TextBox>("StartValueTextBox");
        if (startValueTextBox != null)
        {
            startValueTextBox.AttachNumericValidation();
        }

        var ratioTextBox = this.FindControl<TextBox>("RatioTextBox");
        if (ratioTextBox != null)
        {
            ratioTextBox.AttachNumericValidation();
        }
        
        DataContextChanged += OnDataContextChanged;
    }
    
    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is FillDialogViewModel vm)
        {
            vm.CloseRequested += (s, args) => Close(vm.DialogResult);
        }
    }
}
