using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using EconomicEvaluation.Client.ViewModels;
using System;
using System.Linq;

namespace EconomicEvaluation.Client;

public partial class ChatModelsInfoView : UserControl
{
    private ChatModelsInfoModel? _viewModel;
    private bool _isInitialized;

    public ChatModelsInfoView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isInitialized) return;
        _isInitialized = true;
        
        _viewModel = DataContext as ChatModelsInfoModel;
        if (_viewModel != null)
        {
            UpdateModeButtons();
            UpdateTestResultDisplay();
            
            _viewModel.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName == nameof(ChatModelsInfoModel.TestResult))
                {
                    UpdateTestResultDisplay();
                }
            };
        }

        if (OperatingSystem.IsBrowser())
        {
            foreach (var comboBox in this.GetVisualDescendants().OfType<ComboBox>())
            {
                comboBox.Classes.Add("popupfix");
            }
        }
    }

    private void UpdateModeButtons()
    {
        if (_viewModel == null || ModeServerBtn == null || ModeCustomBtn == null) return;
        
        var isServerMode = _viewModel.SelectedModeIndex == 0;
        UpdateModeButton(ModeServerBtn, isServerMode);
        UpdateModeButton(ModeCustomBtn, !isServerMode);
    }

    private void UpdateModeButton(Button button, bool isSelected)
    {
        if (button == null) return;
        
        if (isSelected)
        {
            button.Background = new SolidColorBrush(Color.Parse("#FFFFFF"));
            button.Foreground = new SolidColorBrush(Color.Parse("#1E293B"));
            button.FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold;
            button.CornerRadius = new CornerRadius(8);
        }
        else
        {
            button.Background = new SolidColorBrush(Colors.Transparent);
            button.Foreground = new SolidColorBrush(Color.Parse("#64748B"));
            button.FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Medium;
            button.CornerRadius = new CornerRadius(8);
        }
    }

    private void UpdateTestResultDisplay()
        {
            if (_viewModel == null || TestResultBorder == null || TestResultIcon == null || TestResultText == null) return;
            
            var result = _viewModel.TestResult;
            if (string.IsNullOrWhiteSpace(result))
            {
                TestResultBorder.Background = new SolidColorBrush(Colors.Transparent);
                TestResultBorder.BorderBrush = new SolidColorBrush(Colors.Transparent);
                TestResultBorder.BorderThickness = new Thickness(0);
                
                var iconBorder = (Border?)TestResultIcon.Parent;
                if (iconBorder != null)
                {
                    iconBorder.Background = new SolidColorBrush(Colors.Transparent);
                }
                
                TestResultIcon.Data = Geometry.Parse("");
                TestResultIcon.Fill = new SolidColorBrush(Colors.Transparent);
                TestResultText.Foreground = new SolidColorBrush(Colors.Transparent);
                return;
            }
            
            if (result.StartsWith("✅"))
            {
                TestResultBorder.Background = new SolidColorBrush(Color.Parse("#D1FAE5"));
                TestResultBorder.BorderBrush = new SolidColorBrush(Color.Parse("#10B981"));
                TestResultBorder.BorderThickness = new Thickness(1);
                
                var iconBorder = (Border?)TestResultIcon.Parent;
                if (iconBorder != null)
                {
                    iconBorder.Background = new SolidColorBrush(Color.Parse("#10B981"));
                }
                
                TestResultIcon.Data = Geometry.Parse("M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm-2 15l-5-5 1.41-1.41L10 14.17l7.59-7.59L19 8l-9 9z");
                TestResultIcon.Fill = new SolidColorBrush(Color.Parse("#FFFFFF"));
                TestResultText.Foreground = new SolidColorBrush(Color.Parse("#065F46"));
            }
            else if (result.StartsWith("❌"))
            {
                TestResultBorder.Background = new SolidColorBrush(Color.Parse("#FEE2E2"));
                TestResultBorder.BorderBrush = new SolidColorBrush(Color.Parse("#EF4444"));
                TestResultBorder.BorderThickness = new Thickness(1);
                
                var iconBorder = (Border?)TestResultIcon.Parent;
                if (iconBorder != null)
                {
                    iconBorder.Background = new SolidColorBrush(Color.Parse("#EF4444"));
                }
                
                TestResultIcon.Data = Geometry.Parse("M12 2C6.47 2 2 6.47 2 12s4.47 10 10 10 10-4.47 10-10S17.53 2 12 2zm5 11H7v-2h10v2z");
                TestResultIcon.Fill = new SolidColorBrush(Color.Parse("#FFFFFF"));
                TestResultText.Foreground = new SolidColorBrush(Color.Parse("#991B1B"));
            }
        }

    public void ModeServerBtn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.SelectedModeIndex = 0;
            _viewModel.OnModeChanged();
            UpdateModeButtons();
        }
    }

    public void ModeCustomBtn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.SelectedModeIndex = 1;
            _viewModel.OnModeChanged();
            UpdateModeButtons();
        }
    }

    public void ModeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _viewModel?.OnModeChanged();
        UpdateModeButtons();
    }

    public void ProviderCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _viewModel?.OnProviderChanged();
    }

    public void ServerCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _viewModel?.OnServerConfigChanged();
    }

    public void RefreshBtn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _ = _viewModel?.RefreshServerConfigsAsync();
    }

    public void SaveBtn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _viewModel?.Save();
    }

    public async void TestConnectionBtn_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_viewModel == null)
            return;

        try
        {
            await _viewModel.TestConnection();
        }
        catch (Exception ex)
        {
            EconomicEvaluation.Client.Services.Logging.ClientLogger.Error(
                "chat.models_info.test_connection_failed",
                ex,
                ex.Message,
                category: "config");
        }
    }
}
