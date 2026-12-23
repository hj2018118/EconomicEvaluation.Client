# 第三方组件与许可声明

本项目在构建或运行过程中使用了以下第三方组件与资源。以下信息基于各组件随包分发的元数据整理，**最终以各组件的官方许可文本为准**。

## NuGet 依赖

| 组件 | 许可证 |
| --- | --- |
| Avalonia、Avalonia.Themes.Fluent、Avalonia.Desktop、Avalonia.Browser、Avalonia.Controls.DataGrid、Avalonia.AvaloniaEdit、Avalonia.Fonts.Inter | MIT |
| AvaloniaUI.DiagnosticsSupport | 包元数据未声明许可证表达式（仅 Debug 构建使用的开发者工具，请以其上游仓库为准） |
| CommunityToolkit.Mvvm | MIT |
| ClosedXML | MIT |
| NPOI | OSMF EULA（基于 Apache-2.0 的 Open Source Maintenance Fee 许可，见下方说明） |
| Markdig | BSD-2-Clause |
| System.Security.Cryptography.Xml | MIT（.NET 运行时组件） |
| xunit、xunit.runner.visualstudio | Apache-2.0 |
| coverlet.collector | MIT |

> **NPOI 特别说明**：自 2.8.0 起，NPOI 采用 OSMF EULA（Open Source Maintenance Fee EULA）。该许可基于 Apache-2.0，但要求达到一定规模的商业使用者支付维护费以支持开源维护者。本项目在 `EconomicEvaluation.Client.csproj` 中通过 `<AcceptNPOIOSMFLicense>true</AcceptNPOIOSMFLicense>` 接受该许可。若你将本项目用于商业用途，请自行确认是否满足 OSMF 的相关要求，详见 <https://github.com/nissl-lab/npoi>。

## 内置字体

| 字体文件 | 字体 | 许可证 |
| --- | --- | --- |
| `EconomicEvaluation.Client/Assets/fonts/AlibabaPuHuiTi-3-55-Regular.ttf` | 阿里巴巴普惠体 3.0 | 阿里巴巴普惠体许可（免费商用，详见阿里官方说明） |
| `EconomicEvaluation.Client/Assets/fonts/NotoColorEmoji-Regular.ttf` | Noto Color Emoji | SIL Open Font License 1.1 |
| （随 Avalonia.Fonts.Inter 提供） | Inter | SIL Open Font License 1.1 |

## 内置模板

`Templates/ServerTemplate/` 下的计算模板、文档模板与工作流配置为本项目自有内容，随社区版以 MIT 许可证发布（MIT 许可证仅适用于社区版，见 [LICENSE](LICENSE)）。

## 安装包内置的 .NET 运行时

Windows 安装包（Inno Setup）会内置并自动安装 **.NET 10 Windows Desktop Runtime（x64）** 运行安装器（`windowsdesktop-runtime-win-x64.exe`），用于在未安装运行时的计算机上部署本应用。特此声明：

- 该运行时安装器由 **Microsoft 官方提供**（来源：<https://dotnet.microsoft.com/download/dotnet/10.0>），**不属于本项目产物**，其版权归 Microsoft 所有。
- .NET 运行时本身依据 **MIT 许可证** 开源（详见 <https://github.com/dotnet/runtime/blob/main/LICENSE.TXT>），Microsoft 允许再分发运行时安装程序。
- 本项目仅以**未经修改的原始安装包**形式随附该运行时，不对其做任何修改、拆分或重新授权；其使用受 Microsoft 相应条款约束。
- 若目标机器已安装 .NET 10 桌面运行时，安装程序将自动跳过运行时的安装。

---

如你认为本清单存在遗漏或错误，欢迎通过 Issue 或 PR 指正。
