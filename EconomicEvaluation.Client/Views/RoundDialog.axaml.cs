using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client;

public partial class RoundDialog : Window
{
    public RoundDialog()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        
        DataContextChanged += OnDataContextChanged;
    }
    
    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is RoundDialogViewModel vm)
        {
            vm.CloseRequested += (s, args) => Close(vm.DialogResult);
        }
    }
}
