# 经济评价系统客户端（EconomicEvaluation.Client）

基于 [Avalonia](https://avaloniaui.net/) 与 .NET 10 构建的经济评价系统客户端，一套代码同时提供**桌面端**（Windows）与**浏览器端**（WebAssembly）两种运行形态。客户端负责经济评价项目的建模、费用/效益表格录入、财务指标计算、敏感性分析、文档生成，以及通过 AI 对话自动填表等能力。

> 本项目为客户端。仓库内置社区版计算模板（离线可用），运行时连接后端服务（默认本地开发地址 `http://localhost:5277`）。

## 功能特性

- **项目管理**：新建/打开经济评价项目，按项目类型与评价类别（国民经济评价 / 财务评价）选择模板。
- **表格录入与计算**：费用表、效益表、投资与成本表等多类表格；支持常量填充、等差/等比/几何填充、插值填充等批量录入方式；内置公式求值。
- **财务与经济指标计算**：投资回收期、净现值（NPV）、内部收益率（IRR）等常用指标，敏感性分析图表。
- **文档生成**：基于 Markdown 生成评价文档，支持导出。
- **AI 对话填表**：内置 Chat 面板，可接入兼容 OpenAI 协议的模型服务（如 DeepSeek、阿里云百炼等），由对话结果自动回填表格；支持自定义模型地址与 API Key。
- **跨端运行**：桌面端（Avalonia Desktop）与 Web 端（Avalonia Browser / WebAssembly）共用同一套 UI 与业务逻辑。
- **离线模板**：社区版随客户端打包内置计算模板快照，无需后端即可完成基础建模。

## 技术栈

| 分类 | 选型 |
| --- | --- |
| 运行时 / SDK | .NET 10 |
| UI 框架 | Avalonia 12（Desktop + Browser） |
| MVVM | CommunityToolkit.Mvvm |
| 表格 / 编辑器 | Avalonia.Controls.DataGrid、Avalonia.AvaloniaEdit |
| Markdown | Markdig |
| Office 文档 | ClosedXML、NPOI |
| 包管理 | NuGet 中央包管理（`Directory.Packages.props`） |

## 目录结构

```
EconomicEvaluation.Client/
├─ EconomicEvaluation.Client.slnx           # 解决方案（.slnx 格式）
├─ Directory.Packages.props                 # 中央包版本管理
├─ EconomicEvaluation.Client/               # 共享库：UI、ViewModel、模型、服务
│  ├─ Assets/                               # 图标与内置字体
│  ├─ Configuration/                        # 运行时配置（economic_evaluation.config 等）
│  ├─ Models/                               # 指标计算与领域模型
│  ├─ Services/                             # 登录、导出、模板、日志、LLM 等服务
│  ├─ ViewModels/                           # MVVM ViewModel
│  └─ Views/                                # Avalonia 视图（.axaml）
├─ EconomicEvaluation.Client.Desktop/       # 桌面端入口（WinExe）
├─ EconomicEvaluation.Client.Browser/       # Web 端入口（WebAssembly）
├─ Templates/ServerTemplate/                # 内置计算模板快照（随构建复制到输出目录）
└─ Docker/Web/                              # Web 端 Nginx 静态托管镜像工程
```

> 说明：Windows 安装包工程（Inno Setup）与一键打包脚本属于内部打包资料，不随本开源仓库分发。

## 环境要求

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- 构建 / 运行 **Web 端** 还需安装 WebAssembly 工作负载：

  ```powershell
  dotnet workload install wasm-tools
  ```

- 打包 Windows 安装包另需 [Inno Setup 6](https://jrsoftware.org/isinfo.php)（安装包工程为内部资料，不随本仓库分发）。

## 构建与运行

```powershell
# 还原依赖
dotnet restore EconomicEvaluation.Client.slnx

# 构建整个解决方案
dotnet build EconomicEvaluation.Client.slnx -c Release
```

桌面端：

```powershell
dotnet run --project EconomicEvaluation.Client.Desktop
```

Web 端（浏览器）：

```powershell
dotnet run --project EconomicEvaluation.Client.Browser
```

## 配置说明

客户端运行时读取 `Configuration/economic_evaluation.config`（XML）用于连接后端与若干功能开关，关键配置项：

| 配置项 | 说明 | 默认值 |
| --- | --- | --- |
| `ServerBaseUrl` | 后端服务基础地址 | `http://localhost:5277` |
| `LoginPath` / `TokensPath` | 登录与令牌接口路径 | `/login` / `/get-tokens` |
| `TemplatesPath` 等 | 模板相关接口路径 | 见配置文件 |
| `HelpWebsiteUrl` | 帮助文档地址（菜单「账户 → 帮助」打开） | 本 GitHub 仓库地址 |
| `RequestTimeoutSeconds` | 请求超时时间（秒） | `1200` |
| `ClientLogEnabled` 等 | 客户端日志开关与阈值 | 见配置文件 |

> 桌面端安装包会写入真实后端地址；`__ORIGIN__` 仅适用于浏览器部署场景。

## 部署

- **Web 端（Docker / Nginx）**：见 [Docker/Web/README.md](Docker/Web/README.md)。
- **Windows 桌面端**：使用安装包 `经济评价系统_Setup_<版本>_win-x64.exe` 安装。安装包内置 .NET 10 Windows Desktop Runtime（Microsoft 官方提供，MIT 许可，允许再分发）；若系统已安装 .NET 10 桌面运行时，安装程序会自动跳过其安装。产权与许可声明详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 社区版软件使用说明

社区版（Community Edition）随客户端内置计算模板快照，**无需登录、无需后端服务即可离线使用**，适合个人用户进行基础的工程经济评价建模、录入、计算与敏感性分析。

### 1. 安装与启动

1. 运行安装包 `经济评价系统_Setup_0.1.1_win-x64.exe`，按向导完成安装（可勾选创建桌面快捷方式）。
2. 若系统未安装 .NET 10 桌面运行时，安装程序会自动安装内置的运行时。
3. 启动「经济评价系统」后进入主界面；在登录窗口点击**「以社区版离线体验（无需登录）」**即可直接使用。

### 2. 界面概览

- **顶部菜单**：文件（新建项目 / 打开项目）、导出（经济表 / 经济指标表 / 敏感性分析表）、账户（登录 / 帮助 / 退出登录）。
- **左侧导航**：投资成本、费用、效益、成本/费用及效益表、经济表、敏感性分析表等。
- **帮助**：点击菜单「账户 → 帮助」将在浏览器打开本项目 GitHub 仓库页面（<https://github.com/hj2018118/EconomicEvaluation.Client>）。

### 3. 新建项目

1. 菜单「文件 → 新建项目」，在项目创建窗口填写：
   - 项目名称、项目起始时间（年）、项目计算期、项目投资期、基准收益率（%）；
   - **评价类型**：国民经济评价 或 财务评价；
   - **项目类型与计算模板**：模板列表随项目类型联动，内置模板涵盖**公路项目**（高/低等级 × 国民经济/财务评价）与**市政工程**（道路桥隧、给排水、园林绿化、环卫、燃气、供热等）。
2. 点击「创建并保存」，选择本地保存位置，项目以 JSON 文件形式保存在本机。

### 4. 数据录入

- **手工录入**：在左侧导航进入对应表格（投资成本、费用、效益等），直接编辑单元格。
- **批量填充**：选中单元格后通过右键菜单/填充功能支持**常数、等差、等比、线性插值、等间隔**填充，填充完成后可设置四舍五入位数。
- **重新计算**：表格数据修改后，点击表格区域的「重新计算」按钮，内置公式引擎会自动更新相关指标。

### 5. 指标计算与敏感性分析

- **经济表**：左侧导航「经济表」中切换「经济表 / 经济指标」查看计算结果，包括净现值（NPV）、动态/静态投资回收期，以及国民经济评价口径的 ENPV、EIRR、费用效益比（B-C）与可行性结论。
- **敏感性分析**：左侧导航「敏感性分析表」，提供效益×费用变动（±20% 档）热力矩阵，以及折现率敏感性折线图与数据表。
- **导出**：菜单「导出」可将经济表、经济指标表、敏感性分析表导出为 Excel（.xlsx）文件。

### 6. 打开已有项目

菜单「文件 → 打开项目」，选择此前保存的项目 JSON 文件即可继续编辑与计算。

### 7. 社区版功能范围

| 功能 | 社区版 | 说明 |
| --- | --- | --- |
| 项目管理、表格录入、指标计算、敏感性分析、Excel 导出 | ✅ 可用 | 离线可用 |
| 内置计算模板 | ✅ 只读 | 使用随客户端打包的模板快照，不接收服务端模板更新，不支持自定义模板 |
| AI 对话填表（Chat）、文档生成、大模型配置 | ❌ 不可用 | 需登录服务端账号后使用（面向专业版场景） |

> 如需 AI 对话填表、评价文档生成等能力，请通过「账户 → 登录」连接部署了后端服务的服务器后使用。

## 内置模板

社区版使用随客户端打包的模板快照，位于仓库 `Templates/ServerTemplate/`，构建时复制到输出目录 `Templates/ServerTemplate/`，由 `BundledTemplateSource` 在运行时加载（浏览器环境不支持本地文件系统，将回退到服务端模板源）。内置模板对社区版为只读。

## 第三方组件与字体

本项目使用了若干开源库与字体，详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 贡献

欢迎提交 Issue 与 Pull Request。

## 开发与文档说明

本仓库的源代码开发与说明文档编写（含 README 中的「社区版软件使用说明」）均使用了 **Qwen（千问）大语言模型辅助编程/辅助生成**，并经人工核对与修订；如内容与实际软件行为存在出入，请以软件实际界面为准，欢迎通过 Issue 指正。

## 许可证

本项目**社区版（Community Edition）**基于 [MIT License](LICENSE) 开源，版权所有 (c) 2026 EconomicEvaluation。**MIT 许可证仅适用于社区版**，专业版及其他商业版本不在该许可证授权范围内。
