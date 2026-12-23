using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.ViewModels;

public partial class TableCellContextMenuViewModel : ViewModelBase
{
    // 静态存储复制的行数据，支持跨实例粘贴，结构为：参数名->年份->参数值
    public static Dictionary<string, Dictionary<string, string>>? CopyRowData { get; private set; }

    // 绑定当前单元格的参数名称，MVVM自动生成属性
    [ObservableProperty]
    private string _parameterName = string.Empty;

    // 绑定当前单元格所属的年份
    [ObservableProperty]
    private string _year = string.Empty;

    // 绑定当前单元格所在的板块名称
    [ObservableProperty]
    private string _sectionName = string.Empty;

    // 绑定当前单元格所在的项目条目名称
    [ObservableProperty]
    private string _itemName = string.Empty;

    // 绑定表格中所有可用的年份列表，用于遍历整行数据
    [ObservableProperty]
    private List<string> _yearsList = new();

    // 存储当前操作的项目文档实例，所有参数修改都作用于该对象
    private ProjectDocument? _project;
    // 存储表格刷新回调方法，修改参数后调用该方法刷新界面显示
    private Action? _refreshTableAction;

    // 视图模型默认构造函数
    public TableCellContextMenuViewModel()
    {
    }

    // 初始化视图模型的核心数据，绑定上下文菜单所需的所有参数和回调
    public void Initialize(ProjectDocument project, string sectionName, string itemName, 
        string parameterName, string year, List<string> yearsList, Action refreshTableAction)
    {
        _project = project;
        SectionName = sectionName;
        ItemName = itemName;
        ParameterName = parameterName;
        Year = year;
        YearsList = yearsList;
        _refreshTableAction = refreshTableAction;
    }

    // 复制行命令：将当前参数所有年份的值存入静态变量，供后续粘贴使用
    [RelayCommand]
    private void CopyRow()
    {
        // 项目为空或参数名称为空时，终止操作
        if (_project == null || string.IsNullOrEmpty(ParameterName))
            return;

        // 初始化静态存储变量，创建新的字典存储本次复制的数据
        CopyRowData = new Dictionary<string, Dictionary<string, string>>();
        var paramData = new Dictionary<string, string>();

        // 遍历所有年份，收集当前参数在每个年份的值
        foreach (var y in YearsList)
        {
            // 从项目文档中获取对应板块、条目、年份下的所有参数
            var paramValues = _project.GetParameters(SectionName, ItemName, y);
            // 如果当前参数存在值，存入临时字典
            if (paramValues.TryGetValue(ParameterName, out var value))
            {
                paramData[y] = value;
            }
        }

        // 将收集到的当前参数的所有年份值存入静态复制数据中
        CopyRowData[ParameterName] = paramData;
    }

    // 粘贴行命令：将之前复制的行数据粘贴到当前参数的对应年份中
    [RelayCommand]
    private void PasteRow()
    {
        // 项目为空、无复制数据、或复制数据中不包含当前参数时，终止操作
        if (_project == null || CopyRowData == null || !CopyRowData.ContainsKey(ParameterName))
            return;

        // 获取之前复制的当前参数的所有年份值
        var paramData = CopyRowData[ParameterName];
        // 遍历复制的所有年份-值对
        foreach (var kvp in paramData)
        {
            // 如果当前表格的年份列表包含该年份，才执行粘贴（避免年份不匹配）
            if (YearsList.Contains(kvp.Key))
            {
                // 将值写入项目文档的对应位置
                _project.TrySetParameter(SectionName, ItemName, kvp.Key, ParameterName, kvp.Value);
            }
        }

        // 重新计算项目所有依赖值，刷新表格显示
        _project.RecalculateAll();
        _refreshTableAction?.Invoke();
    }

    // 打开常数填充对话框命令：为选中年份范围填充统一的数值
    [RelayCommand]
    private async Task OpenConstantFillDialog()
    {
        // 项目为空时终止操作
        if (_project == null) return;

        // 获取应用程序主窗口，作为对话框的父窗口
        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        // 创建常数填充对话框的视图模型和窗口实例
        var vm = new ConstantFillDialogViewModel(YearsList, Year);
        var dialog = new ConstantFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        // 显示对话框并等待用户确认（返回true表示用户点击了确认）
        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            // 常数填充确认后，打开四舍五入设置对话框
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            // 如果四舍五入对话框也确认，执行常数填充逻辑
            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyConstantFill(vm.GetFillValue(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    // 打开等差数列填充对话框命令：为选中年份范围填充按固定差值递增/递减的数值
    [RelayCommand]
    private async Task OpenArithmeticFillDialog()
    {
        // 项目为空时终止操作
        if (_project == null) return;

        // 获取应用程序主窗口，作为对话框的父窗口
        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        // 创建等差数列填充对话框的视图模型和窗口实例
        var vm = new ArithmeticFillDialogViewModel(YearsList, Year);
        var dialog = new ArithmeticFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        // 显示对话框并等待用户确认
        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            // 等差填充确认后，打开四舍五入设置对话框
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            // 如果四舍五入对话框也确认，执行等差数列填充逻辑
            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyArithmeticFill(vm.GetStartValue(), vm.GetDifference(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    // 等比数列填充对话框命令：为选中年份范围填充按固定比例递增/递减的数值
    [RelayCommand]
    private async Task OpenGeometricFillDialog()
    {
        // 项目为空时终止操作
        if (_project == null) return;

        // 获取应用程序主窗口，作为对话框的父窗口
        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        // 创建等比数列填充对话框的视图模型和窗口实例
        var vm = new GeometricFillDialogViewModel(YearsList, Year);
        var dialog = new GeometricFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        // 显示对话框并等待用户确认
        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            // 等比填充确认后，打开四舍五入设置对话框
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            // 如果四舍五入对话框也确认，执行等比数列填充逻辑
            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyGeometricFill(vm.GetStartValue(), vm.GetRatio(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    // 线性插值填充对话框命令：为选中年份范围填充首尾值之间的线性递增数值
    [RelayCommand]
    private async Task OpenInterpolationFillDialog()
    {
        // 项目为空时终止操作
        if (_project == null) return;

        // 获取应用程序主窗口，作为对话框的父窗口
        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        // 创建线性插值填充对话框的视图模型，传入项目及位置参数供对话框读取初始值
        var vm = new InterpolationFillDialogViewModel(YearsList, Year, _project, SectionName, ItemName, ParameterName);
        var dialog = new InterpolationFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        // 显示对话框并等待用户确认
        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            // 插值填充确认后，打开四舍五入设置对话框
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            // 如果四舍五入对话框也确认，执行线性插值填充逻辑
            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyInterpolationFill(vm.GetStartValue(), vm.GetEndValue(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    // 等间隔/间断填充对话框命令：按"填N个、跳M个"的间隔规律填充，跳过位置可等差/等比推算或留空
    [RelayCommand]
    private async Task OpenIntervalFillDialog()
    {
        // 项目为空时终止操作
        if (_project == null) return;

        // 获取应用程序主窗口，作为对话框的父窗口
        var mainWindow = GetMainWindow();
        if (mainWindow == null) return;

        // 创建等间隔填充对话框的视图模型和窗口实例，传入项目及位置参数供对话框读取起始值
        var vm = new IntervalFillDialogViewModel(YearsList, Year, _project, SectionName, ItemName, ParameterName);
        var dialog = new IntervalFillDialog
        {
            DataContext = vm,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        // 显示对话框并等待用户确认
        if (await dialog.ShowDialog<bool>(mainWindow))
        {
            // 等间隔填充确认后，打开四舍五入设置对话框
            var roundVm = new RoundDialogViewModel();
            var roundDialog = new RoundDialog
            {
                DataContext = roundVm,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            // 如果四舍五入对话框也确认，执行等间隔填充逻辑
            if (await roundDialog.ShowDialog<bool>(mainWindow))
            {
                ApplyIntervalFill(vm.GetFillCount(), vm.GetSkipCount(), vm.GetStartValue(), vm.GetStepValue(), vm.GetSkipMode(), vm.GetSkipFirst(), vm.StartYear, vm.EndYear, roundVm.RoundToInteger);
            }
        }
    }

    /// <summary>
    /// 获取应用程序的主窗口实例，用于作为对话框的父窗口
    /// </summary>
    /// <returns>返回主窗口对象，若获取失败则返回null</returns>
    private Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow;
        }

        if (Application.Current?.ApplicationLifetime is ISingleViewApplicationLifetime singleViewLifetime)
        {
            var top = TopLevel.GetTopLevel(singleViewLifetime.MainView);
            if (top is Window win)
                return win;
        }

        return null;
    }

    /// <summary>
    /// 应用常数填充逻辑：为指定年份范围内的所有单元格填充统一数值
    /// </summary>
    /// <param name="fillValue">要填充的常数值</param>
    /// <param name="startYear">填充起始年份</param>
    /// <param name="endYear">填充结束年份</param>
    /// <param name="roundToInteger">是否将数值四舍五入为整数</param>
    private void ApplyConstantFill(double fillValue, string startYear, string endYear, bool roundToInteger)
    {
        // 若项目实例为空，直接终止操作
        if (_project == null) return;

        // 在年份列表中查找起始年份的索引位置
        var startIndex = YearsList.IndexOf(startYear);
        // 在年份列表中查找结束年份的索引位置
        var endIndex = YearsList.IndexOf(endYear);
        // 若两个年份索引都无效（小于0表示未找到），终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算年份范围的最小索引，处理起始年大于结束年的反向选择情况
        var minIndex = Math.Min(startIndex, endIndex);
        // 计算年份范围的最大索引，处理起始年大于结束年的反向选择情况
        var maxIndex = Math.Max(startIndex, endIndex);

        // 遍历最小索引到最大索引之间的所有年份
        for (int i = minIndex; i <= maxIndex; i++)
        {
            // 根据四舍五入要求格式化数值为字符串
            var formattedValue = FormatValue(fillValue, roundToInteger);
            // 将格式化后的数值写入项目文档中对应板块、条目、年份的参数位置
            _project.TrySetParameter(SectionName, ItemName, YearsList[i], ParameterName, formattedValue);
        }

        // 重新计算项目中所有依赖参数的值
        _project.RecalculateAll();
        // 调用表格刷新回调，更新界面显示
        _refreshTableAction?.Invoke();
    }

    /// <summary>
    /// 应用等差数列填充逻辑：为指定年份范围内的单元格填充按固定差值递增/递减的数值
    /// </summary>
    /// <param name="startValue">起始数值</param>
    /// <param name="difference">相邻年份的数值差值（步长）</param>
    /// <param name="startYear">填充起始年份</param>
    /// <param name="endYear">填充结束年份</param>
    /// <param name="roundToInteger">是否将数值四舍五入为整数</param>
    private void ApplyArithmeticFill(double startValue, double difference, string startYear, string endYear, bool roundToInteger)
    {
        // 若项目实例为空，直接终止操作
        if (_project == null) return;

        // 在年份列表中查找起始年份的索引位置
        var startIndex = YearsList.IndexOf(startYear);
        // 在年份列表中查找结束年份的索引位置
        var endIndex = YearsList.IndexOf(endYear);
        // 若两个年份索引都无效，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算年份范围的最小索引，处理反向选择情况
        var minIndex = Math.Min(startIndex, endIndex);
        // 计算年份范围的最大索引，处理反向选择情况
        var maxIndex = Math.Max(startIndex, endIndex);

        // 初始化当前填充值为起始值
        var currentValue = startValue;
        // 确定实际步长：如果起始索引小于等于结束索引，使用原差值；否则取反差值适配反向遍历
        var step = startIndex <= endIndex ? difference : -difference;

        // 遍历所有需要填充的年份索引
        for (int i = minIndex; i <= maxIndex; i++)
        {
            // 根据四舍五入要求格式化当前数值为字符串
            var formattedValue = FormatValue(currentValue, roundToInteger);
            // 将格式化后的数值写入项目文档对应位置
            _project.TrySetParameter(SectionName, ItemName, YearsList[i], ParameterName, formattedValue);
            // 为下一个年份的数值累加步长
            currentValue += step;
        }

        // 重新计算项目所有依赖值
        _project.RecalculateAll();
        // 刷新表格界面显示
        _refreshTableAction?.Invoke();
    }

    /// <summary>
    /// 应用等比数列填充逻辑：为指定年份范围内的单元格填充按固定比例递增/递减的数值
    /// </summary>
    /// <param name="startValue">起始数值</param>
    /// <param name="ratio">相邻年份的数值比例（公比）</param>
    /// <param name="startYear">填充起始年份</param>
    /// <param name="endYear">填充结束年份</param>
    /// <param name="roundToInteger">是否将数值四舍五入为整数</param>
    private void ApplyGeometricFill(double startValue, double ratio, string startYear, string endYear, bool roundToInteger)
    {
        // 若项目实例为空，直接终止操作
        if (_project == null) return;

        // 在年份列表中查找起始年份的索引位置
        var startIndex = YearsList.IndexOf(startYear);
        // 在年份列表中查找结束年份的索引位置
        var endIndex = YearsList.IndexOf(endYear);
        // 若两个年份索引都无效，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算年份范围的最小索引，处理反向选择情况
        var minIndex = Math.Min(startIndex, endIndex);
        // 计算年份范围的最大索引，处理反向选择情况
        var maxIndex = Math.Max(startIndex, endIndex);

        // 初始化当前填充值为起始值
        var currentValue = startValue;
        // 确定实际使用的比例：如果起始索引小于等于结束索引，使用原比例；反向选择时取倒数，避免除0错误
        var ratioToUse = startIndex <= endIndex ? ratio : (ratio != 0 ? 1 / ratio : 1);

        // 遍历所有需要填充的年份索引
        for (int i = minIndex; i <= maxIndex; i++)
        {
            // 根据四舍五入要求格式化当前数值为字符串
            var formattedValue = FormatValue(currentValue, roundToInteger);
            // 将格式化后的数值写入项目文档对应位置
            _project.TrySetParameter(SectionName, ItemName, YearsList[i], ParameterName, formattedValue);
            // 为下一个年份的数值乘以比例
            currentValue *= ratioToUse;
        }

        // 重新计算项目所有依赖值
        _project.RecalculateAll();
        // 刷新表格界面显示
        _refreshTableAction?.Invoke();
    }

    /// <summary>
    /// 应用线性插值填充逻辑：在首尾数值之间生成线性递增的数值，填充指定年份范围
    /// </summary>
    /// <param name="startValue">起始数值</param>
    /// <param name="endValue">结束数值</param>
    /// <param name="startYear">填充起始年份</param>
    /// <param name="endYear">填充结束年份</param>
    /// <param name="roundToInteger">是否将数值四舍五入为整数</param>
    private void ApplyInterpolationFill(double startValue, double endValue, string startYear, string endYear, bool roundToInteger)
    {
        // 若项目实例为空，直接终止操作
        if (_project == null) return;

        // 在年份列表中查找起始年份的索引位置
        var startIndex = YearsList.IndexOf(startYear);
        // 在年份列表中查找结束年份的索引位置
        var endIndex = YearsList.IndexOf(endYear);
        // 若两个年份索引都无效，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算年份范围的最小索引，处理反向选择情况
        var minIndex = Math.Min(startIndex, endIndex);
        // 计算年份范围的最大索引，处理反向选择情况
        var maxIndex = Math.Max(startIndex, endIndex);
        // 计算总间隔步数，即需要填充的年份区间长度
        var steps = maxIndex - minIndex;

        // 若步数小于等于0（只有一个年份或无效范围），终止操作
        if (steps <= 0) return;

        // 确定实际的首尾数值：如果起始索引小于等于结束索引，使用输入的起始值；否则交换首尾值适配反向遍历
        var startVal = startIndex <= endIndex ? startValue : endValue;
        // 确定实际的结束数值，同上处理反向选择情况
        var endVal = startIndex <= endIndex ? endValue : startValue;
        // 计算每一步的数值增量，即总差值除以总步数得到线性步长
        var increment = (endVal - startVal) / steps;

        // 遍历所有步数，依次填充数值
        for (int i = 0; i <= steps; i++)
        {
            // 计算当前年份的插值数值
            var value = startVal + increment * i;
            // 根据四舍五入要求格式化当前数值为字符串
            var formattedValue = FormatValue(value, roundToInteger);
            // 将格式化后的数值写入项目文档对应位置（从最小索引开始依次填充）
            _project.TrySetParameter(SectionName, ItemName, YearsList[minIndex + i], ParameterName, formattedValue);
        }

        // 重新计算项目所有依赖值
        _project.RecalculateAll();
        // 刷新表格界面显示
        _refreshTableAction?.Invoke();
    }
    /// <summary>
    /// 应用等间隔/间断填充逻辑：按"填N个、间隔M个"的循环规律填充年份范围。
    /// 等差/等比数列在所有年份上连续推算（间隔位同样消耗一个数列值，间隔不影响数列的推算），
    /// 填写位置写入当前数列值，间隔位置不落值（留空）。
    /// 起始方式决定循环从填写开始（先填后跳）还是从间隔开始（先跳后填）
    /// </summary>
    /// <param name="fillCount">每轮填写的单元格个数</param>
    /// <param name="skipCount">每轮间隔（跳过）的单元格个数</param>
    /// <param name="startValue">数列起始值</param>
    /// <param name="stepValue">等差数列的公差或等比数列的公比</param>
    /// <param name="sequenceType">数列类型（等差/等比）</param>
    /// <param name="skipFirst">是否先跳后填（false表示先填后跳）</param>
    /// <param name="startYear">填充起始年份</param>
    /// <param name="endYear">填充结束年份</param>
    /// <param name="roundToInteger">是否将数值四舍五入为整数</param>
    private void ApplyIntervalFill(int fillCount, int skipCount, double startValue, double stepValue,
        IntervalSkipMode sequenceType, bool skipFirst, string startYear, string endYear, bool roundToInteger)
    {
        // 若项目实例为空或填写个数无效，直接终止操作
        if (_project == null || fillCount < 1) return;

        // 在年份列表中查找起始年份和结束年份的索引位置
        var startIndex = YearsList.IndexOf(startYear);
        var endIndex = YearsList.IndexOf(endYear);
        // 若两个年份索引都无效，终止操作
        if (startIndex < 0 || endIndex < 0) return;

        // 计算年份范围的最小索引，处理反向选择情况
        var minIndex = Math.Min(startIndex, endIndex);
        // 计算年份范围的最大索引，处理反向选择情况
        var maxIndex = Math.Max(startIndex, endIndex);

        // 一轮循环的总长度 = 填写个数 + 间隔个数
        var cycle = fillCount + skipCount;
        // 是否正向遍历（起始年索引不大于结束年索引）
        var forward = startIndex <= endIndex;
        // 等差步长：反向遍历时取反差值适配方向
        var step = forward ? stepValue : -stepValue;
        // 等比公比：反向遍历时取倒数，避免除0错误
        var ratio = forward ? stepValue : (stepValue != 0 ? 1 / stepValue : 1);
        // 是否按等比数列推算，否则按等差数列推算
        var useGeometric = sequenceType == IntervalSkipMode.Geometric;

        // 初始化当前数列值为起始值
        var currentValue = startValue;

        // 遍历年份范围内的所有位置：数列在每个位置都连续推进，间隔位只清空不落值
        for (int offset = 0; offset <= maxIndex - minIndex; offset++)
        {
            // 先填后跳：每轮前fillCount个为填写位；先跳后填：每轮后fillCount个为填写位（前skipCount个为间隔位）
            var posInCycle = offset % cycle;
            var isFillPosition = skipFirst ? posInCycle >= skipCount : posInCycle < fillCount;

            string cellValue;
            if (isFillPosition)
            {
                // 填写位置：写入当前数列值
                cellValue = FormatValue(currentValue, roundToInteger);
            }
            else
            {
                // 间隔位置：不落值，写入空字符串清空该单元格
                cellValue = string.Empty;
            }
            _project.TrySetParameter(SectionName, ItemName, YearsList[minIndex + offset], ParameterName, cellValue);

            // 数列在每个位置都推进一格：等差累加步长，等比乘以公比
            if (useGeometric) currentValue *= ratio;
            else currentValue += step;
        }

        // 重新计算项目所有依赖值
        _project.RecalculateAll();
        // 调用表格刷新回调，更新界面显示
        _refreshTableAction?.Invoke();
    }

    /// <summary>
    /// 格式化数值为字符串，根据四舍五入设置处理整数或保留八位小数
    /// </summary>
    /// <param name="value">需要格式化的原始数值</param>
    /// <param name="roundToInteger">是否将数值四舍五入为整数</param>
    /// <returns>格式化后的字符串，使用固定不变的文化区域设置避免格式问题</returns>
    private string FormatValue(double value, bool roundToInteger)
    {
        // 如果需要四舍五入为整数
        if (roundToInteger)
        {
            // 对数值取整后转换为字符串，使用固定文化区域保证数字格式统一
            return Math.Round(value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        // 不需要取整时保留八位小数
        else
        {
            // 对数值保留八位小数后，按"0.00000000"格式转换为字符串，确保始终显示八位小数
            return Math.Round(value, 8).ToString("0.00000000", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
