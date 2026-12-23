using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using EconomicEvaluation.Client.ViewModels;
using EconomicEvaluation.Client.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace EconomicEvaluation.Client;

public partial class CreatPro : UserControl
{
    // UI控件引用：存储界面上的交互元素，用于后续的事件绑定和状态修改
    private Button? _createButton;              // 创建项目按钮
    private TextBlock? _statusText;            // 状态提示文本，显示加载/保存等操作结果
    private TextBlock? _templateIllustrate;    // 模板说明文本，显示选中计算模板的描述信息
    private ComboBox? _evaluationTypeComboBox; // 评价类型下拉选择框（国民经济评价/财务评价）
    private ComboBox? _projectClassesComboBox; // 项目类型下拉选择框
    private ComboBox? _projectMathTemplateComboBox; // 计算模板下拉选择框

    // 评价类型选项：与后端模板配置中的"评价类型"字段对应
    private static readonly string[] EvaluationTypes = { "国民经济评价", "财务评价" };
    
    // 模板缓存：缓存当前选中的模板详情，避免重复请求服务器
    private string? _cachedTemplateKey;         // 缓存的唯一键，由项目类型、模板名、用户名拼接生成
    private string? _cachedTemplateDetails;     // 缓存的模板详情数据

    // 项目创建完成事件：外部可以订阅该事件，接收新创建的项目名称
    public event Action<string>? ProjectCreated;

    // 构造函数：初始化组件和控件，启动模板数据加载任务
    public CreatPro()
    {
        InitializeComponent();   // 加载XAML界面资源
        InitializeControls();    // 绑定界面控件到私有字段并注册事件
        _ = InitializeTemplatesAsync(); // 异步初始化模板数据，忽略任务返回值避免阻塞UI
    }

    // 从服务器加载项目模板数据的异步方法
    private async System.Threading.Tasks.Task InitializeTemplatesAsync()
    {
        // 获取当前登录用户名，未登录则使用系统环境用户名
        var username = (UserSession.Username ?? Environment.UserName ?? string.Empty).Trim();
        // 调用模型层方法从服务器加载模板，ConfigureAwait(true)确保回到UI线程更新界面
        await CreatProModels.LoadTemplatesFromServerAsync(username).ConfigureAwait(true);
        
        // 处理模板加载失败的情况
        if (CreatProModels.IsLoadFailed)
        {
            if (_statusText is not null)
                _statusText.Text = CreatProModels.LoadErrorMessage ?? "获取模板数据失败";
            if (_createButton is not null)
                _createButton.IsEnabled = false; // 加载失败则禁用创建按钮，防止用户继续操作
        }
        else
        {
            LoadProjectTypes(); // 加载成功则将项目类型填充到下拉选择框
        }
    }

    // 初始化XAML组件：加载当前用户控件的XAML资源
    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // 初始化界面控件：通过控件名查找界面元素并注册事件处理方法
    private void InitializeControls()
    {
        // 按XAML中定义的控件名查找对应元素，存储到私有字段
        _createButton = this.FindControl<Button>("CreateButton");
        _statusText = this.FindControl<TextBlock>("StatusTextBlock");
        _templateIllustrate = this.FindControl<TextBlock>("TemplateIllustrate");
        _evaluationTypeComboBox = this.FindControl<ComboBox>("EvaluationTypeComboBox");
        _projectClassesComboBox = this.FindControl<ComboBox>("ProjectClassesComboBox");
        _projectMathTemplateComboBox = this.FindControl<ComboBox>("ProjectMathTemplateComboBox");

        // 为评价类型下拉框注册选中项变更事件
        if (_evaluationTypeComboBox != null)
        {
            _evaluationTypeComboBox.SelectionChanged += EvaluationTypeComboBox_SelectionChanged;
        }

        // 为项目类型下拉框注册选中项变更事件
        if (_projectClassesComboBox != null)
        {
            _projectClassesComboBox.SelectionChanged += ProjectClassesComboBox_SelectionChanged;
        }

        // 为计算模板下拉框注册选中项变更事件
        if (_projectMathTemplateComboBox != null)
        {
            _projectMathTemplateComboBox.SelectionChanged += ProjectMathTemplateComboBox_SelectionChanged;
        }
    }

    // 加载评价类型与项目类型到下拉选择框：评价类型为固定选项，默认选中第一项
    private void LoadProjectTypes()
    {
        if (_evaluationTypeComboBox != null)
        {
            _evaluationTypeComboBox.ItemsSource = EvaluationTypes;
            // 默认选中国民经济评价，避免模板下拉框初始为空
            _evaluationTypeComboBox.SelectedIndex = 0;
        }
        if (_projectClassesComboBox != null)
        {
            _projectClassesComboBox.ItemsSource = CreatProModels.ProjectTypes;
        }
    }

    // 获取当前选中的评价类型，未选择时返回空字符串
    private string GetSelectedEvaluationType()
    {
        return (_evaluationTypeComboBox?.SelectedItem as string ?? string.Empty).Trim();
    }

    // 评价类型下拉框选中项变更事件处理：切换评价类型时按当前项目类型刷新对应的计算模板列表
    private void EvaluationTypeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_projectClassesComboBox != null && _projectMathTemplateComboBox != null && _templateIllustrate != null)
        {
            // 获取当前选中的项目类型
            var selectedProjectType = _projectClassesComboBox.SelectedItem as string;
            if (!string.IsNullOrEmpty(selectedProjectType))
            {
                // 根据项目类型与评价类型过滤计算模板列表，更新到模板下拉框
                var templates = CreatProModels.GetTemplatesByProjectTypeAndEvaluation(selectedProjectType, GetSelectedEvaluationType());
                _projectMathTemplateComboBox.ItemsSource = templates;
                // 清空模板下拉框的选中状态和说明文本
                _projectMathTemplateComboBox.SelectedItem = null;
                _templateIllustrate.Text = string.Empty;
            }
        }
    }

    // 项目类型下拉框选中项变更事件处理：切换项目类型时按当前评价类型更新对应的计算模板列表
    private void ProjectClassesComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_projectClassesComboBox != null && _projectMathTemplateComboBox != null && _templateIllustrate != null)
        {
            // 获取当前选中的项目类型
            var selectedProjectType = _projectClassesComboBox.SelectedItem as string;
            if (!string.IsNullOrEmpty(selectedProjectType))
            {
                // 根据项目类型与评价类型过滤计算模板列表，更新到模板下拉框
                var templates = CreatProModels.GetTemplatesByProjectTypeAndEvaluation(selectedProjectType, GetSelectedEvaluationType());
                _projectMathTemplateComboBox.ItemsSource = templates;
                // 清空模板下拉框的选中状态和说明文本
                _projectMathTemplateComboBox.SelectedItem = null;
                _templateIllustrate.Text = string.Empty;
            }
        }
    }

    // 计算模板下拉框选中项变更事件处理：切换模板时更新模板说明文本
    private void ProjectMathTemplateComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_projectMathTemplateComboBox != null && _templateIllustrate != null)
        {
            // 获取当前选中的计算模板名
            var selectedTemplate = _projectMathTemplateComboBox.SelectedItem as string;
            if (!string.IsNullOrEmpty(selectedTemplate))
            {
                // 从模型层获取模板的描述信息，显示到说明文本块
                var description = CreatProModels.GetTemplateDescription(selectedTemplate);
                _templateIllustrate.Text = description;
            }
            else
            {
                // 未选中任何模板时清空说明文本
                _templateIllustrate.Text = string.Empty;
            }
        }
    }

    // 创建项目按钮点击事件处理：收集用户输入、验证、生成项目文件并保存
    private async void CreateButton_OnClick(object? sender, RoutedEventArgs e)
    {
        // 按钮为空直接返回，避免空引用异常
        if (_createButton is null)
            return;

        try
        {
            // 点击后立即禁用按钮，防止重复提交
            _createButton.IsEnabled = false;

            // 从界面控件收集所有用户输入的项目信息
            var projectName = this.FindControl<TextBox>("ProjectNameTextBox")?.Text ?? string.Empty;
            var beginPicker = this.FindControl<DatePicker>("ProjectBeginYearPicker");
            var beginDate = beginPicker?.SelectedDate;
            int beginYear = beginDate?.Year ?? DateTime.Now.Year; // 未选择日期则默认使用当前年份
            var projectTime = this.FindControl<TextBox>("ProjectTimeTextBox")?.Text ?? string.Empty;
            var projectBuildTime = this.FindControl<TextBox>("ProjectBuildTimeTextBox")?.Text ?? string.Empty;
            var discountRate = this.FindControl<TextBox>("DiscountRateTextBox")?.Text ?? string.Empty;
            var evaluationType = GetSelectedEvaluationType();
            var projectClasses = this.FindControl<ComboBox>("ProjectClassesComboBox")?.SelectedItem?.ToString() ?? string.Empty;
            var projectMathTemplate = this.FindControl<ComboBox>("ProjectMathTemplateComboBox")?.SelectedItem?.ToString() ?? string.Empty;

            // 对所有输入内容做去首尾空格处理，避免无效空白字符
            projectName = (projectName ?? "").Trim();
            projectTime = (projectTime ?? "").Trim();
            projectBuildTime = (projectBuildTime ?? "").Trim();
            discountRate = (discountRate ?? "").Trim();
            evaluationType = (evaluationType ?? "").Trim();
            projectClasses = (projectClasses ?? "").Trim();
            projectMathTemplate = (projectMathTemplate ?? "").Trim();

            // 转换选中的日期为本地时间格式
            DateTime? dateTimeValue = beginDate.HasValue ? beginDate.Value.LocalDateTime : (DateTime?)null;
            // 调用输入验证方法，检查所有输入是否符合格式要求
            if (!TryValidateInputs(projectName, dateTimeValue, projectTime, projectBuildTime, discountRate, evaluationType, projectClasses, projectMathTemplate, out var tip))
            {
                if (_statusText is not null)
                    _statusText.Text = tip; // 验证失败则显示错误提示
                return;
            }

            // 获取当前用户账号，和模板加载时保持一致
            var userAccount = (UserSession.Username ?? Environment.UserName ?? string.Empty).Trim();
            // 创建30秒的取消令牌源，防止异步操作长时间阻塞
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));

            // 检查模板缓存：如果当前选中的模板和缓存不一致，重新加载模板详情
            if (_cachedTemplateDetails is null || !string.Equals(_cachedTemplateKey, projectClasses + "\n" + projectMathTemplate + "\n" + userAccount, StringComparison.Ordinal))
            {
                try
                {
                    // 加载模板详情并更新缓存
                    _cachedTemplateDetails = await LoadTemplateDetailsAsync(userAccount, projectClasses, projectMathTemplate).ConfigureAwait(true);
                    _cachedTemplateKey = projectClasses + "\n" + projectMathTemplate + "\n" + userAccount;
                }
                catch
                {
                    // 加载失败则清空缓存，不影响后续流程
                    _cachedTemplateDetails = null;
                    _cachedTemplateKey = "";
                }
            }

            // 调用方法生成项目的JSON字符串，包含所有项目信息
            var json = await CreatProModels.CreateProjectJsonAsync(
                projectName,
                projectTime,
                projectBuildTime,
                beginYear.ToString(),
                userAccount,
                discountRate,
                evaluationType,
                projectClasses,
                projectMathTemplate).ConfigureAwait(true);

            // 获取用户选择的保存位置：本地还是服务器
            var saveLocal = this.FindControl<RadioButton>("SaveLocalRadio")?.IsChecked ?? true;
            string saveLocation = saveLocal ? "local" : "server";

            // 获取当前控件的顶层窗口，用于调用系统文件选择器
            var topLevel = TopLevel.GetTopLevel(this);
            // 调用保存方法，将JSON项目文件保存到选中的位置
            var savedResult = await SaveProjectJsonWithPathAsync(topLevel, json, saveLocation, userAccount, projectName).ConfigureAwait(true);
            if (!savedResult.ok)
                throw new Exception("保存操作返回失败"); // 保存失败抛出异常，进入catch块处理
            else
            {
                if (_statusText is not null)
                    _statusText.Text = "保存成功"; // 保存成功更新状态文本
            }

            // 将创建的项目信息同步到全局聊天流程，供后续页面使用
            try
            {
                var projectDoc = JsonDocument.Parse(json);
                var root = projectDoc.RootElement;
                if (root.TryGetProperty("项目信息", out var projectInfoElement))
                {
                    var projectInfo = new Dictionary<string, object>();
                    foreach (var property in projectInfoElement.EnumerateObject())
                    {
                        projectInfo[property.Name] = property.Value.ToString();
                    }
                    ChatProjectFlow.SetProjectInfo(projectInfo);
                }
            }
            catch (Exception ex)
            {
                // 解析项目信息失败不影响主流程，仅在状态文本后追加提示
                if (_statusText is not null)
                    _statusText.Text += $"（项目信息解析失败：{ex.Message}）";
            }

            // 项目保存成功后，通知全局流程并触发跳转
            if (savedResult.ok)
            {
                ChatProjectFlow.NotifyProjectCreated(projectName, json, savedResult.savedPath);
                ProjectCreated?.Invoke(projectName);
            }
        }
        catch (Exception ex)
        {
            // 所有异常统一处理，在状态文本显示错误信息
            if (_statusText is not null)
                _statusText.Text = "保存失败：" + ex.Message;
        }
        finally
        {
            // 无论成功失败，最后都重新启用创建按钮，允许用户再次操作
            _createButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// 验证用户输入的所有项目参数是否符合格式要求
    /// </summary>
    /// <param name="projectName">用户输入的项目名称</param>
    /// <param name="beginDate">用户选择的项目起始日期</param>
    /// <param name="projectTime">用户输入的项目计算期</param>
    /// <param name="projectBuildTime">用户输入的项目投资期</param>
    /// <param name="discountRate">用户输入的基准收益率</param>
    /// <param name="evaluationType">用户选中的评价类型</param>
    /// <param name="projectClasses">用户选中的项目类型</param>
    /// <param name="projectMathTemplate">用户选中的计算模板</param>
    /// <param name="tip">输出参数，验证失败时返回错误提示信息</param>
    /// <returns>验证通过返回true，验证失败返回false</returns>
    private bool TryValidateInputs(string projectName, DateTime? beginDate, string projectTime, string projectBuildTime, string discountRate, string evaluationType, string projectClasses, string projectMathTemplate, out string tip)
    {
        tip = string.Empty;

        // 验证项目名称非空
        if (string.IsNullOrEmpty(projectName))
        {
            tip = "请输入项目名称";
            return false;
        }

        // 验证项目计算期为正整数
        if (!int.TryParse(projectTime, out int time) || time <= 0)
        {
            tip = "请输入有效的项目计算期";
            return false;
        }

        // 验证项目投资期为正整数
        if (!int.TryParse(projectBuildTime, out int buildTime) || buildTime <= 0)
        {
            tip = "请输入有效的项目投资期";
            return false;
        }

        // 验证基准收益率为正小数
        if (!decimal.TryParse(discountRate, out decimal rate) || rate <= 0)
        {
            tip = "请输入有效的基准收益率";
            return false;
        }

        // 验证已选择评价类型
        if (string.IsNullOrEmpty(evaluationType))
        {
            tip = "请选择评价类型";
            return false;
        }

        // 验证已选择项目类型
        if (string.IsNullOrEmpty(projectClasses))
        {
            tip = "请选择项目类型";
            return false;
        }

        // 验证已选择计算模板
        if (string.IsNullOrEmpty(projectMathTemplate))
        {
            tip = "请选择计算模板";
            return false;
        }

        // 所有验证项通过
        return true;
    }

    /// <summary>
    /// 异步加载选中模板的详情数据（复用服务器 template-details 接口，与项目创建流程使用同一数据源）
    /// </summary>
    /// <param name="userAccount">当前登录用户的账号</param>
    /// <param name="projectClasses">选中的项目类型</param>
    /// <param name="projectMathTemplate">选中的计算模板名称</param>
    /// <returns>模板详情 JSON 字符串；加载失败时返回空字符串</returns>
    private async System.Threading.Tasks.Task<string> LoadTemplateDetailsAsync(string userAccount, string projectClasses, string projectMathTemplate)
    {
        try
        {
            var config = EconomicEvaluation.Client.Configuration.ConfigManager.Settings;
            var baseUri = EconomicEvaluation.Client.Configuration.ServerEndpointResolver.GetServerBaseUri(config);

            // 拼接模板详情请求路径，添加 URL 编码的查询参数避免特殊字符问题
            var path = EconomicEvaluation.Client.Configuration.ServerEndpointResolver.NormalizePath(config.AllTemplatePath, "/templates/template-details")
                       + "?username=" + Uri.EscapeDataString((userAccount ?? "").Trim())
                       + "&projectType=" + Uri.EscapeDataString(projectClasses ?? "")
                       + "&templateName=" + Uri.EscapeDataString(projectMathTemplate ?? "");

            using var client = new System.Net.Http.HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(20) };
            // 用户已登录时附加 Bearer 认证头
            if (!string.IsNullOrWhiteSpace(UserSession.Token))
            {
                client.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", UserSession.Token);
            }

            using var response = await client.GetAsync(path).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
                return string.Empty;

            return await response.Content.ReadAsStringAsync().ConfigureAwait(true);
        }
        catch
        {
            // 加载失败返回空字符串，调用方已有缓存清理逻辑兜底
            return string.Empty;
        }
    }
}
