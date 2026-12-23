using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace EconomicEvaluation.Client.ViewModels;

public partial class AutoFillConfirmDialogViewModel : ViewModelBase
{
    public bool DialogResult { get; private set; }

    public event EventHandler? CloseRequested;

    [RelayCommand]
    private void Confirm()
    {
        DialogResult = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel()
    {
        DialogResult = false;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
