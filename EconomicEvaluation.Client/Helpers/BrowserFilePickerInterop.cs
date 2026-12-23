using System;
using System.Threading.Tasks;

#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

namespace EconomicEvaluation.Client.Helpers;

// 浏览器环境文件选择器互操作工具类。
// 通过条件编译为浏览器和非浏览器平台提供不同实现。
internal static partial class BrowserFilePickerInterop
{
    /// <summary>
    /// 检查当前环境是否持有文件写入句柄，仅浏览器环境有效。
    /// </summary>
    /// <returns>存在有效写入句柄返回 true，否则返回 false</returns>
    public static bool HasWriteHandle()
    {
        // 非浏览器环境不支持文件句柄能力。
        if (!OperatingSystem.IsBrowser())
            return false;
        // 浏览器环境交由底层实现检测。
        return HasWriteHandleImpl();
    }

    /// <summary>
    /// 将文本写入之前已选择的文件，需要提前获得写入权限。
    /// </summary>
    /// <param name="text">要写入的文本内容</param>
    /// <param name="mime">文件的 MIME 类型，指定编码格式</param>
    /// <returns>异步任务，写入成功返回 true，失败返回 false</returns>
    public static Task<bool> WritePickedTextAsync(string text, string mime)
    {
        // 非浏览器环境不支持写入。
        if (!OperatingSystem.IsBrowser())
            return Task.FromResult(false);
        // 调用底层实现，并为可空参数提供默认值。
        return WritePickedTextImpl(text ?? "", mime ?? "text/plain;charset=utf-8");
    }

    /// <summary>
    /// 触发浏览器另存为对话框，将文本保存为本地文件。
    /// </summary>
    /// <param name="suggestedFileName">保存对话框中默认显示的文件名</param>
    /// <param name="text">要保存的文本内容</param>
    /// <param name="mime">文件的 MIME 类型，指定编码格式</param>
    /// <returns>异步任务，保存成功返回文件标识，失败返回 null</returns>
    public static Task<string?> SaveTextAsAsync(string suggestedFileName, string text, string mime)
    {
        // 非浏览器环境无法弹出保存对话框。
        if (!OperatingSystem.IsBrowser())
            return Task.FromResult<string?>(null);
        // 调用底层实现，并为可空参数提供默认值。
        return SaveTextAsImpl(suggestedFileName ?? "project.json", text ?? "", mime ?? "text/plain;charset=utf-8");
    }

#if BROWSER
    // 仅在浏览器目标下绑定前端 JavaScript 方法。
    /// <summary>
    /// 导入 JavaScript 环境中的写入句柄检测方法。
    /// </summary>
    [JSImport("globalThis.EconomicEvaluationFilePicker_hasWriteHandle")]
    private static partial bool HasWriteHandleImpl();

    /// <summary>
    /// 导入 JavaScript 环境中的文本写入方法。
    /// </summary>
    [JSImport("globalThis.EconomicEvaluationFilePicker_writePickedText")]
    private static partial Task<bool> WritePickedTextImpl(string text, string mime);

    /// <summary>
    /// 导入 JavaScript 环境中的另存为方法。
    /// </summary>
    [JSImport("globalThis.EconomicEvaluationFilePicker_saveTextAs")]
    private static partial Task<string?> SaveTextAsImpl(string suggestedFileName, string text, string mime);
#else
    // 非浏览器环境提供桩实现。
    /// <summary>
    /// 非浏览器环境固定返回无写入句柄。
    /// </summary>
    private static bool HasWriteHandleImpl() => false;
    /// <summary>
    /// 非浏览器环境固定返回写入失败。
    /// </summary>
    private static Task<bool> WritePickedTextImpl(string text, string mime) => Task.FromResult(false);
    /// <summary>
    /// 非浏览器环境固定返回保存失败。
    /// </summary>
    private static Task<string?> SaveTextAsImpl(string suggestedFileName, string text, string mime) => Task.FromResult<string?>(null);
#endif
}


