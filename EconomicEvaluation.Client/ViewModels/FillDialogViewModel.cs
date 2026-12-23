using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace EconomicEvaluation.Client.ViewModels;

public abstract partial class FillDialogViewModel : ViewModelBase
{
    // 开始年份的可观测属性，MVVM框架会自动生成属性变更通知
    [ObservableProperty]
    private string _startYear = string.Empty;

    // 结束年份的可观测属性，MVVM框架会自动生成属性变更通知
    [ObservableProperty]
    private string _endYear = string.Empty;

    // 可选年份列表的可观测属性，存储所有可供选择的年份字符串
    [ObservableProperty]
    private List<string> _years = new();

    // 错误消息文本的可观测属性，用于展示校验失败时的提示信息
    [ObservableProperty]
    private string _errorMessage = string.Empty;

    // 是否显示错误提示的可观测属性，控制错误UI的显示与隐藏
    [ObservableProperty]
    private bool _showError = false;

    // 对话框的交互结果，true表示用户确认操作，false表示取消，仅本类和子类可修改
    public bool DialogResult { get; protected set; }

    // 请求关闭对话框的事件，ViewModel通过触发该事件通知UI层关闭窗口
    public event EventHandler? CloseRequested;

    // 构造函数：初始化年份列表并设置默认的开始/结束年份
    // yearsList：所有可供选择的年份集合
    // currentYear：默认选中的当前年份，如果存在于年份列表中会设为开始年份
    protected FillDialogViewModel(List<string> yearsList, string currentYear)
    {
        // 给年份列表赋值，MVVM会自动触发列表变更通知
        Years = yearsList;
        // 年份列表非空时才进行初始化设置
        if (Years.Count > 0)
        {
            // 默认将列表的第一个年份设为开始年份
            StartYear = Years.First();
            // 默认将列表的最后一个年份设为结束年份
            EndYear = Years.Last();
            // 如果传入的当前年份不为空且存在于年份列表中，将其设为开始年份
            if (!string.IsNullOrEmpty(currentYear) && Years.Contains(currentYear))
            {
                StartYear = currentYear;
            }
        }
    }

    // 确认按钮的命令绑定方法，MVVM框架会自动生成可绑定的ICommand
    [RelayCommand]
    protected virtual void Confirm()
    {
        // 先执行输入校验，校验通过后再关闭对话框
        if (ValidateInput())
        {
            // 将对话框结果设为确认
            DialogResult = true;
            // 触发关闭请求事件，通知UI层关闭当前对话框
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    // 取消按钮的命令绑定方法，MVVM框架会自动生成可绑定的ICommand
    [RelayCommand]
    protected virtual void Cancel()
    {
        // 将对话框结果设为取消
        DialogResult = false;
        // 触发关闭请求事件，通知UI层关闭当前对话框
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    // 输入校验的虚方法，子类可以重写实现自定义的校验逻辑
    // 默认直接返回true，基类不做额外校验
    protected virtual bool ValidateInput()
    {
        return true;
    }

    // 显示校验错误的辅助方法，接收错误消息并更新错误状态
    protected void ShowValidationError(string message)
    {
        // 设置错误提示的文本内容
        ErrorMessage = message;
        // 标记为显示错误，UI层会同步展示错误信息
        ShowError = true;
    }

    // 隐藏校验错误的辅助方法，重置错误状态
    protected void HideValidationError()
    {
        // 标记为隐藏错误，UI层会隐藏错误信息
        ShowError = false;
        // 清空错误消息文本
        ErrorMessage = string.Empty;
    }

    // 验证输入字符串是否为合法数字的工具方法
    // input：待验证的输入字符串，可为null
    // 返回值：true表示输入是合法数字，false表示不合法
    protected bool IsValidNumber(string? input)
    {
        // 空字符串或纯空白字符串都判定为非法
        if (string.IsNullOrWhiteSpace(input))
            return false;
        
        // 仅输入单独的小数点"."也判定为非法
        if (input.Trim() == ".")
            return false;

        // 使用固定区域性（ invariant culture ）尝试解析为浮点数，解析成功则返回true
        return double.TryParse(input, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out _);
    }
}
