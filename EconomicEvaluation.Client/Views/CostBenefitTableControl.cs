using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EconomicEvaluation.Client.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace EconomicEvaluation.Client.Views;

public class CostBenefitTableControl : TableControl
{
    public delegate void DeleteItemDelegate(string section, string itemName);

    private sealed class EditableCellState
    {
        public EditableCellState(TextBox textBox, string? sectionName, string itemName, int columnIndex)
        {
            TextBox = textBox;
            SectionName = sectionName;
            ItemName = itemName;
            ColumnIndex = columnIndex;
        }

        public TextBox TextBox { get; }
        public string? SectionName { get; }
        public string ItemName { get; }
        public int ColumnIndex { get; }
    }

    public DeleteItemDelegate? DeleteItemCallback { get; set; }
    public Func<System.Threading.Tasks.Task>? SaveChangesCallback { get; set; }

    private readonly IBrush _surfaceBrush = Brushes.White;
    private readonly IBrush _surfaceAltBrush = new SolidColorBrush(Color.FromRgb(243, 244, 246));
    private readonly IBrush _borderBrush = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0));
    private readonly IBrush _textBrush = new SolidColorBrush(Color.FromRgb(17, 24, 39));
    private readonly IBrush _accentBrush = new SolidColorBrush(Color.FromRgb(37, 99, 23));
    private readonly System.Collections.Generic.List<EditableCellState> _editableCells = new();

    public CostBenefitTableControl() : base()
    {
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        
        if (_currentViewModel != null)
        {
            UnsubscribeFromViewModel(_currentViewModel);
        }

        _currentViewModel = DataContext as CostBenefitViewModel;
        
        if (_currentViewModel != null)
        {
            SubscribeToViewModel(_currentViewModel);
            UpdateUI();
        }
    }

    private void SubscribeToViewModel(TableViewModel viewModel)
    {
        viewModel.PropertyChanged += ViewModel_PropertyChanged;
        viewModel.Headers.CollectionChanged += HeadersOrRows_CollectionChanged;
        viewModel.Rows.CollectionChanged += HeadersOrRows_CollectionChanged;
    }

    private void UnsubscribeFromViewModel(TableViewModel viewModel)
    {
        viewModel.PropertyChanged -= ViewModel_PropertyChanged;
        viewModel.Headers.CollectionChanged -= HeadersOrRows_CollectionChanged;
        viewModel.Rows.CollectionChanged -= HeadersOrRows_CollectionChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateUI();
    }

    private void HeadersOrRows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateUI();
    }

    public void Refresh()
    {
        UpdateUI();
    }

    protected override void UpdateUI()
    {
        var viewModel = DataContext as CostBenefitViewModel;
        if (viewModel == null || TitleBlock == null || ErrorTextBlock == null || TableContainer == null || ScrollContainer == null)
            return;

        TitleBlock.Text = viewModel.Title;
        ErrorTextBlock.Text = viewModel.ErrorMessage;
        ErrorTextBlock.IsVisible = !string.IsNullOrWhiteSpace(viewModel.ErrorMessage);
        ScrollContainer.IsVisible = string.IsNullOrWhiteSpace(viewModel.ErrorMessage);

        if (HorizontalScrollBar != null)
        {
            HorizontalScrollBar.IsVisible = string.IsNullOrWhiteSpace(viewModel.ErrorMessage);
        }

        if (!string.IsNullOrWhiteSpace(viewModel.ErrorMessage))
            return;

        TableContainer.Children.Clear();
        _editableCells.Clear();

        if (viewModel.Headers.Count > 0)
        {
            var headerGrid = CreateRowGrid(viewModel.Headers, true, null);
            TableContainer.Children.Add(headerGrid);
        }

        foreach (var row in viewModel.Rows)
        {
            var cells = new ObservableCollection<string>();
            foreach (var cell in row.Cells)
                cells.Add(cell);
            
            var rowGrid = CreateRowGrid(cells, row.IsTotal, row.OriginalItemName ?? (cells.Count > 0 ? cells[0] : null), row.SectionName, viewModel);
            TableContainer.Children.Add(rowGrid);
        }

        if (HorizontalScrollBar != null)
        {
            double scrollableWidth = ScrollContainer.Extent.Width - ScrollContainer.Viewport.Width;
            HorizontalScrollBar.Maximum = Math.Max(0, scrollableWidth);
            HorizontalScrollBar.ViewportSize = ScrollContainer.Viewport.Width;
            HorizontalScrollBar.IsVisible = scrollableWidth > 0;
        }
    }

    protected override Control CreateRowGrid(ObservableCollection<string> cells, bool isHeader, string? itemName)
    {
        return CreateRowGrid(cells, isHeader, itemName, null, DataContext as CostBenefitViewModel);
    }

    private Control CreateRowGrid(ObservableCollection<string> cells, bool isHeader, string? itemName, string? sectionName, CostBenefitViewModel? viewModel)
    {
        bool isTotalRow = isHeader || string.Equals(itemName, "合计", StringComparison.Ordinal);
        
        var grid = new Grid
        {
            ColumnSpacing = 0,
            RowSpacing = 0,
            Background = isTotalRow ? Brushes.LightGray : _surfaceBrush
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        for (int i = 1; i < cells.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        }

        bool isCustomItem = viewModel != null && !string.IsNullOrEmpty(itemName) && viewModel.CanDeleteItem(sectionName, itemName);
        
        if (isCustomItem)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        }

        Border WrapCell(Control content)
        {
            return new Border
            {
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(0, 0, 1, 1),
                Padding = new Thickness(0),
                Child = content
            };
        }

        for (int i = 0; i < cells.Count; i++)
        {
            Control cellContent;
            
            if (isHeader)
            {
                cellContent = new TextBlock
                {
                    Text = cells[i],
                    Padding = new Thickness(10, 8),
                    TextWrapping = TextWrapping.Wrap,
                    FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
                    Foreground = _textBrush,
                    FontSize = 14,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
            }
            else if (isCustomItem && i > 0)
            {
                var textBox = new TextBox
                {
                    Text = cells[i],
                    Padding = new Thickness(8, 8),
                    TextWrapping = TextWrapping.Wrap,
                    Background = _surfaceBrush,
                    Foreground = _textBrush,
                    FontSize = 13,
                    CornerRadius = new CornerRadius(4),
                    BorderBrush = _borderBrush,
                    BorderThickness = new Thickness(1),
                    HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                _editableCells.Add(new EditableCellState(textBox, sectionName, itemName ?? "", i));
                textBox.LostFocus += async (_, __) => await SaveCellValueAsync(sectionName, itemName, i, textBox.Text, viewModel);
                cellContent = textBox;
            }
            else
            {
                string displayText = cells[i];
                if (isCustomItem && i == 0 && viewModel != null)
                {
                    displayText = viewModel.GetDisplayItemName(itemName ?? "");
                }
                cellContent = new TextBlock
                {
                    Text = displayText,
                    Padding = new Thickness(10, 8),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = _textBrush,
                    FontSize = 13,
                    FontWeight = isTotalRow ? (OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold) : FontWeight.Normal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
            }

            var cell = WrapCell(cellContent);
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        if (isCustomItem && DeleteItemCallback != null)
        {
            var deleteBtn = new Button
            {
                Content = "删除",
                Background = Brushes.Red,
                Foreground = Brushes.White,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6),
                FontSize = 12,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(4)
            };

            deleteBtn.Click += (_, __) =>
            {
                var section = string.IsNullOrWhiteSpace(sectionName) ? GetSectionFromItemName(itemName) : sectionName;
                DeleteItemCallback(section, itemName);
            };

            Grid.SetColumn(deleteBtn, cells.Count);
            grid.Children.Add(deleteBtn);
        }

        return grid;
    }

    public async System.Threading.Tasks.Task CommitAllEditsAsync()
    {
        var viewModel = DataContext as CostBenefitViewModel;
        if (viewModel == null)
            return;

        var years = viewModel.GetYears();
        foreach (var cell in _editableCells.ToArray())
        {
            if (string.IsNullOrWhiteSpace(cell.ItemName))
                continue;
            if (cell.ColumnIndex <= 0 || cell.ColumnIndex > years.Count)
                continue;

            var section = string.IsNullOrWhiteSpace(cell.SectionName) ? GetSectionFromItemName(cell.ItemName) : cell.SectionName;
            var year = years[cell.ColumnIndex - 1];
            viewModel.SaveItemValue(section, cell.ItemName, year, cell.TextBox.Text);
        }

        if (SaveChangesCallback != null)
            await SaveChangesCallback();
    }

    private async System.Threading.Tasks.Task SaveCellValueAsync(string? sectionName, string? itemName, int columnIndex, string? value, CostBenefitViewModel? viewModel = null)
    {
        if (viewModel == null || string.IsNullOrEmpty(itemName))
            return;

        var section = string.IsNullOrWhiteSpace(sectionName) ? GetSectionFromItemName(itemName) : sectionName;
        var years = viewModel.GetYears();
        
        if (columnIndex > 0 && columnIndex <= years.Count)
        {
            var year = years[columnIndex - 1];
            viewModel.SaveItemValue(section, itemName, year, value);
            if (SaveChangesCallback != null)
                await SaveChangesCallback();
        }
    }

    private string GetSectionFromItemName(string? itemName)
    {
        if (string.IsNullOrEmpty(itemName))
            return "投资成本";

        if (itemName.StartsWith("自定义_投资成本_"))
            return "投资成本";
        if (itemName.StartsWith("自定义_费用_"))
            return "费用";
        if (itemName.StartsWith("自定义_效益_"))
            return "效益";

        return "投资成本";
    }
}
