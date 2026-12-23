using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class ConstantFillDialog : Window
{
    public ConstantFillDialog()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        
        var fillValueTextBox = this.FindControl<TextBox>("FillValueTextBox");
        if (fillValueTextBox != null)
        {
            fillValueTextBox.AttachNumericValidation();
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
