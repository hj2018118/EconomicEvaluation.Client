using System;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace EconomicEvaluation.Client.Helpers;

// 数值输入帮助类：为TextBox扩展数字输入验证功能
public static class NumericInputHelper
{
    // 编译正则表达式，用于验证输入格式是否符合数字规则
    // 正则表达式说明：
    // ^[+-]?                开头可以有一个正负号（可选）
    // (\d+(\.\d{0,8})?      匹配整数部分+最多8位小数的格式（如123、123.45678）
    // |\.\d{1,8})?$         或者匹配纯小数格式（如.456，至少1位最多8位小数）
    private static readonly Regex NumericPattern = new Regex(
        @"^[+-]?(\d+(\.\d{0,8})?|\.\d{1,8})?$",
        RegexOptions.Compiled);

    // 扩展方法：为指定TextBox附加数字输入验证逻辑
    public static void AttachNumericValidation(this TextBox textBox)
    {
        // 注册TextInput事件的隧道处理，拦截输入前的验证
        textBox.AddHandler(InputElement.TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        // 注册文本变更事件，处理输入后可能的无效文本清理
        textBox.TextChanged += OnTextChanged;
    }

    // 文本输入事件处理：在用户输入字符前拦截验证
    private static void OnTextInput(object? sender, TextInputEventArgs e)
    {
        // 发送者不是TextBox则直接返回
        if (sender is not TextBox textBox) return;
        // 输入文本为空则直接返回
        if (string.IsNullOrEmpty(e.Text)) return;

        // 获取当前文本框的内容，空值转空字符串
        var currentText = textBox.Text ?? "";
        // 获取当前光标位置
        var caretIndex = textBox.CaretIndex;
        // 模拟插入输入后的新文本内容
        var newText = currentText.Insert(caretIndex, e.Text);

        // 如果新文本不符合格式要求，标记事件已处理，阻止输入
        if (!IsValidInput(newText))
        {
            e.Handled = true;
        }
    }

    // 文本变更事件处理：文本更新后验证并清理无效内容
    private static void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        // 发送者不是TextBox则直接返回
        if (sender is not TextBox textBox) return;

        // 获取当前文本框的内容
        var text = textBox.Text;
        // 如果当前内容不符合输入格式
        if (!IsValidInput(text))
        {
            // 获取最长的有效前缀文本
            var validText = GetValidPrefix(text);
            // 如果有效文本和原文本不同，更新文本框内容
            if (validText != text)
            {
                textBox.Text = validText;
                // 将光标移到有效文本的末尾
                textBox.CaretIndex = validText.Length;
            }
        }
    }

    // 验证输入字符串是否符合预定义的数字格式规则
    private static bool IsValidInput(string? input)
    {
        // 空字符串或null视为有效输入
        if (string.IsNullOrEmpty(input)) return true;
        // 用正则表达式验证输入格式
        return NumericPattern.IsMatch(input);
    }

    // 从输入字符串中获取最长的有效前缀，用于清理无效文本
    private static string GetValidPrefix(string? input)
    {
        // 空输入直接返回空字符串
        if (string.IsNullOrEmpty(input)) return "";

        // 从最长的可能前缀开始倒序检查，找到第一个符合规则的前缀
        for (int i = input.Length; i >= 0; i--)
        {
            // 截取前i个字符作为测试前缀
            var prefix = input.Substring(0, i);
            // 如果前缀有效，直接返回
            if (IsValidInput(prefix))
            {
                return prefix;
            }
        }

        // 所有前缀都无效时返回空字符串（保底情况）
        return "";
    }

    // 对外公开的验证方法：检查输入是否能被正确解析为有效数字（用于最终提交前校验）
    public static bool IsValidNumber(string? input)
    {
        // 空输入视为有效（可根据业务需求调整）
        if (string.IsNullOrEmpty(input)) return true;
        // 使用double类型解析，采用 invariant culture 避免区域格式问题，解析成功则返回true
        return double.TryParse(input, System.Globalization.NumberStyles.Float, 
            System.Globalization.CultureInfo.InvariantCulture, out _);
    }
}
