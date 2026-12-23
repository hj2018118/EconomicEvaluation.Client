namespace EconomicEvaluation.Client.Configuration;

using System;

#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

// 服务器端点解析器静态分部类，用于统一处理服务端地址的解析与构建
internal static partial class ServerEndpointResolver
{
    // 浏览器环境占位符，配置中使用该字符串表示使用当前浏览器的源地址
    private const string BrowserOriginPlaceholder = "__ORIGIN__";
    // 桌面端默认回退地址，当无法获取当前环境的源地址时使用的默认地址
    private const string DesktopFallbackBaseUrl = "http://localhost";

    // 获取服务端基础URL，根据配置和运行环境自动解析出正确的服务端地址
    public static string GetServerBaseUrl(ConfigSettings? settings = null)
    {
        // 读取配置中的服务端地址，默认值为空字符串并去除首尾空白字符
        var raw = (settings?.ServerBaseUrl ?? "").Trim();

        // 如果地址为空或匹配浏览器占位符，说明需要使用当前运行环境的源地址
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, BrowserOriginPlaceholder, StringComparison.OrdinalIgnoreCase))
            return GetRuntimeOrigin();

        // 如果地址中不包含URL协议标识（://），自动添加http协议前缀
        if (!raw.Contains("://", StringComparison.Ordinal))
            raw = "http://" + raw;

        // 去除地址末尾的所有斜杠，统一格式后返回
        return raw.TrimEnd('/');
    }

    // 获取服务端基础URI，将字符串地址转换为绝对Uri对象
    public static Uri GetServerBaseUri(ConfigSettings? settings = null)
    {
        // 调用GetServerBaseUrl获取字符串地址，创建绝对Uri实例
        return new Uri(GetServerBaseUrl(settings), UriKind.Absolute);
    }

    // 获取用于显示的服务端地址，和基础地址逻辑保持一致
    public static string GetDisplayServerAddress(ConfigSettings? settings = null)
    {
        return GetServerBaseUrl(settings);
    }

    // 标准化路径格式，确保路径以斜杠开头，处理空路径的默认值
    public static string NormalizePath(string? path, string defaultPath)
    {
        // 如果输入路径为空或空白，使用默认路径；否则去除输入路径的首尾空白
        var normalized = string.IsNullOrWhiteSpace(path) ? defaultPath : path.Trim();
        // 如果标准化后的路径不以斜杠开头，手动添加前缀斜杠
        if (!normalized.StartsWith("/", StringComparison.Ordinal))
            normalized = "/" + normalized;
        // 返回格式化后的路径
        return normalized;
    }

    // 构建完整的请求URL，拼接基础地址和标准化后的路径
    public static string BuildUrl(string? path, ConfigSettings? settings = null, string defaultPath = "/")
    {
        // 获取服务端基础地址
        var baseUrl = GetServerBaseUrl(settings);
        // 标准化传入的路径部分
        var normalizedPath = NormalizePath(path, defaultPath);
        // 拼接基础地址和路径，返回完整URL
        return $"{baseUrl}{normalizedPath}";
    }

    // 获取当前运行环境的源地址，根据运行平台返回不同的地址
    private static string GetRuntimeOrigin()
    {
        // 判断当前是否运行在浏览器环境中
        if (OperatingSystem.IsBrowser())
        {
            try
            {
                // 调用浏览器端实现获取当前页面的源地址
                var origin = GetBrowserOriginImpl();
                // 如果成功获取到非空的源地址，去除末尾斜杠后返回
                if (!string.IsNullOrWhiteSpace(origin))
                    return origin.TrimEnd('/');
            }
            catch
            {
                // 获取过程中发生任何异常，直接忽略，继续执行后续的回退逻辑
            }
        }

        // 非浏览器环境或浏览器获取失败，返回桌面端默认回退地址
        return DesktopFallbackBaseUrl;
    }

#if BROWSER
    // 浏览器环境下的JS导入方法，从浏览器的location对象中获取origin属性
    [JSImport("globalThis.location.origin")]
    private static partial string GetBrowserOriginImpl();
#else
    // 非浏览器环境下的实现，直接返回桌面端回退地址
    private static string GetBrowserOriginImpl() => DesktopFallbackBaseUrl;
#endif
}
