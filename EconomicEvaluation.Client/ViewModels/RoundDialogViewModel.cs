using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace EconomicEvaluation.Client.ViewModels;

public partial class RoundDialogViewModel : ViewModelBase
{
    public bool DialogResult { get; private set; }
    public bool RoundToInteger { get; private set; }

    public event EventHandler? CloseRequested;

    [RelayCommand]
    private void Yes()
    {
        RoundToInteger = true;
        DialogResult = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void No()
    {
        RoundToInteger = false;
        DialogResult = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
