using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using System.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.ViewModels;
using EconomicEvaluation.Client;
using EconomicEvaluation.Client.Services;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.Views;

public partial class MathView : UserControl
{
    private object? _defaultWorkspaceContent;
    private MathViewModel? _viewModel;
    private ExportService _exportService;
    private MathChatView? _mathChatView;
    private DocumentView? _documentView;
    private bool _startupAutoLoginStarted;

    public MathView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        _defaultWorkspaceContent = null;
        _exportService = new ExportService();
    }

    // 控件加载完成后执行的初始化方法
    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // 按当前版本设置 Chat/文档生成/模型配置导航入口与 tokens 详情入口显隐，并订阅版本变更事件以支持实时刷新
        UpdateChatNavVisibility();
        UpdateFeatureNavVisibility();
        UpdateTokensVisibility();
        EditionFeatureService.EditionChanged += _ =>
        {
            // 版本可能由后台会话刷新变更，统一投递到 UI 线程刷新界面
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                UpdateChatNavVisibility();
                UpdateFeatureNavVisibility();
                UpdateTokensVisibility();
            });
        };

        // 会话变更（启动自动登录、登录、登出、后台会话刷新）后刷新账户菜单与 tokens 显隐
        EditionFeatureService.SessionChanged += () =>
        {
            // 会话可能由后台线程恢复（如启动自动登录），统一投递到 UI 线程刷新界面
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                UpdateAccountMenuState();
                UpdateTokensVisibility();
            });
        };

        // 初始化账户菜单状态（登录/退出登录按钮可用性、tokens 显隐）
        UpdateAccountMenuState();

        // 启动时若存在已保存凭据（曾勾选"自动登录"），静默恢复登录会话：
        // 登录界面移入账户菜单后启动不再实例化 MainViewModel，故在此触发自动登录；
        // 会话恢复成功后经 SessionChanged 事件自动刷新账户菜单与功能显隐
        if (!_startupAutoLoginStarted)
        {
            _startupAutoLoginStarted = true;
            _ = SessionAuthHelper.EnsureSessionAsync(forceRefresh: false, CancellationToken.None);
        }

        // 从DataContext中获取MathViewModel实例，完成视图和视图模型的绑定
        _viewModel = DataContext as MathViewModel;
        // 验证视图模型实例是否成功获取
        if (_viewModel != null)
        {
            // 订阅视图模型的消息请求事件，触发时调用OnMessageRequested处理
            _viewModel.MessageRequested += OnMessageRequested;
            // 订阅项目打开完成事件，用于自动触发工作流
            _viewModel.ProjectOpened += OnProjectOpened;
            // 初次加载时更新顶部的项目名称显示
            UpdateProjectNameDisplay();
            // 订阅视图模型的属性变化事件，监听指定属性的变更
            _viewModel.PropertyChanged += (_, args) =>
            {
                // 判断变更的属性是项目名称，只有ProjectName发生变化时
                if (args.PropertyName == nameof(MathViewModel.ProjectName))
                {
                    // 重新更新项目名称的界面显示
                    UpdateProjectNameDisplay();
                }
            };
        }
    }

    // 项目打开完成事件处理，自动触发工作流
    private void OnProjectOpened(string projectName)
    {
        // 确保项目文档已加载后再触发工作流（社区版无Chat功能，不自动跳转Chat页面）
        if (_viewModel?.ProjectDocument != null && EditionFeatureService.IsChatEnabled)
        {
            // 自动切换到Chat页面并触发工作流
            ShowChat(autoStartWorkflow: true);
        }
    }

    // 更新界面顶部项目名称显示的通用方法
    private void UpdateProjectNameDisplay()
    {
        // 根据控件名称查找界面上的项目名称文本块
        var projectNameText = this.Find<TextBlock>("projectNameInfo");
        // 验证文本块和视图模型都不为空，避免空引用异常
        if (projectNameText != null && _viewModel != null)
        {
            // 格式化项目名称文本，若项目名称为空则显示"未选择"
            projectNameText.Text = $"项目：{_viewModel.ProjectName ?? "未选择"}";
        }
    }

    // 处理视图模型发来的消息请求事件
    private void OnMessageRequested(string title, string message)
    {
        // 调用通用模块内容展示方法，显示传入的标题和消息
        ShowModuleContent(title, message);
    }

    // Tokens状态按钮的点击事件处理方法，异步执行异步操作
    private async void TokensStatusButton_OnClick(object? sender, RoutedEventArgs e)
    {
        // 验证视图模型实例存在，避免空引用
        if (_viewModel != null)
        {
            // 异步调用视图模型的刷新Tokens信息方法，获取最新的Tokens数据
            await _viewModel.RefreshTokensInfoAsync();
            // 切换Tokens弹窗的显示状态，点击时反转当前状态
            _viewModel.IsTokensPopupOpen = !_viewModel.IsTokensPopupOpen;
        }
    }

    // 顶部菜单栏所有菜单项的统一点击事件处理方法，支持异步操作
    private async void MenuItem_OnClick(object? sender, RoutedEventArgs e)
    {
        // 将事件源不是菜单项的话直接返回，终止执行
        if (sender is not MenuItem item)
            return;

        // 获取触发点击的菜单项的名称属性，用于判断点击的是哪个功能
        var name = item.Name;
        // 根据菜单项名称分支处理不同的功能
        switch (name)
        {
            // 登出菜单项的处理逻辑
            case "SignOutMenuItem":
                // 未登录时菜单项已禁用，此处兜底拦截
                if (string.IsNullOrWhiteSpace(UserSession.Token))
                    break;
                // 调用MathViewModel的静态登出方法，执行退出登录操作
            MathViewModel.PerformSignOut();
            UpdateAccountMenuState();
            break;
            // 登录菜单项的处理逻辑：程序内打开登录界面（社区版无需登录，此入口供其他版本使用）
            case "SignInMenuItem":
                // 已登录时菜单项已禁用，此处兜底拦截
                if (!string.IsNullOrWhiteSpace(UserSession.Token))
                    break;
                ShowLoginDialog();
                break;
            // 大模型配置菜单项的处理逻辑
            case "LlmConfig":
                ShowLlmConfigDialog();
                break;
            // 帮助菜单项的处理逻辑
            case "Help":
                // 验证视图模型存在
                if (_viewModel != null)
                {
                    // 执行打开帮助网站的命令，跳转到帮助页面
                    _viewModel.OpenHelpWebsiteCommand.Execute(null);
                }
                break;
            // 打开项目菜单项的处理逻辑
            case "OpenProject":
                var openProjectVm = _viewModel ?? DataContext as MathViewModel;
                if (openProjectVm != null)
                {
                    // 异步调用打开项目的方法，传入当前视图作为宿主窗口
                    await openProjectVm.OpenProjectAsync(this);
                }
                break;
            // 新建项目菜单项的处理逻辑
            case "NewProject":
                ShowCreateProject();
                break;
            // 经济表格菜单项的处理逻辑
            case "EconomicTable":
                if (_viewModel?.ProjectDocument is ProjectDocument project1)
                {
                    var topLevel = TopLevel.GetTopLevel(this);
                    await _exportService.ExportServiceData(topLevel, project1.ToJsonString(), "EconomicTable", _viewModel.ProjectName);
                }
                else
                {
                    _viewModel?.DisplayMessage("导出", "请先打开项目");
                }
                break;
            // 经济指标表格菜单项的处理逻辑
            case "EconomicTargetTable":
                if (_viewModel?.ProjectDocument is ProjectDocument project2)
                {
                    var topLevel = TopLevel.GetTopLevel(this);
                    await _exportService.ExportServiceData(topLevel, project2.ToJsonString(), "EconomicIndicator", _viewModel.ProjectName);
                }
                else
                {
                    _viewModel?.DisplayMessage("导出", "请先打开项目");
                }
                break;
            // 敏感性分析表格菜单项的处理逻辑
            case "SensitivityAnalysisTable":
                if (_viewModel?.ProjectDocument is ProjectDocument project3)
                {
                    var topLevel = TopLevel.GetTopLevel(this);
                    await _exportService.ExportServiceData(topLevel, project3.ToJsonString(), "SensitivityTable", _viewModel.ProjectName);
                }
                else
                {
                    _viewModel?.DisplayMessage("导出", "请先打开项目");
                }
                break;
            // 导出Word文档菜单项的处理逻辑
            case "WordExport":
                // 版本功能门禁兜底：社区版不开放文档导出（正常情况下菜单项已隐藏）
                if (!EditionFeatureService.IsDocumentGenerationEnabled)
                {
                    _viewModel?.DisplayMessage("导出", "当前版本暂不支持文档导出功能");
                    break;
                }
                if (_viewModel?.ProjectDocument is ProjectDocument project4)
                {
                    var topLevel = TopLevel.GetTopLevel(this);
                    await _exportService.ExportServiceData(topLevel, project4.ToJsonString(), "DocumentWord", _viewModel.ProjectName);
                }
                else
                {
                    _viewModel?.DisplayMessage("导出", "请先打开项目");
                }
                break;
        }
    }

    // 左侧导航列表的指针按下事件处理方法，处理导航项的点击切换
    private void NavList_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // 事件源不是列表框的话直接返回
        if (sender is not ListBox listBox)
            return;

        // 从点击事件源向上查找所有可视化祖先，找到第一个被点击的列表项，确认点击的是哪个导航项
        var hit = (e.Source as Visual)?
            .GetSelfAndVisualAncestors()
            .OfType<ListBoxItem>()
            .FirstOrDefault();

        // 没有找到任何列表项的话直接返回
        if (hit is null)
            return;

        // 将点击的列表项设置为列表框的选中项
        listBox.SelectedItem = hit;
        // 根据选中的导航项切换工作区显示的内容
        ActivateFromNavSelectedItem(hit);
    }

    // 展示新建项目页面的方法，切换工作区内容到新建项目界面
    private void ShowCreateProject()
    {
        // 验证工作区内容、主容器、标题、副标题控件都存在，避免空引用
        if (WorkspaceContent is null || WorkspaceTitle is null || WorkspaceSubtitle is null)
            return;

        // 设置工作区标题为新建项目
        WorkspaceTitle.Text = "新建项目";
        // 设置工作区副标题说明新建项目的功能
        WorkspaceSubtitle.Text = "创建新项目并配置项目参数";
        
        // 实例化新建项目的控件CreatPro
        var createPro = new CreatPro();
        // 订阅新建项目控件的项目创建完成事件，创建完成后触发OnProjectCreated
        createPro.ProjectCreated += OnProjectCreated;
        // 将工作区内容切换为新建项目控件，显示新建项目界面
        WorkspaceContent.Content = createPro;
    }

    // 项目创建完成后的事件处理方法，接收新建的项目名称作为参数
    private async void OnProjectCreated(string projectName)
    {
        // 先判断视图模型实例是否存在，避免空引用异常
        if (_viewModel != null)
        {
            // 更新视图模型的项目名称、标题、副标题等属性
            _viewModel.NotifyProjectOpened(projectName);
            
            // 从全局流程中获取项目JSON和项目文档
            var attachment = ChatProjectFlow.CurrentProjectAttachment;
            if (attachment != null)
            {
                try
                {
                    // 使用ReadAllTextAsync方法读取附件内容
                    var projectJson = await attachment.ReadAllTextAsync().ConfigureAwait(true);
                    if (!string.IsNullOrEmpty(projectJson))
                    {
                        // 更新视图模型的项目数据
                        _viewModel.CurrentProjectData = projectJson;
                    }
                }
                catch
                {
                    // 读取失败不影响主流程
                }
            }
            
            // 使用已解析的项目文档（由ChatProjectFlow.NotifyProjectCreated创建）
            var projectDoc = ChatProjectFlow.CurrentProjectDocument;
            if (projectDoc != null)
            {
                var savedPath = (ChatProjectFlow.CurrentProjectSavedPath ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(savedPath))
                    projectDoc.SourceFileName = savedPath;

                // 通过反射设置私有字段（因为ProjectDocument属性是只读的）
                var field = _viewModel.GetType().GetField("_projectDocument", 
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                field?.SetValue(_viewModel, projectDoc);
                
                // 重新计算所有经济指标，确保数据准确性
                projectDoc.RecalculateAll();
                
                // 更新界面顶部的项目名称显示
                UpdateProjectNameDisplay();
                
                // 项目创建完成后，自动切换到Chat功能页面并触发工作流（社区版无Chat功能，不自动跳转）
                if (EditionFeatureService.IsChatEnabled)
                    ShowChat(autoStartWorkflow: true);
            }
            else
            {
                // 如果项目文档为空，显示错误信息
                _viewModel.DisplayMessage("错误", "无法获取项目文档，工作流无法启动");
            }
        }
    }

    // 根据导航列表选中的项，切换工作区显示内容的通用方法
    private void ActivateFromNavSelectedItem(object? selectedItem)
    {
        // 验证工作区相关控件都存在，避免空引用
        if (WorkspaceContent is null || WorkspaceTitle is null || WorkspaceSubtitle is null)
            return;

        // 选中的对象不是列表项的话，显示默认的工作台页面
        if (selectedItem is not ListBoxItem item)
        {
            // 设置工作台标题
            WorkspaceTitle.Text = "工作台";
            // 设置工作台副标题
            WorkspaceSubtitle.Text = "项目总览 · 数据录入 · 报表导出";
            // 工作区内容恢复为初始保存的默认内容
            WorkspaceContent.Content = _defaultWorkspaceContent;
            return;
        }

        // 获取列表项的Tag属性，作为导航项的唯一标识键
        var key = item.Tag as string;
        // 根据导航项的标识键，切换不同的工作区内容
        switch (key)
        {
            // 聊天功能导航项的处理逻辑
            case "chat":
                // 调用展示聊天页面的方法，切换到聊天界面
                ShowChat();
                break;
            // 投资成本导航项的处理逻辑
            case "construction":
                // 设置工作区标题为投资成本
                WorkspaceTitle.Text = "投资成本";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "录入项目投资成本数据";
                // 调用展示投资成本表格的方法
                ShowInvestmentCostTable();
                break;
            // 费用导航项的处理逻辑
            case "cost":
                // 设置工作区标题为费用
                WorkspaceTitle.Text = "费用";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "录入项目费用数据";
                // 调用展示费用表格的方法
                ShowCostTable();
                break;
            // 效益导航项的处理逻辑
            case "benefit":
                // 设置工作区标题为效益
                WorkspaceTitle.Text = "效益";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "录入项目效益数据";
                // 调用展示效益表格的方法
                ShowBenefitTable();
                break;
            // 成本费用效益汇总表导航项的处理逻辑
            case "endform":
                // 设置工作区标题为成本、费用及效益表
                WorkspaceTitle.Text = "成本、费用及效益表";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "汇总成本、费用及效益数据";
                // 调用展示成本效益汇总表格的方法
                ShowCostBenefitTable();
                break;
            // 经济评价表格导航项的处理逻辑
            case "economics":
                // 设置工作区标题为经济表
                WorkspaceTitle.Text = "经济表";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "生成经济评价报表";
                // 调用展示经济表格的方法
                ShowEconomicTable();
                break;
            // 敏感性分析表格导航项的处理逻辑
            case "sensitivity":
                // 设置工作区标题为敏感性分析表
                WorkspaceTitle.Text = "敏感性分析表";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "进行敏感性分析";
                // 调用展示敏感性分析表格的方法
                ShowSensitivityTable();
                break;
            // 文档生成导航项的处理逻辑
            case "documentation":
                // 设置工作区标题为文档
                WorkspaceTitle.Text = "文档";
                // 设置工作区副标题说明功能
                WorkspaceSubtitle.Text = "生成项目文档";
                // 调用展示文档Chat页面的方法
                ShowDocumentView();
                break;
            // 未匹配到任何已知导航项，默认显示工作台页面
            default:
                // 设置工作台标题
                WorkspaceTitle.Text = "工作台";
                // 设置工作台副标题
                WorkspaceSubtitle.Text = "项目总览 · 数据录入 · 报表导出";
                // 恢复工作区默认内容
                WorkspaceContent.Content = _defaultWorkspaceContent;
                break;
        }
    }

    // 展示投资成本表格页面的方法
    private void ShowInvestmentCostTable()
    {
        // 创建SectionTableViewModel实例
        var viewModel = new SectionTableViewModel();
        // 设置项目文档
        viewModel._project = _viewModel?.ProjectDocument;
        // 设置重新计算回调
        viewModel.OnRecalculateAsync = async () =>
        {
            if (_viewModel != null)
            {
                await _viewModel.SaveProjectAsync();
            }
        };
        // 显示完整的可编辑表格界面
        WorkspaceContent.Content = viewModel.ShowProjectSectionEditor("投资成本", "录入项目投资成本数据");
    }

    // 展示费用表格页面的方法
    private void ShowCostTable()
    {
        // 创建SectionTableViewModel实例
        var viewModel = new SectionTableViewModel();
        // 设置项目文档
        viewModel._project = _viewModel?.ProjectDocument;
        // 设置重新计算回调
        viewModel.OnRecalculateAsync = async () =>
        {
            if (_viewModel != null)
            {
                await _viewModel.SaveProjectAsync();
            }
        };
        // 显示完整的可编辑表格界面
        WorkspaceContent.Content = viewModel.ShowProjectSectionEditor("费用", "录入项目费用数据");
    }

    // 展示效益表格页面的方法
    private void ShowBenefitTable()
    {
        // 创建SectionTableViewModel实例
        var viewModel = new SectionTableViewModel();
        // 设置项目文档
        viewModel._project = _viewModel?.ProjectDocument;
        // 设置重新计算回调
        viewModel.OnRecalculateAsync = async () =>
        {
            if (_viewModel != null)
            {
                await _viewModel.SaveProjectAsync();
            }
        };
        // 显示完整的可编辑表格界面
        WorkspaceContent.Content = viewModel.ShowProjectSectionEditor("效益", "录入项目效益数据");
    }

    // 展示成本效益汇总表格页面的方法
    private void ShowCostBenefitTable()
    {
        var projectDoc = _viewModel?.ProjectDocument;
        projectDoc?.EnsureCustomItemsAreRemovable();
        var viewModel = new CostBenefitViewModel();

        var accentBrush = (IBrush?)Resources["MmAccentBrush"];
        var surfaceBrush = (IBrush?)Resources["MmSurfaceBrush"];
        var surfaceAltBrush = (IBrush?)Resources["MmSurfaceAltBrush"];
        var borderBrush = (IBrush?)Resources["MmBorderBrush"];
        var textBrush = (IBrush?)Resources["MmTextBrush"];

        var mainPanel = new DockPanel { LastChildFill = true };

        var buttonPanel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 16)
        };

        var addItemBtn = new Button
        {
            Content = "新增子项",
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            MinWidth = 100,
            Height = 36,
            Background = accentBrush,
            Foreground = Brushes.White,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(16, 8),
            FontSize = 14,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            IsEnabled = projectDoc != null
        };

        var recalcBtn = new Button
        {
            Content = "重新计算",
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            MinWidth = 100,
            Height = 36,
            Background = surfaceAltBrush,
            Foreground = textBrush,
            CornerRadius = new CornerRadius(8),
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 8),
            FontSize = 14,
            IsEnabled = projectDoc != null
        };

        var tableControl = new CostBenefitTableControl();
        tableControl.SaveChangesCallback = async () =>
        {
            if (_viewModel != null)
                await _viewModel.SaveProjectAsync();
        };
        
        tableControl.DeleteItemCallback = async (section, itemName) => 
        {
            viewModel.RemoveCustomItem(section, itemName);
            tableControl.Refresh();
            if (_viewModel != null)
                await _viewModel.SaveProjectAsync();
        };
        tableControl.DataContext = viewModel;
        viewModel.LoadData(projectDoc);
        addItemBtn.IsEnabled = viewModel.CanAddItems;
        recalcBtn.IsEnabled = viewModel.CanAddItems;

        addItemBtn.Click += (_, __) => ShowAddItemDialog(
            viewModel,
            () => tableControl.Refresh(),
            async () =>
            {
                if (_viewModel != null)
                    await _viewModel.SaveProjectAsync();
            });
        recalcBtn.Click += async (_, __) => 
        {
            tableControl.Focus();
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { });
            await tableControl.CommitAllEditsAsync();
            if (_viewModel != null)
                await _viewModel.SaveProjectAsync();
            viewModel.RecalculateAll();
            tableControl.Refresh();
            if (_viewModel != null)
            {
                await _viewModel.SaveProjectAsync();
            }
        };

        buttonPanel.Children.Add(addItemBtn);
        buttonPanel.Children.Add(recalcBtn);

        DockPanel.SetDock(buttonPanel, Dock.Top);

        mainPanel.Children.Add(buttonPanel);
        mainPanel.Children.Add(tableControl);

        WorkspaceContent.Content = mainPanel;
    }

    private void ShowAddItemDialog(CostBenefitViewModel viewModel, Action? onSuccess = null, Func<Task>? persistAsync = null)
    {
        var accentBrush = (IBrush?)Resources["MmAccentBrush"];
        var surfaceBrush = (IBrush?)Resources["MmSurfaceBrush"];
        var surfaceAltBrush = (IBrush?)Resources["MmSurfaceAltBrush"];
        var borderBrush = (IBrush?)Resources["MmBorderBrush"];
        var textBrush = (IBrush?)Resources["MmTextBrush"];
        var subTextBrush = (IBrush?)Resources["MmSubTextBrush"];

        var previousWorkspaceContent = WorkspaceContent?.Content;
        Window? dialog = null;
        Action close;

        if (!OperatingSystem.IsBrowser())
        {
            dialog = new Window
            {
                Title = "新增子项",
                Width = 400,
                Height = 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = surfaceBrush,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12)
            };
            close = () => dialog.Close();
        }
        else
        {
            close = () =>
            {
                if (WorkspaceContent is not null)
                    WorkspaceContent.Content = previousWorkspaceContent;
            };
        }

        var mainPanel = new StackPanel { Spacing = 0 };

        var headerBorder = new Border
        {
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 16)
        };
        var headerText = new TextBlock
        {
            Text = "新增子项",
            FontSize = 16,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Bold,
            Foreground = textBrush
        };
        headerBorder.Child = headerText;

        var contentBorder = new Border { Padding = new Thickness(20, 20) };
        var contentPanel = new StackPanel { Spacing = 16 };

        var sectionLabel = new TextBlock
        {
            Text = "选择章节",
            FontSize = 14,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            Foreground = textBrush
        };
        var sectionCombo = new ComboBox
        {
            ItemsSource = new[] { "投资成本", "费用", "效益" },
            SelectedIndex = 0,
            MinWidth = 340,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Background = surfaceAltBrush,
            Foreground = textBrush,
            Padding = new Thickness(12, 8)
        };

        var nameLabel = new TextBlock
        {
            Text = "子项名称",
            FontSize = 14,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            Foreground = textBrush
        };
        var nameTextBox = new TextBox
        {
            MinWidth = 340,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Background = surfaceAltBrush,
            Foreground = textBrush,
            Padding = new Thickness(12, 8),
            PlaceholderText = "请输入子项名称"
        };

        var errorTextBlock = new TextBlock
        {
            Text = "",
            Foreground = Brushes.Red,
            FontSize = 12,
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };

        var buttonStack = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var cancelBtn = new Button
        {
            Content = "取消",
            MinWidth = 88,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = surfaceAltBrush,
            Foreground = textBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 8),
            FontSize = 14
        };

        var okBtn = new Button
        {
            Content = "确定",
            MinWidth = 88,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = accentBrush,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(16, 8),
            FontSize = 14,
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold
        };

        okBtn.Click += async (_, __) =>
        {
            var section = sectionCombo.SelectedItem?.ToString() ?? "";
            var name = nameTextBox.Text?.Trim() ?? "";
            
            errorTextBlock.IsVisible = false;
            
            if (string.IsNullOrEmpty(name))
            {
                errorTextBlock.Text = "请输入子项名称";
                errorTextBlock.IsVisible = true;
                return;
            }

            string errorMessage;
            if (viewModel.AddCustomItem(section, name, out errorMessage))
            {
                close();
                onSuccess?.Invoke();
                if (persistAsync != null)
                    await persistAsync();
            }
            else
            {
                errorTextBlock.Text = errorMessage;
                errorTextBlock.IsVisible = true;
            }
        };

        cancelBtn.Click += (_, __) => close();

        buttonStack.Children.Add(cancelBtn);
        buttonStack.Children.Add(okBtn);

        contentPanel.Children.Add(sectionLabel);
        contentPanel.Children.Add(sectionCombo);
        contentPanel.Children.Add(nameLabel);
        contentPanel.Children.Add(nameTextBox);
        contentPanel.Children.Add(errorTextBlock);
        contentPanel.Children.Add(buttonStack);

        contentBorder.Child = contentPanel;

        mainPanel.Children.Add(headerBorder);
        mainPanel.Children.Add(contentBorder);

        if (dialog is not null)
        {
            dialog.Content = mainPanel;

            var window = TopLevel.GetTopLevel(this) as Window;
            if (window != null)
            {
                dialog.ShowDialog(window);
            }
            else
            {
                dialog.Show();
            }
        }
        else
        {
            if (WorkspaceContent is not null)
            {
                WorkspaceContent.Content = new Border
                {
                    Background = surfaceBrush,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(0),
                    Child = mainPanel
                };
            }
        }
    }

    // 展示经济评价表格页面的方法：用切换卡片在"经济表"与"经济指标"两个表之间切换，各自独占整个内容区高度
    private void ShowEconomicTable()
    {
        var viewModel = new EconomicViewModel();
        viewModel.LoadData(_viewModel?.ProjectDocument);
        var indicatorViewModel = new EconomicIndicatorViewModel();
        indicatorViewModel.LoadData(_viewModel?.ProjectDocument);

        var economicTableControl = new TableControl { DataContext = viewModel };

        var indicatorTableControl = new TableControl
        {
            DataContext = indicatorViewModel
        };

        var indicatorSection = new Avalonia.Controls.StackPanel { Spacing = 0 };
        indicatorSection.Children.Add(indicatorTableControl);

        // 财务评价结论（含可行性判断）以全宽文本展示在指标表下方
        if (!string.IsNullOrWhiteSpace(indicatorViewModel.FinancialConclusionText))
        {
            var conclusionText = new TextBlock
            {
                Text = "评价结论：" + indicatorViewModel.FinancialConclusionText,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Margin = new Avalonia.Thickness(2, 10, 2, 0),
                Foreground = (IBrush?)Resources["MmTextBrush"]
            };
            indicatorSection.Children.Add(conclusionText);
        }

        // 切换卡片按钮样式：选中态白底蓝字加粗，未选中态透明底灰字（与敏感性矩阵的指标切换卡片一致）
        Avalonia.Controls.Button CreateTabButton(string content)
        {
            return new Avalonia.Controls.Button
            {
                Content = content,
                Padding = new Avalonia.Thickness(14, 7),
                FontSize = 13,
                Background = Avalonia.Media.Brushes.Transparent,
                BorderThickness = new Avalonia.Thickness(0),
                CornerRadius = new Avalonia.CornerRadius(8),
                Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#6B7280")),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
            };
        }

        void ApplyTabStyle(Avalonia.Controls.Button button, bool isActive)
        {
            button.Background = isActive ? Avalonia.Media.Brushes.White : Avalonia.Media.Brushes.Transparent;
            button.Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(isActive ? "#2563EB" : "#6B7280"));
            button.FontWeight = isActive ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal;
        }

        var economicTab = CreateTabButton("经济表");
        var indicatorTab = CreateTabButton("经济指标");

        // 两个表叠放在同一单元格内，通过可见性切换，同一时间只显示一个
        void SelectTable(bool showEconomic)
        {
            economicTableControl.IsVisible = showEconomic;
            indicatorSection.IsVisible = !showEconomic;
            ApplyTabStyle(economicTab, showEconomic);
            ApplyTabStyle(indicatorTab, !showEconomic);
        }

        economicTab.Click += (_, _) => SelectTable(true);
        indicatorTab.Click += (_, _) => SelectTable(false);

        var tabsPanel = new Avalonia.Controls.StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 2
        };
        tabsPanel.Children.Add(economicTab);
        tabsPanel.Children.Add(indicatorTab);

        var tabsBorder = new Avalonia.Controls.Border
        {
            Background = (IBrush?)Resources["MmSurfaceAltBrush"],
            BorderBrush = (IBrush?)Resources["MmBorderBrush"],
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(10),
            Padding = new Avalonia.Thickness(3),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            Margin = new Avalonia.Thickness(0, 0, 0, 10)
        };
        tabsBorder.Child = tabsPanel;

        var contentGrid = new Avalonia.Controls.Grid();
        contentGrid.Children.Add(economicTableControl);
        contentGrid.Children.Add(indicatorSection);

        var pageGrid = new Avalonia.Controls.Grid
        {
            RowDefinitions = new Avalonia.Controls.RowDefinitions("Auto,*")
        };
        Avalonia.Controls.Grid.SetRow(tabsBorder, 0);
        Avalonia.Controls.Grid.SetRow(contentGrid, 1);
        pageGrid.Children.Add(tabsBorder);
        pageGrid.Children.Add(contentGrid);

        // 默认显示经济表
        SelectTable(true);

        WorkspaceContent.Content = pageGrid;
    }

    // 展示敏感性分析表格页面的方法：效益×费用热力矩阵（指标切换） + 折现率敏感性分区（折线图 + 表格）
    private void ShowSensitivityTable()
    {
        var project = _viewModel?.ProjectDocument;

        // 效益×费用矩阵单元格取数委托：键格式与 RecalculateSensitivity 一致（"-20%"/"0%"/"20%" 等）
        System.Text.Json.Nodes.JsonObject? CellAccessor(string benefitKey, string costKey)
        {
            var matrix = project?.TryGetComputedObject("敏感性分析");
            return matrix?[benefitKey + "(效益)"]?[costKey + "(费用)"] as System.Text.Json.Nodes.JsonObject;
        }

        var matrixView = new SensitivityMatrixView(CellAccessor);

        var discountViewModel = new DiscountRateSensitivityViewModel();
        discountViewModel.LoadData(project);

        var chart = new SensitivityChartView();
        chart.SetData(discountViewModel.SensitivityResults);

        // 折现率表：TableControl 自带标题（"折现率敏感性分析"），此处不再重复加标题
        // 该表共 6 列，收窄列宽避免在右侧列内被横向截断
        var discountTable = new TableControl { FirstColumnWidth = 128, DataColumnWidth = 102 };
        discountTable.DataContext = discountViewModel;

        // 下区：折线图（左 40%）+ 折现率表（右 60%），保证表格 6 列尽量完整显示
        var lowerGrid = new Avalonia.Controls.Grid { ColumnSpacing = 16, RowSpacing = 12 };
        lowerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40, GridUnitType.Star) });
        lowerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60, GridUnitType.Star) });
        Avalonia.Controls.Grid.SetColumn(chart, 0);
        Avalonia.Controls.Grid.SetColumn(discountTable, 1);
        lowerGrid.Children.Add(chart);
        lowerGrid.Children.Add(discountTable);

        var page = new StackPanel { Spacing = 16 };
        page.Children.Add(matrixView);
        page.Children.Add(lowerGrid);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Padding = new Thickness(4),
            Content = page
        };

        WorkspaceContent.Content = scroll;
    }

    // 展示文档Chat页面的方法
    private void ShowDocumentView()
    {
        if (WorkspaceContent is null)
            return;

        // 版本功能门禁：社区版不开放文档生成
        if (!EditionFeatureService.IsDocumentGenerationEnabled)
        {
            if (WorkspaceTitle is not null) WorkspaceTitle.Text = "文档";
            if (WorkspaceSubtitle is not null) WorkspaceSubtitle.Text = "评价文档生成";
            WorkspaceContent.Content = BuildFeatureDisabledContent("文档生成");
            return;
        }

        if (_documentView == null)
        {
            _documentView = new DocumentView();
        }

        var sendToLlm = _viewModel?.GetSendToDocumentChatDelegate();
        if (sendToLlm != null)
        {
            _documentView.ChatCompletionRequested = prompt => sendToLlm(prompt, null);
            _documentView.StreamChatCompletionRequested = async (prompt, onDelta) =>
            {
                await sendToLlm(prompt, onDelta).ConfigureAwait(true);
            };
        }

        _documentView.SetProject(_viewModel?.ProjectDocument);
        if (_documentView.DataContext is DocumentViewModel documentVm)
        {
            documentVm.SaveProjectRequested = _viewModel == null
                ? null
                : () => _viewModel.SaveProjectAsync(_documentView);
        }
        
        WorkspaceContent.Content = _documentView;
    }

    // 展示聊天功能页面的方法，切换工作区内容到聊天界面
    private void ShowChat()
    {
        ShowChat(autoStartWorkflow: false);
    }

    // 展示聊天功能页面的方法，支持可选的工作流自动触发
    private void ShowChat(bool autoStartWorkflow)
    {
        // 验证工作区相关控件和项目文档都存在
        if (WorkspaceContent is null || WorkspaceTitle is null || WorkspaceSubtitle is null)
            return;

        // 版本功能门禁：当前版本未开放 Chat 功能时，提示并阻止切换（社区版）
        if (!EditionFeatureService.IsChatEnabled)
        {
            WorkspaceTitle.Text = "Chat";
            WorkspaceSubtitle.Text = "对话与助手";
            WorkspaceContent.Content = BuildFeatureDisabledContent("Chat");
            return;
        }

        // 设置聊天页面的标题
        WorkspaceTitle.Text = "Chat";
        // 设置聊天页面的副标题说明功能
        WorkspaceSubtitle.Text = "对话与助手";

        // 获取或创建MathChatView实例，每次都重新初始化确保数据最新
        if (_mathChatView == null)
        {
            _mathChatView = new MathChatView();
        }
        
        // 重新初始化MathChatView（确保项目文档已就绪）
        InitializeMathChatView(_mathChatView);
        
        // 工作区内容切换为MathChatView聊天控件，显示聊天界面
        WorkspaceContent.Content = _mathChatView;

        // 如果需要自动触发工作流
        if (autoStartWorkflow)
        {
            _mathChatView.StartWorkflow();
        }
    }

    // 按当前版本设置 Chat 导航项及其分隔线的显隐（版本功能门禁）
    private void UpdateChatNavVisibility()
    {
        var enabled = EditionFeatureService.IsChatEnabled;
        if (this.Find<Avalonia.Controls.ListBoxItem>("NavChatItem") is { } chatItem)
            chatItem.IsVisible = enabled;
        if (this.Find<Avalonia.Controls.ListBoxItem>("NavChatDivider") is { } divider)
            divider.IsVisible = enabled;
    }

    // 按当前版本设置文档生成导航项、分隔线、"文档导出"菜单项与"大模型配置"菜单项的显隐（社区版隐藏入口）
    private void UpdateFeatureNavVisibility()
    {
        var docEnabled = EditionFeatureService.IsDocumentGenerationEnabled;
        if (this.Find<Avalonia.Controls.ListBoxItem>("NavDocumentationItem") is { } docItem)
            docItem.IsVisible = docEnabled;
        if (this.Find<Avalonia.Controls.ListBoxItem>("NavDocumentationDivider") is { } docDivider)
            docDivider.IsVisible = docEnabled;
        if (this.Find<Avalonia.Controls.MenuItem>("WordExport") is { } wordExportItem)
            wordExportItem.IsVisible = docEnabled;

        var modelConfigEnabled = EditionFeatureService.IsModelConfigEnabled;
        if (this.Find<Avalonia.Controls.MenuItem>("LlmConfig") is { } llmConfigItem)
            llmConfigItem.IsVisible = modelConfigEnabled;
    }

    // 按当前版本设置 tokens 详情入口的显隐：社区版隐藏，其他版本显示
    private void UpdateTokensVisibility()
    {
        var visible = EditionFeatureService.Current != ProductEdition.Community;
        if (this.Find<Button>("TokensStatusButton") is { } button)
            button.IsVisible = visible;
        // 社区版下若 tokens 弹窗处于打开状态，一并关闭
        if (!visible && _viewModel != null)
            _viewModel.IsTokensPopupOpen = false;
    }

    // 账户菜单弹出时刷新菜单项状态（登录/退出登录可用性与文案）
    private void AccountMenu_OnSubmenuOpened(object? sender, RoutedEventArgs e)
    {
        UpdateAccountMenuState();
    }

    // 更新账户菜单状态：
    // 1) 已登录：登录项禁用并显示"已登录：用户名"，退出登录项可用
    // 2) 未登录：登录项可用并显示"登录"，退出登录项禁用
    private void UpdateAccountMenuState()
    {
        var isSignedIn = !string.IsNullOrWhiteSpace(UserSession.Token);

        if (this.Find<MenuItem>("SignInMenuItem") is { } signInItem)
        {
            signInItem.IsEnabled = !isSignedIn;
            signInItem.Header = isSignedIn
                ? $"已登录：{UserSession.DisplayName ?? UserSession.Username}"
                : "登录";
        }

        if (this.Find<MenuItem>("SignOutMenuItem") is { } signOutItem)
            signOutItem.IsEnabled = isSignedIn;
    }

    // 构建"功能未开放"提示内容（版本功能门禁拦截时使用）
    private Control BuildFeatureDisabledContent(string featureName)
    {
        var panel = new StackPanel
        {
            Spacing = 12,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        panel.Children.Add(new TextBlock
        {
            Text = $"当前版本暂不支持{featureName}功能",
            FontSize = 18,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = "请升级到支持该功能的版本后使用。",
            FontSize = 13,
            Opacity = 0.7,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
        });
        return panel;
    }

    // 初始化MathChatView控件
    private void InitializeMathChatView(MathChatView chatView)
    {
        System.Diagnostics.Debug.WriteLine("[MathView] InitializeMathChatView 开始执行");
        
        if (_viewModel?.ProjectDocument == null)
        {
            System.Diagnostics.Debug.WriteLine("[MathView] _viewModel 或 ProjectDocument 为空");
            return;
        }

        var projectDoc = _viewModel.ProjectDocument;
        
        // 获取项目目录：优先从已保存的文件路径获取，否则使用临时目录
        var projectDir = string.Empty;
        if (_viewModel.CurrentProjectFile is Avalonia.Platform.Storage.IStorageFile storageFile)
        {
            var localPath = EconomicEvaluation.Client.Helpers.StoragePathHelper.TryGetLocalPath(storageFile);
            projectDir = string.IsNullOrWhiteSpace(localPath) ? "" : (System.IO.Path.GetDirectoryName(localPath) ?? "");
        }
        else
        {
            var sourcePath = (projectDoc.SourceFileName ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(sourcePath)
                && !sourcePath.StartsWith("server://", StringComparison.OrdinalIgnoreCase)
                && !sourcePath.StartsWith("browser://", StringComparison.OrdinalIgnoreCase))
            {
                projectDir = System.IO.Path.GetDirectoryName(sourcePath) ?? "";
            }
            if (string.IsNullOrWhiteSpace(projectDir))
                projectDir = System.IO.Path.GetTempPath();
        }

        var workflowJson = GetWorkflowJson(projectDoc);

        // 从ViewModel获取LLM服务委托（MVVM模式）：自动填充 + 聊天流式
        var sendToLLM = _viewModel.GetSendToLLMDelegate();
        var sendChatStream = _viewModel.GetChatStreamDelegate();

        chatView.Initialize(
            projectDoc,
            projectDir,
            workflowJson,
            _viewModel?.CurrentProjectFile as Avalonia.Platform.Storage.IStorageFile,
            sendToLLM,
            sendChatStream);
    }

    // 获取工作流JSON配置
    private string GetWorkflowJson(ProjectDocument projectDoc)
    {
        var workflowNode = projectDoc.Root["项目信息"]?["chat提示工作流"];
        if (workflowNode != null && !string.IsNullOrWhiteSpace(workflowNode.ToString()))
        {
            return workflowNode.ToString();
        }
        return "{\"模板名称\":\"项目参数填写\",\"模板描述\":\"请按照步骤填写项目参数\"}";
    }

    // 通用的模块内容展示方法，接收标题和描述，显示一个简单的模块占位页面
    private void ShowModuleContent(string title, string description)
    {
        // 验证工作区内容控件存在，避免空引用
        if (WorkspaceContent is null)
            return;

        // 从当前控件的资源字典中获取次级背景画刷
        var surfaceAlt = (IBrush?)Resources["MmSurfaceAltBrush"];
        // 从资源字典中获取边框画刷
        var borderBrush = (IBrush?)Resources["MmBorderBrush"];
        // 从资源字典中获取次级文本画刷，用于次要文字的灰色文字
        var subText = (IBrush?)Resources["MmSubTextBrush"];
        // 从资源字典中获取主题强调色画刷
        var accent = (IBrush?)Resources["MmAccentBrush"];

        // 给工作区设置一个带边框的容器，作为模块的占位内容
        WorkspaceContent.Content = new Border
        {
            // 背景色使用资源中的次级背景色
            Background = surfaceAlt,
            // 边框色使用资源中的边框色
            BorderBrush = borderBrush,
            // 边框宽度为1像素
            BorderThickness = new Thickness(1),
            // 容器圆角为16，实现圆角矩形
            CornerRadius = new CornerRadius(16),
            // 内边距为18，内容和边框之间的距离
            Padding = new Thickness(18),
            // 容器内部使用网格布局
            Child = new Grid
            {
                // 网格分为两列，宽度分别为自适应剩余空间和自动适应内容
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                // 列之间的间距为12
                ColumnSpacing = 12,
                // 网格内的子元素集合
                Children =
                {
                    // 内部使用垂直堆叠面板排列标题和描述
                    new StackPanel
                    {
                        // 元素之间的间距为6
                        Spacing = 6,
                        // 堆叠面板内的子元素
                        Children =
                        {
                            // 模块标题文本块，字体大小22，加粗
                            new TextBlock { Text = title, FontSize = 22, FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Black },
                            // 模块描述文本块，使用次级文本颜色，自动换行
                            new TextBlock { Text = description, Foreground = subText, TextWrapping = TextWrapping.Wrap }
                        }
                    }
                }
            }
        };
    }

    // 导航列表选中项变化事件处理方法，切换工作区内容
    private void NavList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 调用导航选中项变化时，调用通用切换方法，传入当前选中的项
        ActivateFromNavSelectedItem(NavList?.SelectedItem);
    }

    // 导航栏展开收起开关的状态变化事件处理方法，切换导航栏宽度
    private void NavToggle_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        // 判断事件源是切换按钮的话
        if (sender is ToggleButton toggle)
        {
            // 调用应用导航宽度的方法，传入切换按钮的选中状态，展开或收起导航栏
            ApplyNavWidth(toggle.IsChecked ?? false);
        }
    }

    // 应用导航栏宽度的方法，根据展开状态设置不同的宽度
    private void ApplyNavWidth(bool expanded)
    {
        // 验证导航面板控件存在，避免空引用
        if (NavPane is null)
            return;

        // 展开时导航栏宽度280像素，收起时宽度72像素，仅显示图标
        NavPane.Width = expanded ? 280 : 72;
    }

    // 显示大模型配置对话框的方法
    private void ShowLlmConfigDialog()
    {
        // 版本功能门禁：社区版不开放模型配置（工作区显示升级提示）
        if (!EditionFeatureService.IsModelConfigEnabled)
        {
            if (WorkspaceContent is not null)
            {
                if (WorkspaceTitle is not null) WorkspaceTitle.Text = "大模型配置";
                if (WorkspaceSubtitle is not null) WorkspaceSubtitle.Text = "配置您的大模型服务，包括服务器配置和自定义配置";
                WorkspaceContent.Content = BuildFeatureDisabledContent("模型配置");
            }
            return;
        }

        if (OperatingSystem.IsBrowser())
        {
            if (WorkspaceContent is null || WorkspaceTitle is null || WorkspaceSubtitle is null)
                return;

            WorkspaceTitle.Text = "大模型配置";
            WorkspaceSubtitle.Text = "配置您的大模型服务，包括服务器配置和自定义配置";
            WorkspaceContent.Content = new ChatModelsInfoView { DataContext = new ChatModelsInfoModel() };
            return;
        }

        var surfaceBrush = (IBrush?)Resources["MmSurfaceBrush"];
        var borderBrush = (IBrush?)Resources["MmBorderBrush"];

        var dialog = new Window
        {
            Title = "大模型配置",
            Width = 720,
            Height = 780,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = surfaceBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            CanMinimize = false,
            CanMaximize = false,
            CanResize = false
        };

        var viewModel = new ChatModelsInfoModel();
        var view = new ChatModelsInfoView
        {
            DataContext = viewModel
        };

        dialog.Content = view;

        var window = TopLevel.GetTopLevel(this) as Window;
        if (window != null)
        {
            dialog.ShowDialog(window);
        }
        else
        {
            dialog.Show();
        }
    }

    /// <summary>
    /// 在程序内打开登录界面：桌面端以弹窗形式承载登录页，登录成功后关闭弹窗并刷新会话与版本功能显隐；
    /// 浏览器端将工作区切换为登录页，登录成功后恢复默认工作区。
    /// </summary>
    private void ShowLoginDialog()
    {
        if (OperatingSystem.IsBrowser())
        {
            if (WorkspaceContent is null || WorkspaceTitle is null || WorkspaceSubtitle is null)
                return;

            var loginVm = new MainViewModel();
            var browserLoginView = new MainView { DataContext = loginVm };
            loginVm.SignedIn += (_, _) =>
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    // 登录成功后恢复默认工作区内容
                    if (WorkspaceTitle != null)
                        WorkspaceTitle.Text = "工作台";
                    if (WorkspaceSubtitle != null)
                        WorkspaceSubtitle.Text = "项目总览 · 数据录入 · 报表导出";
                    if (WorkspaceContent != null)
                        WorkspaceContent.Content = _defaultWorkspaceContent;
                });
            };

            WorkspaceTitle.Text = "登录";
            WorkspaceSubtitle.Text = "登录账号以使用对应版本功能";
            WorkspaceContent.Content = browserLoginView;
            return;
        }

        var surfaceBrush = (IBrush?)Resources["MmSurfaceBrush"];
        var borderBrush = (IBrush?)Resources["MmBorderBrush"];

        var dialog = new Window
        {
            Title = "登录",
            Width = 800,
            Height = 500,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = surfaceBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            CanMinimize = false,
            CanMaximize = false,
            CanResize = false
        };

        var vm = new MainViewModel();
        var loginView = new MainView { DataContext = vm };
        dialog.Content = loginView;

        vm.SignedIn += (_, _) =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                // 登录成功后关闭登录弹窗，刷新账户菜单状态与 tokens 显隐，并刷新 Tokens 信息
                dialog.Close();
                UpdateAccountMenuState();
                UpdateTokensVisibility();
                if (_viewModel != null)
                    await _viewModel.RefreshTokensInfoAsync();
            });
        };

        var window = TopLevel.GetTopLevel(this) as Window;
        if (window != null)
        {
            dialog.ShowDialog(window);
        }
        else
        {
            dialog.Show();
        }
    }
}
