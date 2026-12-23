using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace EconomicEvaluation.Client;

public partial class RoundDialogView : UserControl
{
    public RoundDialogView()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}

