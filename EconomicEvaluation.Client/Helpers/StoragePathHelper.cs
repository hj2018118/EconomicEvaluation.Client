namespace EconomicEvaluation.Client.Helpers;

using System;
using System.IO;
using Avalonia.Platform.Storage;

// 内部静态类，用于处理存储项路径转换的工具类
internal static class StoragePathHelper
{
    // 内部静态方法，尝试从存储项中获取本地文件系统路径，转换失败则返回null
    internal static string? TryGetLocalPath(IStorageItem? item)
    {
        // 如果输入的存储项本身为空，直接返回null
        if (item is null)
            return null;

        try
        {
            // 从存储项中获取Uri路径属性
            var uri = item.Path;
            // 如果获取的Uri为空，返回null
            if (uri is null)
                return null;

            // 检查Uri是否为绝对路径，并且协议是文件协议（file:）
            if (uri.IsAbsoluteUri && string.Equals(uri.Scheme, Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase))
                // 符合条件则直接返回Uri对应的本地文件路径
                return uri.LocalPath;

            // 先尝试获取Uri的原始字符串
            var text = uri.OriginalString;
            // 如果原始字符串为空或仅含空白字符，就调用ToString()获取字符串形式
            if (string.IsNullOrWhiteSpace(text))
                text = uri.ToString();

            // 如果两种方式都无法获取有效字符串，返回null
            if (string.IsNullOrWhiteSpace(text))
                return null;

            // 检查字符串是否以file:开头，尝试重新解析为绝对Uri，并且确认协议是文件协议
            if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(text, UriKind.Absolute, out var abs)
                && string.Equals(abs.Scheme, Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase))
            {
                // 解析成功则返回解析后的本地文件路径
                return abs.LocalPath;
            }

            // 检查字符串本身就是一个根化的本地路径（比如Windows的C:\xxx或Linux的/xxx）
            if (Path.IsPathRooted(text))
                // 符合条件直接返回该路径
                return text;

            // 所有情况都不匹配，返回null
            return null;
        }
        catch
        {
            // 过程中出现任何异常都捕获，返回null保证不会抛出异常
            return null;
        }
    }
}

