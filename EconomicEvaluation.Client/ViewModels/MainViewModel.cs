using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services;
using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
#if BROWSER
using System.Runtime.InteropServices.JavaScript;
#endif

namespace EconomicEvaluation.Client.ViewModels;


public partial class MainViewModel : ViewModelBase
{
    private readonly AuthClient _authClient;
    private readonly TokensClient _tokenClient;

    private string? _username; // 用户名输入框绑定字段
    private string? _password; // 密码输入框绑定字段
    private bool _rememberMe = true; // 是否“记住我”（默认勾选）
    private bool _rememberMeSideEffectsEnabled;
    private bool _isBusy; // 是否处于忙碌状态（用于禁用按钮/显示加载）
    private string? _errorMessage; // 错误提示文本（展示给用户）
    private string? _infoMessage; // 信息提示文本（展示给用户）

    public event Action<string?, string?>? SignedIn; // 登录成功事件：向外层（App）通知以进行跳转（token, displayName）

    public string? Username // 绑定：用户名输入
    {
        get => _username; // 读取当前用户名
        set // 写入用户名并通知界面更新
        {
            if (SetProperty(ref _username, value)) // 值变化才触发通知
                SignIn.NotifyCanExecuteChanged(); // 用户名变化可能影响“登录”按钮是否可用
        }
    }

    public string? Password // 绑定：密码输入
    {
        get => _password; // 读取当前密码
        set // 写入密码并通知界面更新
        {
            if (SetProperty(ref _password, value)) // 值变化才触发通知
                SignIn.NotifyCanExecuteChanged(); // 密码变化可能影响“登录”按钮是否可用
        }
    }

    public bool RememberMe // 绑定：“记住我”勾选框
    {
        get => _rememberMe; // 读取当前勾选状态
        set
        {
            _ = _rememberMeSideEffectsEnabled;
            SetProperty(ref _rememberMe, value);
        }
    }

    public bool IsBusy // 绑定：是否正在登录中
    {
        get => _isBusy; // 读取忙碌状态
        private set // 仅允许 ViewModel 内部修改
        {
            if (SetProperty(ref _isBusy, value)) // 值变化才触发通知
            {
                OnPropertyChanged(nameof(IsNotBusy)); // 同步更新 IsNotBusy（派生属性）
                SignIn.NotifyCanExecuteChanged(); // Busy 状态变化会影响“登录”按钮是否可用
            }
        }
    }

    public bool IsNotBusy => !IsBusy; // 便于 XAML 绑定（例如启用/禁用控件）

    public string? ErrorMessage // 绑定：错误提示文本
    {
        get => _errorMessage; // 读取当前错误信息
        private set // 仅允许 ViewModel 内部修改
        {
            if (SetProperty(ref _errorMessage, value)) // 值变化才触发通知
                OnPropertyChanged(nameof(HasError)); // 同步更新 HasError（派生属性）
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage); // 是否有错误信息（用于控制错误提示区域显隐）

    public string? InfoMessage // 绑定：信息提示文本
    {
        get => _infoMessage; // 读取当前提示信息
        private set // 仅允许 ViewModel 内部修改
        {
            if (SetProperty(ref _infoMessage, value)) // 值变化才触发通知
                OnPropertyChanged(nameof(HasInfo)); // 同步更新 HasInfo（派生属性）
        }
    }

    public bool HasInfo => !string.IsNullOrWhiteSpace(InfoMessage); // 是否有提示信息（用于控制提示区域显隐）

    public string ServerAddressText
    {
        get
        {
            var url = ServerEndpointResolver.GetDisplayServerAddress(ConfigManager.Settings);
            return string.IsNullOrWhiteSpace(url) ? "服务器：未配置" : $"服务器：{url}";
        }
    }

    public IAsyncRelayCommand SignIn { get; }
    public IRelayCommand ForgotPassword { get; }
    public IAsyncRelayCommand GetTokenInfo { get; }

    /// <summary>
    /// 社区版离线体验命令：无需登录，以社区版模式直接进入主界面（Chat 等功能按社区版门禁隐藏）。
    /// 仅当本地配置为社区版时可用。
    /// </summary>
    public IRelayCommand OfflineCommunity { get; }

    /// <summary>
    /// 是否显示"社区版离线体验"入口：仅当本地配置为社区版时显示。
    /// </summary>
    public bool CanOfflineCommunityVisible =>
        EditionFeatures.ParseOrDefault(EconomicEvaluation.Client.Configuration.ConfigManager.Settings.Edition)
        == ProductEdition.Community;

    public MainViewModel()
    {
        _authClient = new AuthClient();
        _tokenClient = new TokensClient();
        SignIn = new AsyncRelayCommand(SignInAsync, CanSignIn); // 绑定登录按钮：执行 SignInAsync，CanSignIn 控制可用性
        ForgotPassword = new RelayCommand(() =>
        {
            ErrorMessage = null; // 清空错误信息
            InfoMessage = "如需重置密码，请联系销售人员。"; // 显示提示信息
        });
        GetTokenInfo = new AsyncRelayCommand(ShowTokensUsageAsync, CanGetTokenInfo); // 绑定获取 token 信息按钮：执行 ShowTokensUsageAsync，CanGetTokenInfo 控制可用性
        OfflineCommunity = new RelayCommand(EnterOfflineCommunityAsync, CanEnterOfflineCommunity); // 社区版离线体验入口

        //if (OperatingSystem.IsBrowser())
        //    InfoMessage = $"初始化完成，_rememberMe 默认值={_rememberMe}";

        var loaded = CredentialStore.Current.TryLoad(out var u, out var p);
        //Console.WriteLine($"[AutoLogin] TryLoad result: loaded={loaded}, u={u ?? "null"}, p={p ?? "null"}");

        //if (OperatingSystem.IsBrowser() && !loaded)
        //InfoMessage = string.IsNullOrWhiteSpace(CredentialStore.BrowserStorageError)
        //    ? "未读取到浏览器缓存（Cookie/本地存储）中的账号密码，请先登录一次并勾选自动登录。"
        //    : $"未读取到浏览器缓存（Cookie/本地存储）中的账号密码（{CredentialStore.BrowserStorageError}），请先登录一次并勾选自动登录。";

        if (loaded)
        {
            //Console.WriteLine("[AutoLogin] loaded is true, setting credentials...");
            Username = u;
            Password = p;
            RememberMe = true;
            UserSession.Username = u;
            //Console.WriteLine("[AutoLogin] Credentials set, triggering auto login...");
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    //Console.WriteLine("[AutoLogin] Inside Task.Run, calling SignInAsync...");
                    await SignInAsync();
                    //Console.WriteLine("[AutoLogin] SignInAsync completed");
                }
                catch (Exception)
                {
                    //Console.WriteLine($"[AutoLogin] Exception: {ex.GetType().Name} - {ex.Message}");
                }
            });
            //Console.WriteLine("[AutoLogin] Task.Run started");
        }
        else if (OperatingSystem.IsBrowser())
        {
            Dispatcher.UIThread.Post(async () =>
            {
                var delays = new[] { 200, 800, 2000 };
                foreach (var ms in delays)
                {
                    await Task.Delay(ms);
                    if (IsBusy)
                        return;
                    if (!string.IsNullOrWhiteSpace(Username) || !string.IsNullOrWhiteSpace(Password))
                        return;
                    if (CredentialStore.Current.TryLoad(out var u2, out var p2))
                    {
                        //Console.WriteLine($"[AutoLogin] Delayed TryLoad result: u={u2 ?? "null"}, p={p2 ?? "null"}");
                        //Console.WriteLine("[AutoLogin] Delayed TryLoad succeeded, triggering auto login...");
                        Username = u2;
                        Password = p2;
                        RememberMe = true;
                        UserSession.Username = u2;
                        //InfoMessage = "已从浏览器缓存（Cookie/本地存储）读取账号密码，正在自动登录。";
                        _ = SignInAsync();
                        //Console.WriteLine("[AutoLogin] SignInAsync called from delayed TryLoad");
                        return;
                    }
                }

                //if (!string.IsNullOrWhiteSpace(CredentialStore.BrowserStorageError))
                //InfoMessage = $"未读取到浏览器缓存（Cookie/本地存储）中的账号密码（{CredentialStore.BrowserStorageError}），请先登录一次并勾选“自动登录”。";
            });
        }

        Dispatcher.UIThread.Post(() => _rememberMeSideEffectsEnabled = true);
    }

    private bool CanSignIn() // 登录按钮是否可用
    {
        if (IsBusy) // 正在请求中
            return false; // 禁用登录按钮

        return !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password); // 需要账号、密码都不为空
    }

    private bool CanGetTokenInfo() // 获取token信息按钮是否可用
    {
        if (IsBusy) // 正在请求中
            return false; // 禁用按钮

        return !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password); // 需要账号、密码都不为空
    }

    /// <summary>
    /// 社区版离线体验是否可用：仅当本地配置的产品版本为社区版时显示该入口。
    /// </summary>
    private bool CanEnterOfflineCommunity()
    {
        if (IsBusy)
            return false;

        // 仅社区版配置下提供离线体验入口
        return EditionFeatures.ParseOrDefault(EconomicEvaluation.Client.Configuration.ConfigManager.Settings.Edition)
               == ProductEdition.Community;
    }

    /// <summary>
    /// 以社区版离线模式进入主界面：无需登录，确保版本为社区版后触发 SignedIn 事件切换到主窗口。
    /// 社区版主界面将按版本门禁隐藏 Chat 等功能。
    /// </summary>
    private void EnterOfflineCommunityAsync()
    {
        ErrorMessage = null;
        InfoMessage = null;

        // 显式确保当前版本为社区版（离线模式），主界面据此隐藏 Chat 等受限功能
        EditionFeatureService.SetFromLogin(ProductEdition.Community);

        // 触发登录成功事件（token 为 null 表示离线社区模式），由 App 切换到主窗口
        try
        {
            Dispatcher.UIThread.InvokeAsync(() => SignedIn?.Invoke(null, "社区版离线体验"));
        }
        catch (Exception ex)
        {
            ErrorMessage = $"进入社区版离线模式失败：{ex.GetType().Name} {ex.Message}";
        }
    }

    private async Task SignInAsync() // 执行登录逻辑
    {
        ErrorMessage = null; // 每次登录前清空错误信息
        //InfoMessage = $"登录开始，RememberMe={RememberMe}，Username={Username}"; // 显示初始状态

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password)) // 正常模式：必须输入账号密码
        {
            ErrorMessage = "请输入用户名和密码。"; // 提示用户补齐输入
            return; // 阻止继续请求
        }

        try
        {
            IsBusy = true;
            var timeoutSeconds = ConfigManager.Settings.RequestTimeoutSeconds;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds <= 0 ? 10 : timeoutSeconds));
            var result = await _authClient.SignInAsync(Username, Password, RememberMe, cts.Token);

            if (!result.IsSuccess) // 登录失败
            {
                ErrorMessage = result.ErrorMessage ?? "登录失败。"; // 优先展示后端返回错误，否则使用兜底文本
                return; // 不触发跳转
            }

            if (string.IsNullOrWhiteSpace(result.Token))
            {
                ErrorMessage = "登录失败：未获取到有效的令牌。";
                return;
            }

            //InfoMessage = $"登录成功，准备保存凭据。RememberMe={RememberMe}";

            if (RememberMe && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password))
            {
                //Console.WriteLine($"[AutoLogin] SignInAsync result: Token={result.Token ?? "null"}, DisplayName={result.DisplayName ?? "null"}");
                //InfoMessage = $"开始保存账号密码，RememberMe={RememberMe}";
                CredentialStore.Current.Save(Username, Password);
                if (OperatingSystem.IsBrowser())
                {
                    if (string.IsNullOrWhiteSpace(CredentialStore.BrowserStorageError))
                    {
                        //InfoMessage = $"已保存账号密码到浏览器缓存（自动登录已开启）。请关闭页面重新打开测试自动登录。";
                    }
                    else
                    {
                        //InfoMessage = $"保存失败：{CredentialStore.BrowserStorageError}";
                    }
                }
            }
            else
            {
                //InfoMessage = $"跳过保存：RememberMe={RememberMe}";
            }

            UserSession.Username = Username;
            UserSession.Token = result.Token;
            UserSession.DisplayName = result.DisplayName;

            // 保存Chat Tokens统计信息
            UserSession.TotalTokens = result.TotalTokens;
            UserSession.UsedTokens = result.UsedTokens;
            UserSession.RemainingTokens = result.RemainingTokens;
            UserSession.BaseQuota = result.BaseQuota;
            UserSession.TempQuota = result.TempQuota;
            UserSession.NextResetDate = result.NextResetDate;
            UserSession.TempTokensExpiryDate = result.TempTokensExpiryDate;
            UserSession.ServiceEndUtc = result.ServiceEndUtc;
            UserSession.Edition = result.Edition;
            // 同步版本到功能门禁服务，触发 UI 实时刷新
            EditionFeatureService.SetFromLogin(result.Edition);

            try
            {
                await Dispatcher.UIThread.InvokeAsync(() => SignedIn?.Invoke(result.Token, result.DisplayName));
            }
            catch (Exception ex)
            {
                ErrorMessage = $"登录成功，但页面跳转失败：{ex.GetType().Name} {ex.Message}";
            }
        }
        catch (OperationCanceledException) // 被取消（通常为超时）
        {
            ErrorMessage = "请求超时，请检查服务器地址或网络。"; // 向用户提示网络或地址问题
        }
        catch (HttpRequestException)
        {
            ErrorMessage = OperatingSystem.IsBrowser()
                ? "登录失败：浏览器阻止了请求（可能是跨域 CORS，或 HTTPS 页面访问 HTTP 接口）。"
                : "登录失败：无法连接服务器。";
        }
        catch (Exception ex) // 其他未知异常
        {
            ErrorMessage = $"登录失败：{ex.GetType().Name} {ex.Message}";
        }
        finally
        {
            IsBusy = false; // 请求结束，恢复非忙碌状态
        }
    }

    private async Task ShowTokensUsageAsync()
    {
        try
        {
            var timeoutSeconds = ConfigManager.Settings.RequestTimeoutSeconds;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds <= 0 ? 10 : timeoutSeconds));
            var tokenQuota = await _tokenClient.GetTokenQuotaAsync(Username!, Password!, cts.Token);
            if (tokenQuota != null)
            {
                ErrorMessage = null;
                var resetDate = tokenQuota.NextResetDate?.ToString("yyyy-MM-dd") ?? "未知";
                var expiryDate = tokenQuota.TempTokensExpiryDate?.ToString("yyyy-MM-dd") ?? "未知";
                var serviceEnd = tokenQuota.ServiceEndUtc?.ToString("yyyy-MM-dd") ?? "未知";
                
                InfoMessage = $"月配额: {tokenQuota.Quota}\n临时额度: {tokenQuota.TempTokens}\n已使用: {tokenQuota.UsedTokens}\n剩余: {tokenQuota.RemainingTokens}\n下次重置: {resetDate}\n临时额度到期: {expiryDate}\n服务到期: {serviceEnd}";
            }
        }
        catch (HttpRequestException)
        {
            ErrorMessage = "无法连接服务器获取额度信息。";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"获取额度信息失败：{ex.Message}";
        }
    }
}

public static class UserSession
{
    public static string? Username { get; set; }
    public static string? Token { get; set; }
    public static string? DisplayName { get; set; }

    // Chat Tokens 统计信息
    public static long TotalTokens { get; set; }
    public static long UsedTokens { get; set; }
    public static long RemainingTokens { get; set; }
    public static long BaseQuota { get; set; }
    public static long TempQuota { get; set; }
    public static DateTime? NextResetDate { get; set; }
    public static DateTime? TempTokensExpiryDate { get; set; }
    public static DateTime? ServiceEndUtc { get; set; }

    /// <summary>
    /// 用户的产品版本（0=社区版，2=专业版，3=企业版；历史值 1=个人版 兼容映射为专业版）。客户端据此进行功能门禁。
    /// </summary>
    public static int Edition { get; set; }

    public static void ClearTokens()
    {
        TotalTokens = 0;
        UsedTokens = 0;
        RemainingTokens = 0;
        BaseQuota = 0;
        TempQuota = 0;
        NextResetDate = null;
        TempTokensExpiryDate = null;
        ServiceEndUtc = null;
        Edition = 0;
    }
}

public interface ICredentialStore
{
    bool TryLoad(out string username, out string password);
    void Save(string username, string password);
    void Clear();
}

public static partial class CredentialStore
{
    public static ICredentialStore Current { get; set; }
    public static string? BrowserStorageError { get; private set; }

    static CredentialStore()
    {
        Current = OperatingSystem.IsBrowser()
            ? new BrowserCredentialStore()
            : new FileCredentialStore();
    }

    private sealed partial class BrowserCredentialStore : ICredentialStore
    {
        private const string StorageKey = "EconomicEvaluation.credentials";
        private const string StorageKeyUsername = "EconomicEvaluation.credentials.u";
        private const string StorageKeyPassword = "EconomicEvaluation.credentials.p";

        private sealed class StoredCredentials
        {
            public string? Username { get; set; }
            public string? Password { get; set; }
        }

        public bool TryLoad(out string username, out string password)
        {
            username = "";
            password = "";

            try
            {
                var u = StorageGet(StorageKeyUsername);
                var p = StorageGet(StorageKeyPassword);

                if (!string.IsNullOrWhiteSpace(u) && !string.IsNullOrWhiteSpace(p))
                {
                    username = u;
                    password = p;
                    BrowserStorageError = null;
                    return true;
                }

                BrowserStorageError = "存储中未找到账号密码";
                return false;
            }
            catch (Exception ex)
            {
                BrowserStorageError = $"{ex.GetType().Name} {ex.Message}";
                return false;
            }
        }

        public void Save(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                return;

            try
            {
                StorageSet(StorageKeyUsername, username);
                StorageSet(StorageKeyPassword, password);

                var roundtripU = StorageGet(StorageKeyUsername);
                var roundtripP = StorageGet(StorageKeyPassword);

                if (string.IsNullOrWhiteSpace(roundtripU) || string.IsNullOrWhiteSpace(roundtripP))
                    BrowserStorageError = "浏览器缓存写入后读取为空";
                else
                    BrowserStorageError = null;
            }
            catch (Exception ex)
            {
                BrowserStorageError = $"{ex.GetType().Name} {ex.Message}";
                Console.WriteLine($"[C#] Save exception: {ex.GetType().Name} {ex.Message}");
            }
        }

        public void Clear()
        {
            try
            {
                StorageRemove(StorageKey);
                StorageRemove(StorageKeyUsername);
                StorageRemove(StorageKeyPassword);
                BrowserStorageError = null;
            }
            catch (Exception ex)
            {
                BrowserStorageError = $"{ex.GetType().Name} {ex.Message}";
            }
        }

#if BROWSER
        [JSImport("globalThis.EconomicEvaluationCredentials_get")]
        internal static partial string? StorageGet(string key);

        [JSImport("globalThis.EconomicEvaluationCredentials_set")]
        internal static partial void StorageSet(string key, string value);

        [JSImport("globalThis.EconomicEvaluationCredentials_remove")]
        internal static partial void StorageRemove(string key);

        [JSImport("globalThis.EconomicEvaluationCredentials_getLastError")]
        internal static partial string? StorageGetLastError();
#else
        internal static string? StorageGet(string key) => null;

        internal static void StorageSet(string key, string value)
        {
        }

        internal static void StorageRemove(string key)
        {
        }

        internal static string? StorageGetLastError() => null;
#endif
    }

    private sealed class FileCredentialStore : ICredentialStore
    {
        private sealed class StoredCredentials
        {
            public string? Username { get; set; }
            public string? Password { get; set; }
        }

        public bool TryLoad(out string username, out string password)
        {
            username = "";
            password = "";

            try
            {
                var path = GetFilePath();
                if (!System.IO.File.Exists(path))
                    return false;

                var json = System.IO.File.ReadAllText(path);
                var stored = JsonSerializer.Deserialize<StoredCredentials>(json);
                if (stored is null || string.IsNullOrWhiteSpace(stored.Username) || string.IsNullOrWhiteSpace(stored.Password))
                    return false;

                username = stored.Username;
                password = stored.Password;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Save(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
                return;

            try
            {
                var path = GetFilePath();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);

                var json = JsonSerializer.Serialize(new StoredCredentials { Username = username, Password = password });
                System.IO.File.WriteAllText(path, json);
            }
            catch
            {
            }
        }

        public void Clear()
        {
            try
            {
                var path = GetFilePath();
                if (System.IO.File.Exists(path))
                    System.IO.File.Delete(path);
            }
            catch
            {
            }
        }

        private static string GetFilePath()
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return System.IO.Path.Combine(root, "EconomicEvaluation", "credentials.json");
        }
    }

}


