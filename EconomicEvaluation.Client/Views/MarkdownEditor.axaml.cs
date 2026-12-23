using Avalonia;
using Avalonia.Controls;
using EconomicEvaluation.Client.ViewModels;
using System;

namespace EconomicEvaluation.Client.Views;

public partial class MarkdownEditor : UserControl
{
    private TextBox? _editor;

    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<MarkdownEditor, string>(nameof(Text), string.Empty);

    public static readonly StyledProperty<string> SelectedTextProperty =
        AvaloniaProperty.Register<MarkdownEditor, string>(nameof(SelectedText), string.Empty);

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string SelectedText
    {
        get => GetValue(SelectedTextProperty);
        set => SetValue(SelectedTextProperty, value);
    }

    public MarkdownEditor()
    {
        InitializeComponent();
        PropertyChanged += MarkdownEditor_PropertyChanged;
    }

    private void MarkdownEditor_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextProperty && _editor != null)
        {
            var newValue = e.NewValue as string;
            if (_editor.Text != newValue)
            {
                _editor.Text = newValue ?? string.Empty;
            }
        }
    }

    private void InitializeComponent()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
        _editor = this.FindControl<TextBox>("Editor");

        if (_editor != null)
        {
            _editor.TextChanged += OnTextChanged;
        }
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_editor != null && _editor.Text != Text)
        {
            Text = _editor.Text;
        }
    }

    public string GetSelectedText()
    {
        return _editor?.SelectedText ?? string.Empty;
    }
}