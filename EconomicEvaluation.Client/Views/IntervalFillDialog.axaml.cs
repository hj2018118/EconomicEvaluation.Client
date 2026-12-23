using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class IntervalFillDialog : Window
{
    public IntervalFillDialog()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);

        // 为数字输入框附加数字校验
        var fillCountTextBox = this.FindControl<TextBox>("FillCountTextBox");
        if (fillCountTextBox != null)
        {
            fillCountTextBox.AttachNumericValidation();
        }

        var skipCountTextBox = this.FindControl<TextBox>("SkipCountTextBox");
        if (skipCountTextBox != null)
        {
            skipCountTextBox.AttachNumericValidation();
        }

        var startValueTextBox = this.FindControl<TextBox>("StartValueTextBox");
        if (startValueTextBox != null)
        {
            startValueTextBox.AttachNumericValidation();
        }

        var stepValueTextBox = this.FindControl<TextBox>("StepValueTextBox");
        if (stepValueTextBox != null)
        {
            stepValueTextBox.AttachNumericValidation();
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