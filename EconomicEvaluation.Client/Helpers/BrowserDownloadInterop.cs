namespace EconomicEvaluation.Client.Helpers;

#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif
using System;

// 浏览器环境下载功能互操作类，仅在浏览器环境下生效
internal static partial class BrowserDownloadInterop
{
    // 下载文本内容到浏览器本地文件。
    // fileName: 保存的文件名，默认值为 download.txt
    // text: 要下载的文本内容，默认值为空字符串
    // mime: 文件的 MIME 类型，默认使用 utf-8 编码的纯文本类型
    public static void DownloadText(string fileName, string text, string mime)
    {
        // 非浏览器环境不执行任何操作。
        if (!OperatingSystem.IsBrowser())
            return;

        // 调用内部实现，并为可空参数提供默认值。
        DownloadTextImpl(fileName ?? "download.txt", text ?? "", mime ?? "text/plain;charset=utf-8");
    }

    // 下载二进制字节数组到浏览器本地文件。
    // fileName: 保存的文件名，默认值为 download.bin
    // bytes: 要下载的二进制字节数组，默认值为空字节数组
    // mime: 文件的 MIME 类型，默认使用通用二进制流类型
    public static void DownloadBytes(string fileName, byte[] bytes, string mime)
    {
        // 非浏览器环境不执行任何操作。
        if (!OperatingSystem.IsBrowser())
            return;

        // 调用内部实现，并为可空参数提供默认值。
        DownloadBytesImpl(fileName ?? "download.bin", bytes ?? Array.Empty<byte>(), mime ?? "application/octet-stream");
    }

    // 浏览器环境下通过 JSImport 绑定到前端 JavaScript 实现。
#if BROWSER
    // 对应浏览器中注册的 EconomicEvaluationDownload_downloadText 方法。
    [JSImport("globalThis.EconomicEvaluationDownload_downloadText")]
    private static partial void DownloadTextImpl(string fileName, string text, string mime);

    // 对应浏览器中注册的 EconomicEvaluationDownload_downloadBytes 方法。
    [JSImport("globalThis.EconomicEvaluationDownload_downloadBytes")]
    private static partial void DownloadBytesImpl(string fileName, byte[] bytes, string mime);
#else
    // 非浏览器环境下的空实现。
    private static void DownloadTextImpl(string fileName, string text, string mime)
    {
        // 空实现，仅用于满足编译。
    }

    // 非浏览器环境下的空实现。
    private static void DownloadBytesImpl(string fileName, byte[] bytes, string mime)
    {
        // 空实现，仅用于满足编译。
    }
#endif
}


