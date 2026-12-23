using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class AutoFillConfirmDialog : Window
{
    public AutoFillConfirmDialog()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        if (OperatingSystem.IsBrowser())
            return;
        if (DataContext is AutoFillConfirmDialogViewModel vm)
        {
            vm.CloseRequested += (s, e) => Close(vm.DialogResult);
        }
    }
}
