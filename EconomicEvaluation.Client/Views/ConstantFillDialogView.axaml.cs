using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.Helpers;

namespace EconomicEvaluation.Client;

public partial class ConstantFillDialogView : UserControl
{
    public ConstantFillDialogView()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
        var fillValueTextBox = this.FindControl<TextBox>("FillValueTextBox");
        fillValueTextBox?.AttachNumericValidation();
    }
}

