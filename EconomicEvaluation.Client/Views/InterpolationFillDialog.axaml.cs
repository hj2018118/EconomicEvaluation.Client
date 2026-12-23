using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class InterpolationFillDialog : Window
{
    public InterpolationFillDialog()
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

        var endValueTextBox = this.FindControl<TextBox>("EndValueTextBox");
        if (endValueTextBox != null)
        {
            endValueTextBox.AttachNumericValidation();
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
