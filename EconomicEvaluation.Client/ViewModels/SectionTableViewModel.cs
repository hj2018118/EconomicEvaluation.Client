using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EconomicEvaluation.Client.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using System.Threading.Tasks;

namespace EconomicEvaluation.Client.ViewModels;

public partial class SectionTableViewModel : TableViewModel
{
    // 当前绑定的项目文档实例，存储整个项目的所有数据，可为null表示未加载项目
    public ProjectDocument? _project;
    // 当前正在编辑的章节名称，记录当前UI展示的是哪个章节的内容，初始为空字符串
    private string _currentSectionName = "";
    // 用于显示当前选中项目计算公式的UI文本块，可为null表示控件尚未初始化
    private TextBlock? _formulaDisplay;
    // 重新计算所有项目数据时的异步回调函数，外部可订阅该事件实现项目保存等操作，可为null表示未设置回调
    public Func<Task>? OnRecalculateAsync;
    
    /// <summary>
    /// 通过项目名称匹配获取计算公式
    /// 计算公式存储在原始数据节点（投资成本、费用、效益）中，需要通过项目名称匹配获取
    /// 直接从"项目结果"同级的"投资成本"、"费用"、"效益"节点查找
    /// </summary>
    /// <param name="section">章节名称（可能是原始节点或项目结果节点）</param>
    /// <param name="itemName">项目名称</param>
    /// <returns>计算公式文本</returns>
    private string GetItemFormulaWithMatching(string section, string itemName)
    {
        // 检查项目文档实例是否为空，为空则直接返回项目未加载的提示
        if (_project == null)
            return "项目未加载";
        
        // 检查传入的项目名称是否为空或为默认的空标识，满足条件则返回当前项目为空的提示
        if (string.IsNullOrWhiteSpace(itemName) || itemName == "(空)")
            return "当前项目为空";
        
        // 初始化列表用于存储所有遍历到的有效项目，格式为"章节名称/项目名称"，用于后续找不到公式时的提示
        var foundItems = new List<string>();
        
        // 遍历三个固定的原始数据节点：投资成本、费用、效益，从这些节点中查找目标项目的公式
        foreach (var originalSection in new[] { "投资成本", "费用", "效益" })
        {
            // 第一次尝试：直接使用传入的项目名称从当前原始节点获取公式
            try
            {
                // 调用项目文档的方法获取指定节点、指定项目的公式
                var formula = _project.GetItemFormula(originalSection, itemName);
                // 输出调试日志，记录本次直接获取的路径和结果
                System.Diagnostics.Debug.WriteLine($"Direct get: {originalSection}/{itemName} -> '{formula}'");
                // 验证获取到的公式不为空且不是默认的空值标记"<>"，如果有效则直接返回该公式
                if (!string.IsNullOrWhiteSpace(formula) && formula != "<>")
                    return formula;
            }
            catch (Exception ex) 
            { 
                // 捕获直接获取过程中抛出的异常，输出错误日志并继续执行后续逻辑
                System.Diagnostics.Debug.WriteLine($"Direct get error: {ex.Message}");
            }
            
            // 第一次直接获取失败后，尝试获取当前原始节点下的所有项目名称，进行模糊匹配查找
            try
            {
                // 调用项目文档的方法获取当前原始节点下的所有项目名称列表
                var itemNames = _project.GetSectionItemNames(originalSection);
                // 遍历当前节点下的每一个项目名称
                foreach (var name in itemNames)
                {
                    // 将当前遍历到的项目添加到已找到项目列表中，格式为"原始节点名称/项目名称"
                    foundItems.Add($"{originalSection}/{name}");
                    
                    // 对项目名称做去首尾空白处理后，进行不区分大小写的匹配，判断是否和目标项目名称一致
                    if (string.Equals(name.Trim(), itemName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        // 匹配成功后，尝试从当前原始节点、匹配到的项目名称获取公式
                        try
                        {
                            var formula = _project.GetItemFormula(originalSection, name);
                            // 输出调试日志，记录本次匹配获取的路径和结果
                            System.Diagnostics.Debug.WriteLine($"Match get: {originalSection}/{name} -> '{formula}'");
                            // 验证公式有效性，有效则直接返回
                            if (!string.IsNullOrWhiteSpace(formula) && formula != "<>")
                                return formula;
                        }
                        catch (Exception ex) 
                        { 
                            // 捕获匹配获取过程中抛出的异常，输出错误日志，跳过当前项目继续查找
                            System.Diagnostics.Debug.WriteLine($"Match get error: {ex.Message}");
                            continue; 
                        }
                    }
                }
            }
            catch (Exception ex) 
            { 
                // 捕获获取当前节点所有项目名称时抛出的异常，输出错误日志，继续处理下一个原始节点
                System.Diagnostics.Debug.WriteLine($"GetSectionItemNames error: {ex.Message}");
            }
        }
        
        // 所有原始节点都遍历完成后仍未找到有效公式，判断是否有收集到任何项目
        if (foundItems.Count > 0)
        {
            // 拼接可用项目提示，最多显示前5个项目，超过5个则追加省略号和总数量
            var availableItems = string.Join(", ", foundItems.Take(5));
            if (foundItems.Count > 5)
                availableItems += $"...(共{foundItems.Count}个)";
            // 返回包含可用项目列表的未找到公式提示
            return $"未找到公式 [项目:{itemName}]。可用项目: {availableItems}";
        }
        
        // 没有收集到任何项目，返回基础的未找到公式提示
        return $"未找到公式 [项目:{itemName}]";
    }
    
    /// <summary>
    /// 根据章节名称获取对应的原始数据节点名称
    /// 计算公式存储在原始数据节点（投资成本、费用、效益）中，而不是在项目结果节点下
    /// </summary>
    /// <param name="section">章节名称</param>
    /// <returns>原始数据节点名称，如果无法映射则返回null</returns>
    private string? TryGetOriginalSection(string section)
    {
        // 检查输入的章节名称是否为空或仅包含空白字符
        if (string.IsNullOrWhiteSpace(section))
            // 如果是空的，直接返回null表示无法找到对应原始节点
            return null;
        
        // 对输入的章节名称去除首尾空白字符，统一格式方便后续匹配
        var sectionTrimmed = section.Trim();
        
        // 直接匹配原始节点名称
        if (new[] { "投资成本", "费用", "效益" }.Contains(sectionTrimmed))
            // 如果处理后的章节名称本身就是三个原始节点之一，直接返回该名称
            return sectionTrimmed;
        
        // 处理带前缀的情况，如"项目结果_投资成本"或"项目结果/投资成本"
        // 遍历三个原始节点名称，逐个尝试与输入的章节名称进行匹配
        foreach (var originalSection in new[] { "投资成本", "费用", "效益" })
        {
            // 判断处理后的章节名称是否包含原始节点名称，支持多种后缀格式：
            // 1. 直接以原始节点名称结尾（如"项目结果投资成本"）
            // 2. 以下划线加原始节点名称结尾（如"项目结果_投资成本"）
            // 3. 以斜杠加原始节点名称结尾（如"项目结果/投资成本"）
            // 4. 任意位置包含原始节点名称（兜底匹配，覆盖更多命名场景）
            if (sectionTrimmed.EndsWith(originalSection) || 
                sectionTrimmed.EndsWith($"_{originalSection}") ||
                sectionTrimmed.EndsWith($"/{originalSection}") ||
                sectionTrimmed.Contains(originalSection))
            {
                // 只要满足任一匹配条件，就返回对应的原始节点名称
                return originalSection;
            }
        }
        
        // 所有匹配条件都不满足，无法映射到任何原始节点，返回null
        return null;
    }

    /// <summary>
    /// 更新公式显示
    /// </summary>
    private void UpdateFormulaDisplay()
    {
        // 首先检查公式显示文本块控件是否已初始化
        if (_formulaDisplay == null)
        {
            // 控件未初始化时输出调试错误日志
            System.Diagnostics.Debug.WriteLine("Error: _formulaDisplay is null");
            // 终止后续执行，避免空引用异常
            return;
        }
        
        // 初始化选中项目名称为空字符串，用于存储当前下拉框选中的项目
        var selectedItem = "";
        // 检查项目下拉框控件是否已初始化
        if (itemCombo != null)
            // 下拉框存在时，获取当前选中项的字符串值，选中项为空则默认赋值为空字符串
            selectedItem = itemCombo.SelectedItem?.ToString() ?? "";
        
        // 输出调试日志，记录当前章节名称和选中的项目名称，方便排查问题
        System.Diagnostics.Debug.WriteLine($"UpdateFormulaDisplay - Section: {_currentSectionName}, Item: '{selectedItem}'");
        
        // 检查选中的项目名称是否为空，或者是默认的空项目标识"(空)"
        if (string.IsNullOrEmpty(selectedItem) || selectedItem == "(空)")
        {
            // 符合空项目条件时，给公式显示文本块赋值"当前项目为空"的提示
            _formulaDisplay.Text = "当前项目为空";
            // 终止后续公式获取逻辑
            return;
        }
        
        // 将公式获取逻辑包裹在try-catch块中，捕获过程中可能抛出的异常，避免程序崩溃
        try
        {
            // 调用匹配查询方法，根据当前章节名称和选中的项目名称获取对应的计算公式
            var formula = GetItemFormulaWithMatching(_currentSectionName, selectedItem);
            // 输出调试日志，记录查询到的公式结果
            System.Diagnostics.Debug.WriteLine($"Formula result: '{formula}'");
            // 将获取到的公式赋值给公式显示文本块，展示在界面上
            _formulaDisplay.Text = formula;
        }
        catch (Exception ex)
        {
            // 捕获获取公式过程中抛出的异常，输出错误日志记录异常信息
            System.Diagnostics.Debug.WriteLine($"Error getting formula: {ex.Message}");
            // 将异常信息拼接为用户友好的错误提示，显示在公式文本块中
            _formulaDisplay.Text = $"获取公式出错: {ex.Message}";
        }
    }
    
    // 声明项目选择下拉框的类级别成员变量，用于存储ComboBox控件实例，可为null表示控件未初始化
    private ComboBox? itemCombo;

    /// <summary>
    /// 显示项目章节编辑器，用于构建和渲染章节的参数编辑UI界面
    /// </summary>
    /// <param name="sectionName">当前要编辑的章节名称</param>
    /// <param name="description">章节的描述文本</param>
    public Border ShowProjectSectionEditor(string sectionName, string description)
    {
        // 将当前编辑的章节名称保存到类级别变量，供其他方法（如公式更新）使用
        _currentSectionName = sectionName;
        
        // 检查项目文档实例是否为空，若未加载项目则返回提示页面
        if (_project is null)
        {
            // 调用通用模块显示方法，提示用户先打开或创建项目
            return ShowModule(sectionName, "请先打开或创建项目文件。");
        }

        var resultSectionName = ResolveResultSectionName(sectionName);
        var items = ProjectResult.GetItemNames(_project, resultSectionName).ToList();
        // 如果两种方式都未获取到项目，添加默认的空项目标识，避免下拉框为空
        if (items.Count == 0)
            items.Add("(空)");

        // 创建本地的项目选择下拉框控件实例，配置基础属性
        var itemCombo = new ComboBox
        {
            // 设置下拉框的数据源为刚才获取的项目名称列表
            ItemsSource = items,
            // 设置下拉框最小宽度，确保显示效果统一
            MinWidth = 220,
            // 默认选中第一个项目，初始化时自动加载第一个项目的数据
            SelectedIndex = 0,
            // 禁止手动编辑下拉框内容，只能通过选择切换项目
            IsEditable = false
        };
        // 将本地创建的下拉框实例赋值给类级别成员，供其他方法访问
        this.itemCombo = itemCombo;

        // 创建状态文本块，用于显示计算状态等提示信息
        var statusText = new TextBlock
        {
            // 设置文本颜色为灰色，弱化提示信息的视觉权重
            Foreground = Brushes.Gray,
            // 开启文本自动换行，避免长文本溢出控件
            TextWrapping = TextWrapping.Wrap,
            // 设置较小的字体尺寸，符合状态提示的次要信息定位
            FontSize = 12
        };

        // 创建表格滚动容器，用于承载参数表格，支持滚动查看完整内容
        var tableScroll = new ScrollViewer
        {
            // 始终显示水平滚动条，确保宽表格可以左右滚动查看
            HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
            // 始终显示垂直滚动条，确保长表格可以上下滚动查看
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            // 设置内边距为0，避免滚动容器出现不必要的空白
            Padding = new Thickness(0, 0, 0, 0),
            // 开启边界裁剪，超出滚动容器的内容会被隐藏，避免溢出界面
            ClipToBounds = true,
            // 设置滚动容器背景为白色，与整体界面风格统一
            Background = Brushes.White,
            // 设置边框颜色为浅灰色，保持界面风格一致
            BorderBrush = Brushes.LightGray,
            // 设置边框厚度为0，隐藏滚动容器的边框
            BorderThickness = new Thickness(0)
        };

        // 创建重新计算按钮，用于触发全量数据重计算
        var recalcBtn = new Button 
        { 
            // 按钮显示的文本内容
            Content = "重新计算",
            // 按钮内的文本水平居中显示
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            // 设置按钮最小宽度，避免按钮过小影响点击体验
            MinWidth = 100,
            // 设置按钮背景色为道奇蓝，突出可交互性
            Background = Brushes.DodgerBlue,
            // 设置按钮文本颜色为白色，与蓝色背景形成对比，提升可读性
            Foreground = Brushes.White,
            // 设置按钮圆角半径，使按钮样式更柔和
            CornerRadius = new CornerRadius(6),
            // 设置按钮内边距，增加按钮的点击区域和视觉舒适度
            Padding = new Thickness(12, 6)
        };

        var displayYears = ProjectResult.GetYearsByParam(_project, resultSectionName);
        // 获取项目列表中的第一个项目作为默认加载项，若列表为空则用空字符串兜底
        var firstItem = items.FirstOrDefault() ?? "";

        // 定义更新表格的内部方法，根据选中的项目名称重新渲染参数表格
        void UpdateTable(string itemName)
        {
            // 空值检查，项目文档未加载时直接返回，避免空引用异常
            if (_project is null) return;
            // 调用构建参数表格的方法，将生成的表格设置为滚动容器的内容
            tableScroll.Content = BuildParameterResultTable(itemName, displayYears, sectionName, () => UpdateTable(itemName));
        }

        // 定义异步的全量刷新方法，用于重新计算所有项目数据并更新界面
        async void RefreshAll()
        {
            // 空值检查，项目文档未加载时直接返回
            if (_project is null) return;
            
            if (OnRecalculateAsync != null)
            {
                statusText.Text = "正在保存用户填写数值...";
                await OnRecalculateAsync();
            }

            // 更新状态文本，提示用户正在进行计算
            statusText.Text = "正在重新计算并写入项目结果...";
            ProjectResult.RecalculateAndSync(_project);
            // 获取当前下拉框选中的项目名称，若选中项为空则使用第一个项目兜底
            var selectedItem = itemCombo.SelectedItem?.ToString() ?? firstItem;
            // 用最新的计算结果更新表格数据
            UpdateTable(selectedItem);
            
            // 如果外部注册了重计算完成的回调函数，调用该回调（通常用于保存项目数据）
            if (OnRecalculateAsync != null)
            {
                statusText.Text = "计算完成，正在保存...";
                await OnRecalculateAsync();
            }
            
            statusText.Text = "已写入“项目结果”并保存";
            
            // 延迟2秒后清除状态文本，提升界面整洁度
            await System.Threading.Tasks.Task.Delay(2000).ContinueWith(t => 
            {
                // 将更新UI的操作提交到UI线程，避免跨线程操作UI引发异常
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    // 二次检查状态文本控件是否存在，避免空引用异常
                    if (statusText != null)
                        statusText.Text = "";
                });
            });
        }

        // 初始化时调用表格更新方法，加载第一个项目的参数数据
        UpdateTable(firstItem);

        // 为下拉框添加选中项变更事件处理，切换项目时更新表格和公式显示
        itemCombo.SelectionChanged += (_, __) =>
        {
            // 获取当前选中的项目名称，选中项为空时用空字符串兜底
            var selectedItem = itemCombo.SelectedItem?.ToString() ?? "";
            // 更新表格为当前选中项目的数据
            UpdateTable(selectedItem);
            // 同步更新公式显示，展示当前选中项目的计算公式
            UpdateFormulaDisplay();
        };

        // 为重新计算按钮绑定点击事件，点击时触发全量刷新逻辑
        recalcBtn.Click += (_, __) => RefreshAll();

        // 创建内部的 docking 面板，用于整体布局界面元素，最后一个子元素填充剩余空间
        var innerPanel = new DockPanel { LastChildFill = true };

        // 创建顶部栏网格布局，用于承载项目选择标签和下拉框
        var topBar = new Grid
        {
            // 定义三列布局：第一列自适应标签宽度，第二列自适应下拉框宽度，第三列填充剩余空间
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
            // 设置列之间的间距，避免控件挤在一起
            ColumnSpacing = 16,
            // 设置底部外边距，与下方内容保持间距
            Margin = new Thickness(0, 0, 0, 16)
        };
        
        // 创建"项目:"标签文本块，提示用户该控件用于选择项目
        var itemLabel = new TextBlock 
        { 
            // 标签显示的文本内容
            Text = "项目:", 
            // 标签文本在网格单元格内垂直居中
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            // 设置字体为半粗体，突出标签的提示性
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold
        };
        
        // 将标签控件定位到顶部栏网格的第0列
        Grid.SetColumn(itemLabel, 0);
        // 将项目下拉框定位到顶部栏网格的第1列
        Grid.SetColumn(itemCombo, 1);
        
        // 将标签添加到顶部栏网格的子元素集合中
        topBar.Children.Add(itemLabel);
        // 将项目下拉框添加到顶部栏网格的子元素集合中
        topBar.Children.Add(itemCombo);

        // 创建主内容区域网格布局，用于承载左侧按钮面板和右侧表格滚动容器
        var contentPanel = new Grid
        {
            // 定义两列布局：第一列自适应按钮面板宽度，第二列填充剩余空间给表格
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            // 设置列之间的间距，分隔功能区和内容区
            ColumnSpacing = 20
        };

        // 创建按钮面板的垂直栈面板，用于垂直排列按钮和公式面板
        var buttonPanel = new StackPanel { Spacing = 12 };
        // 将重新计算按钮添加到按钮面板的子元素集合中
        buttonPanel.Children.Add(recalcBtn);
        
        // 创建公式区域的标题文本块，提示用户下方是当前项目的计算公式
        var formulaTitle = new TextBlock
        {
            // 标题显示的文本内容
            Text = "当前公式:",
            // 设置字体为半粗体，突出标题的辨识度
            FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
            // 设置标题字体尺寸，略大于普通文本
            FontSize = 13,
            // 设置底部外边距，与下方的公式内容保持间距
            Margin = new Thickness(0, 0, 0, 4)
        };
        
        // 创建公式内容显示文本块，用于展示当前选中项目的计算公式
        var formulaDisplay = new TextBlock
        {
            // 开启文本自动换行，避免长公式溢出控件
            TextWrapping = TextWrapping.Wrap,
            // 设置公式文本的字体尺寸
            FontSize = 13,
            // 设置公式文本颜色为深蓝色，突出公式内容的特殊性
            Foreground = Brushes.DarkBlue,
            // 设置公式文本块的最大宽度，避免过长的公式撑大面板
            MaxWidth = 200
        };
        
        // 为公式内容创建滚动容器，公式过长时可滚动查看完整内容
        var formulaScrollViewer = new ScrollViewer
        {
            // 将公式文本块设置为滚动容器的内容
            Content = formulaDisplay,
            // 垂直滚动条自动显示，内容超出高度时才出现滚动条
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            // 禁用水平滚动条，公式通过自动换行适配宽度
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // 设置公式滚动容器的固定宽度
            Width = 230,
            // 设置公式滚动容器的固定高度
            Height = 300,
            // 设置内边距为0，避免滚动容器出现不必要的空白
            Padding = new Thickness(0)
        };
        
        // 创建公式面板的垂直栈面板，用于承载公式标题和滚动容器
        var formulaPanel = new StackPanel
        {
            // 设置公式面板的背景色为爱丽丝蓝，与主界面背景区分开
            Background = Brushes.AliceBlue,
            // 设置顶部外边距，与上方的重新计算按钮保持间距
            Margin = new Thickness(0, 12, 0, 0),
            // 设置面板最小高度，避免内容为空时面板过度压缩
            MinHeight = 60,
            // 面板的子元素集合，嵌套一层边框实现内边距
            Children =
            {
                new Border
                {
                    // 设置边框的内边距，让公式内容与面板边缘保持间距
                    Padding = new Thickness(8, 6),
                    // 边框内嵌套一个垂直栈面板，排列标题和滚动容器
                    Child = new StackPanel
                    {
                        // 设置面板内子元素的间距
                        Spacing = 4,
                        // 栈面板的子元素集合，包含公式标题和滚动容器
                        Children =
                        {
                            formulaTitle,
                            formulaScrollViewer
                        }
                    }
                }
            }
        };
        
        // 将本地创建的公式显示文本块赋值给类级别成员，供UpdateFormulaDisplay方法访问
        _formulaDisplay = formulaDisplay;
        // 将公式面板添加到左侧按钮面板的子元素集合中
        buttonPanel.Children.Add(formulaPanel);
        
        // 调用公式更新方法，初始化时显示第一个项目的计算公式
        UpdateFormulaDisplay();

        // 将左侧按钮面板定位到主内容网格的第0列
        Grid.SetColumn(buttonPanel, 0);
        // 将右侧表格滚动容器定位到主内容网格的第1列
        Grid.SetColumn(tableScroll, 1);
        
        // 将按钮面板添加到主内容网格的子元素集合中
        contentPanel.Children.Add(buttonPanel);
        // 将表格滚动容器添加到主内容网格的子元素集合中
        contentPanel.Children.Add(tableScroll);

        // 创建底部栏网格布局，用于承载当前章节信息和状态文本
        var bottomBar = new Grid
        {
            // 定义两列布局：第一列填充剩余空间，第二列自适应状态文本宽度
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            // 设置列之间的间距
            ColumnSpacing = 12,
            // 设置顶部外边距，与上方的主内容区域保持间距
            Margin = new Thickness(0, 16, 0, 0)
        };
        
        // 创建信息面板的水平栈面板，用于水平排列章节信息和状态文本
        var infoPanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        // 添加当前章节名称的文本块，显示用户正在编辑的章节
        infoPanel.Children.Add(new TextBlock { Text = $"当前章节: {sectionName}", Foreground = Brushes.Gray, FontSize = 12 });
        // 将状态文本添加到信息面板，显示计算状态
        infoPanel.Children.Add(statusText);
        
        // 将信息面板添加到底部栏网格的子元素集合中
        bottomBar.Children.Add(infoPanel);

        // 将顶部栏停靠在DockPanel的顶部，固定在界面上方
        DockPanel.SetDock(topBar, Dock.Top);
        // 将底部栏停靠在DockPanel的底部，固定在界面下方
        DockPanel.SetDock(bottomBar, Dock.Bottom);

        // 将顶部栏添加到DockPanel的子元素集合中
        innerPanel.Children.Add(topBar);
        // 将底部栏添加到DockPanel的子元素集合中
        innerPanel.Children.Add(bottomBar);
        // 将主内容面板添加到DockPanel的子元素集合中，填充中间剩余空间
        innerPanel.Children.Add(contentPanel);

        // 创建最外层的边框容器，包裹整个编辑器界面，作为返回值
        return new Border
        {
            // 设置容器背景为白色，与整体界面风格统一
            Background = Brushes.White,
            // 设置容器边框颜色为浅灰色，形成界面分割
            BorderBrush = Brushes.LightGray,
            // 设置容器边框厚度，显示细边框
            BorderThickness = new Thickness(1),
            // 设置容器的圆角半径，使界面风格更柔和
            CornerRadius = new CornerRadius(12),
            // 设置容器的内边距，让内部内容与边框保持间距
            Padding = new Thickness(20),
            // 将之前构建的DockPanel设置为容器的子元素
            Child = innerPanel,
            // 设置容器的外边距，与页面其他元素保持间距
            Margin = new Thickness(8)
        };
    }

    /// <summary>
    /// 构建参数与计算结果表格，返回可直接渲染的Avalonia控件
    /// </summary>
    /// <param name="itemName">当前要展示的项目名称</param>
    /// <param name="displayYears">要显示的年度列表</param>
    /// <param name="sectionName">章节名称</param>
    /// <param name="refreshTableAction">刷新表格的方法</param>
    /// <returns>包装完成的表格控件</returns>
    Control BuildParameterResultTable(string itemName, IReadOnlyList<string> displayYears, string sectionName, Action refreshTableAction)
    {
        if (_project is null)
            return new TextBlock { Text = "请先打开或创建项目文件。", Foreground = Brushes.Red };

        static string DisplayCell(string? s)
        {
            var t = (s ?? "").Trim();
            return t == "<>" ? "" : t;
        }

        // 获取参数名称 - 一次性获取，避免重复循环
        List<string> paramNames = GetParameterNames(sectionName, itemName);
        if (paramNames.Count == 0)
        {
            return new TextBlock { Text = $"当前项目 \"{itemName}\" 暂无参数数据。", Foreground = Brushes.Gray, Padding = new Thickness(16) };
        }

        // 获取单位列表
        var units = ProjectResult.GetUnits(_project, ResolveResultSectionName(sectionName), itemName);

        // 性能优化：减少浏览器环境下的数据量
        var isBrowser = System.OperatingSystem.IsBrowser();
        if (isBrowser && displayYears.Count * Math.Max(1, paramNames.Count) > 250)
        {
            var y = displayYears.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(y))
                displayYears = new[] { y };
        }

        // 预加载所有数据，避免在循环中重复调用
        var allParams = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        foreach (var year in displayYears)
        {
            allParams[year] = GetParametersForYear(sectionName, itemName, year);
        }

        var grid = new Grid
        {
            ColumnSpacing = 0,
            RowSpacing = 0
        };

        var cols = 2 + displayYears.Count;  // 参数 + 单位 + 年份
        var colDefs = new List<string> { "240", "80" };  // 第一列：参数名，第二列：单位
        colDefs.AddRange(Enumerable.Repeat("140", displayYears.Count));
        grid.ColumnDefinitions = new ColumnDefinitions(string.Join(",", colDefs));

        var rows = 1 + paramNames.Count + 2;  // 表头 + 参数 + 合计 + 计算结果
        grid.RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", rows)));

        Border WrapCell(Control content, bool header, bool isUnitCol = false)
        {
            return new Border
            {
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(0, 0, 1, 1),
                Background = header ? Brushes.LightGray : Brushes.White,
                Padding = new Thickness(isUnitCol ? 4 : 10, 8),
                Child = content
            };
        }

        void AddCell(int r, int c, Control content, bool header, bool isUnitCol = false)
        {
            var cell = WrapCell(content, header, isUnitCol);
            grid.Children.Add(cell);
            Grid.SetRow(cell, r);
            Grid.SetColumn(cell, c);
        }

        // 添加表头
        AddCell(0, 0, new TextBlock { Text = "参数", FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, header: true);
        AddCell(0, 1, new TextBlock { Text = "单位", FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, header: true, isUnitCol: true);
        for (var c = 0; c < displayYears.Count; c++)
            AddCell(0, c + 2, new TextBlock { Text = displayYears[c], FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, header: true);

        // 添加参数行
        for (var r = 0; r < paramNames.Count; r++)
        {
            var pName = paramNames[r];
            var unit = r < units.Count ? units[r] : "";
            
            // 参数名
            AddCell(r + 1, 0, new TextBlock { Text = pName, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center }, header: false);
            
            // 单位列
            var unitLabel = new TextBlock 
            { 
                Text = unit,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, 
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.Gray,
                FontSize = 12
            };
            AddCell(r + 1, 1, unitLabel, header: false, isUnitCol: true);

            // 年度数据
            for (var c = 0; c < displayYears.Count; c++)
            {
                var year = displayYears[c];
                var current = allParams.TryGetValue(year, out var p) ? p : new Dictionary<string, string>();
                var value = current.TryGetValue(pName, out var v) ? v : "";
                
                var tb = CreateTextBox(value, pName, itemName, year, sectionName, displayYears.ToList(), refreshTableAction);
                AddCell(r + 1, c + 2, tb, header: false);
            }
        }

        // 添加计算结果行（取消绿色填充）
        var resultRow = 1 + paramNames.Count;
        AddCell(resultRow, 0, new TextBlock { Text = "计算结果", FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, header: true);
        AddCell(resultRow, 1, new TextBlock { Text = "", FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, header: true, isUnitCol: true);
        
        for (var c = 0; c < displayYears.Count; c++)
        {
            var year = displayYears[c];
            var result = GetItemResultValue(sectionName, itemName, year);
            
            AddCell(resultRow, c + 2, new TextBlock 
            { 
                Text = DisplayCell(result), 
                TextWrapping = TextWrapping.Wrap, 
                FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.SemiBold,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            }, header: true);
        }

        // 将 Grid 包装在 Border 中，确保内容不被滚动条遮挡
        var tableContainer = new Border
        {
            Padding = new Thickness(4, 4, 16, 16),
            Child = grid
        };

        return tableContainer;
    }

    // 辅助方法：获取参数名称
    private List<string> GetParameterNames(string sectionName, string itemName)
    {
        if (_project == null)
            return new List<string>();
        return ProjectResult.GetParameterNames(_project, ResolveResultSectionName(sectionName), itemName).ToList();
    }

    // 辅助方法：获取某一年的所有参数
    private IReadOnlyDictionary<string, string> GetParametersForYear(string sectionName, string itemName, string year)
    {
        if (_project == null)
            return new Dictionary<string, string>();
        return ProjectResult.GetParameters(_project, ResolveResultSectionName(sectionName), itemName, year);
    }

    // 辅助方法：获取计算结果
    private string GetItemResultValue(string sectionName, string itemName, string year)
    {
        if (_project == null)
            return "";
        return ProjectResult.GetItemDisplayValue(_project, ResolveResultSectionName(sectionName), itemName, year);
    }

    private string ResolveResultSectionName(string sectionName)
    {
        if (string.IsNullOrWhiteSpace(sectionName))
            return "";

        return TryGetOriginalSection(sectionName) ?? sectionName.Trim();
    }

    // 辅助方法：创建TextBox
    private TextBox CreateTextBox(string value, string pName, string itemName, string year, string sectionName, List<string> displayYears, Action refreshTableAction)
    {
        static string DisplayCell(string? s)
        {
            var t = (s ?? "").Trim();
            return t == "<>" ? "" : t;
        }

        static bool TryNormalizeNumber(string? raw, out string normalized)
        {
            normalized = "";
            var s = (raw ?? "").Trim();
            if (string.IsNullOrWhiteSpace(s))
                return true;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ||
                double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out v))
            {
                normalized = v.ToString("0.###############", CultureInfo.InvariantCulture);
                return true;
            }
            return false;
        }

        var tb = new TextBox
        {
            Text = DisplayCell(value),
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 36,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent
        };
        
        // 创建右键菜单
        var contextMenu = new ContextMenu();
        
        // 创建ViewModel
        var menuVm = new TableCellContextMenuViewModel();
        if (_project != null)
        {
            menuVm.Initialize(_project, sectionName, itemName, pName, year, displayYears, refreshTableAction);
        }
        
        // 添加菜单项
        var copyItem = new MenuItem { Header = "复制整行" };
        copyItem.Click += (_, _) => menuVm.CopyRowCommand.Execute(null);
        contextMenu.Items.Add(copyItem);
        
        contextMenu.Items.Add(new Separator());
        
        var constantFillItem = new MenuItem { Header = "等值填充..." };
        constantFillItem.Click += async (_, _) => await menuVm.OpenConstantFillDialogCommand.ExecuteAsync(null);
        contextMenu.Items.Add(constantFillItem);
        
        var arithmeticFillItem = new MenuItem { Header = "差值填充..." };
        arithmeticFillItem.Click += async (_, _) => await menuVm.OpenArithmeticFillDialogCommand.ExecuteAsync(null);
        contextMenu.Items.Add(arithmeticFillItem);
        
        var geometricFillItem = new MenuItem { Header = "等比数列填充..." };
        geometricFillItem.Click += async (_, _) => await menuVm.OpenGeometricFillDialogCommand.ExecuteAsync(null);
        contextMenu.Items.Add(geometricFillItem);
        
        var interpolationFillItem = new MenuItem { Header = "插值填充..." };
        interpolationFillItem.Click += async (_, _) => await menuVm.OpenInterpolationFillDialogCommand.ExecuteAsync(null);
        contextMenu.Items.Add(interpolationFillItem);
        
        var intervalFillItem = new MenuItem { Header = "等间隔/间断填充..." };
        intervalFillItem.Click += async (_, _) => await menuVm.OpenIntervalFillDialogCommand.ExecuteAsync(null);
        contextMenu.Items.Add(intervalFillItem);
        
        contextMenu.Items.Add(new Separator());
        
        var pasteItem = new MenuItem { Header = "粘贴" };
        pasteItem.Click += (_, _) => menuVm.PasteRowCommand.Execute(null);
        pasteItem.IsEnabled = TableCellContextMenuViewModel.CopyRowData != null;
        contextMenu.Items.Add(pasteItem);
        
        tb.ContextMenu = contextMenu;
        
        var lastValid = tb.Text ?? "";
        tb.GotFocus += (_, _) => 
        { 
            lastValid = tb.Text ?? "";
            tb.Background = Brushes.LightYellow;
        };
        tb.LostFocus += (_, _) =>
        {
            tb.Background = Brushes.Transparent;
            if (_project is null)
                return;
            
            if (!TryNormalizeNumber(tb.Text, out var normalized))
            {
                tb.Text = lastValid;
                return;
            }
            
            tb.Text = normalized;
            
            if (!string.IsNullOrEmpty(sectionName))
            {
                _project.TrySetParameter(sectionName, itemName, year, pName, tb.Text ?? "");
            }
            else
            {
                foreach (var possibleSection in new[] { "投资成本", "费用", "效益" })
                {
                    try
                    {
                        _project.TrySetParameter(possibleSection, itemName, year, pName, tb.Text ?? "");
                        break;
                    }
                    catch { /* 忽略 */ }
                }
            }
            _project.RecalculateAll();
        };
        
        return tb;
    }

    /// <summary>
    /// 显示通用模块提示界面，用于展示错误、提示等简单信息页面
    /// </summary>
    /// <param name="title">模块标题</param>
    /// <param name="description">模块描述文本</param>
    public Border ShowModule(string title, string description)
    {
        return new Border
        {
            Background = Brushes.White,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(24),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12,
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 10,
                        Children =
                        {
                            new TextBlock { Text = title, FontSize = 24, FontWeight = OperatingSystem.IsBrowser() ? FontWeight.Normal : FontWeight.Black },
                            new TextBlock { Text = description, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, FontSize = 14 }
                        }
                    }
                }
            }
        };
    }
}
