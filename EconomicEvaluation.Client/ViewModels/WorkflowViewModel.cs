using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Services;

namespace EconomicEvaluation.Client.ViewModels;

public partial class WorkflowViewModel : ViewModelBase
{
    // 项目文档实例，存储项目的所有基础数据和配置
    private readonly ProjectDocument _projectDocument;
    // 工作流数据填充服务，负责处理步骤数据的读取和存储
    private readonly WorkflowFillService _workflowFillService;
    // 参数验证服务，负责加载和执行参数校验规则
    private readonly ParameterValidationService _validationService;
    // 工作流管理器，核心工作流逻辑处理，管理工作流步骤的流转和状态
    private readonly ChatWorkflowManager _workflowManager;
    // 错误回调委托，发生错误时调用，传递错误信息
    private Action<string>? _onError;
    // 工作流完成回调委托，整个工作流完成时触发
    private Action? _onWorkflowCompleted;
    // 消息回调委托，传递消息标题和内容，用于外部接收工作流消息
    private Action<string, string>? _onMessage;
    // 步骤保存回调委托，当前步骤数据保存完成时触发
    private Action? _onStepSaved;
    // 项目信息缓存字典，缓存项目基础信息字段的取值，避免重复查询
    private readonly Dictionary<string, string> _projectInfoCache = new();
    // 缓存的叶子节点值字典，存储项目文档中所有叶子节点的取值列表，按key分组
    private Dictionary<string, List<string?>>? _cachedLeafValues;

    // 数据填充完成事件，当步骤数据填充完成后触发
    public event Action? OnDataFilled;

    // 对外暴露的项目文档只读属性，返回内部持有的项目文档实例
    public ProjectDocument ProjectDocument => _projectDocument;

    // ObservableProperty特性会自动生成属性通知，当前步骤的索引，从0开始计数
    [ObservableProperty]
    private int _currentStepIndex;

    // 当前步骤的显示标题，用于UI上展示步骤名称
    [ObservableProperty]
    private string _currentStepTitle = "";

    // 当前步骤的提示文本，用于引导用户填写当前步骤的字段
    [ObservableProperty]
    private string _currentStepPrompt = "";

    // 工作流是否处于激活状态，标记工作流是否可用
    [ObservableProperty]
    private bool _isWorkflowActive;

    // 是否可以返回上一步，控制UI上的返回按钮是否可用
    [ObservableProperty]
    private bool _canGoBack;

    // 是否可以进入下一步，控制UI上的下一步按钮是否可用
    [ObservableProperty]
    private bool _canGoNext;

    // 是否可以完成整个工作流，只有在最后一步时该属性为true，控制完成按钮可用状态
    [ObservableProperty]
    private bool _canFinish;

    // 工作流状态文本，用于UI上展示当前工作流的整体完成进度
    [ObservableProperty]
    private string _workflowStatusText = "";

    // 是否处于加载状态，标记是否正在加载数据，用于控制加载动画显示
    [ObservableProperty]
    private bool _isLoading;

    // 是否处于保存状态，标记是否正在保存数据，用于控制保存中状态的UI显示
    [ObservableProperty]
    private bool _isSaving;

    // 是否存在未保存的修改，标记当前步骤有数据修改但未保存，用于提示用户保存
    [ObservableProperty]
    private bool _hasUnsavedChanges;

    // 校验错误信息，存储当前步骤所有字段的校验错误汇总，用于UI展示错误
    [ObservableProperty]
    private string _validationErrorMessage = "";

    // 系统消息内容，展示全局的系统提示信息，如操作成功、失败提示
    [ObservableProperty]
    private string _systemMessage = "";

    // 系统消息类型，标记系统消息的级别（信息、警告、错误等），用于匹配不同的UI样式
    [ObservableProperty]
    private SystemMessageType _systemMessageType = SystemMessageType.Info;

    // 是否显示系统消息，控制UI上系统消息提示框的显示隐藏
    [ObservableProperty]
    private bool _showSystemMessage;

    // 所有步骤的状态集合，存储每个步骤的完成状态、是否是当前步骤等信息，用于步骤导航UI
    [ObservableProperty]
    private ObservableCollection<StepStatusItem> _stepStatuses = new();

    // 当前步骤是否启用可选提示，标记当前步骤是否允许用户填写额外的可选备注
    [ObservableProperty]
    private bool _currentStepOptionalPromptEnabled;

    // 当前步骤的可选提示内容，存储用户填写的可选备注信息
    [ObservableProperty]
    private string _currentStepOptionalPrompt = "";

    // 当前步骤的字段集合，存储当前步骤所有需要填写的字段视图模型，用于UI绑定展示表单
    public ObservableCollection<WorkflowFieldViewModel> CurrentStepFields { get; } = new();

    // 工作流的总步骤数，从工作流管理器获取总步骤数量
    public int TotalSteps => _workflowManager.GetTotalSteps();

    // 工作流的标题，从工作流配置中获取模板名称作为工作流标题
    public string WorkflowTitle => _workflowManager.Config.TemplateName;

    // 工作流的描述，从工作流配置中获取模板描述作为工作流的说明文本
    public string WorkflowDescription => _workflowManager.Config.TemplateDescription;

    // 是否是第一个步骤，判断当前步骤索引是否为0，用于辅助UI状态判断
    public bool IsFirstStep => CurrentStepIndex == 0;

    // 是否是最后一个步骤，判断当前步骤索引是否等于总步骤数减一，辅助UI状态判断
    public bool IsLastStep => CurrentStepIndex == TotalSteps - 1;

    // 工作流的完成进度百分比，计算已完成步骤占总步骤的比例，用于进度条绑定
    public double WorkflowProgress => TotalSteps > 0 ? (double)CompleteStepsCount / TotalSteps * 100 : 0;

    // 已填写的步骤数量，统计所有标记为已填写的步骤总数
    public int FilledStepsCount => StepStatuses.Count(s => s.IsFilled);

    // 已完成的步骤数量，统计所有标记为完全完成的步骤总数
    public int CompleteStepsCount => StepStatuses.Count(s => s.IsComplete);

    // 工作流视图模型的构造函数，注入所有依赖服务和回调，初始化工作流核心实例
    public WorkflowViewModel(
        ProjectDocument projectDocument,
        WorkflowFillService workflowFillService,
        ParameterValidationService validationService,
        string workflowJson,
        Action<string>? onError = null,
        Action? onWorkflowCompleted = null,
        Action<string, string>? onMessage = null,
        Action? onStepSaved = null)
    {
        // 初始化项目文档实例
        _projectDocument = projectDocument;
        // 初始化工作流数据填充服务
        _workflowFillService = workflowFillService;
        // 初始化参数验证服务
        _validationService = validationService;
        // 使用传入的工作流配置JSON实例化工作流管理器
        _workflowManager = new ChatWorkflowManager(workflowJson);
        // 订阅工作流管理器的错误事件，转发到外部注入的错误回调
        _workflowManager.OnError += msg => _onError?.Invoke(msg);
        // 订阅工作流管理器的初始化完成事件，绑定初始化后的处理方法
        _workflowManager.OnInitialized += OnWorkflowInitializedAsync;
        // 保存外部注入的回调委托
        _onError = onError;
        _onWorkflowCompleted = onWorkflowCompleted;
        _onMessage = onMessage;
        _onStepSaved = onStepSaved;

        // 初始状态下工作流未激活，等待加载完成
        IsWorkflowActive = false;
        // 设置初始加载状态的提示文本
        WorkflowStatusText = "正在加载工作流配置...";
    }

    // 工作流初始化完成后触发的异步处理方法，负责初始化工作流所需的核心数据和UI状态
    private async void OnWorkflowInitializedAsync()
    {
        // 将数据预处理操作放入后台线程执行，避免阻塞UI主线程
        await Task.Run(() =>
        {
            // 遍历项目文档根节点，收集所有叶子节点的值并按key分组缓存，供后续字段填充使用
            _cachedLeafValues = CollectAllLeafValuesByKey(_projectDocument.Root);
            // 加载并初始化参数验证规则，为后续步骤的字段校验做准备
            LoadValidationRules();
        });

        // 切回UI主线程执行所有UI相关的初始化操作，确保线程安全
        Dispatcher.UIThread.Post(() =>
        {
            // 初始化所有步骤的状态集合，设置每个步骤的初始完成状态、显示标题等基础信息
            InitializeStepStatuses();

            // 获取工作流配置的总步骤数量
            var total = TotalSteps;
            // 判断是否存在有效步骤
            if (total > 0)
            {
                // 将当前步骤索引初始化为第一步（从0开始计数）
                CurrentStepIndex = 0;
                // 标记工作流为激活状态，允许用户进行交互操作
                IsWorkflowActive = true;
                // 更新当前步骤的所有UI状态，加载第一步的字段、标题、提示等信息
                UpdateCurrentStep();
            }
            else
            {
                // 工作流配置为空时，禁用工作流交互
                IsWorkflowActive = false;
                // 设置状态文本提示用户工作流配置存在问题
                WorkflowStatusText = "工作流配置为空";
            }
        });
    }

    /// <summary>
    /// 初始化所有步骤的状态集合，创建步骤导航UI所需的基础状态数据
    /// </summary>
    private void InitializeStepStatuses()
    {
        // 清空原有的步骤状态集合，准备重新创建
        StepStatuses.Clear();
        // 获取工作流的总步骤数量
        var total = TotalSteps;
        // 遍历所有步骤，逐个创建状态项
        for (int i = 0; i < total; i++)
        {
            // 根据索引从工作流管理器中获取对应的步骤对象
            var step = _workflowManager.TryGetStepByIndex(i);
            // 优先使用步骤配置的参数名称作为标题，不存在则生成默认的步骤序号标题
            var title = step?.ParameterName ?? $"步骤 {i + 1}";
            // 检查该步骤是否已经保存过数据（是否已填写）
            var hasData = _workflowFillService.HasStepData(i);
            // 检查该步骤的所有必填字段是否都已完成填写，是否达到完成状态
            var isComplete = HasStepAllFieldsFilled(i);

            // 将当前步骤的状态项添加到步骤状态集合中
            StepStatuses.Add(new StepStatusItem
            {
                // 步骤的索引序号，从0开始计数
                Index = i,
                // 步骤的显示标题
                Title = title,
                // 标记该步骤是否已有填写数据
                IsFilled = hasData,
                // 标记该步骤是否已完全完成（所有必填字段都填写完毕）
                IsComplete = isComplete,
                // 标记该步骤是否是当前正在展示的步骤
                IsCurrent = i == CurrentStepIndex,
                // 根据步骤的填写完成状态，设置步骤的状态类型（待处理、已填写、已完成）
                StatusType = hasData ? (isComplete ? StepStatusType.Complete : StepStatusType.Filled) : StepStatusType.Pending,
                // 根据步骤状态设置对应的显示颜色：已完成用绿色，已填写未完成用橙色，未填写用红色
                StatusColor = hasData ? (isComplete ? Brushes.Green : Brushes.Orange) : Brushes.Red
            });
        }
    }

    /// <summary>
    /// 加载项目中的参数校验规则，为后续的字段数据校验做准备
    /// </summary>
    private void LoadValidationRules()
    {
        try
        {
            // 调用参数验证服务的方法，从项目文档中加载所有校验规则
            _validationService.LoadRulesFromProject(_projectDocument);
        }
        catch (Exception ex)
        {
            // 捕获加载过程中的异常，切回UI线程显示错误消息
            Dispatcher.UIThread.Post(() => ShowMessage("加载校验规则失败", ex.Message, SystemMessageType.Error));
        }
    }

    /// <summary>
    /// 更新当前步骤的所有UI状态和数据，在切换步骤时调用，刷新页面展示内容
    /// </summary>
    private void UpdateCurrentStep()
    {
        // 获取工作流的总步骤数量
        var total = TotalSteps;
        // 处理工作流无任何步骤的异常情况
        if (total == 0)
        {
            // 将工作流设置为未激活状态，禁止用户交互
            IsWorkflowActive = false;
            // 更新工作流状态文本，提示用户工作流配置为空
            WorkflowStatusText = "工作流配置为空";
            // 弹出系统消息警告用户工作流配置存在问题
            ShowMessage("工作流配置", "当前工作流没有定义任何步骤", SystemMessageType.Warning);
            // 刷新所有绑定的UI属性，确保界面状态同步
            RefreshUI();
            return;
        }

        // 对当前步骤索引做边界检查，确保索引不会小于0，防止出现越界错误
        if (CurrentStepIndex < 0)
            CurrentStepIndex = 0;
        // 再次检查索引，确保不会超过总步骤数的最大值，避免越界
        if (CurrentStepIndex >= total)
            CurrentStepIndex = total - 1;

        // 从工作流管理器获取当前步骤的标题，更新页面显示的步骤标题
        CurrentStepTitle = _workflowManager.GetStepTitle(CurrentStepIndex);
        // 从工作流管理器获取当前步骤的提示文本，更新页面的引导提示
        CurrentStepPrompt = _workflowManager.GetStepPrompt(CurrentStepIndex);

        // 获取当前步骤的详细配置对象
        var currentStep = _workflowManager.TryGetStepByIndex(CurrentStepIndex);
        // 根据步骤配置设置是否启用可选备注功能，配置不存在时默认禁用
        CurrentStepOptionalPromptEnabled = currentStep?.OptionalPromptEnabled ?? false;
        // 清空可选备注的输入内容，准备加载新步骤的数据
        CurrentStepOptionalPrompt = "";

        // 设置返回上一步按钮的可用状态：只有当前步骤不是第一步时才可返回
        CanGoBack = CurrentStepIndex > 0;
        // 设置进入下一步按钮的可用状态：只有当前步骤不是最后一步时才可前进
        CanGoNext = CurrentStepIndex < total - 1;
        // 设置完成工作流按钮的可用状态：只有当前步骤是最后一步时才可完成整个流程
        CanFinish = CurrentStepIndex == total - 1;

        // 更新所有步骤的状态信息，同步当前步骤的变化
        UpdateStepStatuses();
        // 加载当前步骤需要展示的所有表单字段，绑定到页面的字段集合
        LoadCurrentStepFields();
        // 更新工作流的状态文本，刷新完成进度的展示
        UpdateWorkflowStatusText();
        // 清空上一步骤残留的所有校验错误信息
        ClearValidationErrors();
        // 刷新所有绑定的UI属性，确保界面状态与数据完全同步
        RefreshUI();
    }

    /// <summary>
    /// 更新所有步骤的状态，同步步骤的完成度、是否为当前步骤等UI展示状态
    /// </summary>
    private void UpdateStepStatuses()
    {
        // 遍历所有步骤状态项，逐个更新状态
        for (int i = 0; i < StepStatuses.Count; i++)
        {
            // 从数据填充服务查询当前步骤是否已保存过数据
            var hasData = _workflowFillService.HasStepData(i);
            // 调用内部方法判断当前步骤的所有必填字段是否都已填写完成
            var isComplete = HasStepAllFieldsFilled(i);
            // 获取当前索引对应的步骤状态项实例
            var item = StepStatuses[i];
            // 更新步骤是否已填写数据的标记
            item.IsFilled = hasData;
            // 更新步骤是否已完全完成的标记
            item.IsComplete = isComplete;
            // 根据步骤状态设置对应的状态枚举：已完成/已填写未完成/待处理
            item.StatusType = hasData ? (isComplete ? StepStatusType.Complete : StepStatusType.Filled) : StepStatusType.Pending;
            // 根据步骤状态设置对应的显示颜色：已完成为绿色，已填写未完成为橙色，未填写为红色
            item.StatusColor = hasData ? (isComplete ? Brushes.Green : Brushes.Orange) : Brushes.Red;
            // 标记当前步骤是否是UI上展示的活跃步骤
            item.IsCurrent = i == CurrentStepIndex;
        }
        // 通知UI绑定系统StepStatuses集合已更新，刷新步骤导航栏的显示
        OnPropertyChanged(nameof(StepStatuses));
    }

    /// <summary>
    /// 刷新所有绑定到UI的公共属性，触发界面重新渲染以同步最新状态
    /// </summary>
    public void RefreshUI()
    {
        // 通知总步骤数属性变更，刷新依赖该属性的UI元素
        OnPropertyChanged(nameof(TotalSteps));
        // 通知工作流完成进度属性变更，刷新进度条等进度展示元素
        OnPropertyChanged(nameof(WorkflowProgress));
        // 通知工作流状态文本属性变更，刷新进度描述文本
        OnPropertyChanged(nameof(WorkflowStatusText));
        // 通知当前步骤标题属性变更，刷新页面顶部的步骤名称显示
        OnPropertyChanged(nameof(CurrentStepTitle));
        // 通知当前步骤提示文本属性变更，刷新用户引导提示内容
        OnPropertyChanged(nameof(CurrentStepPrompt));
        // 通知返回上一步按钮可用性属性变更，刷新后退按钮的启用状态
        OnPropertyChanged(nameof(CanGoBack));
        // 通知进入下一步按钮可用性属性变更，刷新前进按钮的启用状态
        OnPropertyChanged(nameof(CanGoNext));
        // 通知完成工作流按钮可用性属性变更，刷新完成按钮的启用状态
        OnPropertyChanged(nameof(CanFinish));
        // 通知步骤状态集合属性变更，刷新步骤导航栏的所有状态展示
        OnPropertyChanged(nameof(StepStatuses));
    }

    /// <summary>
    /// 更新工作流状态文本，展示当前的步骤完成进度
    /// </summary>
    private void UpdateWorkflowStatusText()
    {
        // 获取已填写步骤的数量
        var filledCount = FilledStepsCount;
        // 获取已完成步骤的数量
        var completeCount = CompleteStepsCount;
        // 获取工作流的总步骤数
        var totalCount = TotalSteps;
        // 拼接进度文本并更新到状态属性，用于UI展示
        WorkflowStatusText = $"已完成 {completeCount}/{totalCount} 个步骤，{filledCount} 个已填写";
    }

    /// <summary>
    /// 加载当前步骤的字段数据，清空原有字段并启动异步加载任务
    /// </summary>
    private void LoadCurrentStepFields()
    {
        // 清空当前步骤的字段集合，准备加载新步骤的字段
        CurrentStepFields.Clear();
        // 启动异步加载方法，不等待其完成（丢弃任务引用，避免阻塞当前线程）
        _ = LoadCurrentStepFieldsAsync();
    }

    /// <summary>
    /// 异步加载当前步骤的所有字段数据，包括字段初始化、值填充、单位获取等操作
    /// </summary>
    private async Task LoadCurrentStepFieldsAsync()
    {
        // 根据当前步骤索引从工作流管理器获取对应的步骤配置对象
        var step = _workflowManager.TryGetStepByIndex(CurrentStepIndex);
        // 如果步骤不存在，抛出用户提示并终止加载流程
        if (step == null)
        {
            // 切回UI线程显示错误消息，确保线程安全
            Dispatcher.UIThread.Post(() =>
                ShowMessage("步骤加载失败", $"无法找到步骤 {CurrentStepIndex + 1}", SystemMessageType.Error));
            return;
        }

        // 在线程池任务中调用数据填充服务，获取当前步骤已保存的数据，避免阻塞UI主线程
        var existingData = await Task.Run(() => _workflowFillService.GetStepData(CurrentStepIndex));
        // 从步骤数据中提取values字段，转换为JsonObject以便后续读取字段值
        var existingValues = existingData?["values"] as JsonObject;
        // 从已保存的数据中提取可选备注内容，如果不存在则设置为空字符串
        var existingOptionalPrompt = existingValues?["_optionalPrompt"]?.ToString() ?? "";

        // 创建临时字段列表，用于存储所有要添加到当前步骤的字段视图模型，最后批量添加到UI集合
        var fieldsToAdd = new List<WorkflowFieldViewModel>();

        // 判断当前步骤配置中是否存在有效的字段定义列表
        if (step.Fields != null && step.Fields.Count > 0)
        {
            // 遍历步骤配置中的每个字段定义
            foreach (var fieldDef in step.Fields)
            {
                // 跳过空的字段定义或名称为空的无效字段，避免后续处理出错
                if (fieldDef == null || string.IsNullOrWhiteSpace(fieldDef.Name))
                    continue;

                // 根据字段定义创建字段视图模型实例，初始化核心属性
                var fieldVm = new WorkflowFieldViewModel
                {
                    // 字段的显示名称，与配置中的名称保持一致
                    Name = fieldDef.Name,
                    // 字段的数据类型，配置中未指定则默认使用string类型
                    Type = string.IsNullOrWhiteSpace(fieldDef.Type) ? "string" : fieldDef.Type,
                    // 标记该字段是否为按年份填写的年度数据字段
                    PerYear = fieldDef.PerYear,
                    // 年度字段的年份范围，存储该字段需要覆盖的所有年份
                    YearRange = fieldDef.YearRange,
                    // 字段关联的校验规则键，用于从验证服务中获取对应的校验规则
                    RuleKey = fieldDef.RuleKey,
                    // 标记该字段是否为必填项：存在校验规则、是表格类型、是年度类型的字段都为必填
                    IsRequired = !string.IsNullOrEmpty(fieldDef.RuleKey) || string.Equals(fieldDef.Type, "table", StringComparison.OrdinalIgnoreCase) || fieldDef.PerYear,
                    // 字段的目标映射列表，存储该字段需要写入到项目文档的哪些位置，配置为空则初始化空列表
                    Targets = fieldDef.Targets?.ToList() ?? new List<WorkflowFieldTarget>()
                };

                // 从原始节点获取单位信息（原有注释保留）
                if (fieldDef.PerYear && fieldDef.Targets != null && fieldDef.Targets.Count > 0)
                {
                    // 获取该字段的第一个目标映射节点，用于读取单位信息
                    var firstTarget = fieldDef.Targets[0];
                    // 验证目标节点的节名称和项名称都不为空，确保能正确查询单位
                    if (!string.IsNullOrEmpty(firstTarget.Section) && !string.IsNullOrEmpty(firstTarget.Item))
                    {
                        // 从项目文档中获取指定节和项的所有单位列表
                        var units = _projectDocument.GetUnits(firstTarget.Section, firstTarget.Item);
                        // 验证单位列表不为空，避免空引用错误
                        if (units != null && units.Count > 0)
                        {
                            // 根据参数名获取对应的单位索引（原有注释保留）
                            var paramName = firstTarget.Param;
                            // 验证参数名称不为空，确保能正确查询单位索引
                            if (!string.IsNullOrEmpty(paramName))
                            {
                                // 从项目文档中获取该参数在单位列表中的索引位置
                                var unitIndex = _projectDocument.GetParamIndex(firstTarget.Section, firstTarget.Item, paramName);
                                // 验证索引的合法性，在单位列表范围内则使用该索引对应的单位
                                if (unitIndex >= 0 && unitIndex < units.Count)
                                {
                                    fieldVm.Unit = units[unitIndex];
                                }
                                // 索引无效则默认使用单位列表中的第一个单位
                                else
                                {
                                    fieldVm.Unit = units[0];
                                }
                            }
                            // 参数名称为空，同样默认使用第一个单位
                            else
                            {
                                fieldVm.Unit = units[0];
                            }
                        }
                    }
                }

                // 如果当前字段是表格类型，初始化表格行集合，用于存储表格的多行数据
                if (fieldDef.Type == "table")
                {
                    fieldVm.TableRows = new List<Dictionary<string, string>>();
                }
                // 如果当前字段是年度类型，初始化年度值字典，用于存储各年份的填写数据
                else if (fieldDef.PerYear)
                {
                    fieldVm.YearlyValues = new Dictionary<string, string>();
                }

                // 调用字段值加载方法，从已保存的数据或项目信息中为字段填充初始值
                LoadFieldValue(fieldVm, fieldDef, existingValues);

                // 如果字段配置了校验规则键，从验证服务中获取对应的完整校验规则字符串
                if (!string.IsNullOrEmpty(fieldVm.RuleKey))
                {
                    var rule = _validationService.GetAllRules().GetValueOrDefault(fieldVm.RuleKey, "");
                    fieldVm.ValidationRule = rule;
                }

                // 订阅字段的属性变更事件，当字段数据修改时触发未保存更改标记
                fieldVm.PropertyChanged += OnFieldPropertyChanged;
                // 将初始化完成的字段视图模型添加到临时字段列表中
                fieldsToAdd.Add(fieldVm);
            }
        }

        // 如果步骤配置中没有定义字段，或者遍历后没有生成有效的字段视图模型，进入缺失字段加载逻辑
        if (fieldsToAdd.Count == 0)
        {
            // 在线程池任务中调用工作流管理器，获取当前步骤缺失的必填字段列表，避免阻塞UI
            var missingFields = await Task.Run(() =>
                _workflowManager.GetMissingRequiredFieldsForStep(_projectDocument.Root, CurrentStepIndex));

            // 验证缺失字段列表不为空，避免空引用错误
            if (missingFields != null)
            {
                // 遍历所有缺失的必填字段
                foreach (var field in missingFields)
                {
                    // 跳过字段名称为空的无效字段，避免后续处理出错
                    if (string.IsNullOrWhiteSpace(field.FieldName))
                        continue;

                    // 为缺失字段创建字段视图模型实例，默认设置为必填的字符串类型字段
                    var fieldVm = new WorkflowFieldViewModel
                    {
                        // 缺失字段的名称
                        Name = field.FieldName,
                        // 字段类型固定为string
                        Type = "string",
                        // 缺失字段都是必填项
                        IsRequired = true,
                        // 加载字段关联的校验规则，不存在则设置为空字符串
                        ValidationRule = field.Rule ?? ""
                    };

                    // 检查已保存的数据中是否存在该字段的值，如果存在则加载到字段视图模型
                    if (existingValues != null && existingValues.ContainsKey(field.FieldName))
                    {
                        fieldVm.InputValue = existingValues[field.FieldName]?.ToString() ?? "";
                        // 标记该字段是否已填写，只要输入值不为空或空白就标记为已填写
                        fieldVm.IsFilled = !string.IsNullOrWhiteSpace(fieldVm.InputValue);
                    }
                    // 已保存的数据中不存在该字段的值，尝试从项目基础信息中读取默认值
                    else
                    {
                        var projectInfoValue = GetValueFromProjectInfo(field.FieldName);
                        // 如果从项目信息中读取到了有效值，填充到字段并标记为已填写
                        if (!string.IsNullOrWhiteSpace(projectInfoValue))
                        {
                            fieldVm.InputValue = projectInfoValue;
                            fieldVm.IsFilled = true;
                        }
                    }

                    // 同样订阅字段的属性变更事件，跟踪未保存的修改
                    fieldVm.PropertyChanged += OnFieldPropertyChanged;
                    // 将缺失字段的视图模型添加到临时字段列表中
                    fieldsToAdd.Add(fieldVm);
                }
            }
        }

        // 所有字段加载完成后，切回UI线程，将临时列表中的字段批量添加到UI绑定的集合中
        Dispatcher.UIThread.Post(() =>
        {
            // 如果当前步骤启用了可选备注功能，加载已保存的可选备注内容，否则清空
            CurrentStepOptionalPrompt = CurrentStepOptionalPromptEnabled ? existingOptionalPrompt : "";
            // 遍历临时字段列表，将所有字段视图模型添加到当前步骤的字段集合中，触发UI渲染
            foreach (var field in fieldsToAdd)
            {
                CurrentStepFields.Add(field);
            }
        });
    }

    /// <summary>
    /// 字段属性变更事件处理方法，监听字段值变化，标记存在未保存的修改
    /// </summary>
    /// <param name="sender">触发事件的字段视图模型实例</param>
    /// <param name="e">属性变更事件参数，包含变更的属性名称</param>
    private void OnFieldPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // 仅当输入值、年度字段值集合或表格行数据发生变更时，才标记存在未保存修改
        if (e.PropertyName == nameof(WorkflowFieldViewModel.InputValue) ||
            e.PropertyName == nameof(WorkflowFieldViewModel.YearlyValues) ||
            e.PropertyName == nameof(WorkflowFieldViewModel.TableRows))
        {
            // 将未保存修改标记设为true，提示用户需要保存数据
            HasUnsavedChanges = true;
        }
    }

    /// <summary>
    /// 加载字段的初始值，优先从已保存的步骤数据中读取，不存在则尝试从项目基础信息中获取
    /// </summary>
    /// <param name="fieldVm">字段的视图模型实例，用于存储加载后的值</param>
    /// <param name="fieldDef">字段的配置定义，包含字段的核心配置信息</param>
    /// <param name="existingValues">当前步骤已保存的所有字段值集合，可能为null</param>
    private void LoadFieldValue(WorkflowFieldViewModel fieldVm, WorkflowFieldDefinition fieldDef, JsonObject? existingValues)
    {
        // 检查已保存的数据中是否存在当前字段的值
        if (existingValues != null && existingValues.ContainsKey(fieldVm.Name))
        {
            // 从已保存数据中提取字段的原始值
            var value = existingValues[fieldVm.Name];
            // 确保值不为空，再调用转换方法将Json值转换为字段可用的格式
            if (value != null)
            {
                SetFieldValueFromJson(fieldVm, value);
                // 加载完成后直接返回，无需后续从项目信息中读取
                return;
            }
        }

        // 已保存数据中无当前字段的值，尝试从项目的基础信息中读取默认值
        var projectInfoValue = GetValueFromProjectInfo(fieldVm.Name);
        // 检查从项目信息中读取到的值是否有效（非空且非空白）
        if (!string.IsNullOrWhiteSpace(projectInfoValue))
        {
            // 将读取到的项目信息值赋值给字段的输入值
            fieldVm.InputValue = projectInfoValue;
            // 标记该字段已完成填写
            fieldVm.IsFilled = true;
            // 加载完成后直接返回
            return;
        }

        // 无论是已保存数据还是项目基础信息都未获取到有效值，标记字段为未填写状态
        fieldVm.IsFilled = false;
    }

    /// <summary>
    /// 从项目文档的"项目信息"节点中读取指定字段的值，支持缓存避免重复查询
    /// </summary>
    /// <param name="fieldName">要查询的字段名称</param>
    /// <returns>查询到的字段值，不存在或查询失败则返回null</returns>
    private string? GetValueFromProjectInfo(string fieldName)
    {
        // 先校验输入的字段名称是否有效，空或空白直接返回null
        if (string.IsNullOrWhiteSpace(fieldName))
            return null;

        // 检查项目信息缓存中是否已存在该字段的查询结果，存在则直接返回缓存值
        if (_projectInfoCache.TryGetValue(fieldName, out var cachedValue))
            return cachedValue;

        try
        {
            // 从项目文档的根节点中提取"项目信息"节点，转换为JsonObject以便操作
            var projectInfo = _projectDocument.Root["项目信息"] as JsonObject;
            // 项目信息节点不存在，直接返回null
            if (projectInfo == null)
                return null;

            // 初始化存储查询结果的变量，默认值为null
            string? value = null;

            // 先在项目信息节点的第一级属性中查找是否存在目标字段
            if (projectInfo.ContainsKey(fieldName))
            {
                // 第一级存在该字段，转换为字符串存储到结果变量
                value = projectInfo[fieldName]?.ToString();
            }
            else
            {
                // 第一级未找到，遍历项目信息节点下的所有嵌套节点
                foreach (var kvp in projectInfo)
                {
                    // 检查当前遍历到的节点是否是JsonObject，且该嵌套节点中存在目标字段
                    if (kvp.Value is JsonObject nestedObj && nestedObj.ContainsKey(fieldName))
                    {
                        // 嵌套节点中找到目标字段，转换为字符串存储到结果变量
                        value = nestedObj[fieldName]?.ToString();
                        // 找到后跳出循环，不再继续遍历
                        break;
                    }
                }
            }

            // 如果查询到了有效值，将其存入项目信息缓存，避免后续重复查询
            if (!string.IsNullOrWhiteSpace(value))
            {
                _projectInfoCache[fieldName] = value;
            }

            // 返回最终查询到的结果
            return value;
        }
        catch
        {
            // 捕获查询过程中所有异常，查询失败直接返回null
            return null;
        }
    }

    /// <summary>
    /// 从JSON节点中解析字段值并设置到字段视图模型中，根据字段类型处理不同的赋值逻辑
    /// </summary>
    /// <param name="fieldVm">字段的视图模型实例，用于存储解析后的值</param>
    /// <param name="value">包含字段值的JSON节点，从已保存的步骤数据中读取</param>
    private void SetFieldValueFromJson(WorkflowFieldViewModel fieldVm, JsonNode value)
    {
        // 首先判断字段类型是否为表格类型，并且JSON值是数组类型（表格数据以JSON数组格式存储）
        if (fieldVm.Type == "table" && value is JsonArray tableArray)
        {
            // 初始化表格行集合，用于存储解析后的多行表格数据
            fieldVm.TableRows = new List<Dictionary<string, string>>();
            // 遍历JSON数组中的每一行数据
            foreach (var row in tableArray)
            {
                // 判断当前行是否为JSON对象（表格的每一行以键值对形式存储单元格数据）
                if (row is JsonObject rowObj)
                {
                    // 创建字典存储当前行的所有单元格数据，键为列名，值为单元格内容
                    var dict = new Dictionary<string, string>();
                    // 遍历行对象中的所有键值对，逐个解析单元格数据
                    foreach (var kvp in rowObj)
                    {
                        // 将单元格值转换为字符串，空值则用空字符串替代，存入字典
                        dict[kvp.Key] = kvp.Value?.ToString() ?? "";
                    }
                    // 将解析完成的行字典添加到表格行集合中
                    fieldVm.TableRows.Add(dict);
                }
            }
            // 标记表格字段是否已填写：只要有至少一行数据就视为已填写
            fieldVm.IsFilled = fieldVm.TableRows.Count > 0;
        }
        // 判断字段是否为年度类型（按年份存储的数据），并且JSON值是对象类型（年度数据以年份为键的JSON对象存储）
        else if (fieldVm.PerYear && value is JsonObject yearObj)
        {
            // 初始化年度值字典，用于存储各年份对应的填写数据
            fieldVm.YearlyValues = new Dictionary<string, string>();
            // 遍历年度对象中的所有键值对，逐个解析年份数据
            foreach (var kvp in yearObj)
            {
                // 将年份对应的值转换为字符串，空值则用空字符串替代，存入字典
                fieldVm.YearlyValues[kvp.Key] = kvp.Value?.ToString() ?? "";
            }
            // 标记年度字段是否已填写：只要有至少一个年份的数据就视为已填写
            fieldVm.IsFilled = fieldVm.YearlyValues.Count > 0;
        }
        // 处理普通类型的字段（非表格、非年度的简单字段）
        else
        {
            // 将JSON值转换为字符串赋值给字段的输入值，空值则用空字符串替代
            fieldVm.InputValue = value.ToString() ?? "";
            // 标记普通字段是否已填写：输入值不为空或空白字符串就视为已填写
            fieldVm.IsFilled = !string.IsNullOrWhiteSpace(fieldVm.InputValue);
        }
    }

    /// <summary>
    /// 检查指定索引的步骤是否所有必填字段都已填写完成，用于判断步骤是否达到完成状态
    /// </summary>
    /// <param name="stepIndex">要检查的步骤索引，从0开始计数</param>
    /// <returns>如果所有必填字段都已填写返回true，否则返回false</returns>
    private bool HasStepAllFieldsFilled(int stepIndex)
    {
        // 根据步骤索引从工作流管理器中获取对应的步骤配置对象
        var step = _workflowManager.TryGetStepByIndex(stepIndex);
        // 如果步骤对象不存在，直接返回未完成状态
        if (step == null)
            return false;

        // 如果该步骤仅启用了可选备注功能，无需检查其他字段，直接返回已完成
        if (step.OptionalPromptEnabled)
            return true;

        // 从数据填充服务中获取该步骤已保存的所有数据
        var existingData = _workflowFillService.GetStepData(stepIndex);
        // 从已保存数据中提取values字段，转换为JSON对象以便读取字段值
        var existingValues = existingData?["values"] as JsonObject;

        // 如果已保存的字段值集合为空，说明没有任何填写数据，直接返回未完成
        if (existingValues == null || existingValues.Count == 0)
            return false;

        // 检查步骤中是否存在任何必填字段：包含校验规则、表格类型、年度类型的字段都属于必填
        var hasRequiredFields = step.Fields.Any(f => !string.IsNullOrEmpty(f.RuleKey) || string.Equals(f.Type, "table", StringComparison.OrdinalIgnoreCase) || f.PerYear);
        // 检查步骤中是否存在任何必填参数：步骤配置中定义的RequiredParameters列表里的非空参数
        var hasRequiredParameters = step.RequiredParameters.Any(p => !string.IsNullOrWhiteSpace(p));

        // 如果该步骤既没有必填字段也没有必填参数，只要有任何填写数据就视为已完成
        if (!hasRequiredFields && !hasRequiredParameters)
        {
            return existingValues.Count > 0;
        }

        // 遍历步骤配置中的所有字段，逐个检查必填字段的填写情况
        foreach (var field in step.Fields)
        {
            // 仅处理必填字段：包含校验规则、表格类型、年度类型的字段
            if (!string.IsNullOrEmpty(field.RuleKey) || string.Equals(field.Type, "table", StringComparison.OrdinalIgnoreCase) || field.PerYear)
            {
                // 检查已保存的数据中是否存在该字段，不存在则步骤未完成
                if (!existingValues.ContainsKey(field.Name))
                    return false;
                // 获取该字段在已保存数据中的值
                var value = existingValues[field.Name];
                // 如果字段值为null，直接返回未完成
                if (value == null)
                    return false;

                // 如果当前字段是表格类型，检查表格数据的合法性
                if (string.Equals(field.Type, "table", StringComparison.OrdinalIgnoreCase))
                {
                    // 将字段值转换为JSON数组，转换失败则数据格式错误，返回未完成
                    var tableArray = value as JsonArray;
                    // 表格数组为空或不存在，返回未完成
                    if (tableArray == null || tableArray.Count == 0)
                        return false;

                    // 遍历表格中的每一行数据
                    foreach (var row in tableArray)
                    {
                        // 将行转换为JSON对象，转换失败或行对象为空，返回未完成
                        var rowObj = row as JsonObject;
                        if (rowObj == null || rowObj.Count == 0)
                            return false;

                        // 遍历行中的每一个单元格
                        foreach (var cell in rowObj)
                        {
                            // 单元格值为null或空白字符串，说明存在未填写的单元格，返回未完成
                            if (cell.Value == null || string.IsNullOrWhiteSpace(cell.Value.ToString()))
                                return false;
                        }
                    }
                }
                // 如果当前字段是年度类型，检查年度数据的合法性
                else if (field.PerYear)
                {
                    // 将字段值转换为JSON对象，转换失败则数据格式错误，返回未完成
                    var yearlyObj = value as JsonObject;
                    // 年度对象为空或不存在，返回未完成
                    if (yearlyObj == null || yearlyObj.Count == 0)
                        return false;

                    // 遍历年度对象中的每一个年份数据
                    foreach (var yearValue in yearlyObj)
                    {
                        // 年份对应的值为null或空白字符串，说明该年份数据未填写，返回未完成
                        if (yearValue.Value == null || string.IsNullOrWhiteSpace(yearValue.Value.ToString()))
                            return false;
                    }
                }
                // 处理普通类型的必填字段
                else
                {
                    // 字段值为空白字符串，说明未填写，返回未完成
                    if (string.IsNullOrWhiteSpace(value.ToString()))
                        return false;
                }
            }
        }

        // 遍历步骤配置中的所有必填参数，逐个检查填写情况
        foreach (var requiredParam in step.RequiredParameters)
        {
            // 跳过空的必填参数配置，不进行检查
            if (string.IsNullOrWhiteSpace(requiredParam))
                continue;
            
            // 检查已保存的数据中是否存在该必填参数，不存在则返回未完成
            if (!existingValues.ContainsKey(requiredParam))
                return false;
            // 获取该参数在已保存数据中的值
            var value = existingValues[requiredParam];
            // 参数值为null或空白字符串，说明未填写，返回未完成
            if (value == null || string.IsNullOrWhiteSpace(value.ToString()))
                return false;
        }

        // 所有必填字段和必填参数都通过检查，步骤已完成，返回true
        return true;
    }

    /// <summary>
    /// 切换到工作流的下一步，处理步骤切换前的校验、保存等逻辑
    /// </summary>
    public void GoToNextStep()
    {
        // 检查是否允许前进：当前步骤不是最后一步才能进入下一步
        if (!CanGoNext)
            return;

        // 先对当前步骤进行数据校验，校验不通过则无法切换步骤
        if (!ValidateCurrentStep())
            return;

        // 保存当前步骤的所有填写数据，保存失败则无法切换步骤
        if (!SaveCurrentStep())
            return;

        // 将当前步骤索引加1，切换到下一步
        CurrentStepIndex++;
        // 更新当前步骤的所有UI状态，加载新步骤的字段、标题等信息
        UpdateCurrentStep();
        // 弹出系统消息提示用户步骤切换成功，显示新步骤的序号和标题
        ShowMessage("步骤切换", $"已切换到第 {CurrentStepIndex + 1} 步：{CurrentStepTitle}", SystemMessageType.Info);
    }

    /// <summary>
    /// 切换到工作流的上一步，处理步骤切换前的校验、保存等逻辑
    /// </summary>
    public void GoToPreviousStep()
    {
        // 检查是否允许返回：当前步骤不是第一步才能返回上一步
        if (!CanGoBack)
            return;

        // 先对当前步骤进行数据校验，校验不通过则无法切换步骤
        if (!ValidateCurrentStep())
            return;

        // 保存当前步骤的所有填写数据，保存失败则无法切换步骤
        if (!SaveCurrentStep())
            return;

        // 将当前步骤索引减1，切换到上一步
        CurrentStepIndex--;
        // 更新当前步骤的所有UI状态，加载新步骤的字段、标题等信息
        UpdateCurrentStep();
        // 弹出系统消息提示用户步骤切换成功，显示新步骤的序号和标题
        ShowMessage("步骤切换", $"已切换到第 {CurrentStepIndex + 1} 步：{CurrentStepTitle}", SystemMessageType.Info);
    }

    public void GoToStep(int stepIndex)
    {
        if (stepIndex < 0 || stepIndex >= TotalSteps)
            return;

        if (stepIndex == CurrentStepIndex)
            return;

        CurrentStepIndex = stepIndex;
        UpdateCurrentStep();
        ShowMessage("步骤切换", $"已切换到第 {CurrentStepIndex + 1} 步：{CurrentStepTitle}", SystemMessageType.Info);
    }

    public bool ValidateCurrentStep()
    {
        System.Diagnostics.Debug.WriteLine($"ValidateCurrentStep called - CurrentStepOptionalPromptEnabled: {CurrentStepOptionalPromptEnabled}, CurrentStepFields.Count: {CurrentStepFields.Count}");
        
        if (CurrentStepOptionalPromptEnabled)
        {
            System.Diagnostics.Debug.WriteLine("ValidateCurrentStep: Skipping validation due to optional prompt");
            return true;
        }

        ValidationErrorMessage = "";
        var errors = new List<string>();

        foreach (var field in CurrentStepFields)
        {
            field.ErrorMessage = "";

            if (string.Equals(field.Type, "table", StringComparison.OrdinalIgnoreCase))
            {
                ValidateTableField(field, errors);
            }
            else if (field.PerYear)
            {
                ValidateYearlyField(field, errors);
            }
            else
            {
                if (!field.IsRequired && string.IsNullOrWhiteSpace(field.InputValue))
                    continue;

                ValidateSimpleField(field, errors);
            }
        }

        if (errors.Count > 0)
        {
            ValidationErrorMessage = string.Join("; ", errors);
            ShowMessage("校验失败", ValidationErrorMessage, SystemMessageType.Error);
            return false;
        }

        return true;
    }

    private void ValidateTableField(WorkflowFieldViewModel field, List<string> errors)
    {
        if (field.TableRows == null || field.TableRows.Count == 0)
        {
            if (field.IsRequired)
            {
                field.ErrorMessage = $"{field.Name} 表格不能为空";
                errors.Add(field.ErrorMessage);
            }
            return;
        }

        for (int rowIndex = 0; rowIndex < field.TableRows.Count; rowIndex++)
        {
            var row = field.TableRows[rowIndex];
            
            foreach (var cell in row)
            {
                if (string.IsNullOrWhiteSpace(cell.Value))
                {
                    field.ErrorMessage = $"{field.Name} 表格第 {rowIndex + 1} 行有未填写的单元格";
                    errors.Add(field.ErrorMessage);
                    return;
                }

                if (!string.IsNullOrEmpty(field.ValidationRule))
                {
                    var result = _validationService.Validate(field.Name, cell.Value);
                    if (!result.IsValid)
                    {
                        field.ErrorMessage = $"{field.Name} 表格第 {rowIndex + 1} 行数据校验失败: {result.ErrorMessage}";
                        errors.Add(field.ErrorMessage);
                        return;
                    }
                }
            }
        }
    }

    private void ValidateYearlyField(WorkflowFieldViewModel field, List<string> errors)
    {
        if (field.YearlyValues == null || field.YearlyValues.Count == 0)
        {
            if (field.IsRequired)
            {
                field.ErrorMessage = $"{field.Name} 需要填写数据";
                errors.Add(field.ErrorMessage);
            }
            return;
        }

        foreach (var yearValue in field.YearlyValues)
        {
            if (string.IsNullOrWhiteSpace(yearValue.Value))
            {
                field.ErrorMessage = $"{field.Name} 年份 {yearValue.Key} 的数据未填写";
                errors.Add(field.ErrorMessage);
                return;
            }

            if (!string.IsNullOrEmpty(field.ValidationRule))
            {
                var result = _validationService.Validate(field.Name, yearValue.Value);
                if (!result.IsValid)
                {
                    field.ErrorMessage = $"{field.Name} 年份 {yearValue.Key} 数据校验失败: {result.ErrorMessage}";
                    errors.Add(field.ErrorMessage);
                    return;
                }
            }
        }
    }

    private void ValidateSimpleField(WorkflowFieldViewModel field, List<string> errors)
    {
        if (field.IsRequired && string.IsNullOrWhiteSpace(field.InputValue))
        {
            field.ErrorMessage = $"{field.Name} 是必填项";
            errors.Add(field.ErrorMessage);
            return;
        }

        if (!string.IsNullOrWhiteSpace(field.InputValue) && !string.IsNullOrEmpty(field.ValidationRule))
        {
            var result = _validationService.Validate(field.Name, field.InputValue);
            if (!result.IsValid)
            {
                field.ErrorMessage = result.ErrorMessage ?? "校验失败";
                errors.Add($"{field.Name}: {field.ErrorMessage}");
            }
        }
    }

    private void ClearValidationErrors()
    {
        ValidationErrorMessage = "";
        foreach (var field in CurrentStepFields)
        {
            field.ErrorMessage = "";
        }
    }

    public bool SaveCurrentStep()
    {
        System.Diagnostics.Debug.WriteLine($"SaveCurrentStep called - IsSaving: {IsSaving}, CurrentStepIndex: {CurrentStepIndex}, CurrentStepFields.Count: {CurrentStepFields.Count}");
        
        if (IsSaving)
        {
            System.Diagnostics.Debug.WriteLine("SaveCurrentStep: Already saving, returning false");
            return false;
        }

        try
            {
                IsSaving = true;
                var parameters = new List<ParameterItemViewModel>();
                var targets = new List<FieldTargetMapping>();

                foreach (var field in CurrentStepFields)
                {
                    var param = new ParameterItemViewModel
                    {
                        Name = field.Name,
                        InputValue = field.InputValue,
                        DataType = string.Equals(field.Type, "table", StringComparison.OrdinalIgnoreCase) ? ParameterDataType.Table : 
                                   (field.PerYear ? ParameterDataType.Yearly : ParameterDataType.Simple)
                    };

                    if (string.Equals(field.Type, "table", StringComparison.OrdinalIgnoreCase) && field.TableRows != null)
                    {
                        param.TableRows = field.TableRows;
                    }
                    else if (field.PerYear && field.YearlyValues != null)
                    {
                        param.YearlyValues = field.YearlyValues;
                    }

                    parameters.Add(param);

                    if (field.Targets != null && field.Targets.Any())
                    {
                        foreach (var target in field.Targets)
                        {
                            targets.Add(new FieldTargetMapping
                            {
                                FieldName = field.Name,
                                TargetKind = target.Kind,
                                TargetKey = target.Key,
                                Section = target.Section,
                                Item = target.Item,
                                Param = target.Param
                            });
                        }
                    }
                }

                if (CurrentStepOptionalPromptEnabled && !string.IsNullOrWhiteSpace(CurrentStepOptionalPrompt))
                {
                    parameters.Add(new ParameterItemViewModel
                    {
                        Name = "_optionalPrompt",
                        InputValue = CurrentStepOptionalPrompt,
                        DataType = ParameterDataType.Simple
                    });
                }

                if (CurrentStepOptionalPromptEnabled && parameters.Count == 0)
                {
                    parameters.Add(new ParameterItemViewModel
                    {
                        Name = "_optionalPromptCompleted",
                        InputValue = "true",
                        DataType = ParameterDataType.Simple
                    });
                }

                var result = _workflowFillService.SaveParameters(CurrentStepIndex, parameters, targets.Any() ? targets : null);

                if (!result.IsSuccess && result.Errors != null)
            {
                foreach (var kvp in result.Errors)
                {
                    var field = CurrentStepFields.FirstOrDefault(f => f.Name == kvp.Key);
                    if (field != null)
                        field.ErrorMessage = kvp.Value;
                }
                ShowMessage("保存失败", "部分字段验证失败", SystemMessageType.Error);
                return false;
            }

            UpdateStepStatuses();
            UpdateWorkflowStatusText();
            HasUnsavedChanges = false;
            //_workflowFillService.SyncWorkflowDataToProject();
            _onStepSaved?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            var errorMsg = $"保存失败: {ex.Message}\n类型: {ex.GetType().Name}\n堆栈: {ex.StackTrace}";
            System.Diagnostics.Debug.WriteLine(errorMsg);
            ShowMessage("保存失败", ex.Message, SystemMessageType.Error);
            return false;
        }
        finally
        {
            IsSaving = false;
        }
    }

    public void FinishWorkflow()
    {
        try
        {
            foreach (var stepStatus in StepStatuses)
            {
                if (!stepStatus.IsComplete)
                {
                    ShowMessage("工作流未完成", $"第 {stepStatus.Index + 1} 步 '{stepStatus.Title}' 未完成", SystemMessageType.Warning);
                    return;
                }
            }

            IsWorkflowActive = false;
            _workflowFillService.SyncWorkflowDataToProject();
            ShowMessage("工作流完成", "所有步骤已完成，数据已同步", SystemMessageType.Success);
            _onWorkflowCompleted?.Invoke();
        }
        catch (Exception ex)
        {
            ShowMessage("工作流完成失败", ex.Message, SystemMessageType.Error);
        }
    }

    public void SyncWorkflowDataToProject()
    {
        try
        {
            _workflowFillService.SyncWorkflowDataToProject();
            OnDataFilled?.Invoke();
        }
        catch (Exception ex)
        {
            ShowMessage("同步失败", ex.Message, SystemMessageType.Error);
        }
    }

    public void StartWorkflow()
    {
        try
        {
            _validationService.LoadRulesFromProject(_projectDocument);
            _workflowFillService.InitializeSteps();
            InitializeStepStatuses();
            CurrentStepIndex = 0;
            IsWorkflowActive = true;
            UpdateCurrentStep();
            ShowMessage("工作流开始", "工作流已启动，请按步骤填写数据", SystemMessageType.Info);
        }
        catch (Exception ex)
        {
            ShowMessage("工作流启动失败", ex.Message, SystemMessageType.Error);
        }
    }

    public bool HasAnyMissingRequired()
    {
        try
        {
            return _workflowManager.HasAnyMissingRequired(_projectDocument.Root);
        }
        catch (Exception ex)
        {
            ShowMessage("检查失败", ex.Message, SystemMessageType.Error);
            return false;
        }
    }

    public void RefreshWorkflow()
    {
        try
        {
            LoadValidationRules();
            InitializeStepStatuses();
            UpdateCurrentStep();
            ShowMessage("刷新成功", "工作流已刷新", SystemMessageType.Info);
        }
        catch (Exception ex)
        {
            ShowMessage("刷新失败", ex.Message, SystemMessageType.Error);
        }
    }

    public void CancelWorkflow()
    {
        IsWorkflowActive = false;
        ShowMessage("工作流已取消", "工作流已取消，未保存的数据将丢失", SystemMessageType.Warning);
    }

    public void SetOptionalPrompt(string prompt)
    {
        CurrentStepOptionalPrompt = prompt;
        HasUnsavedChanges = true;
    }

    private void ShowMessage(string title, string message, SystemMessageType type)
    {
        SystemMessage = message;
        SystemMessageType = type;
        ShowSystemMessage = true;

        _onMessage?.Invoke(title, message);

        System.Timers.Timer timer = new System.Timers.Timer(5000);
        timer.Elapsed += (sender, e) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                ShowSystemMessage = false;
                timer.Dispose();
            });
        };
        timer.Start();
    }

    private static Dictionary<string, List<string?>> CollectAllLeafValuesByKey(JsonNode node)
    {
        var result = new Dictionary<string, List<string?>>(StringComparer.Ordinal);
        var stack = new Stack<JsonNode?>();
        stack.Push(node);

        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n is null)
                continue;

            if (n is JsonObject obj)
            {
                foreach (var kv in obj)
                {
                    var key = kv.Key ?? "";
                    var v = kv.Value;
                    if (v is JsonValue val)
                    {
                        var s = val.ToString();
                        if (!result.TryGetValue(key, out var list))
                        {
                            list = new List<string?>();
                            result[key] = list;
                        }
                        list.Add(s);
                    }
                    else
                    {
                        stack.Push(v);
                    }
                }
            }
            else if (n is JsonArray arr)
            {
                foreach (var item in arr)
                {
                    stack.Push(item);
                }
            }
        }

        return result;
    }
}

public enum StepStatusType
{
    Pending,
    Filled,
    Complete
}

public enum SystemMessageType
{
    Info,
    Success,
    Warning,
    Error
}

public class StepStatusItem : ViewModelBase
{
    private bool _isFilled;
    private bool _isComplete;
    private bool _isCurrent;
    private StepStatusType _statusType = StepStatusType.Pending;
    private IBrush _statusColor = Brushes.Red;

    public int Index { get; set; }
    public string Title { get; set; } = "";

    public bool IsFilled
    {
        get => _isFilled;
        set => SetProperty(ref _isFilled, value);
    }

    public bool IsComplete
    {
        get => _isComplete;
        set => SetProperty(ref _isComplete, value);
    }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    public StepStatusType StatusType
    {
        get => _statusType;
        set => SetProperty(ref _statusType, value);
    }

    public IBrush StatusColor
    {
        get => _statusColor;
        set => SetProperty(ref _statusColor, value);
    }
}

public class WorkflowFieldViewModel : ViewModelBase
    {
        private string _name = "";
        private string _type = "string";
        private string _inputValue = "";
        private string _validationRule = "";
        private string _errorMessage = "";
        private bool _isFilled;
        private bool _isRequired;
        private bool _perYear;
        private string? _yearRange;
        private string? _ruleKey;
        private Dictionary<string, string>? _yearlyValues;
        private List<Dictionary<string, string>>? _tableRows;
        private List<WorkflowFieldTarget>? _targets;
        private string _unit = "";

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Type
    {
        get => _type;
        set => SetProperty(ref _type, value);
    }

    public string InputValue
    {
        get => _inputValue;
        set => SetProperty(ref _inputValue, value);
    }

    public string ValidationRule
    {
        get => _validationRule;
        set => SetProperty(ref _validationRule, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public bool IsFilled
    {
        get => _isFilled;
        set => SetProperty(ref _isFilled, value);
    }

    public bool IsRequired
    {
        get => _isRequired;
        set => SetProperty(ref _isRequired, value);
    }

    public bool PerYear
    {
        get => _perYear;
        set => SetProperty(ref _perYear, value);
    }

    public string? YearRange
    {
        get => _yearRange;
        set => SetProperty(ref _yearRange, value);
    }

    public string? RuleKey
    {
        get => _ruleKey;
        set => SetProperty(ref _ruleKey, value);
    }

    public Dictionary<string, string>? YearlyValues
    {
        get => _yearlyValues;
        set => SetProperty(ref _yearlyValues, value);
    }

    public List<Dictionary<string, string>>? TableRows
    {
        get => _tableRows;
        set => SetProperty(ref _tableRows, value);
    }

    public List<WorkflowFieldTarget>? Targets
    {
        get => _targets;
        set => SetProperty(ref _targets, value);
    }

    public string Unit
    {
        get => _unit;
        set => SetProperty(ref _unit, value);
    }
}
