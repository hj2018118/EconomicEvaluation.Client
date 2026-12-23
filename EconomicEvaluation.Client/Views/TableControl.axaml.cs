using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using EconomicEvaluation.Client.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace EconomicEvaluation.Client.Views;

public partial class TableControl : UserControl
{
    // 首列（项目名称列）与数据列宽度；列数多、容器窄的表格（如折现率敏感性分析）可在绑定 DataContext 前调窄，避免横向截断
    public double FirstColumnWidth { get; set; } = 200;
    public double DataColumnWidth { get; set; } = 120;

    protected TableViewModel? _currentViewModel;

    public TableControl()
    {
        InitializeComponent();
        var scrollContainer = this.FindControl<ScrollViewer>("ScrollContainer");
        
        if (scrollContainer != null && HorizontalScrollBar != null)
        {
            scrollContainer.ScrollChanged += ScrollContainer_ScrollChanged;
            HorizontalScrollBar.ValueChanged += HorizontalScrollBar_ValueChanged;
            scrollContainer.SizeChanged += (_, _) => ScheduleHorizontalScrollSync();
        }
    }

    private bool _isScrolling = false;
    private bool _pendingScrollSync = false;

    private void ScrollContainer_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_isScrolling || HorizontalScrollBar == null || sender is not ScrollViewer scrollViewer)
            return;

        _isScrolling = true;
        SyncHorizontalScrollBar(scrollViewer);
        _isScrolling = false;
    }

    private void HorizontalScrollBar_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isScrolling || sender is not ScrollBar scrollBar)
            return;

        var scrollContainer = this.FindControl<ScrollViewer>("ScrollContainer");
        if (scrollContainer != null)
        {
            _isScrolling = true;
            scrollContainer.Offset = new Vector(scrollBar.Value, scrollContainer.Offset.Y);
            _isScrolling = false;
        }
    }

    private void SyncHorizontalScrollBar(ScrollViewer scrollViewer)
    {
        if (HorizontalScrollBar == null)
            return;

        double scrollableWidth = scrollViewer.Extent.Width - scrollViewer.Viewport.Width;
        HorizontalScrollBar.Maximum = Math.Max(0, scrollableWidth);
        HorizontalScrollBar.ViewportSize = scrollViewer.Viewport.Width;
        HorizontalScrollBar.Value = scrollViewer.Offset.X;
        HorizontalScrollBar.IsVisible = scrollableWidth > 0 && scrollViewer.IsVisible;
    }

    private void ScheduleHorizontalScrollSync()
    {
        if (_pendingScrollSync)
            return;

        _pendingScrollSync = true;
        Dispatcher.UIThread.Post(() =>
        {
            _pendingScrollSync = false;
            if (ScrollContainer == null)
                return;
            SyncHorizontalScrollBar(ScrollContainer);
        }, DispatcherPriority.Background);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        
        if (_currentViewModel != null)
        {
            UnsubscribeFromViewModel(_currentViewModel);
        }

        _currentViewModel = DataContext as TableViewModel;
        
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

    protected virtual void UpdateUI()
    {
        if (_currentViewModel == null || TitleBlock == null || ErrorTextBlock == null || TableContainer == null || ScrollContainer == null)
            return;

        TitleBlock.Text = _currentViewModel.Title;
        ErrorTextBlock.Text = _currentViewModel.ErrorMessage;
        ErrorTextBlock.IsVisible = !string.IsNullOrWhiteSpace(_currentViewModel.ErrorMessage);
        ScrollContainer.IsVisible = string.IsNullOrWhiteSpace(_currentViewModel.ErrorMessage);
        
        if (HorizontalScrollBar != null)
        {
            HorizontalScrollBar.IsVisible = string.IsNullOrWhiteSpace(_currentViewModel.ErrorMessage);
        }

        if (!string.IsNullOrWhiteSpace(_currentViewModel.ErrorMessage))
            return;

        TableContainer.Children.Clear();

        if (_currentViewModel.Headers.Count > 0)
        {
            var headerGrid = CreateRowGrid(_currentViewModel.Headers, true, null);
            TableContainer.Children.Add(headerGrid);
        }

        foreach (var row in _currentViewModel.Rows)
        {
            var cells = new ObservableCollection<string>();
            foreach (var cell in row.Cells)
                cells.Add(cell);
            var rowGrid = CreateRowGrid(cells, row.IsTotal, row.OriginalItemName ?? (cells.Count > 0 ? cells[0] : null));
            TableContainer.Children.Add(rowGrid);
        }

        ScheduleHorizontalScrollSync();
    }

    protected virtual Control CreateRowGrid(ObservableCollection<string> cells, bool isHeader, string? itemName)
    {
        var isTotalRow = isHeader || string.Equals(itemName, "合计", StringComparison.Ordinal);
        // 基准行（首列含"（基准）"标记）整行浅蓝高亮，用于折现率敏感性分析等场景
        var isBaseRow = !isHeader && cells.Count > 0 && (cells[0] ?? "").Contains("（基准）", StringComparison.Ordinal);

        var grid = new Grid
        {
            ColumnSpacing = 0,
            RowSpacing = 0
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FirstColumnWidth) });
        for (int i = 1; i < cells.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DataColumnWidth) });
        }

        Border WrapCell(Control content, bool header, bool baseRow = false)
        {
            var border = new Border
            {
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(0, 0, 1, 1),
                Background = header ? Brushes.LightGray : (baseRow ? new SolidColorBrush(Color.Parse("#EFF6FF")) : Brushes.White),
                Padding = new Thickness(10, 8),
                Child = content
            };
            if (baseRow && !header)
            {
                // 基准行左侧主色条：Grid 叠加，色条贴住单元格左缘
                var wrapper = new Grid();
                border.Child = wrapper;
                border.Padding = new Thickness(13, 8, 10, 8);
                var accentBar = new Border
                {
                    Width = 3,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
                    Background = new SolidColorBrush(Color.Parse("#2563EB"))
                };
                wrapper.Children.Add(content);
                wrapper.Children.Add(accentBar);
            }
            return border;
        }

        for (int i = 0; i < cells.Count; i++)
        {
            var text = cells[i] ?? "";

            // 可行性徽标：可行=绿 / 不可行=红
            if (!isHeader && (text == "可行" || text == "不可行"))
            {
                var isOk = text == "可行";
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(10, 3),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    Background = new SolidColorBrush(isOk ? Color.Parse("#DCFCE7") : Color.Parse("#FEE2E2")),
                    Child = new TextBlock
                    {
                        Text = text,
                        FontSize = 11.5,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(isOk ? Color.Parse("#16A34A") : Color.Parse("#DC2626"))
                    }
                };
                var badgeCell = WrapCell(badge, false, isBaseRow);
                Grid.SetColumn(badgeCell, i);
                grid.Children.Add(badgeCell);
                continue;
            }

            var textBlock = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                FontSize = isHeader ? 14 : 13,
                FontWeight = isTotalRow || (isBaseRow && i == 0) ? (OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold) : FontWeight.Normal,
                Foreground = isBaseRow && i == 0
                    ? new SolidColorBrush(Color.Parse("#2563EB"))
                    : new SolidColorBrush(Color.FromRgb(17, 24, 39))
            };

            var cell = WrapCell(textBlock, isTotalRow, isBaseRow);
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        return grid;
    }
}
