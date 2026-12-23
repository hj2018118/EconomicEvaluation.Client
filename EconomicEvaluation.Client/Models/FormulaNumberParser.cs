using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace EconomicEvaluation.Client.Models;

// 公式数字解析器静态类，负责将包含数字的字符串解析为双精度浮点数
internal static class FormulaNumberParser
{
    /// <summary>
    /// 尝试将输入字符串解析为双精度浮点数，支持百分比格式、千分位逗号、正负号等
    /// </summary>
    /// <param name="raw">待解析的原始字符串，可为null</param>
    /// <param name="value">输出的解析结果，解析失败则为0</param>
    /// <returns>解析成功返回true，失败返回false</returns>
    public static bool TryParseNumber(string? raw, out double value)
    {
        // 初始化输出值为0
        value = 0;
        // 预处理输入字符串：null转为空字符串后去除首尾空白字符
        var s = (raw ?? "").Trim();
        // 若处理后为空，或为特殊空标记"<>"，直接返回解析失败
        if (string.IsNullOrWhiteSpace(s) || s == "<>")
            return false;

        // 内部静态方法：从文本中提取第一个符合数字格式的子串（支持正负号、整数、小数）
        static string? TryExtractNumberToken(string text)
        {
            // 使用正则匹配第一个符合格式的数字序列：可选正负号+数字+可选小数部分
            var m = Regex.Match(text, @"[-+]?\d+(\.\d+)?");
            // 匹配成功则返回匹配的字符串，否则返回null
            return m.Success ? m.Value : null;
        }

        // 标准化输入字符串：移除所有英文逗号和中文逗号（处理千分位分隔符），再次去除首尾空白
        var normalized = s.Replace(",", "").Replace("，", "").Trim();
        // 处理百分比格式的字符串（以%结尾）
        if (normalized.EndsWith("%", StringComparison.Ordinal))
        {
            // 移除末尾的%符号，得到纯数字部分并去除首尾空白
            var core = normalized[..^1].Trim();
            // 尝试从核心字符串中提取纯数字子串，提取失败则保留原核心字符串
            core = TryExtractNumberToken(core) ?? core;
            // 先使用固定区域性（不变文化）解析数字，解析成功则除以100转换为小数，返回true
            if (double.TryParse(core, NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
            {
                value = p / 100.0;
                return true;
            }
            // 固定区域性解析失败，尝试使用当前系统区域性解析，同样转换为小数后返回true
            if (double.TryParse(core, NumberStyles.Float, CultureInfo.CurrentCulture, out p))
            {
                value = p / 100.0;
                return true;
            }
            // 两种格式都解析失败，返回解析失败
            return false;
        }

        // 非百分比格式，先尝试用固定区域性解析标准化后的字符串
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;
        // 固定区域性解析失败，尝试用当前系统区域性解析
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            return true;

        // 直接解析失败，尝试从标准化字符串中提取纯数字子串
        var token = TryExtractNumberToken(normalized);
        // 成功提取到非空的数字子串
        if (!string.IsNullOrWhiteSpace(token))
        {
            // 先尝试用固定区域性解析提取的数字子串
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return true;
            // 固定区域性解析失败，尝试用当前系统区域性解析
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
                return true;
        }

        // 所有解析方式都失败，返回false
        return false;
    }
}
