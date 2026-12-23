using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Helpers;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.ViewModels;

namespace EconomicEvaluation.Client
{
public partial class MathChatView
{
    // 异步保存项目文件的核心方法，处理本地和服务器两种保存场景
    private async Task SaveProjectFileAsync()
    {
        // 调试日志：记录方法开始执行
        System.Diagnostics.Debug.WriteLine("[MathChatView] SaveProjectFileAsync 开始执行");
        
        // 检查项目文档对象是否为空，为空则直接跳过保存流程
        if (_projectDocument == null)
        {
            System.Diagnostics.Debug.WriteLine("[MathChatView] _projectDocument 为空，跳过保存");
            return;
        }

        try
        {
            // 异步获取文件保存锁，ConfigureAwait(true)表示继续在原上下文执行
            await _saveFileLock.WaitAsync().ConfigureAwait(true);
            // 将项目文档序列化为JSON字符串
            var jsonContent = _projectDocument.ToJsonString();

            if (_projectFile != null)
            {
                await using var stream = await _projectFile.OpenWriteAsync().ConfigureAwait(true);
                if (stream.CanSeek)
                {
                    stream.Position = 0;
                    stream.SetLength(0);
                }
                await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                await writer.WriteAsync(jsonContent).ConfigureAwait(true);
                await writer.FlushAsync().ConfigureAwait(true);
                await stream.FlushAsync().ConfigureAwait(true);

                var localPath = (StoragePathHelper.TryGetLocalPath(_projectFile) ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(localPath))
                    _projectDocument.SourceFileName = localPath;

                OnMessage?.Invoke($"项目文件已保存：{_projectFile.Name}");
                return;
            }

            var path = (_projectDocument.SourceFileName ?? "").Trim();
            System.Diagnostics.Debug.WriteLine($"[MathChatView] 工作流保存目标路径: {path}");

            if (path.StartsWith("server://", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(UserSession.Token))
                {
                    OnError?.Invoke("保存到服务器需要先登录。请先登录您的账号。");
                    return;
                }

                var lastSlash = path.LastIndexOf('/');
                var fileName = (lastSlash >= 0 && lastSlash < path.Length - 1) ? path[(lastSlash + 1)..] : "project.json";
                if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    fileName += ".json";

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await CreatProModels.SaveProjectToServerAsync(fileName, jsonContent, cts.Token).ConfigureAwait(true);
                System.Diagnostics.Debug.WriteLine($"[MathChatView] 项目文件已保存到服务器: {fileName}");
                OnMessage?.Invoke($"项目文件已保存到服务器：{fileName}");
                return;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                if (OperatingSystem.IsBrowser())
                {
                    OnError?.Invoke("浏览器端请先使用“保存项目”选择下载位置。");
                    return;
                }

                OnError?.Invoke("无法确定项目文件位置");
                return;
            }

            if (OperatingSystem.IsBrowser()
                && path.StartsWith("browser://", StringComparison.OrdinalIgnoreCase))
            {
                var fileName = path["browser://".Length..].Trim();
                if (string.IsNullOrWhiteSpace(fileName))
                    fileName = "project.json";
                if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    fileName += ".json";

                if (BrowserFilePickerInterop.HasWriteHandle())
                {
                    var ok = await BrowserFilePickerInterop.WritePickedTextAsync(jsonContent, "application/json;charset=utf-8").ConfigureAwait(true);
                    if (ok)
                    {
                        OnMessage?.Invoke($"项目文件已保存：{fileName}");
                        return;
                    }

                    OnError?.Invoke("无法写回已打开的文件（浏览器权限不足或不支持覆盖写入）。请重新通过“打开项目”选择文件，或先使用“保存项目”另存为获取文件句柄。");
                    return;
                }

                BrowserDownloadInterop.DownloadText(fileName, jsonContent, "application/json;charset=utf-8");
                OnMessage?.Invoke($"项目文件已保存：{fileName}");
                return;
            }

            if (OperatingSystem.IsBrowser())
            {
                OnError?.Invoke("浏览器端无法直接写入本地路径，请先使用“保存项目”选择下载位置。");
                return;
            }

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            await File.WriteAllTextAsync(path, jsonContent, Encoding.UTF8).ConfigureAwait(true);
            _projectDocument.SourceFileName = path;

            System.Diagnostics.Debug.WriteLine($"[MathChatView] 项目文件保存成功: {path}");
            OnMessage?.Invoke($"项目文件已保存：{path}");
        }
        catch (Exception ex)
        {
            // 捕获所有保存过程中的异常，打印错误日志
            System.Diagnostics.Debug.WriteLine($"[MathChatView] 保存项目文件失败: {ex.Message}");
            // 触发错误提示，将异常信息展示给用户
            OnError?.Invoke($"保存项目文件失败: {ex.Message}");
        }
        finally
        {
            // 无论保存成功还是失败，最终释放文件锁：如果锁的当前计数为0（已被获取），则释放锁
            if (_saveFileLock.CurrentCount == 0)
                _saveFileLock.Release();
        }
    }

    // 供UI调用的保存方法，async void是事件处理等UI场景的规范用法
    private async void SaveProjectFile()
    {
        // 等待异步保存方法执行完成
        await SaveProjectFileAsync();
    }
}

public partial class CreatPro
{
    /// <summary>
    /// 根据指定路径类型保存项目JSON内容的异步方法，支持本地和服务器两种存储场景
    /// </summary>
    /// <param name="topLevel">Avalonia框架的TopLevel对象，用于获取存储服务（可空）</param>
    /// <param name="json">要保存的项目JSON字符串内容</param>
    /// <param name="saveLocation">保存位置标识，"local"表示本地，其他值表示服务器</param>
    /// <param name="userAccount">当前登录的用户账号，用于拼接服务器路径</param>
    /// <param name="projectName">项目名称，用于生成文件名和服务器路径</param>
    /// <returns>异步返回元组，第一个元素表示是否保存成功，第二个元素返回保存后的路径</returns>
    private async System.Threading.Tasks.Task<(bool ok, string savedPath)> SaveProjectJsonWithPathAsync(TopLevel? topLevel, string json, string saveLocation, string userAccount, string projectName)
    {
        // 判断保存位置是否为本地
        if (saveLocation == "local")
        {
            if (OperatingSystem.IsBrowser())
            {
                var suggestedFileName = (projectName ?? "").Trim();
                if (string.IsNullOrWhiteSpace(suggestedFileName))
                    suggestedFileName = "project";
                if (!suggestedFileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    suggestedFileName += ".json";

                var savedName = await BrowserFilePickerInterop.SaveTextAsAsync(suggestedFileName, json, "application/json;charset=utf-8").ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(savedName))
                {
                    var savedPath = $"browser://{savedName}";
                    System.Diagnostics.Debug.WriteLine($"[CreatPro] 新建项目已保存到本地: {savedPath}");
                    return (true, savedPath);
                }
                return (false, string.Empty);
            }

            // 优先使用传入的topLevel对象进行本地保存流程
            if (topLevel != null)
            {
                // 初始化文件保存选择器的配置选项
                var options = new FilePickerSaveOptions
                {
                    Title = "保存项目文件", // 保存对话框的标题文本
                    // 配置文件类型筛选器，仅允许选择JSON格式文件
                    FileTypeChoices = new[] { new FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } } },
                    // 设置对话框默认显示的文件名，格式为"项目名.json"
                    SuggestedFileName = $"{projectName}.json"
                };
                // 不设置SuggestedStartLocation：已知文件夹解析在本机返回空路径时会导致原生保存对话框抛出"The path is empty"

                // 弹出系统文件保存选择器，等待用户选择保存位置并确认
                var file = await topLevel.StorageProvider.SaveFilePickerAsync(options).ConfigureAwait(true);
                // 检查用户是否成功选择并确认了保存文件
                if (file != null)
                {
                    // 异步打开选中文件的写入流，使用using自动释放资源
                    await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
                    // 将JSON字符串转换为UTF8编码的字节数组，准备写入文件
                    var jsonBytes = System.Text.Encoding.UTF8.GetBytes(json);
                    // 异步将字节数组全部内容写入文件流
                    await stream.WriteAsync(jsonBytes, 0, jsonBytes.Length).ConfigureAwait(true);
                    // 刷新流的缓冲区，确保所有数据都写入磁盘
                    await stream.FlushAsync().ConfigureAwait(true);
                    var savedPath = OperatingSystem.IsBrowser()
                        ? $"browser://{file.Name}"
                        : (StoragePathHelper.TryGetLocalPath(file) ?? "");
                    System.Diagnostics.Debug.WriteLine($"[CreatPro] 新建项目已保存到本地: {savedPath}");
                    return (true, savedPath);
                }
                // 用户取消了保存对话框，返回保存失败和空路径
                return (false, string.Empty);
            }
            // 传入的topLevel为空时，尝试通过桌面应用生命周期获取主窗口
            else
            {
                // 尝试将当前应用程序生命周期转换为经典桌面样式的生命周期对象
                var desktop = Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
                // 验证桌面生命周期对象和主窗口是否成功获取
                if (desktop?.MainWindow != null)
                {
                    // 初始化文件保存选择器的配置选项
                    var options = new FilePickerSaveOptions
                    {
                        Title = "保存项目文件", // 保存对话框的标题文本
                        // 配置文件类型筛选器，仅允许选择JSON格式文件
                        FileTypeChoices = new[] { new FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } } },
                        // 设置对话框默认显示的文件名，格式为"项目名.json"
                        SuggestedFileName = $"{projectName}.json"
                    };
                    // 不设置SuggestedStartLocation：已知文件夹解析在本机返回空路径时会导致原生保存对话框抛出"The path is empty"

                    // 从主窗口的存储服务弹出文件保存选择器，等待用户操作
                    var file = await desktop.MainWindow.StorageProvider.SaveFilePickerAsync(options).ConfigureAwait(true);
                    // 检查用户是否成功选择并确认了保存文件
                    if (file != null)
                    {
                        // 异步打开选中文件的写入流，使用using自动释放资源
                        await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
                        // 使用JSON序列化器直接将JSON字符串序列化写入流（此处原逻辑为重复序列化，保留原实现）
                        await System.Text.Json.JsonSerializer.SerializeAsync(stream, json).ConfigureAwait(true);
                        var savedPath = OperatingSystem.IsBrowser()
                            ? $"browser://{file.Name}"
                            : (StoragePathHelper.TryGetLocalPath(file) ?? "");
                        System.Diagnostics.Debug.WriteLine($"[CreatPro] 新建项目已保存到本地: {savedPath}");
                        return (true, savedPath);
                    }
                }
                // 无法获取有效窗口或用户取消保存，返回保存失败和空路径
                return (false, string.Empty);
            }
        }
        // 保存位置为服务器的处理分支
        else
        {
            // 验证用户是否已登录，即用户会话中是否存在有效令牌
            if (string.IsNullOrWhiteSpace(UserSession.Token))
            {
                // 未登录时抛出未授权访问异常，提示用户先登录
                throw new UnauthorizedAccessException("保存到服务器需要先登录。请先登录您的账号。");
            }

            // 创建30秒超时的取消令牌源，防止服务器请求无限等待
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            // 调用服务器保存方法，将项目JSON内容上传到服务器
            await CreatProModels.SaveProjectToServerAsync($"{projectName}.json", json, cts.Token).ConfigureAwait(true);
            // 输出调试日志，记录服务器端的保存路径
            System.Diagnostics.Debug.WriteLine($"[CreatPro] 新建项目已保存到服务器: server://{userAccount}/{projectName}.json");
            // 返回保存成功结果，拼接自定义的服务器格式路径
            return (true, $"server://{userAccount}/{projectName}.json");
        }
    }
}
}

namespace EconomicEvaluation.Client.ViewModels
{
public partial class MathViewModel
{
    // 异步保存项目的入口方法，供外部调用触发保存流程
    public Task SaveProjectAsync()
    {
        return SaveProjectAsync(null);
    }

    public async Task SaveProjectAsync(object? parameter)
    {
        // 检查核心项目文档对象是否为空，为空则无法执行保存
        if (_projectDocument == null)
        {
            // 弹出提示框告知用户没有可保存的项目
            ShowMessage("保存", "当前没有打开的项目");
            // 空文档直接终止保存流程
            return;
        }

        // 判断当前是否已绑定有效的存储文件对象，若未绑定则进入文件选择流程
        if (CurrentProjectFile is not IStorageFile file)
        {
            var sourcePath = (_projectDocument.SourceFileName ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(sourcePath)
                && !sourcePath.StartsWith("browser://", StringComparison.OrdinalIgnoreCase)
                && !sourcePath.StartsWith("server://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var jsonContent = _projectDocument.ToJsonString();
                    await File.WriteAllTextAsync(sourcePath, jsonContent, Encoding.UTF8).ConfigureAwait(true);
                    CurrentProjectData = jsonContent;
                    return;
                }
                catch
                {
                    // 回退到原有另存为流程，避免影响正常保存功能。
                }
            }

            // 调用内部方法获取当前视图的TopLevel窗口层级对象，用于调用系统存储服务
            var topLevel = GetTopLevelFromParameter(parameter);
            // 验证TopLevel对象及其存储服务是否可用，且支持保存操作
            if (topLevel?.StorageProvider is null || !topLevel.StorageProvider.CanSave)
            {
                if (OperatingSystem.IsBrowser())
                {
                    var projectNameFallback = (ProjectName ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(projectNameFallback) || projectNameFallback == "未选择")
                        projectNameFallback = "project";

                    var jsonContentFallback = _projectDocument.ToJsonString();
                    if (BrowserFilePickerInterop.HasWriteHandle())
                    {
                        var ok = await BrowserFilePickerInterop.WritePickedTextAsync(jsonContentFallback, "application/json;charset=utf-8").ConfigureAwait(true);
                        if (ok)
                        {
                            CurrentProjectData = jsonContentFallback;
                            _projectDocument.SourceFileName = $"browser://{projectNameFallback}.json";
                            return;
                        }
                    }

                    var savedName = await BrowserFilePickerInterop.SaveTextAsAsync($"{projectNameFallback}.json", jsonContentFallback, "application/json;charset=utf-8").ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(savedName))
                    {
                        CurrentProjectData = jsonContentFallback;
                        _projectDocument.SourceFileName = $"browser://{savedName}";
                        return;
                    }

                    BrowserDownloadInterop.DownloadText($"{projectNameFallback}.json", jsonContentFallback, "application/json;charset=utf-8");
                    CurrentProjectData = jsonContentFallback;
                    _projectDocument.SourceFileName = $"browser://{projectNameFallback}.json";
                    return;
                }

                // 平台不支持文件保存时弹出提示
                ShowMessage("保存", "当前平台不支持文件保存");
                // 终止保存流程
                return;
            }

            // 处理项目名称：先去除首尾空白，处理空名称或默认无效名称的情况
            var projectName = (ProjectName ?? "").Trim();
            // 如果处理后的项目名称为空，或是默认的"未选择"占位符，统一设置为默认文件名"project"
            if (string.IsNullOrWhiteSpace(projectName) || projectName == "未选择")
                projectName = "project";

            // 初始化系统文件保存对话框的配置参数
            var options = new FilePickerSaveOptions
            {
                // 对话框标题文本，显示在系统窗口标题栏
                Title = "保存项目文件",
                // 文件类型筛选器，仅允许用户选择或保存为JSON格式文件
                FileTypeChoices = new[] { new FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } } },
                // 对话框默认填充的文件名，组合处理后的项目名和.json后缀
                SuggestedFileName = $"{projectName}.json"
            };

            // 弹出系统原生的文件保存选择器，等待用户选择路径并确认，ConfigureAwait(true)保持原UI上下文执行
            var selected = await topLevel.StorageProvider.SaveFilePickerAsync(options).ConfigureAwait(true);
            // 如果用户取消了保存对话框（返回空文件对象），直接终止保存流程
            if (selected == null)
                return;

            // 用户成功选择文件后，将选中的存储文件对象赋值给局部变量file
            file = selected;
            // 更新ViewModel中的当前项目文件绑定，下次保存可直接使用该路径
            CurrentProjectFile = file;
        }

        // 进入核心保存逻辑的异常捕获块，处理所有写入过程中的错误
        try
        {
            // 将选中的本地文件路径更新到项目文档的源文件路径字段中，持久化记录保存位置
            var localPath = (StoragePathHelper.TryGetLocalPath(file) ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(localPath))
                _projectDocument.SourceFileName = localPath;
            // 调用项目文档的序列化方法，将整个文档对象转换为JSON字符串
            var jsonContent = _projectDocument.ToJsonString();

            // 异步打开存储文件的写入流，await using保证流使用完毕后自动释放资源
            await using var stream = await file.OpenWriteAsync();
            // 检查流是否支持随机读写（可定位流位置），如果支持则清空原有内容避免残留旧数据
            if (stream.CanSeek)
            {
                // 将流的读写指针重置到流的起始位置
                stream.Position = 0;
                // 截断流的长度为0，彻底删除原有文件内容
                stream.SetLength(0);
            }
            // 创建流写入器，绑定到文件流，using同步释放写入器资源
            await using var writer = new StreamWriter(stream);
            // 异步将序列化后的JSON字符串全部写入文件流
            await writer.WriteAsync(jsonContent);

            // 更新ViewModel中的当前项目原始数据字段，记录本次保存的JSON内容
            CurrentProjectData = jsonContent;
        }
        catch (Exception ex)
        {
            // 捕获保存过程中所有异常，弹出错误提示框，将异常信息展示给用户
            ShowMessage("保存失败", $"保存项目时发生错误：{ex.Message}");
        }
    }

    // 重新计算所有项目数据并保存的复合方法，供外部调用
    public async Task RecalculateAndSaveAsync()
    {
        // 检查核心项目文档对象是否为空，为空则无法执行计算和保存
        if (_projectDocument == null)
        {
            // 弹出提示框告知用户没有可操作的项目
            ShowMessage("重新计算", "当前没有打开的项目");
            // 空文档直接终止流程
            return;
        }

        // 进入计算和保存的异常捕获块，处理过程中所有错误
        try
        {
            // 调用项目文档的全局重计算方法，更新所有公式和计算结果
            _projectDocument.RecalculateAll();
            // 重计算完成后，调用上述的保存项目方法，将更新后的文档写入文件
            await SaveProjectAsync();
        }
        catch (Exception ex)
        {
            // 捕获过程中所有异常，弹出错误提示框展示失败原因
            ShowMessage("重新计算失败", $"重新计算时发生错误：{ex.Message}");
        }
    }
}

public partial class DocumentViewModel
{
    // 文档保存的私有异步方法，供当前ViewModel内部调用
    private async Task SaveDocumentAsync()
    {
        // 检查当前绑定的项目对象是否为空，为空则无法执行保存
        if (_project is null)
        {
            // 向聊天窗口或系统消息区域添加提示，引导用户先打开项目
            AddSystemMessage("请先打开项目文件。");
            // 空项目直接终止保存流程
            return;
        }
        // 进入保存逻辑的异常捕获块，处理持久化过程中的错误
        try
        {
            if (SaveProjectRequested != null)
            {
                await SaveProjectRequested().ConfigureAwait(false);
                AddSystemMessage("已保存到当前项目文件。");
                return;
            }

            // 调用项目持久化服务的自动保存方法，若满足保存条件则写入文件，ConfigureAwait(false)表示不强制回到原上下文
            await _projectPersistenceService.SaveIfPossibleAsync(_project).ConfigureAwait(false);
            // 保存成功后向系统消息区域添加成功提示
            AddSystemMessage("已保存到当前项目文件。");
        }
        catch (Exception ex)
        {
            // 捕获保存过程中所有异常，将错误信息添加到系统消息区域告知用户
            AddSystemMessage($"保存失败：{ex.Message}");
        }
    }
}

internal partial class CreatProModels
{
    public static async Task SaveProjectToServerAsync(string fileName, string content, CancellationToken ct = default)
    {
        var serverBaseUrl = GetServerBaseUrl();
        var saveProjectPath = GetSaveProjectPath();
        var fullUrl = $"{serverBaseUrl}{saveProjectPath}";

        using var httpClient = new HttpClient();
        httpClient.Timeout = TimeSpan.FromSeconds(30);

        if (!string.IsNullOrWhiteSpace(UserSession.Token))
        {
            httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", UserSession.Token);
        }

        var requestBody = new System.Text.Json.Nodes.JsonObject
        {
            ["fileName"] = fileName
        };
        
        var contentNode = System.Text.Json.Nodes.JsonNode.Parse(content);
        requestBody["content"] = contentNode;

        var jsonContent = requestBody.ToJsonString(new System.Text.Json.JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        var stringContent = new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json");

        System.Diagnostics.Debug.WriteLine($"[SaveProjectToServer] URL: {fullUrl}");
        System.Diagnostics.Debug.WriteLine($"[SaveProjectToServer] Token: {(string.IsNullOrWhiteSpace(UserSession.Token) ? "NULL" : UserSession.Token.Substring(0, Math.Min(20, UserSession.Token.Length)) + "...")}");
        System.Diagnostics.Debug.WriteLine($"[SaveProjectToServer] Request Body: {jsonContent}");

        var response = await httpClient.PostAsync($"{serverBaseUrl}{saveProjectPath}", stringContent, ct).ConfigureAwait(false);
        
        var responseContent = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        System.Diagnostics.Debug.WriteLine($"[SaveProjectToServer] Response Status: {response.StatusCode}");
        System.Diagnostics.Debug.WriteLine($"[SaveProjectToServer] Response Body: {responseContent}");
        
        if (!response.IsSuccessStatusCode)
        {
            if ((int)response.StatusCode == 401)
            {
                throw new UnauthorizedAccessException($"保存失败：未授权访问 (401)。请检查是否已登录。响应内容：{responseContent}");
            }
            throw new HttpRequestException($"保存失败：{response.StatusCode} {response.ReasonPhrase}。响应内容：{responseContent}");
        }
    }

    private static string GetSaveProjectPath()
    {
        return ServerEndpointResolver.NormalizePath(ConfigManager.Settings.SaveProjectPath, "/save-project-file");
    }
}

}

namespace EconomicEvaluation.Client.Services
{
public sealed class ProjectPersistenceService
{
    public async Task SaveIfPossibleAsync(ProjectDocument doc)
    {
        if (doc == null)
            throw new ArgumentNullException(nameof(doc));

        var path = (doc.SourceFileName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("当前项目没有可用的文件路径（SourceFileName为空），请先手动保存项目文件。");

        var json = doc.ToJsonString();
        await File.WriteAllTextAsync(path, json, Encoding.UTF8).ConfigureAwait(false);
    }
}


}
