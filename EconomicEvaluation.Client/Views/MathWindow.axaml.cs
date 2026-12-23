using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using EconomicEvaluation.Client.ViewModels;

namespace EconomicEvaluation.Client;

public partial class MathWindow : Window
{
    public MathWindow()
    {
        InitializeComponent();
        DataContext = new MathViewModel();
    }
}