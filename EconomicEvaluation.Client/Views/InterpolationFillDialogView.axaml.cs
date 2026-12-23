using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;

namespace EconomicEvaluation.Client;

public partial class InterpolationFillDialogView : UserControl
{
    public InterpolationFillDialogView()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<TextBox>("StartValueTextBox")?.AttachNumericValidation();
        this.FindControl<TextBox>("EndValueTextBox")?.AttachNumericValidation();
    }
}

