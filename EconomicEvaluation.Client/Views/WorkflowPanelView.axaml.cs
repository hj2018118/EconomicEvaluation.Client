using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.ViewModels;
using EconomicEvaluation.Client.Views;
using System.Text.Json.Nodes;

namespace EconomicEvaluation.Client.Views;

public partial class WorkflowPanelView : UserControl
{
    // 工作流视图模型，存储当前面板绑定的工作流数据
    private WorkflowViewModel? _viewModel;
    // 字典映射表格中的文本框到对应的字段模型、索引和年份，用于跟踪输入框与数据的关联
    private readonly Dictionary<TextBox, (WorkflowFieldViewModel, int, string)> _tableTextBoxMap = new();
    // UI更新挂起标记，使用原子操作防止重复调度UI更新
    private int _updateUiPending;
    // 字段面板更新挂起标记，使用原子操作防止重复调度字段面板更新
    private int _updateFieldsPending;
    // 步骤列表更新挂起标记，使用原子操作防止重复调度步骤列表更新
    private int _updateStepsPending;
    // 字段更新锁，防止在手动更新字段面板时触发集合变更事件导致的循环更新
    private bool _isUpdatingFields;
    // 存储可选提示文本的内容，用于跟踪用户输入的提示文本
    private string _optionalPromptContent = "";
    private bool _suppressOptionalPromptTextChanged;
    private Border? _dialogOverlay;
    private ContentControl? _dialogContentHost;
    private Border? _yearlyFieldsHorizontalScrollBarHost;
    private ScrollBar? _yearlyFieldsHorizontalScrollBar;
    private ScrollViewer? _yearlyFieldsScrollViewer;
    private Grid? _yearlyFieldsGrid;
    private EventHandler<ScrollChangedEventArgs>? _yearlyFieldsScrollChangedHandler;
    private EventHandler<SizeChangedEventArgs>? _yearlyFieldsScrollViewerSizeChangedHandler;
    private EventHandler<AvaloniaPropertyChangedEventArgs>? _yearlyFieldsScrollViewerPropertyChangedHandler;
    private EventHandler<RangeBaseValueChangedEventArgs>? _yearlyFieldsScrollBarValueChangedHandler;

    private void EnsureDialogHost()
    {
        _dialogOverlay ??= this.FindControl<Border>("DialogOverlay");
        _dialogContentHost ??= this.FindControl<ContentControl>("DialogContentHost");
        _yearlyFieldsHorizontalScrollBarHost ??= this.FindControl<Border>("YearlyFieldsHorizontalScrollBarHost");
        _yearlyFieldsHorizontalScrollBar ??= this.FindControl<ScrollBar>("YearlyFieldsHorizontalScrollBar");
    }

    private void ShowOverlayMessage(string title, string message)
    {
        EnsureDialogHost();
        if (_dialogOverlay == null || _dialogContentHost == null)
            return;

        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.Normal, Foreground = Brushes.Black });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Brushes.Gray });
        var closeBtn = new Button
        {
            Content = "关闭",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right
        };
        closeBtn.Click += (_, _) =>
        {
            _dialogOverlay.IsVisible = false;
            _dialogContentHost.Content = null;
        };
        panel.Children.Add(closeBtn);

        _dialogContentHost.Content = panel;
        _dialogOverlay.IsVisible = true;
    }

    private void UnbindYearlyFieldsHorizontalScrollBar()
    {
        if (_yearlyFieldsScrollViewer != null)
        {
            if (_yearlyFieldsScrollChangedHandler != null)
                _yearlyFieldsScrollViewer.ScrollChanged -= _yearlyFieldsScrollChangedHandler;
            if (_yearlyFieldsScrollViewerSizeChangedHandler != null)
                _yearlyFieldsScrollViewer.SizeChanged -= _yearlyFieldsScrollViewerSizeChangedHandler;
            if (_yearlyFieldsScrollViewerPropertyChangedHandler != null)
                _yearlyFieldsScrollViewer.PropertyChanged -= _yearlyFieldsScrollViewerPropertyChangedHandler;
        }

        if (_yearlyFieldsHorizontalScrollBar != null && _yearlyFieldsScrollBarValueChangedHandler != null)
            _yearlyFieldsHorizontalScrollBar.ValueChanged -= _yearlyFieldsScrollBarValueChangedHandler;

        _yearlyFieldsScrollViewer = null;
        _yearlyFieldsGrid = null;
        _yearlyFieldsScrollChangedHandler = null;
        _yearlyFieldsScrollViewerSizeChangedHandler = null;
        _yearlyFieldsScrollViewerPropertyChangedHandler = null;
        _yearlyFieldsScrollBarValueChangedHandler = null;
    }

    private void HideYearlyFieldsHorizontalScrollBar()
    {
        EnsureDialogHost();
        UnbindYearlyFieldsHorizontalScrollBar();
        if (_yearlyFieldsHorizontalScrollBar != null)
            _yearlyFieldsHorizontalScrollBar.IsVisible = false;
        if (_yearlyFieldsHorizontalScrollBarHost != null)
            _yearlyFieldsHorizontalScrollBarHost.IsVisible = false;
    }

    private void BindYearlyFieldsHorizontalScrollBar(ScrollViewer scrollViewer, Grid grid)
    {
        EnsureDialogHost();
        if (_yearlyFieldsHorizontalScrollBarHost == null || _yearlyFieldsHorizontalScrollBar == null)
            return;

        UnbindYearlyFieldsHorizontalScrollBar();
        _yearlyFieldsScrollViewer = scrollViewer;
        _yearlyFieldsGrid = grid;

        _yearlyFieldsHorizontalScrollBarHost.IsVisible = true;
        _yearlyFieldsHorizontalScrollBar.IsVisible = true;

        var isScrolling = false;
        var pendingSync = false;

        void HideInternalHorizontalScrollBars()
        {
            foreach (var sb in scrollViewer.GetVisualDescendants().OfType<ScrollBar>())
            {
                if (sb.Orientation != Avalonia.Layout.Orientation.Horizontal)
                    continue;
                sb.IsVisible = false;
                sb.IsHitTestVisible = false;
                sb.Height = 0;
                sb.MinHeight = 0;
                sb.MaxHeight = 0;
                sb.Margin = new Thickness(0);
            }
        }

        void Sync()
        {
            HideInternalHorizontalScrollBars();

            var contentWidth = grid.Bounds.Width;
            if (contentWidth <= 0)
                contentWidth = grid.DesiredSize.Width;
            if (contentWidth <= 0)
                contentWidth = grid.MinWidth;

            var extentWidth = Math.Max(scrollViewer.Extent.Width, contentWidth);

            var viewportWidth = scrollViewer.Viewport.Width;
            if (viewportWidth <= 0)
                viewportWidth = scrollViewer.Bounds.Width;
            if (viewportWidth <= 0)
            {
                var hostWidth = _yearlyFieldsHorizontalScrollBarHost.Bounds.Width;
                var hostPadding = _yearlyFieldsHorizontalScrollBarHost.Padding;
                viewportWidth = Math.Max(0, hostWidth - hostPadding.Left - hostPadding.Right);
            }
            var scrollableWidth = extentWidth - viewportWidth;

            _yearlyFieldsHorizontalScrollBar.Maximum = Math.Max(0, scrollableWidth);
            _yearlyFieldsHorizontalScrollBar.ViewportSize = viewportWidth;
            _yearlyFieldsHorizontalScrollBar.Value = scrollViewer.Offset.X;

            var visible = scrollableWidth > 0 && scrollViewer.IsVisible;
            _yearlyFieldsHorizontalScrollBar.IsVisible = visible;
            _yearlyFieldsHorizontalScrollBarHost.IsVisible = visible;
        }

        void ScheduleSync()
        {
            if (pendingSync)
                return;

            pendingSync = true;
            Dispatcher.UIThread.Post(() =>
            {
                pendingSync = false;
                Sync();
            }, DispatcherPriority.Background);
        }

        _yearlyFieldsScrollChangedHandler = (_, _) =>
        {
            if (isScrolling)
                return;
            isScrolling = true;
            Sync();
            isScrolling = false;
        };
        scrollViewer.ScrollChanged += _yearlyFieldsScrollChangedHandler;

        _yearlyFieldsScrollBarValueChangedHandler = (_, e) =>
        {
            if (isScrolling)
                return;
            isScrolling = true;
            scrollViewer.Offset = new Vector(e.NewValue, scrollViewer.Offset.Y);
            isScrolling = false;
        };
        _yearlyFieldsHorizontalScrollBar.ValueChanged += _yearlyFieldsScrollBarValueChangedHandler;

        _yearlyFieldsScrollViewerSizeChangedHandler = (_, _) => ScheduleSync();
        scrollViewer.SizeChanged += _yearlyFieldsScrollViewerSizeChangedHandler;
        grid.SizeChanged += (_, _) => ScheduleSync();

        _yearlyFieldsScrollViewerPropertyChangedHandler = (_, e) =>
        {
            if (e.Property == ScrollViewer.ExtentProperty ||
                e.Property == ScrollViewer.ViewportProperty ||
                e.Property == ScrollViewer.OffsetProperty)
            {
                ScheduleSync();
            }
        };
        scrollViewer.PropertyChanged += _yearlyFieldsScrollViewerPropertyChangedHandler;

        scrollViewer.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(Sync, DispatcherPriority.Background);

        EventHandler? layoutHandler = null;
        layoutHandler = (_, _) =>
        {
            if (scrollViewer.Viewport.Width <= 0)
                return;
            ScheduleSync();
            scrollViewer.LayoutUpdated -= layoutHandler;
        };
        scrollViewer.LayoutUpdated += layoutHandler;

        ScheduleSync();
    }

    // 构造函数：初始化工作流面板视图
    public WorkflowPanelView()
    {
        // 初始化Avalonia组件，加载XAML定义的UI元素
        InitializeComponent();
        EnsureDialogHost();
        AttachedToVisualTree += (_, _) => EnsureDialogHost();
        // 订阅可选提示文本框的文本变更事件，处理用户输入
        OptionalPromptTextBox.TextChanged += OnOptionalPromptTextChanged;
    }

    // 绑定视图模型到当前面板，建立视图与数据的关联
    public void BindViewModel(WorkflowViewModel viewModel)
    {
        // 保存传入的视图模型实例
        _viewModel = viewModel;

        // 如果视图模型不为空，订阅所有需要的事件
        if (_viewModel != null)
        {
            // 订阅视图模型的属性变更事件，当任何属性变化时调度UI更新
            _viewModel.PropertyChanged += (s, e) => ScheduleUpdateUI();
            // 订阅当前步骤字段集合的变更事件，当字段集合变化时调度字段面板更新
            _viewModel.CurrentStepFields.CollectionChanged += OnFieldsCollectionChanged;
            // 订阅步骤状态集合的变更事件，当步骤状态变化时调度步骤列表更新
            _viewModel.StepStatuses.CollectionChanged += (s, e) => ScheduleUpdateStepsList();
            // 初始化时立即执行一次UI更新，渲染初始状态
            UpdateUI();
        }
    }

    // 可选提示文本框的文本变更事件处理函数，当用户输入提示文本时触发
    private void OnOptionalPromptTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressOptionalPromptTextChanged)
            return;

        // 验证发送事件的对象是文本框
        if (sender is TextBox textBox)
        {
            // 更新本地存储的提示文本内容，空值转换为空字符串
            _optionalPromptContent = textBox.Text ?? "";
            // 更新字符计数显示，将文本长度转换为字符串显示在界面上
            PromptCharCount.Text = _optionalPromptContent.Length.ToString();
            // 将更新后的提示文本同步到视图模型，如果视图模型存在则调用其设置方法
            _viewModel?.SetOptionalPrompt(_optionalPromptContent);
        }
    }

    // 当前步骤字段集合的变更事件处理函数，当字段集合添加/移除/更新时触发
    private void OnFieldsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // 如果当前正在手动更新字段面板，忽略本次集合变更，防止循环触发更新
        if (_isUpdatingFields)
            return;

        // 调度字段面板更新，将更新操作加入UI线程队列
        ScheduleUpdateFieldsPanel();
    }

    // 调度UI更新的方法，使用原子操作确保同一时间只有一个更新请求被处理
    private void ScheduleUpdateUI()
    {
        // 原子操作：将_updateUiPending从0修改为1，如果修改成功（返回0，说明之前未挂起更新）
        if (Interlocked.CompareExchange(ref _updateUiPending, 1, 0) == 0)
        {
            // 在UI线程上执行更新操作，确保所有UI操作都在主线程执行
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // 重置挂起标记，允许下一次更新请求被调度
                _updateUiPending = 0;
                // 执行实际的UI更新逻辑
                UpdateUI();
            });
        }
    }
    // 调度字段面板更新的方法：使用原子操作确保同一时间只有一个更新请求被处理
    private void ScheduleUpdateFieldsPanel()
    {
        // 原子操作：将_updateFieldsPending从0修改为1，如果修改成功（返回0，说明之前未挂起更新）
        if (Interlocked.CompareExchange(ref _updateFieldsPending, 1, 0) == 0)
        {
            // 在UI线程上异步执行更新操作，确保所有UI操作都在主线程执行
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // 重置挂起标记，允许下一次更新请求被调度
                _updateFieldsPending = 0;
                // 执行实际的字段面板更新逻辑
                UpdateFieldsPanel();
            });
        }
    }

    // 调度步骤列表更新的方法：使用原子操作确保同一时间只有一个更新请求被处理
    private void ScheduleUpdateStepsList()
    {
        // 原子操作：将_updateStepsPending从0修改为1，如果修改成功（返回0，说明之前未挂起更新）
        if (Interlocked.CompareExchange(ref _updateStepsPending, 1, 0) == 0)
        {
            // 在UI线程上异步执行更新操作，确保所有UI操作都在主线程执行
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // 重置挂起标记，允许下一次更新请求被调度
                _updateStepsPending = 0;
                // 执行实际的步骤列表更新逻辑
                UpdateStepsList();
            });
        }
    }

    // 整体UI更新方法：刷新工作流面板所有核心UI元素
    private void UpdateUI()
    {
        // 如果视图模型为空，直接返回避免空引用异常
        if (_viewModel == null)
            return;

        // 更新工作流标题文本，绑定视图模型中的标题数据
        WorkflowTitle.Text = _viewModel.WorkflowTitle;
        // 更新工作流描述文本，绑定视图模型中的描述数据
        WorkflowDescription.Text = _viewModel.WorkflowDescription;
        // 更新工作流状态文本，绑定视图模型中的状态数据
        StatusText.Text = _viewModel.WorkflowStatusText;
        // 更新工作流进度条数值，绑定视图模型中的进度数据
        WorkflowProgressBar.Value = _viewModel.WorkflowProgress;

        // 调用可选提示区域更新方法
        UpdateOptionalPromptSection();
        // 调用步骤列表更新方法
        UpdateStepsList();
        // 调用字段面板更新方法
        UpdateFieldsPanel();
    }

    // 更新可选提示区域的UI状态和内容
    private void UpdateOptionalPromptSection()
    {
        // 如果视图模型为空，直接返回避免空引用异常
        if (_viewModel == null)
            return;

        // 从视图模型获取可选提示区域是否需要启用
        bool isEnabled = _viewModel.CurrentStepOptionalPromptEnabled;
        // 设置提示区域的可见性，匹配启用状态
        OptionalPromptSection.IsVisible = isEnabled;

        // 如果提示区域需要显示
        if (isEnabled)
        {
            // 仅当文本框当前内容与视图模型不一致时才更新，避免触发不必要的文本变更事件
            if (OptionalPromptTextBox.Text != _viewModel.CurrentStepOptionalPrompt)
            {
                // 同步视图模型中的提示文本到文本框，空值转换为空字符串避免null
                _suppressOptionalPromptTextChanged = true;
                OptionalPromptTextBox.Text = _viewModel.CurrentStepOptionalPrompt ?? "";
                _suppressOptionalPromptTextChanged = false;
            }
            // 更新字符计数显示，将文本长度转换为字符串展示在界面上
            PromptCharCount.Text = OptionalPromptTextBox.Text.Length.ToString();
        }
    }

    // 更新步骤列表的UI，同步视图模型中的步骤状态到界面按钮
    private void UpdateStepsList()
    {
        // 如果视图模型为空，直接返回避免空引用异常
        if (_viewModel == null)
            return;

        // 创建当前步骤数据的临时列表，存储所有步骤的核心展示数据
        var currentItems = new List<(int Index, string Title, bool IsCurrent, bool IsFilled, bool IsComplete, IBrush StatusColor)>();
        // 遍历视图模型中的所有步骤状态，将数据添加到临时列表
        foreach (var step in _viewModel.StepStatuses)
        {
            currentItems.Add((step.Index, step.Title, step.IsCurrent, step.IsFilled, step.IsComplete, step.StatusColor));
        }

        // 创建现有按钮的字典，用于快速查找已存在的步骤按钮，键为步骤索引
        var existingButtons = new Dictionary<int, Button>();
        // 遍历步骤列表容器中的所有子元素，筛选出有效的步骤按钮并存入字典
        foreach (var item in StepsList.Items)
        {
            if (item is Button btn && btn.Tag is int index)
            {
                existingButtons[index] = btn;
            }
        }

        // 遍历当前所有步骤数据，更新或创建对应的步骤按钮
        foreach (var (index, title, isCurrent, isFilled, isComplete, statusColor) in currentItems)
        {
            // 如果当前步骤索引在现有按钮字典中存在，直接更新按钮内容
            if (existingButtons.TryGetValue(index, out var existingBtn))
            {
                // 调用按钮更新方法，刷新按钮的文本、状态和样式
                UpdateStepButton(existingBtn, title, isCurrent, isFilled, isComplete, statusColor);
                // 从字典中移除已处理的按钮，剩余的就是需要删除的无效按钮
                existingButtons.Remove(index);
            }
            else
            {
                // 如果现有按钮中没有当前步骤的按钮，创建新的步骤按钮
                var newBtn = CreateStepButton(index, title, isCurrent, isFilled, isComplete, statusColor);
                // 将新按钮添加到步骤列表容器中
                StepsList.Items.Add(newBtn);
            }
        }

        // 遍历所有剩余的无效按钮（不再需要的旧步骤按钮）
        foreach (var btn in existingButtons.Values)
        {
            // 移除按钮的点击事件订阅，避免内存泄漏
            btn.Click -= OnStepClick;
            // 从步骤列表容器中移除该按钮
            StepsList.Items.Remove(btn);
        }
    }

    // 创建新的步骤按钮，初始化按钮的布局、样式和事件
    private Button CreateStepButton(int index, string title, bool isCurrent, bool isFilled, bool isComplete, IBrush statusColor)
    {
        // 实例化新按钮，设置基础间距和Tag（存储步骤索引用于后续识别）
        var button = new Button
        {
            Margin = new Thickness(0, 4),
            Tag = index
        };
        // 为按钮添加工作流步骤的基础样式类
        button.Classes.Add("workflow-step");
        // 更新按钮的样式类，根据是否为当前步骤、是否已填写设置对应样式
        UpdateStepButtonClasses(button, isCurrent, isFilled);

        // 创建按钮内部的网格布局，定义四列布局分别存储状态圆点、标题文本、状态图标
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };

        // 创建步骤状态指示器
        var stepIndicatorHost = new ContentControl
        {
            Width = 14,
            Height = 14,
            Margin = new Thickness(0, 0, 10, 0),
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Content = CreateStepIndicator(isComplete, statusColor)
        };
        Grid.SetColumn(stepIndicatorHost, 0);

        // 创建步骤标题文本块，显示步骤的名称
        var titleText = new TextBlock
        {
            Text = title,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Medium
        };
        // 将标题文本放置在网格的第二列
        Grid.SetColumn(titleText, 1);

        // 创建步骤状态图标
        var statusIconHost = new ContentControl
        {
            Content = CreateStatusIcon(isFilled, isComplete)
        };
        Grid.SetColumn(statusIconHost, 2);

        // 将所有子元素添加到网格布局中
        grid.Children.Add(stepIndicatorHost);
        grid.Children.Add(titleText);
        grid.Children.Add(statusIconHost);

        // 将网格设置为按钮的内容
        button.Content = grid;
        // 订阅按钮的点击事件，处理步骤切换逻辑
        button.Click += OnStepClick;

        // 返回创建完成的按钮
        return button;
    }

    // 更新步骤按钮的内容和状态，同步视图模型数据到已存在的步骤按钮
    private void UpdateStepButton(Button button, string title, bool isCurrent, bool isFilled, bool isComplete, IBrush statusColor)
    {
        // 更新按钮的CSS样式类，匹配当前步骤状态
        UpdateStepButtonClasses(button, isCurrent, isFilled);

        // 验证按钮的内容是网格布局（与创建时的结构一致）
        if (button.Content is Grid grid)
        {
            // 遍历网格内的所有子元素，更新对应控件的内容
            foreach (var child in grid.Children)
            {
                // 如果是第二列（标题列）的文本块，更新步骤标题
                if (child is TextBlock textBlock && Grid.GetColumn(textBlock) == 1)
                {
                    textBlock.Text = title;
                }
                else if (child is ContentControl stepIndicatorHost && Grid.GetColumn(stepIndicatorHost) == 0)
                {
                    stepIndicatorHost.Content = CreateStepIndicator(isComplete, statusColor);
                }
                else if (child is ContentControl statusIconHost && Grid.GetColumn(statusIconHost) == 2)
                {
                    statusIconHost.Content = CreateStatusIcon(isFilled, isComplete);
                }
            }
        }
    }

    // 更新步骤按钮的CSS样式类，根据步骤状态添加/移除对应样式
    private void UpdateStepButtonClasses(Button button, bool isCurrent, bool isFilled)
    {
        // 先移除所有可能的状态类，避免样式冲突
        button.Classes.Remove("current");
        button.Classes.Remove("filled");
        button.Classes.Remove("pending");

        // 当前步骤添加current样式，已完成步骤添加filled样式，待处理步骤添加pending样式
        if (isCurrent)
            button.Classes.Add("current");
        else if (isFilled)
            button.Classes.Add("filled");
        else
            button.Classes.Add("pending");
    }

    private Control CreateStepIndicator(bool isComplete, IBrush statusColor)
    {
        return new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = statusColor
        };
    }

    private Control CreateStatusIcon(bool isFilled, bool isComplete)
    {
        if (isComplete)
            return CreateIconViewbox(Geometry.Parse("M20 6 L9 17 L4 12"), new SolidColorBrush(Color.Parse("#10B981")), new Thickness(0));

        if (isFilled)
            return CreateIconViewbox(Geometry.Parse("M6 12 H18"), new SolidColorBrush(Color.Parse("#F59E0B")), new Thickness(0));

        return CreateIconViewbox(Geometry.Parse("M12 6 V14 M12 18 L12 18"), new SolidColorBrush(Color.Parse("#EF4444")), new Thickness(8, 0, 0, 0));
    }

    private Viewbox CreateIconViewbox(Geometry geometry, IBrush stroke, Thickness margin)
    {
        return new Viewbox
        {
            Width = 14,
            Height = 14,
            Margin = margin,
            Child = new Path
            {
                Data = geometry,
                Stroke = stroke,
                StrokeThickness = 2,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round
            }
        };
    }

    // 更新字段面板的所有内容，同步当前步骤的字段数据到界面
    private void UpdateFieldsPanel()
    {
        // 视图模型为空时直接返回，避免空引用异常
        if (_viewModel == null)
            return;

        // 设置字段更新锁定标记，防止触发集合变更事件导致循环更新
        _isUpdatingFields = true;
        try
        {
            // 清空文本框映射字典，准备重新建立关联
            _tableTextBoxMap.Clear();

            // 更新步骤标题和提示文本，绑定视图模型中的当前步骤数据
            StepTitle.Text = _viewModel.CurrentStepTitle;
            StepPrompt.Text = _viewModel.CurrentStepPrompt;

            // 将当前步骤的字段集合转换为列表，方便后续处理
            var fields = _viewModel.CurrentStepFields.ToList();

            // 如果没有任何字段，显示空状态提示
            if (fields.Count == 0)
            {
                // 清空字段面板的所有子元素
                FieldsPanel.Children.Clear();
                HideYearlyFieldsHorizontalScrollBar();
                // 创建空状态的面板容器
                var noFieldsPanel = new StackPanel { Spacing = 8 };
                // 添加提示文本，告知用户当前步骤无字段
                noFieldsPanel.Children.Add(new TextBlock
                {
                    Text = "当前步骤没有定义任何字段",
                    FontSize = 13,
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                });
                // 将空状态面板添加到字段面板
                FieldsPanel.Children.Add(noFieldsPanel);
                return;
            }

            var existingNormalTable = FieldsPanel.Children
                .OfType<Border>()
                .Select(b => b.Child)
                .OfType<Grid>()
                .FirstOrDefault();

            if (existingNormalTable != null)
            {
                UpdateFieldsTable(existingNormalTable, fields);
                return;
            }

            var hasPerYearFields = fields.Any(f => f.PerYear);
            if (!hasPerYearFields)
                HideYearlyFieldsHorizontalScrollBar();

            CreateFieldsTable(fields);
        }
        finally
        {
            // 无论更新成功或失败，都释放字段更新锁定标记
            _isUpdatingFields = false;
        }
    }

    // 创建字段表格，根据字段类型拆分年度字段和普通字段分别创建表格
    private void CreateFieldsTable(List<WorkflowFieldViewModel> fields)
    {
        // 清空字段面板的所有子元素，准备重新构建
        FieldsPanel.Children.Clear();
        HideYearlyFieldsHorizontalScrollBar();

        // 拆分字段：筛选出需要按年度填写的字段
        var perYearFields = fields.Where(f => f.PerYear).ToList();
        // 筛选出普通字段（不需要按年度填写）
        var normalFields = fields.Where(f => !f.PerYear).ToList();

        // 如果有年度字段，创建年度字段表格
        if (perYearFields.Count > 0)
        {
            CreateYearlyFieldsTable(perYearFields);
        }

        // 如果有普通字段，创建普通字段表格
        if (normalFields.Count > 0)
        {
            CreateNormalFieldsTable(normalFields);
        }
    }

    // 创建年度字段表格，用于展示和编辑需要按年份填写的字段
    private void CreateYearlyFieldsTable(List<WorkflowFieldViewModel> perYearFields)
    {
        // 遍历所有年度字段，确保每个字段的年度值字典已初始化
        foreach (var field in perYearFields)
        {
            EnsureYearlyValuesInitialized(field);
        }

        EnsureDialogHost();
        if (_yearlyFieldsHorizontalScrollBarHost == null || _yearlyFieldsHorizontalScrollBar == null)
            return;

        var scrollViewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 8, 0, 0),
            MinHeight = 200,
            MaxHeight = 400,
            Tag = "YearlyFieldsTable"
        };

        // 创建表格容器边框，作为整个年度表格的外层容器
        var tableContainer = new Border
        {
            // 背景色设为白色，符合表单设计风格
            Background = Brushes.White,
            // 边框颜色使用浅灰色，区分表格与背景
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            // 边框粗细为1px
            BorderThickness = new Thickness(1),
            // 圆角12px，符合现代UI设计
            CornerRadius = new CornerRadius(12),
            // 内边距设为0，避免容器内部留白
            Padding = new Thickness(0)
        };

        // 创建垂直堆栈面板，用于排列表格的标题栏、表格主体和底部提示
        var stackPanel = new StackPanel();

        // 创建表格标题栏边框，包裹标题文本
        var titleBorder = new Border
        {
            // 标题栏背景色使用极浅的灰色，与表格主体区分
            Background = new SolidColorBrush(Color.Parse("#F9FAFB")),
            // 标题栏内边距，调整文本与边框的间距
            Padding = new Thickness(12, 8),
            // 顶部左右圆角，与外层容器的圆角对齐
            CornerRadius = new CornerRadius(12, 12, 0, 0)
        };
        // 创建水平堆栈面板，排列标题文本和年份范围提示
        var titleStack = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        // 添加主标题文本"按年填写字段"
        titleStack.Children.Add(new TextBlock
        {
            Text = "按年填写字段",
            FontSize = 13,
            // 标题加粗，突出层级
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            // 标题文本颜色使用深灰色，保证可读性
            Foreground = new SolidColorBrush(Color.Parse("#374151"))
        });

        // 获取年份范围文本，如果存在则添加到标题中
        var yearRangeText = GetYearRangeText(perYearFields);
        if (!string.IsNullOrEmpty(yearRangeText))
        {
            titleStack.Children.Add(new TextBlock
            {
                // 显示年份范围，用括号包裹
                Text = $"({yearRangeText})",
                FontSize = 12,
                // 辅助文本使用中灰色，弱化层级
                Foreground = new SolidColorBrush(Color.Parse("#6B7280"))
            });
        }
        // 将标题堆栈设置为标题边框的子元素
        titleBorder.Child = titleStack;
        // 将标题边框添加到垂直堆栈面板
        stackPanel.Children.Add(titleBorder);

        // 从所有年度字段中提取所有涉及的年份，按时间排序
        var years = GetAllYearsFromFields(perYearFields);
        // 创建表格网格，设置最小宽度：当年份少时最小600px，年份多时按每列100px计算总宽度
        var grid = new Grid { MinWidth = Math.Max(600, years.Count * 100 + 220) };

        // 添加第一列（字段名列）的列定义：固定宽度150px，最小120px
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150, GridUnitType.Pixel), MinWidth = 120 });
        // 添加第二列（单位列）的列定义：固定宽度70px，最小50px
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70, GridUnitType.Pixel), MinWidth = 50 });
        // 为每个年份添加一列，每列固定宽度100px，最小80px
        foreach (var year in years)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100, GridUnitType.Pixel), MinWidth = 80 });
        }

        // 添加表头行的行定义，高度自动适应内容
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // 为每个年度字段添加行：先添加数据行，再添加分隔行（最后一个字段不添加分隔行）
        for (int i = 0; i < perYearFields.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (i < perYearFields.Count - 1)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Pixel) });
            }
        }

        // 创建字段名列的表头边框
        var headerBorder = new Border
        {
            // 表头背景色使用浅灰色，与数据行区分
            Background = new SolidColorBrush(Color.Parse("#F3F4F6")),
            // 边框颜色使用浅灰色，分隔不同列表头
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            // 边框粗细：底部2px，右侧1px，与表头下方的分割线对齐
            BorderThickness = new Thickness(0, 0, 1, 2),
            Child = new TextBlock
            {
                Text = "字段名",
                FontSize = 12,
                // 表头文本加粗
                FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
                // 表头文本颜色使用中灰色
                Foreground = new SolidColorBrush(Color.Parse("#4B5563")),
                // 表头内边距，调整文本与边框的间距
                Padding = new Thickness(12, 10)
            }
        };
        // 将字段名列表头放置在第0行第0列
        Grid.SetRow(headerBorder, 0);
        Grid.SetColumn(headerBorder, 0);
        // 将表头添加到表格网格
        grid.Children.Add(headerBorder);

        // 创建单位列的表头边框
        var unitHeaderBorder = new Border
        {
            // 背景色与字段名列表头一致
            Background = new SolidColorBrush(Color.Parse("#F3F4F6")),
            // 边框颜色与字段名列表头一致
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            // 边框粗细与字段名列表头一致
            BorderThickness = new Thickness(0, 0, 1, 2),
            Child = new TextBlock
            {
                Text = "单位",
                FontSize = 12,
                FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.Parse("#4B5563")),
                Padding = new Thickness(8, 10),
                // 单位列文本水平居中
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
            }
        };
        // 将单位列表头放置在第0行第1列
        Grid.SetRow(unitHeaderBorder, 0);
        Grid.SetColumn(unitHeaderBorder, 1);
        grid.Children.Add(unitHeaderBorder);

        // 遍历所有年份，创建年份列的表头
        for (int colIndex = 0; colIndex < years.Count; colIndex++)
        {
            var yearText = years[colIndex];
            // 如果年份文本没有以"年"结尾，自动添加"年"字，统一显示格式
            if (!yearText.EndsWith("年"))
            {
                yearText += "年";
            }
            // 创建年份列表头边框
            var yearHeaderBorder = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#F3F4F6")),
                BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
                // 最后一个年份列的右侧边框设为0，避免重复边框
                BorderThickness = new Thickness(0, 0, colIndex < years.Count - 1 ? 1 : 0, 2),
                Child = new TextBlock
                {
                    Text = yearText,
                    FontSize = 12,
                    FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.Parse("#4B5563")),
                    Padding = new Thickness(8, 10),
                    // 年份列文本水平居中
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
                }
            };
            // 将年份列表头放置在第0行，对应列索引+2（前两列是字段名和单位）
            Grid.SetRow(yearHeaderBorder, 0);
            Grid.SetColumn(yearHeaderBorder, colIndex + 2);
            grid.Children.Add(yearHeaderBorder);
        }

        // 遍历所有年度字段，创建每一行的数据单元格
        for (int rowIndex = 0; rowIndex < perYearFields.Count; rowIndex++)
        {
            var field = perYearFields[rowIndex];
            // 计算数据行的实际行索引：每两行（数据行+分隔行）对应一个字段，起始行是1（第0行是表头）
            var dataRowIndex = rowIndex * 2 + 1;

            // 创建字段名单元格的边框
            var fieldNameBorder = new Border
            {
                BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
                // 边框粗细：右侧1px，底部0，与单元格分割线对齐
                BorderThickness = new Thickness(0, 0, 1, 0),
                // 字段名垂直居中
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Child = new TextBlock
                {
                    // 字段名后添加必填星号，如果字段是必填项
                    Text = field.Name + (field.IsRequired ? " *" : ""),
                    FontSize = 13,
                    Padding = new Thickness(12, 12),
                    // 文本自动换行，避免长字段名溢出
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    // 字段名水平居中
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
                }
            };
            // 将字段名单元格放置在数据行的第0列
            Grid.SetRow(fieldNameBorder, dataRowIndex);
            Grid.SetColumn(fieldNameBorder, 0);
            grid.Children.Add(fieldNameBorder);

            // 创建单位单元格的边框
            var unitBorder = new Border
            {
                BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
                BorderThickness = new Thickness(0, 0, 1, 0),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Child = new TextBlock
                {
                    // 单位文本，空值转换为空字符串避免null
                    Text = field.Unit ?? "",
                    FontSize = 13,
                    Padding = new Thickness(8, 12),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                }
            };
            // 将单位单元格放置在数据行的第1列
            Grid.SetRow(unitBorder, dataRowIndex);
            Grid.SetColumn(unitBorder, 1);
            grid.Children.Add(unitBorder);

            // 遍历所有年份，创建当前字段每个年份的输入框
            for (int colIndex = 0; colIndex < years.Count; colIndex++)
            {
                var year = years[colIndex];
                // 创建年份输入文本框
                var yearInput = new TextBox
                {
                    // 输入框上下边距，调整与单元格边框的间距
                    Margin = new Thickness(0, 4, 0, 4),
                    Padding = new Thickness(8, 6),
                    // 添加工作流输入框的样式类
                    Classes = { "workflow-input" },
                    // 输入框水平填充整个单元格
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    // 输入框文本居中对齐
                    TextAlignment = TextAlignment.Center,
                    BorderBrush = new SolidColorBrush(Color.Parse("#D1D5DB")),
                    // 最后一个年份列的右侧边框设为1，统一所有输入框的边框粗细
                    BorderThickness = new Thickness(1, 0, colIndex < years.Count - 1 ? 1 : 1, 0)
                };

                // 为输入框创建右键菜单，支持单元格的快捷操作
                yearInput.ContextMenu = CreateTableCellContextMenu(field, year, years);
                if (OperatingSystem.IsBrowser())
                {
                    yearInput.PointerPressed += (_, e) =>
                    {
                        var point = e.GetCurrentPoint(yearInput);
                        if (point.Properties.IsRightButtonPressed && yearInput.ContextMenu != null)
                        {
                            yearInput.ContextMenu.Open(yearInput);
                            e.Handled = true;
                        }
                    };
                }

                // 使用数据绑定将文本框与字段的年度值字典关联
                var binding = new Binding($"YearlyValues[{year}]")
                {
                    Source = field,
                    Mode = BindingMode.TwoWay
                };
                yearInput.Bind(TextBox.TextProperty, binding);

                // 将年份输入框放置在数据行的对应列（列索引+2）
                Grid.SetRow(yearInput, dataRowIndex);
                Grid.SetColumn(yearInput, colIndex + 2);
                grid.Children.Add(yearInput);
            }

            // 如果不是最后一个字段，创建行分隔线
            if (rowIndex < perYearFields.Count - 1)
            {
                // 分隔线的行索引是数据行索引+1
                var separatorRowIndex = dataRowIndex + 1;
                // 创建分隔线边框，高度1px，作为行之间的分割
                var separator = new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#E5E7EB")),
                    Height = 1
                };
                // 将分隔线放置在分隔行，跨所有列（字段名列+单位列+年份列）
                Grid.SetRow(separator, separatorRowIndex);
                Grid.SetColumn(separator, 0);
                Grid.SetColumnSpan(separator, years.Count + 2);
                grid.Children.Add(separator);
            }
        }

        // 将表格网格添加到垂直堆栈面板
        stackPanel.Children.Add(grid);

        // 如果年份数量超过5个，添加滚动提示栏（当前代码中提示文本为空，保留布局框架）
        if (years.Count > 5)
        {
            var scrollHint = new Border
            {
                Padding = new Thickness(8, 4),
                // 提示栏背景色使用浅蓝色，突出提示
                Background = new SolidColorBrush(Color.Parse("#EFF6FF")),
                // 底部左右圆角，与外层容器的圆角对齐
                CornerRadius = new CornerRadius(0, 0, 12, 12)
            };
            scrollHint.Child = new TextBlock
            {
                Text = "",
                FontSize = 11,
                // 提示文本颜色使用蓝色
                Foreground = new SolidColorBrush(Color.Parse("#3B82F6")),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
            };
            stackPanel.Children.Add(scrollHint);
        }

        tableContainer.Child = stackPanel;
        scrollViewer.Content = tableContainer;

        FieldsPanel.Children.Add(scrollViewer);
        BindYearlyFieldsHorizontalScrollBar(scrollViewer, grid);
    }

    // 创建普通字段表格：处理不需要按年度填写的字段，构建基础表单布局
    private void CreateNormalFieldsTable(List<WorkflowFieldViewModel> normalFields)
    {
        // 创建表格容器边框：作为普通字段表格的外层容器，统一样式风格
        var tableContainer = new Border
        {
            Background = Brushes.White, // 背景设为白色，与表单整体风格统一
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")), // 浅灰色边框，区分表格与页面背景
            BorderThickness = new Thickness(1), // 边框粗细1px，符合现代UI设计
            CornerRadius = new CornerRadius(12), // 圆角12px，柔化视觉边角
            Padding = new Thickness(0), // 内边距设为0，让子元素占满容器空间
            Margin = new Thickness(0, 8, 0, 0), // 添加上边距，与上方的年度字段表格保持间距
        };

        // 创建网格布局表格，用于承载所有普通字段的内容
        var table = new Grid();
        // 先添加表头行，行高自适应内容
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // 遍历所有普通字段，为每个字段添加数据行和分隔行
        for (int i = 0; i < normalFields.Count; i++)
        {
            // 添加当前字段的数据行，行高自适应
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // 除最后一个字段外，都添加字段之间的分隔行
            if (i < normalFields.Count - 1)
            {
                table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
        }
        // 定义第一列（字段名列）：固定宽度180px，最小宽度150px，避免过小影响可读性
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180, GridUnitType.Pixel), MinWidth = 150 });
        // 定义第二列（输入内容列）：剩余宽度自适应填充，最小宽度250px，保证输入框有足够空间
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 250 });

        // 调用方法添加表格的表头元素
        AddTableHeaders(table);
        // 调用方法添加所有普通字段的行内容
        AddNormalFieldRows(table, normalFields);

        // 将网格表格设置为容器边框的子元素
        tableContainer.Child = table;
        // 将整个表格容器添加到字段面板中，完成普通表格的创建
        FieldsPanel.Children.Add(tableContainer);
    }

    // 更新已存在的字段表格：同步最新的字段数据到现有表格，避免重复创建整个表格
    private void UpdateFieldsTable(Grid existingTable, List<WorkflowFieldViewModel> fields)
    {
        // 拆分字段集合：筛选出需要按年度填写的字段
        var perYearFields = fields.Where(f => f.PerYear).ToList();
        // 筛选出普通字段（不需要按年度填写）
        var normalFields = fields.Where(f => !f.PerYear).ToList();

        // 如果存在年度字段，处理年度表格的更新
        if (perYearFields.Count > 0)
        {
            var existingYearlyScrollViewer = FieldsPanel.Children
                .OfType<ScrollViewer>()
                .FirstOrDefault(sv => sv.Tag as string == "YearlyFieldsTable");
            if (existingYearlyScrollViewer != null)
                FieldsPanel.Children.Remove(existingYearlyScrollViewer);

            HideYearlyFieldsHorizontalScrollBar();
            // 重新创建年度字段表格，同步最新数据
            CreateYearlyFieldsTable(perYearFields);
        }
        else
        {
            var existingYearlyScrollViewer = FieldsPanel.Children
                .OfType<ScrollViewer>()
                .FirstOrDefault(sv => sv.Tag as string == "YearlyFieldsTable");
            if (existingYearlyScrollViewer != null)
                FieldsPanel.Children.Remove(existingYearlyScrollViewer);
            HideYearlyFieldsHorizontalScrollBar();
        }

        // 如果存在普通字段，处理普通表格的更新
        if (normalFields.Count > 0)
        {
            // 计算需要的总行数：1行表头 + 每个字段占2行（数据行+分隔行），最后一个字段无分隔行所以减1
            var totalRowsNeeded = 1 + normalFields.Count * 2 - 1;
            
            // 如果现有表格的行定义数超过需要的数量，移除多余的行定义
            while (existingTable.RowDefinitions.Count > totalRowsNeeded)
            {
                existingTable.RowDefinitions.RemoveAt(existingTable.RowDefinitions.Count - 1);
            }

            // 如果现有表格的行定义数不足，添加缺失的行定义
            while (existingTable.RowDefinitions.Count < totalRowsNeeded)
            {
                existingTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            // 复制现有表格的所有子元素到列表，避免遍历过程中修改集合导致异常
            var existingChildren = existingTable.Children.ToList();
            // 创建待删除子元素列表，收集超出行数的控件
            var childrenToRemove = new List<Control>();

            // 遍历所有现有子元素，判断是否超出需要的总行数
            foreach (var child in existingChildren)
            {
                var row = Grid.GetRow(child);
                // 如果子元素所在行号超过最后一行的索引，加入待删除列表
                if (row > totalRowsNeeded - 1)
                {
                    childrenToRemove.Add(child);
                }
            }

            // 批量移除所有超出范围的子元素
            foreach (var child in childrenToRemove)
            {
                existingTable.Children.Remove(child);
            }

            // 遍历所有普通字段，逐个更新或创建字段行
            for (int i = 0; i < normalFields.Count; i++)
            {
                var field = normalFields[i];
                // 计算当前字段数据行的行索引：每个字段占2行，从第1行（表头后第一行）开始
                var rowIndex = i * 2 + 1;

                // 查找当前行第0列（字段名列）的已有元素
                var existingNameBorder = existingTable.Children.FirstOrDefault(c => Grid.GetRow(c) == rowIndex && Grid.GetColumn(c) == 0);
                StackPanel? existingNamePanel = null;
                // 如果找到的元素是边框且内部子元素是堆栈面板，记录为已存在的名字面板
                if (existingNameBorder is Border border && border.Child is StackPanel panel)
                {
                    existingNamePanel = panel;
                }
                // 查找当前行第1列（输入列）的已有输入面板
                var existingInputPanel = existingTable.Children.FirstOrDefault(c => Grid.GetRow(c) == rowIndex && Grid.GetColumn(c) == 1) as StackPanel;

                // 如果已存在名字面板，调用更新方法同步最新字段数据
                if (existingNamePanel != null)
                {
                    UpdateNamePanel(existingNamePanel, field);
                }
                else
                {
                    // 不存在则创建新的名字面板容器边框
                    var nameBorder = new Border
                    {
                        BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")), // 浅灰色右边框，分隔字段名列和输入列
                        BorderThickness = new Thickness(0, 0, 1, 0), // 仅添加右侧边框
                        Padding = new Thickness(0) // 内边距设为0，让子元素占满空间
                    };
                    // 调用方法创建名字面板的具体内容
                    var namePanel = CreateNamePanel(field);
                    nameBorder.Child = namePanel;
                    // 设置名字面板的网格位置
                    Grid.SetRow(nameBorder, rowIndex);
                    Grid.SetColumn(nameBorder, 0);
                    // 将新创建的名字面板添加到表格中
                    existingTable.Children.Add(nameBorder);
                }

                // 如果已存在输入面板，调用更新方法同步最新字段数据
                if (existingInputPanel != null)
                {
                    UpdateInputPanel(existingInputPanel, field);
                }
                else
                {
                    // 不存在则创建新的输入面板
                    var inputPanel = CreateInputPanel(field);
                    // 设置输入面板的网格位置
                    Grid.SetRow(inputPanel, rowIndex);
                    Grid.SetColumn(inputPanel, 1);
                    // 将新创建的输入面板添加到表格中
                    existingTable.Children.Add(inputPanel);
                }

                // 如果不是最后一个字段，需要添加字段间的分隔线
                if (i < normalFields.Count - 1)
                {
                    // 分隔线的行索引是当前数据行的下一行
                    var separatorRowIndex = rowIndex + 1;
                    // 查找当前分隔行是否已存在分隔线
                    var existingSeparator = existingTable.Children.FirstOrDefault(c => 
                        Grid.GetRow(c) == separatorRowIndex && c is Border && (c as Border).Height == 1);
                    // 如果不存在分隔线，创建新的分隔线
                    if (existingSeparator == null)
                    {
                        var separator = new Border
                        {
                            Background = new SolidColorBrush(Color.Parse("#E5E7EB")), // 浅灰色背景作为分隔线
                            Height = 1, // 高度1px，实现线条效果
                            Margin = new Thickness(0) // 外边距设为0，占满整行
                        };
                        // 设置分隔线的网格位置，跨两列显示
                        Grid.SetRow(separator, separatorRowIndex);
                        Grid.SetColumn(separator, 0);
                        Grid.SetColumnSpan(separator, 2);
                        // 将分隔线添加到表格中
                        existingTable.Children.Add(separator);
                    }
                }
            }
        }
    }

    // 获取所有年份的范围文本，用于在表格标题中显示年份区间
    private string GetYearRangeText(List<WorkflowFieldViewModel> perYearFields)
    {
        // 先从所有字段中提取所有涉及的年份集合
        var allYears = GetAllYearsFromFields(perYearFields);
        // 如果年份集合为空，直接返回空字符串
        if (allYears.Count == 0)
            return "";

        // 提取所有年份中的最小年份数字
        var minYear = allYears.Min(y => ExtractYearNumber(y));
        // 提取所有年份中的最大年份数字
        var maxYear = allYears.Max(y => ExtractYearNumber(y));

        // 如果最小年份等于最大年份，只返回单一年份文本
        if (minYear == maxYear)
            return $"{minYear}年";

        // 否则返回年份范围文本，格式为"年份范围: 起始年-结束年"
        return $"年份范围: {minYear}-{maxYear}";
    }

    // 从年份字符串中提取纯数字的年份数值，处理包含"年"字的字符串
    private int ExtractYearNumber(string yearStr)
    {
        // 筛选字符串中的所有数字字符，拼接为纯数字字符串
        var numStr = new string(yearStr.Where(c => char.IsDigit(c)).ToArray());
        // 尝试将数字字符串转换为整数，转换失败则返回0作为默认值
        return int.TryParse(numStr, out var num) ? num : 0;
    }

    // 从所有年度字段中提取所有唯一的年份，按时间顺序排序后返回
    private List<string> GetAllYearsFromFields(List<WorkflowFieldViewModel> perYearFields)
    {
        // 使用HashSet存储年份，自动去重避免重复年份
        var years = new HashSet<string>();
        // 遍历所有年度字段，收集每个字段涉及的年份
        foreach (var field in perYearFields)
        {
            // 如果字段存在目标年份列表，从目标列表中提取年份
            if (field.Targets != null && field.Targets.Any())
            {
                var fieldYears = GetYearsFromTarget(field.Targets);
                foreach (var year in fieldYears)
                {
                    years.Add(year);
                }
            }
            // 如果不存在目标列表但存在年度值字典，从字典键中提取年份
            else if (field.YearlyValues != null)
            {
                foreach (var year in field.YearlyValues.Keys)
                {
                    years.Add(year);
                }
            }
        }
        // 将去重后的年份按数字大小排序，转换为列表返回
        return years.OrderBy(y =>
            {
                // 同样提取每个年份的数字部分用于排序
                var numStr = new string(y.Where(c => char.IsDigit(c)).ToArray());
                return int.TryParse(numStr, out var num) ? num : 0;
            }).ToList();
    }

    // 计算指定年份所有字段的数值总和，返回格式化后的字符串
    private string CalculateYearlyTotal(List<WorkflowFieldViewModel> perYearFields, string year)
    {
        // 初始化总和变量，用于累加所有字段的数值
        double total = 0;
        // 遍历所有年度字段，累加当前年份的数值
        foreach (var field in perYearFields)
        {
            // 检查字段存在年度值字典，且当前年份有值，且值可转换为数字
            if (field.YearlyValues != null && field.YearlyValues.TryGetValue(year, out var value) && double.TryParse(value, out var num))
            {
                // 将转换后的数字累加到总和中
                total += num;
            }
        }
        // 将总和格式化为保留三位小数的字符串返回
        return total.ToString("0.000");
    }

    // 为普通字段表格添加表头，创建字段名称和填写内容两个表头单元格
    private void AddTableHeaders(Grid table)
    {
        // 创建第一个表头（字段名称列）的边框容器
        var headerBorder1 = new Border
        {
            // 表头背景色使用极浅灰色，与表格主体区分
            Background = new SolidColorBrush(Color.Parse("#F9FAFB")),
            // 边框颜色使用浅灰色，分隔列表头和其他元素
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            // 边框粗细：右侧1px，底部2px，与表格分割线样式统一
            BorderThickness = new Thickness(0, 0, 1, 2),
            // 内边距设为0，由内部文本块控制间距
            Padding = new Thickness(0)
        };
        // 创建表头文本块，显示"字段名称"
        headerBorder1.Child = new TextBlock
        {
            Text = "字段名称",
            FontSize = 12,
            // 表头文本加粗，突出层级
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            // 文本颜色使用中灰色，保证可读性
            Foreground = new SolidColorBrush(Color.Parse("#4B5563")),
            // 文本内边距，调整文本与边框的间距
            Padding = new Thickness(12, 10)
        };
        // 将字段名称表头放置在第0行第0列（表格第一行第一列）
        Grid.SetRow(headerBorder1, 0);
        Grid.SetColumn(headerBorder1, 0);
        // 将表头添加到表格网格的子元素集合中
        table.Children.Add(headerBorder1);

        // 创建第二个表头（填写内容列）的边框容器
        var headerBorder2 = new Border
        {
            // 背景色与字段名称列表头一致，保持样式统一
            Background = new SolidColorBrush(Color.Parse("#F9FAFB")),
            // 边框颜色与字段名称列表头一致
            BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
            // 边框粗细：仅底部2px，右侧无边框避免重复边框
            BorderThickness = new Thickness(0, 0, 0, 2),
            // 内边距设为0，由内部文本块控制间距
            Padding = new Thickness(0)
        };
        // 创建表头文本块，显示"填写内容"
        headerBorder2.Child = new TextBlock
        {
            Text = "填写内容",
            FontSize = 12,
            // 表头文本加粗，突出层级
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            // 文本颜色使用中灰色，保证可读性
            Foreground = new SolidColorBrush(Color.Parse("#4B5563")),
            // 文本内边距，调整文本与边框的间距
            Padding = new Thickness(12, 10)
        };
        // 将填写内容表头放置在第0行第1列（表格第一行第二列）
        Grid.SetRow(headerBorder2, 0);
        Grid.SetColumn(headerBorder2, 1);
        // 将表头添加到表格网格的子元素集合中
        table.Children.Add(headerBorder2);
    }

    // 为普通字段表格添加所有字段的行内容，遍历字段创建数据行和分隔线
    private void AddNormalFieldRows(Grid table, List<WorkflowFieldViewModel> fields)
    {
        // 遍历所有普通字段，为每个字段创建对应的行
        for (int i = 0; i < fields.Count; i++)
        {
            // 获取当前遍历的字段对象
            var field = fields[i];
            // 计算当前字段数据行的行索引：每个字段占2行（数据行+分隔行），从第1行开始（第0行是表头）
            var rowIndex = i * 2 + 1;

            // 创建字段名列的边框容器
            var nameBorder = new Border
            {
                // 边框颜色使用浅灰色，分隔字段名列和输入列
                BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")),
                // 边框粗细：仅右侧1px，其他方向无边框
                BorderThickness = new Thickness(0, 0, 1, 0),
                // 内边距设为0，由内部名称面板控制间距
                Padding = new Thickness(0)
            };
            // 调用CreateNamePanel方法创建字段名称面板，包含字段名和必填星号等
            var namePanel = CreateNamePanel(field);
            // 将名称面板设置为边框容器的子元素
            nameBorder.Child = namePanel;
            // 将字段名称边框放置在当前数据行的第0列
            Grid.SetRow(nameBorder, rowIndex);
            Grid.SetColumn(nameBorder, 0);
            // 将字段名称边框添加到表格网格的子元素集合中
            table.Children.Add(nameBorder);

            // 调用CreateInputPanel方法创建输入面板，包含输入框和状态指示器
            var inputPanel = CreateInputPanel(field);
            // 将输入面板放置在当前数据行的第1列
            Grid.SetRow(inputPanel, rowIndex);
            Grid.SetColumn(inputPanel, 1);
            // 将输入面板添加到表格网格的子元素集合中
            table.Children.Add(inputPanel);

            // 如果不是最后一个字段，需要在当前字段行后添加分隔线
            if (i < fields.Count - 1)
            {
                // 创建分隔线边框容器，作为字段之间的分割线
                var separator = new Border
                {
                    // 分隔线背景色使用浅灰色，与表格边框颜色统一
                    Background = new SolidColorBrush(Color.Parse("#E5E7EB")),
                    // 分隔线高度1px，实现细线分割效果
                    Height = 1,
                    // 外边距设为0，让分隔线占满整行宽度
                    Margin = new Thickness(0)
                };
                // 将分隔线放置在当前数据行的下一行（分隔行）
                Grid.SetRow(separator, rowIndex + 1);
                Grid.SetColumn(separator, 0);
                // 设置分隔线跨两列显示，覆盖整个表格宽度
                Grid.SetColumnSpan(separator, 2);
                // 将分隔线添加到表格网格的子元素集合中
                table.Children.Add(separator);
            }
        }
    }

    // 创建字段名称面板：构造包含字段名、必填星号和验证规则的UI容器
    private StackPanel CreateNamePanel(WorkflowFieldViewModel field)
    {
        // 创建垂直堆栈面板作为名称面板的根容器，子元素间距2px
        var namePanel = new StackPanel { Spacing = 2 };

        // 创建水平堆栈面板，用于放置字段名文本和必填星号，元素间距2px
        var nameStack = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 2 };
        // 创建字段名文本块，显示字段的核心名称
        var nameText = new TextBlock
        {
            Text = field.Name, // 绑定视图模型中的字段名称
            FontSize = 13, // 字体大小设为13，保证可读性
            Padding = new Thickness(12, 12, 0, 0), // 内边距：左12、上12，右侧留空给必填星号
            TextWrapping = TextWrapping.Wrap, // 开启自动换行，避免长字段名溢出容器
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center // 垂直居中对齐
        };
        nameStack.Children.Add(nameText); // 将字段名文本添加到水平堆栈

        // 如果当前字段是必填项，添加红色必填星号
        if (field.IsRequired)
        {
            var requiredStar = new TextBlock
            {
                Text = "*", // 必填标记为星号
                FontSize = 13, // 与字段名字体大小一致
                Foreground = new SolidColorBrush(Color.Parse("#EF4444")), // 红色星号突出必填状态
                Padding = new Thickness(0, 12, 12, 0), // 内边距：右12、上12，与字段名保持间距
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center // 与字段名垂直居中对齐
            };
            nameStack.Children.Add(requiredStar); // 将必填星号添加到水平堆栈
        }
        namePanel.Children.Add(nameStack); // 将水平名称堆栈添加到根面板

        // 如果字段存在验证规则，显示规则提示文本
        if (!string.IsNullOrEmpty(field.ValidationRule))
        {
            var ruleText = new TextBlock
            {
                Text = $"规则: {field.ValidationRule}", // 格式化为"规则: 具体规则内容"
                FontSize = 11, // 字体大小小于字段名，作为辅助文本
                Foreground = new SolidColorBrush(Color.Parse("#6B7280")), // 灰色文本弱化次要信息
                Padding = new Thickness(12, 2, 12, 12), // 内边距：上下左右保持与整体布局一致
                TextWrapping = TextWrapping.Wrap // 长规则自动换行
            };
            namePanel.Children.Add(ruleText); // 将规则文本添加到根面板
        }
        else
        {
            // 无验证规则时，添加空白边框保持底部间距统一，避免布局错位
            var bottomPadding = new Border
            {
                Padding = new Thickness(0, 4, 0, 12) // 内边距与有规则时的底部间距保持一致
            };
            namePanel.Children.Add(bottomPadding); // 将空白间距边框添加到根面板
        }

        return namePanel; // 返回构造完成的名称面板
    }

    // 更新已存在的名称面板：同步字段的最新数据到UI元素
    private void UpdateNamePanel(StackPanel namePanel, WorkflowFieldViewModel field)
    {
        // 检查名称面板的第一个子元素是否为存储字段名和星号的水平堆栈
        if (namePanel.Children.Count > 0 && namePanel.Children[0] is StackPanel nameStack)
        {
            // 检查水平堆栈的第一个子元素是否为字段名文本块
            if (nameStack.Children.Count > 0 && nameStack.Children[0] is TextBlock nameText)
            {
                nameText.Text = field.Name; // 更新字段名文本为最新值
            }

            // 查找水平堆栈中是否已存在必填星号元素
            var existingStar = nameStack.Children.FirstOrDefault(c => c is TextBlock text && text.Text == "*") as TextBlock;
            // 如果字段变为必填且不存在星号，添加新的必填星号
            if (field.IsRequired && existingStar == null)
            {
                var requiredStar = new TextBlock
                {
                    Text = "*",
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.Parse("#EF4444")),
                    Padding = new Thickness(0, 12, 12, 0),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                nameStack.Children.Add(requiredStar);
            }
            // 如果字段变为非必填且存在星号，移除已有的必填星号
            else if (!field.IsRequired && existingStar != null)
            {
                nameStack.Children.Remove(existingStar);
            }
        }

        // 处理验证规则的更新逻辑
        if (!string.IsNullOrEmpty(field.ValidationRule))
        {
            // 查找名称面板中是否已存在验证规则文本块
            var existingRule = namePanel.Children.FirstOrDefault(c => c is TextBlock text && text.Text.StartsWith("规则:")) as TextBlock;
            if (existingRule != null)
            {
                existingRule.Text = $"规则: {field.ValidationRule}"; // 存在则更新规则文本
            }
            else
            {
                // 不存在则创建新的规则文本块并添加到面板
                var newRuleText = new TextBlock
                {
                    Text = $"规则: {field.ValidationRule}",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
                    Padding = new Thickness(12, 2, 12, 12),
                    TextWrapping = TextWrapping.Wrap
                };
                namePanel.Children.Add(newRuleText);
            }

            // 查找并移除面板中可能存在的空白间距边框（无规则时添加的占位元素）
            Border? existingPadding = null;
            foreach (var child in namePanel.Children)
            {
                if (child is Border border && border.Child == null)
                {
                    existingPadding = border;
                    break;
                }
            }
            if (existingPadding != null)
            {
                namePanel.Children.Remove(existingPadding);
            }
        }
        else
        {
            // 字段无验证规则时，移除已存在的规则文本块
            var existingRule = namePanel.Children.FirstOrDefault(c => c is TextBlock text && text.Text.StartsWith("规则:")) as TextBlock;
            if (existingRule != null)
            {
                namePanel.Children.Remove(existingRule);
            }

            // 查找面板中是否已存在空白间距边框
            Border? existingPadding = null;
            foreach (var child in namePanel.Children)
            {
                if (child is Border border && border.Child == null)
                {
                    existingPadding = border;
                    break;
                }
            }
            // 不存在空白间距边框则创建新的，保持布局统一
            if (existingPadding == null)
            {
                var bottomPadding = new Border
                {
                    Padding = new Thickness(0, 4, 0, 12)
                };
                namePanel.Children.Add(bottomPadding);
            }
        }
    }

    // 创建输入面板：构造包含输入控件和状态指示器的UI容器
    private StackPanel CreateInputPanel(WorkflowFieldViewModel field)
    {
        // 创建垂直堆栈面板作为输入面板的根容器，子元素间距4px
        var inputPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0) };

        AddInputControl(inputPanel, field); // 添加字段对应的输入控件
        AddStatusIndicator(inputPanel, field); // 添加填写状态指示器

        return inputPanel; // 返回构造完成的输入面板
    }

    // 更新已存在的输入面板：同步字段的最新数据到UI元素
    private void UpdateInputPanel(StackPanel inputPanel, WorkflowFieldViewModel field)
    {
        // 创建待删除子元素列表，收集需要清理的旧UI元素
        var childrenToRemove = new List<Control>();
        // 遍历输入面板的所有子元素，筛选需要移除的类型
        foreach (var child in inputPanel.Children)
        {
            // 堆栈面板或普通文本块加入待删除列表
            if (child is StackPanel || child is TextBlock)
            {
                childrenToRemove.Add(child as Control);
            }
            // 空白边框或非文本块子元素的边框加入待删除列表
            else if (child is Border border)
            {
                if (border.Child == null || !(border.Child is TextBlock))
                {
                    childrenToRemove.Add(border);
                }
            }
        }
        // 批量移除所有待删除的旧元素
        foreach (var child in childrenToRemove)
        {
            inputPanel.Children.Remove(child);
        }

        // 重新添加最新的输入控件和状态指示器
        AddInputControl(inputPanel, field, 0); // 在索引0处插入输入控件
        AddStatusIndicator(inputPanel, field); // 添加更新后的状态指示器
    }

    // 添加输入控件：根据字段类型创建对应的输入UI并添加到父容器
    private void AddInputControl(StackPanel parent, WorkflowFieldViewModel field, int insertIndex = -1)
    {
        Panel inputControl; // 声明输入控件根容器

        // 如果字段类型为表格，调用表格输入面板创建方法
        if (field.Type == "table")
        {
            inputControl = CreateTableInputPanel(field);
        }
        else
        {
            // 普通字段创建单行文本输入框的堆栈容器
            var inputStack = new StackPanel { Margin = new Thickness(0) };
            var inputBox = new TextBox
            {
                Text = field.InputValue, // 绑定视图模型中的输入值
                PlaceholderText = $"请输入{field.Name}", // 水印提示文本
                IsEnabled = true, // 输入框默认启用
                Margin = new Thickness(8, 8, 8, 0), // 外边距：左8、上8、右8，底部留空
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, // 水平填充父容器
                Width = double.NaN, // 宽度自动计算
                MaxWidth = double.PositiveInfinity, // 不限制最大宽度
                Classes = { "workflow-input" }, // 添加工作流输入框的样式类
                CornerRadius = new CornerRadius(8), // 输入框圆角8px
                BorderBrush = new SolidColorBrush(Color.Parse("#E5E7EB")), // 浅灰色边框
                BorderThickness = new Thickness(1), // 边框粗细1px
                Padding = new Thickness(12, 8) // 内边距：左右12、上下8
            };

            // 订阅文本变更事件，将输入值同步回视图模型
            inputBox.TextChanged += (s, e) =>
            {
                if (s is TextBox tb)
                {
                    field.InputValue = tb.Text ?? ""; // 空值转换为空字符串避免null
                }
            };

            inputStack.Children.Add(inputBox); // 将输入框添加到堆栈容器
            inputControl = inputStack; // 设为当前输入控件的根容器
        }

        // 根据插入索引决定是插入到指定位置还是添加到末尾
        if (insertIndex >= 0)
        {
            parent.Children.Insert(insertIndex, inputControl);
        }
        else
        {
            parent.Children.Add(inputControl);
        }
    }
    /// <summary>
    /// 添加状态指示器：根据字段的错误状态、填写状态和必填属性，更新或创建对应的UI提示
    /// </summary>
    /// <param name="parent">父容器堆栈面板，状态指示器将添加到这个容器中</param>
    /// <param name="field">当前处理的字段视图模型，包含字段的所有状态数据</param>
    private void AddStatusIndicator(StackPanel parent, WorkflowFieldViewModel field)
    {
        // 从父容器中查找已存在的状态指示器边框：匹配背景色为已填写的绿色(#DCFCE7)或待填写的红色(#FEE2E2)
        var existingIndicator = parent.Children.FirstOrDefault(c => c is Border border && 
            (border.Background as SolidColorBrush)?.Color is var color && 
            (color == Color.Parse("#DCFCE7") || color == Color.Parse("#FEE2E2"))) as Border;

        // 分支1：当前字段存在错误信息（如验证失败）
        if (!string.IsNullOrEmpty(field.ErrorMessage))
        {
            // 从父容器中查找已存在的红色错误文本块
            var errorText = parent.Children.FirstOrDefault(c => c is TextBlock text && text.Foreground is SolidColorBrush brush && brush.Color == Colors.Red) as TextBlock;

            // 如果已存在错误文本，直接更新文本内容为最新的错误信息
            if (errorText != null)
            {
                errorText.Text = field.ErrorMessage;
            }
            else
            {
                // 不存在错误文本则创建新的文本块，配置红色字体、边距和自动换行
                errorText = new TextBlock
                    {
                        Text = field.ErrorMessage,
                        FontSize = 12,
                        Foreground = Brushes.Red,
                        Margin = new Thickness(8, 0, 8, 12),
                        TextWrapping = TextWrapping.Wrap
                    };
                    // 将新创建的错误文本添加到父容器中
                    parent.Children.Add(errorText);
                }

            // 如果存在旧的状态指示器，从父容器中移除（错误状态优先，覆盖填写状态提示）
            if (existingIndicator != null)
            {
                parent.Children.Remove(existingIndicator);
            }
        }
        // 分支2：当前字段无错误信息，处理正常的填写状态提示
        else
        {
            // 从父容器中查找并移除已存在的错误文本（清除之前的错误提示）
            var existingError = parent.Children.FirstOrDefault(c => c is TextBlock text && text.Foreground is SolidColorBrush brush && brush.Color == Colors.Red) as TextBlock;
            if (existingError != null)
            {
                parent.Children.Remove(existingError);
            }

            // 子分支2.1：字段已完成填写，显示"已填写"成功状态
            if (field.IsFilled)
            {
                // 如果已存在状态指示器，更新其样式为已填写的绿色主题
                if (existingIndicator != null)
                {
                    existingIndicator.Background = new SolidColorBrush(Color.Parse("#DCFCE7"));
                    // 如果指示器内部有文本块，同步更新文本和文字颜色
                    if (existingIndicator.Child is TextBlock text)
                    {
                        text.Text = "已填写 ✅";
                        text.Foreground = new SolidColorBrush(Color.Parse("#166534"));
                    }
                }
                else
                {
                    // 不存在指示器则创建新的边框容器，配置浅绿色背景、圆角和边距
                    var filledIndicator = new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#DCFCE7")),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(8, 4),
                        Margin = new Thickness(8, 4, 8, 12),
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
                    };
                    // 创建内部文本块，显示"已填写 ✓"和深绿色文字
                    filledIndicator.Child = new TextBlock
                    {
                        Text = "已填写 ✅",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.Parse("#166534"))
                    };
                    // 将新创建的已填写指示器添加到父容器
                    parent.Children.Add(filledIndicator);
                }
            }
            // 子分支2.2：字段未填写且为必填项，显示"待填写"警告状态
            else if (field.IsRequired)
            {
                // 如果已存在状态指示器，更新其样式为待填写的红色主题
                if (existingIndicator != null)
                {
                    existingIndicator.Background = new SolidColorBrush(Color.Parse("#FEE2E2"));
                    // 如果指示器内部有文本块，同步更新文本和文字颜色
                    if (existingIndicator.Child is TextBlock text)
                    {
                        text.Text = "待填写 ❌";
                        text.Foreground = new SolidColorBrush(Color.Parse("#DC2626"));
                    }
                }
                else
                {
                    // 不存在指示器则创建新的边框容器，配置浅红色背景、圆角和边距
                    var pendingIndicator = new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#FEE2E2")),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(8, 4),
                        Margin = new Thickness(8, 4, 8, 12),
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
                    };
                    // 创建内部文本块，显示"待填写 ✗"和深红色文字
                    pendingIndicator.Child = new TextBlock
                    {
                        Text = "待填写 ❌",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.Parse("#DC2626"))
                    };
                    // 将新创建的待填写指示器添加到父容器
                    parent.Children.Add(pendingIndicator);
                }
            }
            // 子分支2.3：字段未填写且非必填，移除已存在的状态指示器
            else if (existingIndicator != null)
            {
                parent.Children.Remove(existingIndicator);
            }
            // 子分支2.4：字段既无状态指示器也无需创建，添加空白边框保持底部间距统一
            else
            {
                var bottomPadding = new Border
                {
                    Padding = new Thickness(0, 0, 0, 12)
                };
                parent.Children.Add(bottomPadding);
            }
        }
    }

    /// <summary>
    /// 创建表格单元格的右键上下文菜单，提供多种数据填充功能选项
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="year">当前单元格对应的年份</param>
    /// <param name="yearsList">所有可用年份的原始列表</param>
    /// <returns>创建完成的上下文菜单对象</returns>
    private ContextMenu CreateTableCellContextMenu(WorkflowFieldViewModel field, string year, List<string> yearsList)
    {
        // 初始化上下文菜单实例
        var menu = new ContextMenu();
        
        // 创建用于对话框显示的年份列表（统一添加 "年" 字美化显示）
        var displayYears = new List<string>();
        // 遍历原始年份列表，转换为带"年"字的显示格式
        foreach (var y in yearsList)
        {
            // 如果年份已经以"年"结尾则直接使用，否则添加"年"字后缀
            displayYears.Add(y.EndsWith("年") ? y : y + "年");
        }
        
        // 处理当前年份的显示格式，统一转换为带"年"字的格式
        var displayYear = year.EndsWith("年") ? year : year + "年";

        // 创建"等值填充"菜单项，将相同值填充到选中的年份范围
        var constantFillItem = new MenuItem { Header = "等值填充" };
        // 绑定点击事件，调用等值填充的处理方法
        constantFillItem.Click += async (s, e) =>
        {
            try
            {
                await HandleConstantFill(field, year, displayYears, yearsList, displayYear);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"HandleConstantFill failed: {ex}");
                ShowOverlayMessage("等值填充失败", ex.Message);
            }
        };
        // 将菜单项添加到上下文菜单的子项集合
        menu.Items.Add(constantFillItem);

        // 创建"等差填充"菜单项，将按固定差值递增/递减的值填充到年份范围
        var arithmeticFillItem = new MenuItem { Header = "等差填充" };
        // 绑定点击事件，调用等差填充的处理方法
        arithmeticFillItem.Click += async (s, e) =>
        {
            try
            {
                await HandleArithmeticFill(field, year, displayYears, yearsList, displayYear);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"HandleArithmeticFill failed: {ex}");
                ShowOverlayMessage("等差填充失败", ex.Message);
            }
        };
        // 将菜单项添加到上下文菜单的子项集合
        menu.Items.Add(arithmeticFillItem);

        // 创建"等比填充"菜单项，将按固定比例倍增的数值填充到年份范围
        var geometricFillItem = new MenuItem { Header = "等比填充" };
        // 绑定点击事件，调用等比填充的处理方法
        geometricFillItem.Click += async (s, e) =>
        {
            try
            {
                await HandleGeometricFill(field, year, displayYears, yearsList, displayYear);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"HandleGeometricFill failed: {ex}");
                ShowOverlayMessage("等比填充失败", ex.Message);
            }
        };
        // 将菜单项添加到上下文菜单的子项集合
        menu.Items.Add(geometricFillItem);

        // 创建"插值填充"菜单项，将按线性插值计算的数值填充到年份范围
        var interpolationFillItem = new MenuItem { Header = "插值填充" };
        // 绑定点击事件，调用插值填充的处理方法
        interpolationFillItem.Click += async (s, e) =>
        {
            try
            {
                await HandleInterpolationFill(field, year, displayYears, yearsList, displayYear);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"HandleInterpolationFill failed: {ex}");
                ShowOverlayMessage("插值填充失败", ex.Message);
            }
        };
        // 将菜单项添加到上下文菜单的子项集合
        menu.Items.Add(interpolationFillItem);

        // 返回创建完成的上下文菜单
        return menu;
    }

    /// <summary>
    /// 处理等值填充功能的对话框交互和参数传递
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="year">当前单元格的原始年份</param>
    /// <param name="displayYears">带"年"字的显示用年份列表</param>
    /// <param name="actualYears">原始格式的实际年份列表</param>
    /// <param name="displayYear">当前年份的显示格式字符串</param>
    /// <returns>异步任务对象</returns>
    private async Task HandleConstantFill(WorkflowFieldViewModel field, string year, List<string> displayYears, List<string> actualYears, string displayYear)
    {
        // 创建等值填充对话框的视图模型，传入显示用年份和当前年份
        var vm = new ConstantFillDialogViewModel(displayYears, displayYear);
        if (Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
        {
            if (await ShowBoolDialogAsync(vm, new EconomicEvaluation.Client.ConstantFillDialogView()).ConfigureAwait(true))
            {
                var roundVm = new RoundDialogViewModel();
                if (await ShowBoolDialogAsync(roundVm, new EconomicEvaluation.Client.RoundDialogView()).ConfigureAwait(true))
                {
                    var startYear = ConvertDisplayYearToActual(vm.StartYear);
                    var endYear = ConvertDisplayYearToActual(vm.EndYear);
                    ApplyConstantFill(field, vm.GetFillValue(), startYear, endYear, roundVm.RoundToInteger, actualYears);
                }
            }
            return;
        }
        // 创建等值填充对话框实例，配置对话框属性
        var dialog = new ConstantFillDialog
        {
            DataContext = vm, // 绑定视图模型
            WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口相对于所有者居中
            CanResize = false // 禁止用户调整窗口大小
        };

        // 获取应用程序的主窗口实例，作为对话框的所有者
        // 异步显示等值填充对话框，等待用户确认操作
        if (await ShowBoolDialogAsync(dialog))
        {
            // 用户确认填充后，创建保留小数位数选择对话框的视图模型
            var roundVm = new RoundDialogViewModel();
            // 创建小数位数选择对话框实例
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm, // 绑定视图模型
                WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口居中
                CanResize = false // 禁止调整大小
            };

            // 异步显示小数位数选择对话框，等待用户确认
            if (await ShowBoolDialogAsync(roundDialog))
            {
                // 将显示格式的年份转换回实际存储格式（去掉"年"字后缀）
                var startYear = ConvertDisplayYearToActual(vm.StartYear);
                var endYear = ConvertDisplayYearToActual(vm.EndYear);
                // 调用实际执行等值填充的方法，传入所有处理好的参数
                ApplyConstantFill(field, vm.GetFillValue(), startYear, endYear, roundVm.RoundToInteger, actualYears);
            }
        }
    }

    /// <summary>
    /// 处理等差填充功能的对话框交互和参数传递
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="year">当前单元格的原始年份</param>
    /// <param name="displayYears">带"年"字的显示用年份列表</param>
    /// <param name="actualYears">原始格式的实际年份列表</param>
    /// <param name="displayYear">当前年份的显示格式字符串</param>
    /// <returns>异步任务对象</returns>
    private async Task HandleArithmeticFill(WorkflowFieldViewModel field, string year, List<string> displayYears, List<string> actualYears, string displayYear)
    {
        // 创建等差填充对话框的视图模型，传入显示用年份和当前年份
        var vm = new ArithmeticFillDialogViewModel(displayYears, displayYear);
        if (Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
        {
            if (await ShowBoolDialogAsync(vm, new EconomicEvaluation.Client.ArithmeticFillDialogView()).ConfigureAwait(true))
            {
                var roundVm = new RoundDialogViewModel();
                if (await ShowBoolDialogAsync(roundVm, new EconomicEvaluation.Client.RoundDialogView()).ConfigureAwait(true))
                {
                    var startYear = ConvertDisplayYearToActual(vm.StartYear);
                    var endYear = ConvertDisplayYearToActual(vm.EndYear);
                    ApplyArithmeticFill(field, vm.GetStartValue(), vm.GetDifference(), startYear, endYear, roundVm.RoundToInteger, actualYears);
                }
            }
            return;
        }
        // 创建等差填充对话框实例，配置对话框属性
        var dialog = new ArithmeticFillDialog
        {
            DataContext = vm, // 绑定视图模型
            WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口相对于所有者居中
            CanResize = false // 禁止用户调整窗口大小
        };

        // 获取应用程序的主窗口实例，作为对话框的所有者
        // 异步显示等差填充对话框，等待用户确认操作
        if (await ShowBoolDialogAsync(dialog))
        {
            // 用户确认填充后，创建保留小数位数选择对话框的视图模型
            var roundVm = new RoundDialogViewModel();
            // 创建小数位数选择对话框实例
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm, // 绑定视图模型
                WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口居中
                CanResize = false // 禁止调整大小
            };

            // 异步显示小数位数选择对话框，等待用户确认
            if (await ShowBoolDialogAsync(roundDialog))
            {
                // 将显示格式的年份转换回实际存储格式（去掉"年"字后缀）
                var startYear = ConvertDisplayYearToActual(vm.StartYear);
                var endYear = ConvertDisplayYearToActual(vm.EndYear);
                // 调用实际执行等差填充的方法，传入所有处理好的参数
                ApplyArithmeticFill(field, vm.GetStartValue(), vm.GetDifference(), startYear, endYear, roundVm.RoundToInteger, actualYears);
            }
        }
    }

    /// <summary>
    /// 处理等比填充功能的对话框交互和参数传递
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="year">当前单元格的原始年份</param>
    /// <param name="displayYears">带"年"字的显示用年份列表</param>
    /// <param name="actualYears">原始格式的实际年份列表</param>
    /// <param name="displayYear">当前年份的显示格式字符串</param>
    /// <returns>异步任务对象</returns>
    private async Task HandleGeometricFill(WorkflowFieldViewModel field, string year, List<string> displayYears, List<string> actualYears, string displayYear)
    {
        // 创建等比填充对话框的视图模型，传入显示用年份和当前年份
        var vm = new GeometricFillDialogViewModel(displayYears, displayYear);
        if (Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
        {
            if (await ShowBoolDialogAsync(vm, new EconomicEvaluation.Client.GeometricFillDialogView()).ConfigureAwait(true))
            {
                var roundVm = new RoundDialogViewModel();
                if (await ShowBoolDialogAsync(roundVm, new EconomicEvaluation.Client.RoundDialogView()).ConfigureAwait(true))
                {
                    var startYear = ConvertDisplayYearToActual(vm.StartYear);
                    var endYear = ConvertDisplayYearToActual(vm.EndYear);
                    ApplyGeometricFill(field, vm.GetStartValue(), vm.GetRatio(), startYear, endYear, roundVm.RoundToInteger, actualYears);
                }
            }
            return;
        }
        // 创建等比填充对话框实例，配置对话框属性
        var dialog = new GeometricFillDialog
        {
            DataContext = vm, // 绑定视图模型
            WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口相对于所有者居中
            CanResize = false // 禁止用户调整窗口大小
        };

        // 获取应用程序的主窗口实例，作为对话框的所有者
        // 异步显示等比填充对话框，等待用户确认操作
        if (await ShowBoolDialogAsync(dialog))
        {
            // 用户确认填充后，创建保留小数位数选择对话框的视图模型
            var roundVm = new RoundDialogViewModel();
            // 创建小数位数选择对话框实例
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm, // 绑定视图模型
                WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口居中
                CanResize = false // 禁止调整大小
            };

            // 异步显示小数位数选择对话框，等待用户确认
            if (await ShowBoolDialogAsync(roundDialog))
            {
                // 将显示格式的年份转换回实际存储格式（去掉"年"字后缀）
                var startYear = ConvertDisplayYearToActual(vm.StartYear);
                var endYear = ConvertDisplayYearToActual(vm.EndYear);
                // 调用实际执行等比填充的方法，传入所有处理好的参数
                ApplyGeometricFill(field, vm.GetStartValue(), vm.GetRatio(), startYear, endYear, roundVm.RoundToInteger, actualYears);
            }
        }
    }

    /// <summary>
    /// 处理插值填充功能的对话框交互和参数传递
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="year">当前单元格的原始年份</param>
    /// <param name="displayYears">带"年"字的显示用年份列表</param>
    /// <param name="actualYears">原始格式的实际年份列表</param>
    /// <param name="displayYear">当前年份的显示格式字符串</param>
    /// <returns>异步任务对象</returns>
    private async Task HandleInterpolationFill(WorkflowFieldViewModel field, string year, List<string> displayYears, List<string> actualYears, string displayYear)
    {
        if (_viewModel?.ProjectDocument == null) return;

        // 创建插值填充对话框的视图模型，传入项目文档等必要参数
        var vm = new InterpolationFillDialogViewModel(displayYears, displayYear, _viewModel.ProjectDocument, "", "", field.Name);
        PrefillInterpolationFillValues(vm, field, actualYears);
        if (Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
        {
            if (await ShowBoolDialogAsync(vm, new EconomicEvaluation.Client.InterpolationFillDialogView()).ConfigureAwait(true))
            {
                var roundVm = new RoundDialogViewModel();
                if (await ShowBoolDialogAsync(roundVm, new EconomicEvaluation.Client.RoundDialogView()).ConfigureAwait(true))
                {
                    var startYear = ConvertDisplayYearToActual(vm.StartYear);
                    var endYear = ConvertDisplayYearToActual(vm.EndYear);
                    ApplyInterpolationFill(field, vm.GetStartValue(), vm.GetEndValue(), startYear, endYear, roundVm.RoundToInteger, actualYears);
                }
            }
            return;
        }
        // 创建插值填充对话框实例，配置对话框属性
        var dialog = new InterpolationFillDialog
        {
            DataContext = vm, // 绑定视图模型
            WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口相对于所有者居中
            CanResize = false // 禁止用户调整窗口大小
        };

        // 异步显示插值填充对话框，等待用户确认操作
        if (await ShowBoolDialogAsync(dialog))
        {
            // 用户确认填充后，创建保留小数位数选择对话框的视图模型
            var roundVm = new RoundDialogViewModel();
            // 创建小数位数选择对话框实例
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm, // 绑定视图模型
                WindowStartupLocation = WindowStartupLocation.CenterOwner, // 窗口居中
                CanResize = false // 禁止调整大小
            };

            // 异步显示小数位数选择对话框，等待用户确认
            if (await ShowBoolDialogAsync(roundDialog))
            {
                // 将显示格式的年份转换回实际存储格式（去掉"年"字后缀）
                var startYear = ConvertDisplayYearToActual(vm.StartYear);
                var endYear = ConvertDisplayYearToActual(vm.EndYear);
                // 调用实际执行插值填充的方法，传入所有处理好的参数
                ApplyInterpolationFill(field, vm.GetStartValue(), vm.GetEndValue(), startYear, endYear, roundVm.RoundToInteger, actualYears);
            }
        }
    }

    private void PrefillInterpolationFillValues(InterpolationFillDialogViewModel vm, WorkflowFieldViewModel field, List<string> actualYears)
    {
        if (field.YearlyValues == null)
            return;

        var startKey = ConvertDisplayYearToActual(vm.StartYear);
        var endKey = ConvertDisplayYearToActual(vm.EndYear);

        if (actualYears.Count > 0 && actualYears[0].EndsWith("年"))
        {
            if (!startKey.EndsWith("年"))
                startKey += "年";
            if (!endKey.EndsWith("年"))
                endKey += "年";
        }

        if (field.YearlyValues.TryGetValue(startKey, out var startValue) && !string.IsNullOrWhiteSpace(startValue))
            vm.StartValue = startValue;
        if (field.YearlyValues.TryGetValue(endKey, out var endValue) && !string.IsNullOrWhiteSpace(endValue))
            vm.EndValue = endValue;
    }
    
    /// <summary>
    /// 将显示格式的年份转换回实际存储格式，移除"年"字后缀
    /// </summary>
    /// <param name="displayYear">带"年"字的显示格式年份字符串</param>
    /// <returns>去掉"年"字的实际存储格式年份</returns>
    private string ConvertDisplayYearToActual(string displayYear)
    {
        // 如果输入年份为空或null，直接返回原输入
        if (string.IsNullOrEmpty(displayYear))
            return displayYear;
            
        // 如果输入年份以"年"字结尾，截取去掉最后一个字符的字符串
        if (displayYear.EndsWith("年"))
        {
            return displayYear.Substring(0, displayYear.Length - 1);
        }
            
        // 不符合条件的原字符串直接返回
        return displayYear;
    }

    /// <summary>
    /// 获取当前应用程序的主窗口实例
    /// </summary>
    /// <returns>主窗口对象，获取失败时返回null</returns>
    private Window? GetMainWindow()
    {
        // 检查当前应用程序实例和桌面端应用生命周期是否有效
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 从生命周期对象中返回主窗口实例
            return desktop.MainWindow;
        }
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.ISingleViewApplicationLifetime singleViewLifetime)
        {
            var singleViewTop = TopLevel.GetTopLevel(singleViewLifetime.MainView);
            if (singleViewTop is Window singleViewWindow)
                return singleViewWindow;
        }
        var currentTop = TopLevel.GetTopLevel(this);
        if (currentTop is Window currentWindow)
            return currentWindow;
        // 不符合条件时返回null
        return null;
    }

    private static bool GetBoolDialogResult(Window dialog)
    {
        return dialog.DataContext switch
        {
            FillDialogViewModel fillVm => fillVm.DialogResult,
            RoundDialogViewModel roundVm => roundVm.DialogResult,
            _ => false
        };
    }

    private Task<bool> ShowBoolDialogAsync(object dialogViewModel, Control content)
    {
        EnsureDialogHost();
        if (_dialogOverlay == null || _dialogContentHost == null)
            return Task.FromResult(false);

        content.DataContext = dialogViewModel;
        _dialogContentHost.Content = content;
        _dialogOverlay.IsVisible = true;

        var tcs = new TaskCompletionSource<bool>();

        void Cleanup()
        {
            _dialogOverlay.IsVisible = false;
            _dialogContentHost.Content = null;
        }

        if (dialogViewModel is FillDialogViewModel fillVm)
        {
            EventHandler? handler = null;
            handler = (_, _) =>
            {
                fillVm.CloseRequested -= handler;
                Cleanup();
                tcs.TrySetResult(fillVm.DialogResult);
            };
            fillVm.CloseRequested += handler;
            return tcs.Task;
        }

        if (dialogViewModel is RoundDialogViewModel roundVm)
        {
            EventHandler? handler = null;
            handler = (_, _) =>
            {
                roundVm.CloseRequested -= handler;
                Cleanup();
                tcs.TrySetResult(roundVm.DialogResult);
            };
            roundVm.CloseRequested += handler;
            return tcs.Task;
        }

        Cleanup();
        return Task.FromResult(false);
    }

    private async Task<bool> ShowBoolDialogAsync(Window dialog)
    {
        EnsureDialogHost();

        var mainWindow = GetMainWindow();
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime && mainWindow != null)
            return await dialog.ShowDialog<bool>(mainWindow).ConfigureAwait(true);

        if (_dialogOverlay != null && _dialogContentHost != null)
        {
            var content = dialog.Content as Control;
            if (content != null)
            {
                dialog.Content = null;
                content.DataContext = dialog.DataContext;
            }

            _dialogContentHost.Content = content;
            _dialogOverlay.IsVisible = true;

            var tcs = new TaskCompletionSource<bool>();
            EventHandler? closeHandler = null;
            void Cleanup()
            {
                _dialogOverlay.IsVisible = false;
                _dialogContentHost.Content = null;
            }

            if (dialog.DataContext is FillDialogViewModel fillVm)
            {
                closeHandler = (_, _) =>
                {
                    fillVm.CloseRequested -= closeHandler;
                    Cleanup();
                    tcs.TrySetResult(fillVm.DialogResult);
                };
                fillVm.CloseRequested += closeHandler;
            }
            else if (dialog.DataContext is RoundDialogViewModel roundVm)
            {
                closeHandler = (_, _) =>
                {
                    roundVm.CloseRequested -= closeHandler;
                    Cleanup();
                    tcs.TrySetResult(roundVm.DialogResult);
                };
                roundVm.CloseRequested += closeHandler;
            }
            else
            {
                void OnClosed(object? sender, EventArgs args)
                {
                    dialog.Closed -= OnClosed;
                    Cleanup();
                    tcs.TrySetResult(GetBoolDialogResult(dialog));
                }
                dialog.Closed += OnClosed;
            }

            return await tcs.Task.ConfigureAwait(true);
        }

        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var fallbackTcs = new TaskCompletionSource<bool>();
        void OnFallbackClosed(object? sender, EventArgs args)
        {
            dialog.Closed -= OnFallbackClosed;
            fallbackTcs.TrySetResult(GetBoolDialogResult(dialog));
        }

        dialog.Closed += OnFallbackClosed;
        dialog.Show();
        return await fallbackTcs.Task.ConfigureAwait(true);
    }

    /// <summary>
    /// 实际执行等值填充逻辑，将相同值写入指定年份范围的所有单元格
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="fillValue">要填充的数值</param>
    /// <param name="startYear">填充范围的起始年份</param>
    /// <param name="endYear">填充范围的结束年份</param>
    /// <param name="roundToInteger">是否将数值取整为整数</param>
    /// <param name="yearsList">年份列表，用于确定填充范围</param>
    private void ApplyConstantFill(WorkflowFieldViewModel field, double fillValue, string startYear, string endYear, bool roundToInteger, List<string> yearsList)
    {
        // 如果视图模型为空，直接返回
        if (_viewModel == null) return;

        // 使用传入的年份列表（用户选择的年份范围）
        var actualYearsList = yearsList;

        // 如果字段的年度值字典为空，初始化新的字典
        if (field.YearlyValues == null)
        {
            field.YearlyValues = new Dictionary<string, string>();
        }

        // 使用表格实际使用的年份列表初始化字段的年度值字典
        foreach (var year in actualYearsList)
        {
            if (!field.YearlyValues.ContainsKey(year))
            {
                field.YearlyValues[year] = "";
            }
        }

        // 根据实际年份列表的格式调整起始和结束年份的格式
        // 如果列表中第一个年份带"年"字，则给查询年份也添加"年"字
        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (actualYearsList.Any() && actualYearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        // 查找起始年份和结束年份在实际年份列表中的索引位置
        var startIndex = actualYearsList.IndexOf(searchStartYear);
        var endIndex = actualYearsList.IndexOf(searchEndYear);
        // 如果任意一个年份未找到，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算填充范围的最小索引和最大索引，支持用户反向选择年份
        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);

        // 创建新的字典实例，替换原有字典以触发属性变更通知
        var updatedValues = new Dictionary<string, string>(field.YearlyValues);

        // 遍历填充范围内的所有年份
        for (int i = minIndex; i <= maxIndex; i++)
        {
            // 获取当前遍历到的年份
            var year = actualYearsList[i];
            // 根据取整要求格式化数值为字符串
            var formattedValue = FormatValue(fillValue, roundToInteger);
            // 将格式化后的数值写入新字典
            updatedValues[year] = formattedValue;
        }

        // 替换字典对象，这会触发 YearlyValues 属性的 PropertyChanged 事件
        field.YearlyValues = updatedValues;

        // 先保存当前步骤到填充节点
        _viewModel?.SaveCurrentStep();
        // 立即同步工作流数据到项目文档，确保Chat表格能看到填充的值
        //_viewModel?.SyncWorkflowDataToProject();
    }

    /// <summary>
    /// 实际执行等差填充逻辑，将按固定差值计算的数值写入指定年份范围的单元格
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="startValue">填充的起始数值</param>
    /// <param name="difference">每年的数值差值</param>
    /// <param name="startYear">填充范围的起始年份</param>
    /// <param name="endYear">填充范围的结束年份</param>
    /// <param name="roundToInteger">是否将数值取整为整数</param>
    /// <param name="yearsList">年份列表，用于确定填充范围</param>
    private void ApplyArithmeticFill(WorkflowFieldViewModel field, double startValue, double difference, string startYear, string endYear, bool roundToInteger, List<string> yearsList)
    {
        // 如果视图模型为空，直接返回
        if (_viewModel == null) return;

        // 使用传入的年份列表（用户选择的年份范围）
        var actualYearsList = yearsList;

        // 如果字段的年度值字典为空，初始化新的字典
        if (field.YearlyValues == null)
        {
            field.YearlyValues = new Dictionary<string, string>();
        }

        // 使用表格实际使用的年份列表初始化字段的年度值字典
        foreach (var year in actualYearsList)
        {
            if (!field.YearlyValues.ContainsKey(year))
            {
                field.YearlyValues[year] = "";
            }
        }

        // 根据实际年份列表的格式调整起始和结束年份的格式
        // 如果列表中第一个年份带"年"字，则给查询年份也添加"年"字
        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (actualYearsList.Any() && actualYearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        // 查找起始年份和结束年份在实际年份列表中的索引位置
        var startIndex = actualYearsList.IndexOf(searchStartYear);
        var endIndex = actualYearsList.IndexOf(searchEndYear);
        // 如果任意一个年份未找到，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算填充范围的最小索引和最大索引，支持用户反向选择年份
        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);

        // 初始化当前数值为起始值
        var currentValue = startValue;
        // 根据起始索引是否小于等于结束索引，确定差值的符号，支持反向填充
        var step = startIndex <= endIndex ? difference : -difference;

        // 创建新的字典实例，替换原有字典以触发属性变更通知
        var updatedValues = new Dictionary<string, string>(field.YearlyValues);

        // 遍历填充范围内的所有年份
        for (int i = minIndex; i <= maxIndex; i++)
        {
            // 获取当前遍历到的年份
            var year = actualYearsList[i];
            // 根据取整要求格式化当前数值为字符串
            var formattedValue = FormatValue(currentValue, roundToInteger);
            // 将格式化后的数值写入新字典
            updatedValues[year] = formattedValue;
            // 当前数值累加步长，准备下一个年份的填充
            currentValue += step;
        }

        // 替换字典对象，这会触发 YearlyValues 属性的 PropertyChanged 事件
        field.YearlyValues = updatedValues;

        // 先保存当前步骤到填充节点
        _viewModel?.SaveCurrentStep();
        // 立即同步工作流数据到项目文档，确保Chat表格能看到填充的值
        //_viewModel?.SyncWorkflowDataToProject();
    }

    /// <summary>
    /// 实际执行等比填充逻辑，将按固定比例计算的数值写入指定年份范围的单元格
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="startValue">填充的起始数值</param>
    /// <param name="ratio">每年的数值倍增比例</param>
    /// <param name="startYear">填充范围的起始年份</param>
    /// <param name="endYear">填充范围的结束年份</param>
    /// <param name="roundToInteger">是否将数值取整为整数</param>
    /// <param name="yearsList">年份列表，用于确定填充范围</param>
    private void ApplyGeometricFill(WorkflowFieldViewModel field, double startValue, double ratio, string startYear, string endYear, bool roundToInteger, List<string> yearsList)
    {
        // 如果视图模型为空，直接返回
        if (_viewModel == null) return;

        // 使用传入的年份列表（用户选择的年份范围）
        var actualYearsList = yearsList;

        // 如果字段的年度值字典为空，初始化新的字典
        if (field.YearlyValues == null)
        {
            field.YearlyValues = new Dictionary<string, string>();
        }

        // 使用表格实际使用的年份列表初始化字段的年度值字典
        foreach (var year in actualYearsList)
        {
            if (!field.YearlyValues.ContainsKey(year))
            {
                field.YearlyValues[year] = "";
            }
        }

        // 根据实际年份列表的格式调整起始和结束年份的格式
        // 如果列表中第一个年份带"年"字，则给查询年份也添加"年"字
        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (actualYearsList.Any() && actualYearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        // 查找起始年份和结束年份在实际年份列表中的索引位置
        var startIndex = actualYearsList.IndexOf(searchStartYear);
        var endIndex = actualYearsList.IndexOf(searchEndYear);
        // 如果任意一个年份未找到，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算填充范围的最小索引和最大索引，支持用户反向选择年份
        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);

        // 初始化当前数值为起始值
        var currentValue = startValue;
        // 根据起始索引是否小于等于结束索引，确定比例的倒数（反向填充时使用），避免除以0的情况
        var ratioToUse = startIndex <= endIndex ? ratio : (ratio != 0 ? 1 / ratio : 1);

        // 创建新的字典实例，替换原有字典以触发属性变更通知
        var updatedValues = new Dictionary<string, string>(field.YearlyValues);

        // 遍历填充范围内的所有年份
        for (int i = minIndex; i <= maxIndex; i++)
        {
            // 获取当前遍历到的年份
            var year = actualYearsList[i];
            // 根据取整要求格式化当前数值为字符串
            var formattedValue = FormatValue(currentValue, roundToInteger);
            // 将格式化后的数值写入新字典
            updatedValues[year] = formattedValue;
            // 当前数值乘以比例，准备下一个年份的填充
            currentValue *= ratioToUse;
        }

        // 替换字典对象，这会触发 YearlyValues 属性的 PropertyChanged 事件
        field.YearlyValues = updatedValues;

        // 先保存当前步骤到填充节点
        _viewModel?.SaveCurrentStep();
        // 立即同步工作流数据到项目文档，确保Chat表格能看到填充的值
        //_viewModel?.SyncWorkflowDataToProject();
    }

    /// <summary>
    /// 实际执行线性插值填充逻辑，将按首尾值插值计算的数值写入指定年份范围的单元格
    /// </summary>
    /// <param name="field">当前操作的字段视图模型</param>
    /// <param name="startValue">填充范围的起始数值</param>
    /// <param name="endValue">填充范围的结束数值</param>
    /// <param name="startYear">填充范围的起始年份</param>
    /// <param name="endYear">填充范围的结束年份</param>
    /// <param name="roundToInteger">是否将数值取整为整数</param>
    /// <param name="yearsList">年份列表，用于确定填充范围</param>
    private void ApplyInterpolationFill(WorkflowFieldViewModel field, double startValue, double endValue, string startYear, string endYear, bool roundToInteger, List<string> yearsList)
    {
        // 如果视图模型为空，直接返回
        if (_viewModel == null) return;

        // 使用传入的年份列表（用户选择的年份范围）
        var actualYearsList = yearsList;

        // 如果字段的年度值字典为空，初始化新的字典
        if (field.YearlyValues == null)
        {
            field.YearlyValues = new Dictionary<string, string>();
        }

        // 使用表格实际使用的年份列表初始化字段的年度值字典
        foreach (var year in actualYearsList)
        {
            if (!field.YearlyValues.ContainsKey(year))
            {
                field.YearlyValues[year] = "";
            }
        }

        // 根据实际年份列表的格式调整起始和结束年份的格式
        // 如果列表中第一个年份带"年"字，则给查询年份也添加"年"字
        var searchStartYear = startYear;
        var searchEndYear = endYear;
        if (actualYearsList.Any() && actualYearsList[0].EndsWith("年") && !startYear.EndsWith("年"))
        {
            searchStartYear = startYear + "年";
            searchEndYear = endYear + "年";
        }

        // 查找起始年份和结束年份在实际年份列表中的索引位置
        var startIndex = actualYearsList.IndexOf(searchStartYear);
        var endIndex = actualYearsList.IndexOf(searchEndYear);
        // 如果任意一个年份未找到，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算填充范围的最小索引和最大索引，支持用户反向选择年份
        var minIndex = Math.Min(startIndex, endIndex);
        var maxIndex = Math.Max(startIndex, endIndex);
        // 计算填充范围内的总间隔数（年份数减一）
        var steps = maxIndex - minIndex;

        // 如果间隔数小于等于0，无法进行插值，终止操作
        if (steps <= 0) return;

        // 根据起始索引是否小于等于结束索引，调整实际的首尾数值，支持反向选择年份
        var startVal = startIndex <= endIndex ? startValue : endValue;
        var endVal = startIndex <= endIndex ? endValue : startValue;
        // 计算每一步的数值增量（首尾差值除以总间隔数）
        var increment = (endVal - startVal) / steps;

        // 创建新的字典实例，替换原有字典以触发属性变更通知
        var updatedValues = new Dictionary<string, string>(field.YearlyValues);

        // 遍历所有间隔，计算每个年份的插值数值
        for (int i = 0; i <= steps; i++)
        {
            // 获取当前年份
            var year = actualYearsList[minIndex + i];
            // 计算当前年份的插值数值
            var value = startVal + increment * i;
            // 根据取整要求格式化数值为字符串
            var formattedValue = FormatValue(value, roundToInteger);
            // 将格式化后的数值写入新字典
            updatedValues[year] = formattedValue;
        }

        // 替换字典对象，这会触发 YearlyValues 属性的 PropertyChanged 事件
        field.YearlyValues = updatedValues;

        // 先保存当前步骤到填充节点
        _viewModel?.SaveCurrentStep();
        // 立即同步工作流数据到项目文档，确保Chat表格能看到填充的值
       // _viewModel?.SyncWorkflowDataToProject();
    }

    /// <summary>
    /// 格式化数值，根据是否取整的要求返回对应的字符串
    /// </summary>
    /// <param name="value">需要格式化的数值</param>
    /// <param name="roundToInteger">是否取整为整数</param>
    /// <returns>格式化后的字符串</returns>
    private string FormatValue(double value, bool roundToInteger)
    {
        // 如果需要取整，将数值四舍五入为整数后转换为字符串
        if (roundToInteger)
        {
            return Math.Round(value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        // 否则保留三位小数，格式化为固定三位小数的字符串
        else
        {
            return Math.Round(value, 3).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 创建表格输入面板，处理表格的UI渲染和交互
    /// </summary>
    /// <param name="field">当前字段的视图模型</param>
    /// <returns>创建完成的面板对象</returns>
    private Panel CreateTableInputPanel(WorkflowFieldViewModel field)
    {
        // 初始化水平拉伸的栈面板，设置元素间距为8
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };

        // 如果字段已存在表格行数据且行数大于0
        if (field.TableRows != null && field.TableRows.Count > 0)
        {
            // 获取第一行的所有列名作为表头
            var headers = field.TableRows[0].Keys.ToArray();
            // 构造列宽字符串，每个数据列宽100，最后两个操作列宽自适应
            var columnWidths = string.Join(",", headers.Select(h => "100").Concat(new[] { "Auto", "Auto" }));

            // 创建表头网格，设置列定义和水平拉伸
            var headerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions(columnWidths),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
            };

            // 遍历所有表头，创建表头文本块
            foreach (var header in headers)
            {
                headerGrid.Children.Add(new TextBlock
                {
                    Text = header, // 表头文本
                    FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold, // 加粗显示
                    Width = 100, // 固定宽度100
                    Padding = new Thickness(4, 2) // 内边距
                });
            }

            // 创建操作列的表头文本块
            var actionHeader = new TextBlock
            {
                Text = "操作",
                FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold,
                Padding = new Thickness(4, 2)
            };
            // 将操作列表头设置到最后一个数据列之后的位置
            Grid.SetColumn(actionHeader, headers.Length);
            headerGrid.Children.Add(actionHeader);

            // 将表头网格添加到面板中
            panel.Children.Add(headerGrid);

            // 遍历所有表格行，创建行网格
            for (int rowIndex = 0; rowIndex < field.TableRows.Count; rowIndex++)
            {
                // 获取当前行的数据
                var row = field.TableRows[rowIndex];
                // 创建行网格，使用和表头相同的列定义，设置上边距4
                var rowGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions(columnWidths),
                    Margin = new Thickness(0, 4, 0, 0),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
                };

                // 遍历所有数据列，创建单元格输入框
                for (int colIndex = 0; colIndex < headers.Length; colIndex++)
                {
                    // 获取当前列的列名
                    var header = headers[colIndex];
                    // 尝试获取当前单元格的值，不存在则为空字符串
                    var cellValue = row.TryGetValue(header, out var value) ? value : "";

                    // 创建单元格输入框，设置初始文本、宽高和启用状态
                    var cellInput = new TextBox
                    {
                        Text = cellValue,
                        Width = 100,
                        MaxWidth = 200,
                        IsEnabled = !(_viewModel?.IsWorkflowActive ?? true) // 工作流激活时禁用编辑
                    };

                    // 将输入框和字段、行索引、列名的映射存入字典
                    _tableTextBoxMap[cellInput] = (field, rowIndex, header);

                    // 绑定文本变化事件
                    cellInput.TextChanged += OnTableCellTextChanged;

                    // 设置输入框所在列，添加到行网格
                    Grid.SetColumn(cellInput, colIndex);
                    rowGrid.Children.Add(cellInput);
                }

                // 创建上移按钮，设置内容、大小、大小、边距和启用状态
                var upButton = new Button
                {
                    Content = "↑",
                    Width = 28,
                    Height = 28,
                    IsEnabled = rowIndex > 0 && !(_viewModel?.IsWorkflowActive ?? true), // 非首行且工作流未激活时可用
                    Margin = new Thickness(4, 0)
                };
                // 绑定点击事件，调用行移动方法，向上移动一行
                upButton.Click += (s, e) => MoveTableRow(field, rowIndex, -1);
                // 设置按钮所在列，添加到行网格
                Grid.SetColumn(upButton, headers.Length);
                rowGrid.Children.Add(upButton);

                // 创建下移按钮，设置内容、大小、边距和启用状态
                var downButton = new Button
                {
                    Content = "↓",
                    Width = 28,
                    Height = 28,
                    IsEnabled = rowIndex < field.TableRows.Count - 1 && !(_viewModel?.IsWorkflowActive ?? true), // 非末行且工作流未激活时可用
                    Margin = new Thickness(4, 0)
                };
                // 绑定点击事件，调用行移动方法，向下移动一行
                downButton.Click += (s, e) => MoveTableRow(field, rowIndex, 1);
                // 设置按钮所在列，添加到行网格
                Grid.SetColumn(downButton, headers.Length + 1);
                rowGrid.Children.Add(downButton);

                // 将行网格添加到面板
                panel.Children.Add(rowGrid);
            }

            // 创建添加行按钮，设置内容、对齐方式和启用状态
            var addRowButton = new Button
            {
                Content = "+ 添加行",
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                IsEnabled = !(_viewModel?.IsWorkflowActive ?? true)
            };
            // 绑定点击事件，调用添加行方法
            addRowButton.Click += (s, e) => AddTableRow(field);
            // 添加按钮添加到面板
            panel.Children.Add(addRowButton);

            // 如果行数大于1，创建删除最后一行按钮
            if (field.TableRows.Count > 1)
            {
                var removeRowButton = new Button
                {
                    Content = "- 删除最后一行",
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                    IsEnabled = !(_viewModel?.IsWorkflowActive ?? true)
                };
                // 绑定点击事件，调用删除行方法
                removeRowButton.Click += (s, e) => RemoveTableRow(field);
                // 按钮添加到面板
                panel.Children.Add(removeRowButton);
            }
        }
        // 如果字段类型是表格但还没有创建表格数据
        else if (field.Type == "table")
        {
            // 创建创建表格按钮，设置内容、对齐方式和启用状态
            var createTableButton = new Button
            {
                Content = "创建表格",
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                IsEnabled = !(_viewModel?.IsWorkflowActive ?? true)
            };
            // 绑定点击事件，调用创建空表格方法
            createTableButton.Click += (s, e) => CreateEmptyTable(field);
            // 按钮添加到面板
            panel.Children.Add(createTableButton);
        }

        // 返回创建完成的面板
        return panel;
    }

    /// <summary>
    /// 处理表格单元格文本变化事件，更新数据源
    /// </summary>
    /// <param name="sender">事件发送者</param>
    /// <param name="e">事件参数</param>
    private void OnTableCellTextChanged(object? sender, TextChangedEventArgs e)
    {
        // 验证发送者是输入框且存在映射关系
        if (sender is TextBox textBox && _tableTextBoxMap.TryGetValue(textBox, out var mapping))
        {
            // 解析映射中的字段、行索引、列名
            var (field, rowIndex, header) = mapping;

            // 如果表格行存在且行索引有效，更新单元格数据
            if (field.TableRows != null && rowIndex < field.TableRows.Count)
            {
                field.TableRows[rowIndex][header] = textBox.Text ?? "";
            }
        }
    }

    /// <summary>
    /// 处理添加表格行的逻辑
    /// </summary>
    /// <param name="field">当前字段的视图模型</param>
    private void AddTableRow(WorkflowFieldViewModel field)
    {
        // 如果表格行不存在或为空，直接返回
        if (field.TableRows == null || field.TableRows.Count == 0)
            return;

        // 获取所有列名
        var headers = field.TableRows[0].Keys.ToArray();
        // 创建新行字典
        var newRow = new Dictionary<string, string>();

        // 初始化新行的所有列初始化为空字符串
        foreach (var header in headers)
        {
            newRow[header] = "";
        }

        // 添加新行到表格
        field.TableRows.Add(newRow);
        // 保存当前步骤
        _viewModel?.SaveCurrentStep();
        // 更新字段面板刷新UI
        UpdateFieldsPanel();
    }

    /// <summary>
    /// 处理删除表格最后一行的逻辑
    /// </summary>
    /// <param name="field">当前字段的视图模型</param>
    private void RemoveTableRow(WorkflowFieldViewModel field)
    {
        // 如果表格行存在且行数大于1，删除最后一行
        if (field.TableRows != null && field.TableRows.Count > 1)
        {
            field.TableRows.RemoveAt(field.TableRows.Count - 1);
            // 保存当前步骤
            _viewModel?.SaveCurrentStep();
            // 更新字段面板刷新UI
            UpdateFieldsPanel();
        }
    }

    /// <summary>
    /// 处理表格行移动的逻辑
    /// </summary>
    /// <param name="field">当前字段的视图模型</param>
    /// <param name="rowIndex">当前行索引</param>
    /// <param name="direction">移动方向，-1向上，1向下</param>
    private void MoveTableRow(WorkflowFieldViewModel field, int rowIndex, int direction)
    {
        // 如果表格行不存在，直接返回
        if (field.TableRows == null)
            return;

        // 计算目标索引
        var newIndex = rowIndex + direction;

        // 如果目标索引合法，交换两行数据
        if (newIndex >= 0 && newIndex < field.TableRows.Count)
        {
            var temp = field.TableRows[rowIndex];
            field.TableRows[rowIndex] = field.TableRows[newIndex];
            field.TableRows[newIndex] = temp;
            // 保存当前步骤
            _viewModel?.SaveCurrentStep();
            // 更新字段面板刷新UI
            UpdateFieldsPanel();
        }
    }

    /// <summary>
    /// 创建空表格，初始化默认表头和首行
    /// </summary>
    /// <param name="field">当前字段的视图模型</param>
    private void CreateEmptyTable(WorkflowFieldViewModel field)
    {
        // 如果表格行尚未初始化，创建新的列表
        if (field.TableRows == null)
            field.TableRows = new List<Dictionary<string, string>>();

        // 清空原有数据
        field.TableRows.Clear();

        // 定义默认表头
        var headers = new[] { "序号", "项目", "数值", "备注" };
        // 创建新行字典
        var newRow = new Dictionary<string, string>();

        // 初始化首行所有列为空字符串
        foreach (var header in headers)
        {
            newRow[header] = "";
        }

        // 添加首行到表格
        field.TableRows.Add(newRow);
        // 保存当前步骤
        _viewModel?.SaveCurrentStep();
        // 更新字段面板刷新UI
        UpdateFieldsPanel();
    }

    /// <summary>
    /// 处理步骤按钮点击事件，跳转到指定步骤
    /// </summary>
    /// <param name="sender">事件发送者</param>
    /// <param name="e">事件参数</param>
    private void OnStepClick(object? sender, RoutedEventArgs e)
    {
        // 验证发送者是按钮且Tag包含步骤索引
        if (sender is Button button && button.Tag is int stepIndex)
        {
            // 调用视图模型的跳转方法
            _viewModel?.GoToStep(stepIndex);
        }
    }

    /// <summary>
    /// 处理完成按钮点击事件，结束工作流
    /// </summary>
    /// <param name="sender">事件发送者</param>
    /// <param name="e">事件参数</param>
    private void OnFinishClick(object? sender, RoutedEventArgs e)
    {
        // 调用视图模型的完成方法
        _viewModel?.FinishWorkflow();
    }

    /// <summary>
    /// 处理确认按钮点击事件，验证并推进工作流
    /// </summary>
    /// <param name="sender">事件发送者</param>
    /// <param name="e">事件参数</param>
    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        System.Diagnostics.Debug.WriteLine("OnConfirmClick called");
        
        // 视图模型为空则返回
        if (_viewModel == null)
        {
            System.Diagnostics.Debug.WriteLine("OnConfirmClick: _viewModel is null");
            return;
        }

        System.Diagnostics.Debug.WriteLine("OnConfirmClick: Validating current step...");
        
        // 验证当前步骤失败则返回
        if (!_viewModel.ValidateCurrentStep())
        {
            System.Diagnostics.Debug.WriteLine("OnConfirmClick: Validation failed");
            return;
        }

        System.Diagnostics.Debug.WriteLine("OnConfirmClick: Validation passed, saving step...");
        
        // 保存当前步骤失败则返回
        if (!_viewModel.SaveCurrentStep())
        {
            System.Diagnostics.Debug.WriteLine("OnConfirmClick: Save failed");
            return;
        }
        
        System.Diagnostics.Debug.WriteLine("OnConfirmClick: Save succeeded");

        // 如果是最后一步，结束工作流
        if (_viewModel.IsLastStep)
        {
            _viewModel.FinishWorkflow();
        }
        // 否则跳转到下一步
        else
        {
            _viewModel.GoToNextStep();
        }
    }

    /// <summary>
    /// 确保年度值字典初始化，加载所有可用年份
    /// </summary>
    /// <param name="field">当前字段的视图模型</param>
    private void EnsureYearlyValuesInitialized(WorkflowFieldViewModel field)
    {
        // 如果年度值字典尚未初始化，创建新的字典
        if (field.YearlyValues == null)
        {
            field.YearlyValues = new Dictionary<string, string>();
        }

        // 初始化年份加载标记
        bool hasYears = false;

        // 如果字段存在目标配置且有目标项
        if (field.Targets != null && field.Targets.Any())
        {
            // 从目标中提取年份列表
            var years = GetYearsFromTarget(field.Targets);
            // 如果提取到年份
            if (years.Count > 0)
            {
                // 遍历所有年份，初始化年度值字典中的条目
                foreach (var year in years)
                {
                    if (!field.YearlyValues.ContainsKey(year))
                    {
                        field.YearlyValues[year] = "";
                    }
                    hasYears = true; // 标记年份已加载
                }
            }
        }

        // 如果还未获取到有效年份，且字段中配置了年份范围字符串
        if (!hasYears && !string.IsNullOrEmpty(field.YearRange))
        {
            // 解析年份范围字符串，生成包含所有年份的列表
            var years = ParseYearRange(field.YearRange);
            // 遍历解析得到的所有年份
            foreach (var year in years)
            {
                // 如果年度值字典中还没有该年份的条目
                if (!field.YearlyValues.ContainsKey(year))
                {
                    // 初始化该年份的值为空字符串
                    field.YearlyValues[year] = "";
                }
                // 标记已经成功加载年份
                hasYears = true;
            }
        }

        // 如果经过前面的逻辑仍未获取到有效年份
        if (!hasYears)
        {
            // 从项目全局配置中获取所有可用的年份列表
            var projectYears = GetAvailableYearsFromProject();
            // 如果项目层面存在可用年份
            if (projectYears.Count > 0)
            {
                // 遍历所有项目可用年份
                foreach (var year in projectYears)
                {
                    // 如果年度值字典中还没有该年份的条目
                    if (!field.YearlyValues.ContainsKey(year))
                    {
                        // 初始化该年份的值为空字符串
                        field.YearlyValues[year] = "";
                    }
                }
            }
            // 如果项目也没有可用年份，且当前年度值字典仍然为空
            else if (field.YearlyValues.Count == 0)
            {
                // 兜底添加当前系统年份作为唯一的年份条目
                field.YearlyValues[DateTime.Now.Year.ToString()] = "";
            }
        }
    }

    /// <summary>
    /// 从目标配置列表中提取所有出现的年份，返回排序后的年份字符串列表
    /// </summary>
    /// <param name="targets">字段关联的目标配置列表，包含节和项的路径信息</param>
    /// <returns>提取并排序后的所有唯一年份字符串列表</returns>
    private List<string> GetYearsFromTarget(List<WorkflowFieldTarget> targets)
    {
        // 使用HashSet自动去重，避免同一个年份被重复添加
        var years = new HashSet<string>();

        // 遍历所有目标配置，逐个提取年份
        foreach (var target in targets)
        {
            // 如果当前目标的节名或项名为空，跳过该无效目标
            if (string.IsNullOrEmpty(target.Section) || string.IsNullOrEmpty(target.Item))
                continue;

            // 从项目文档的根节点中尝试获取目标节的JsonObject对象，安全调用避免空引用
            var section = _viewModel?.ProjectDocument?.Root[target.Section] as JsonObject;
            // 如果无法找到对应的节对象，跳过当前目标
            if (section == null)
                continue;

            // 从节对象中尝试获取目标项的JsonObject对象
            var item = section[target.Item] as JsonObject;
            // 如果无法找到对应的项对象，跳过当前目标
            if (item == null)
                continue;

            // 尝试获取项对象下的"参数"节点，该节点下存储了各年份的配置数据
            var parameters = item["参数"] as JsonObject;
            // 如果参数节点存在，遍历参数节点下的所有键值对
            if (parameters != null)
            {
                foreach (var kvp in parameters)
                {
                    // 将参数的键（年份字符串）添加到HashSet中，自动去重
                    years.Add(kvp.Key);
                }
            }
        }

        // 将HashSet中的年份按数字大小排序，转换为列表返回
        return years.OrderBy(y =>
            {
                // 从年份字符串中提取所有数字字符，处理可能包含非数字字符的情况
                var numStr = new string(y.Where(c => char.IsDigit(c)).ToArray());
                // 尝试将提取的数字字符串转换为整数，转换失败则默认按0排序
                return int.TryParse(numStr, out var num) ? num : 0;
            }).ToList();
    }

    private List<string> ParseYearRange(string yearRange)
    {
        var years = new List<string>();
        
        if (yearRange.Contains("-"))
        {
            var parts = yearRange.Split('-');
            if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out int startYear) && 
                int.TryParse(parts[1].Trim(), out int endYear))
            {
                for (int year = startYear; year <= endYear; year++)
                {
                    years.Add(year.ToString());
                }
            }
        }
        else if (int.TryParse(yearRange.Trim(), out int year))
        {
            years.Add(year.ToString());
        }

        return years;
    }

    private List<string> GetAvailableYearsFromProject()
    {
        var years = new HashSet<string>();

        if (_viewModel?.ProjectDocument?.Root["项目信息"] is JsonObject info)
        {
            if (int.TryParse(info["项目起始时间"]?.ToString(), out int startYear) &&
                int.TryParse(info["项目计算期"]?.ToString(), out int duration))
            {
                for (int i = 0; i < duration; i++)
                {
                    years.Add((startYear + i).ToString());
                }
            }
        }

        return years.ToList();
    }
}
