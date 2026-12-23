using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class ArithmeticFillDialog : Window
{
    public ArithmeticFillDialog()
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

        var differenceTextBox = this.FindControl<TextBox>("DifferenceTextBox");
        if (differenceTextBox != null)
        {
            differenceTextBox.AttachNumericValidation();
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
