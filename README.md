# VideoManager

适用于 Windows 11 的本地视频文件管理软件，支持视频扫描索引、分类管理、预览播放、文件操作、标签管理与全文搜索。

## 目录

- [技术栈](#技术栈)
- [环境要求](#环境要求)
- [快速开始](#快速开始)
- [项目结构](#项目结构)
- [构建与运行](#构建与运行)
- [配置说明](#配置说明)
- [核心功能说明](#核心功能说明)
- [常见问题（FAQ）](#常见问题faq)
- [开发约定](#开发约定)

---

## 技术栈

| 层 | 技术 | 说明 |
|---|---|---|
| UI 层 | WinUI 3 (Windows App SDK 1.5) + .NET 8 | Windows 11 原生控件、Mica 背景、x:Bind 编译时绑定 |
| MVVM | CommunityToolkit.Mvvm 8.2 | 源生成器 `[ObservableProperty]` / `[RelayCommand]` |
| 数据访问 | EF Core 8 + SQLite | FTS5 全文索引、DbContextFactory 模式 |
| 媒体 | FFmpegInteropX + WinRT MediaPlayer | 扩展 MKV/AVI/FLV 等格式支持 |
| 日志 | Serilog | 文件滚动日志 + Debug 输出 |
| DI | Microsoft.Extensions.Hosting | Generic Host + 单例/瞬态生命周期 |

---

## 环境要求

### 必备组件

| 组件 | 版本要求 | 安装方式 |
|---|---|---|
| Windows 操作系统 | Windows 10 19041+（推荐 Windows 11） | - |
| .NET SDK | .NET 8.0+ | https://dotnet.microsoft.com/download |
| Visual Studio 2022 | 17.10+ | 含「.NET 桌面开发」与「通用 Windows 平台开发」工作负载 |
| Windows App SDK | 1.5+ | 通过 VS Installer 安装 |
| Windows 10 SDK | 10.0.19041.0+ | 通过 VS Installer 安装 |

### 可选组件

- **FFmpegInteropX**：扩展视频格式支持（MKV/AVI/FLV/WEBM 等非原生格式的元数据提取与播放）。已通过 NuGet 自动恢复。

### 验证环境

```powershell
# 验证 .NET SDK
dotnet --version

# 验证 Windows App SDK workload
dotnet workload list
```

---

## 快速开始

### 1. 获取源码

```powershell
git clone <repo-url> k:\VideoManager
cd k:\VideoManager
```

### 2. 还原 NuGet 包

```powershell
dotnet restore VideoManager.sln
```

### 3. 编译运行

```powershell
# Debug 模式编译运行（默认 x64）
dotnet build VideoManager.sln -c Debug -p:Platform=x64
dotnet run --project src\VideoManager.App\VideoManager.App.csproj -c Debug -p:Platform=x64
```

或在 Visual Studio 中：
1. 打开 `VideoManager.sln`
2. 选择 `x64` 平台与 `Debug` 配置
3. 按 `F5` 调试启动，或 `Ctrl+F5` 直接运行

### 4. 首次启动验证

- 应用启动后会自动创建 SQLite 数据库文件于 `%LOCALAPPDATA%\VideoManager\library.db`
- 日志文件位于 `%LOCALAPPDATA%\VideoManager\Logs\app-YYYYMMDD.log`
- 缩略图缓存位于 `%LOCALAPPDATA%\VideoManager\Thumbs\`

---

## 项目结构

```
k:\VideoManager\
├── VideoManager.sln
├── .gitignore
├── README.md
├── src\
│   ├── VideoManager.Core\              # 核心层：实体、接口、常量、枚举
│   │   ├── Models\
│   │   │   ├── Entities\               # Video / Tag / VideoTag / ScanRootEntity
│   │   │   ├── Enums.cs                # VideoGroupKind / ViewMode / SortDirection / AppThemeMode
│   │   │   ├── VideoSortCriteria.cs    # 排序条件 record
│   │   │   └── ...
│   │   ├── Constants\
│   │   │   └── VideoFormats.cs         # 支持的扩展名、应用常量
│   │   └── Services\Interfaces\        # 仓储、服务接口
│   │
│   ├── VideoManager.Data\              # 数据层：EF Core + SQLite
│   │   ├── LibraryDbContext.cs         # DbContext 与实体映射
│   │   ├── DatabaseInitializer.cs      # 自动建表、FTS5 索引、完整性检查
│   │   ├── DatabasePathProvider.cs     # 数据库/日志/缩略图路径
│   │   └── Repositories\
│   │       ├── VideoRepository.cs      # 含 FTS5 全文检索
│   │       ├── TagRepository.cs
│   │       └── ScanRootRepository.cs
│   │
│   └── VideoManager.App\               # 应用层：WinUI 3 + 服务 + VM
│       ├── App.xaml(.cs)               # 应用入口、Host 构建、异常兜底
│       ├── MainWindow.xaml(.cs)        # 主窗口、NavigationView、搜索框
│       ├── app.manifest                # DPI 感知、通用控件依赖
│       ├── Package.appxmanifest        # MSIX 清单（broadFileSystemAccess）
│       ├── Themes\AppTheme.xaml        # Light/Dark 双主题色
│       ├── Converters\Converters.cs    # 8 个值转换器
│       ├── Hosting\
│       │   └── ServiceCollectionExtensions.cs  # DI 注册中心
│       ├── Services\
│       │   ├── FileScannerService.cs   # 视频扫描、批量入库
│       │   ├── FileOperationService.cs # 复制/移动/删除/重命名
│       │   ├── ThumbnailService.cs     # 缩略图生成（MediaThumbnail）
│       │   ├── MetadataService.cs      # 元数据提取（原生 + FFmpeg）
│       │   ├── WatcherService.cs       # FileSystemWatcher 防抖
│       │   ├── IndexingService.cs      # 索引服务
│       │   ├── SearchService.cs        # 搜索服务（封装仓储）
│       │   ├── TagService.cs           # 标签服务
│       │   ├── ThemeService.cs         # 主题持久化与系统跟随
│       │   ├── DialogService.cs        # ContentDialog 封装
│       │   └── NavigationService.cs    # 页面导航
│       ├── ViewModels\                 # 视图模型（CommunityToolkit.Mvvm）
│       │   ├── VideoLibraryViewModel.cs
│       │   ├── PlayerViewModel.cs
│       │   ├── SettingsViewModel.cs
│       │   └── ViewModelBase.cs
│       └── Views\
│           ├── VideoLibraryPage.xaml(.cs)  # 视频库主页
│           ├── PlayerPage.xaml(.cs)        # 播放器页
│           └── SettingsPage.xaml(.cs)      # 设置页
│
└── tests\
    └── VideoManager.Core.Tests\         # xUnit 单元测试
        ├── VideoRepositoryTests.cs
        └── VideoFormatsTests.cs
```

---

## 构建与运行

### 命令行构建

```powershell
# 还原依赖
dotnet restore VideoManager.sln

# Debug 构建（x64）
dotnet build VideoManager.sln -c Debug -p:Platform=x64

# Release 构建
dotnet build VideoManager.sln -c Release -p:Platform=x64

# 直接运行（Debug）
dotnet run --project src\VideoManager.App\VideoManager.App.csproj -c Debug -p:Platform=x64
```

### Visual Studio 构建

1. 打开 `VideoManager.sln`
2. 顶部配置栏选择 `Debug | x64`（或 `Release | x64`）
3. `Ctrl+Shift+B` 构建解决方案
4. `F5` 启动调试（自动部署并附加调试器）

### 运行单元测试

```powershell
dotnet test tests\VideoManager.Core.Tests\VideoManager.Core.Tests.csproj -c Debug
```

### MSIX 打包（可选）

```powershell
# 安装单文件 MSIX 打包工具
dotnet tool install -g Microsoft.DotNet.Mage

# 生成 MSIX 包
dotnet publish src\VideoManager.App\VideoManager.App.csproj -c Release -p:Platform=x64 -p:WindowsPackageType=MSIX
```

---

## 配置说明

### 数据库

| 项 | 默认值 | 修改位置 |
|---|---|---|
| 数据库文件路径 | `%LOCALAPPDATA%\VideoManager\library.db` | [DatabasePathProvider.cs](file:///k:/VideoManager/src/VideoManager.Data/DatabasePathProvider.cs) |
| 连接字符串 | `Data Source=<path>` | 同上 |
| 启用敏感日志 | DEBUG 模式下启用 | [ServiceCollectionExtensions.cs](file:///k:/VideoManager/src/VideoManager.App/Hosting/ServiceCollectionExtensions.cs) 第 32-34 行 |

### 日志

- **位置**：`%LOCALAPPDATA%\VideoManager\Logs\app-YYYYMMDD.log`
- **保留**：14 天
- **级别**：Information（默认），DEBUG 模式下含 SQL 语句
- **共享**：多进程可同时写入（`shared: true`）
- 配置入口：[App.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/App.xaml.cs) 第 28-38 行

### 缩略图

| 项 | 值 |
|---|---|
| 存储目录 | `%LOCALAPPDATA%\VideoManager\Thumbs\` |
| 命名规则 | `<video-id>.png` |
| 尺寸 | 256×256（[AppConstants.ThumbnailSize](file:///k:/VideoManager/src/VideoManager.Core/Constants/VideoFormats.cs#L32)） |
| 失效策略 | 文件被删除时通过 `MarkUnavailableAsync` 标记 |

### 支持的视频扩展名

默认支持（[VideoFormats.SupportedExtensions](file:///k:/VideoManager/src/VideoManager.Core/Constants/VideoFormats.cs#L8)）：

```
.mp4 .mkv .avi .mov .wmv .flv .webm
.m4v .mpg .mpeg .ts .m2ts .3gp .rmvb .rm
```

### 应用主题

- 持久化键：`AppThemeMode`（存储于 `ApplicationData.Current.LocalSettings`）
- 可选值：`System` / `Light` / `Dark`
- 配置入口：设置页 → 主题模式

### 文件系统权限

`Package.appxmanifest` 中声明了 `broadFileSystemAccess` 能力，使应用可访问用户选择的任意目录。首次运行时系统会提示用户授权「文件系统」权限。

---

## 核心功能说明

### 1. 扫描索引

- 入口：主窗口「扫描」按钮 → 弹出文件夹选择器
- 实现：[FileScannerService](file:///k:/VideoManager/src/VideoManager.App/Services/FileScannerService.cs)
- 流程：枚举目录 → 过滤扩展名 → 提取元数据 → 生成缩略图 → 批量入库（每 200 条/批）
- 进度：通过 `IProgress<ScanProgress>` 实时反馈「发现/索引/失败」计数

### 2. 搜索

- FTS5 全文索引：基于 SQLite FTS5 虚拟表，对 `FileName` 建立倒排索引
- 模糊匹配：使用 `MATCH` 操作符，支持 `OR` / `AND` / 前缀 `*`
- 维度筛选：扩展名、文件夹路径
- 排序：文件名、大小、创建时间、时长
- 防抖：搜索框输入间隔 300ms 内合并为一次查询（[MainWindow.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/MainWindow.xaml.cs) 第 168 行）

### 3. 播放器

- 控件：`MediaPlayerElement`
- 解码：原生 MediaSource + FFmpegInteropX 自动接管非原生格式
- 控制：播放/暂停、音量、倍速（0.5x ~ 2x）、进度条拖动 Seek
- 双向同步：VM ↔ MediaPlayer 通过 `_isInternalSeek` 标志避免回环
- 关键修复：[PlayerPage.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/Views/PlayerPage.xaml.cs) 第 36 行显式 `SetMediaPlayer`

### 4. 文件操作

- 支持：复制、移动、删除（送回收站）、重命名、在资源管理器中显示
- 命名冲突：自动 `GenerateUniqueName`
- 取消：所有操作接收 `CancellationToken`，`OperationCanceledException` 单独抛出而非误吞

### 5. 文件监听

- 基于 `FileSystemWatcher` 实时跟踪已扫描根目录
- `Changed` 事件 500ms 防抖（避免保存文件触发多次回调）
- `Created` / `Deleted` / `Renamed` 立即触发
- 异常处理：监听器出错时记录日志但不中断监听

### 6. 主题

- 三种模式：跟随系统 / 浅色 / 深色
- 系统跟随：通过 `UISettings.ColorValuesChanged` 事件订阅系统主题变更
- 跨线程：`ColorValuesChanged` 在非 UI 线程触发，通过 `DispatcherQueue.TryEnqueue` 切回
- 持久化：`ApplicationData.Current.LocalSettings`
- XAML 资源：[AppTheme.xaml](file:///k:/VideoManager/src/VideoManager.App/Themes/AppTheme.xaml) 使用 `ThemeDictionary` 区分 Light/Dark

---

## 常见问题（FAQ）

### Q1：首次启动抛出 `SqliteException: no such table: Videos`

**原因**：`DatabaseInitializer.InitializeAsync` 未被调用。

**修复**：已在 [App.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/App.xaml.cs#L76-L77) `OnLaunched` 中先 `await dbInit.InitializeAsync()` 再创建主窗口。若问题复现，检查启动日志：

```powershell
Get-Content "$env:LOCALAPPDATA\VideoManager\Logs\app-$(Get-Date -Format yyyyMMdd).log" -Tail 50
```

### Q2：播放器页面打开后无画面、无声音

**原因**：`MediaPlayerElement.MediaPlayer` 默认为 `null`，必须显式 `SetMediaPlayer(new MediaPlayer())`。

**修复**：已在 [PlayerPage.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/Views/PlayerPage.xaml.cs#L36) 构造函数中调用。同时改用 `StorageFile.GetFileFromPathAsync` + `MediaSource.CreateFromStorageFileAsync` 加载视频（兼容 MSIX 沙箱）。

### Q3：MKV/AVI 视频元数据提取失败

**原因**：Windows 原生 `VideoProperties` 仅支持 MP4/MOV/WMV。需 FFmpegInteropX 自动接管。

**检查**：
1. 确认 NuGet 包 `FFmpegInteropX` 已还原：`dotnet list src\VideoManager.App\VideoManager.App.csproj package`
2. 查看 [MetadataService.cs](file:///k:/VideoManager/src/VideoManager.App/Services/MetadataService.cs) 中的降级日志（Debug 级别）

### Q4：扫描大量视频时内存占用持续上升

**原因**：早期版本未显式释放 `MediaSource` 与 `MediaPlaybackItem`。

**修复**：已在 [MetadataService.cs](file:///k:/VideoManager/src/VideoManager.App/Services/MetadataService.cs#L156-L161) `finally` 块中显式 `Dispose`。

### Q5：关闭应用后 `FileSystemWatcher` 仍在后台运行

**原因**：`WatcherService.StopAllAsync` 未被调用。

**修复**：已在 [MainWindow.OnClosed](file:///k:/VideoManager/src/VideoManager.App/MainWindow.xaml.cs#L69-L92) 与 [App.OnMainWindowClosed](file:///k:/VideoManager/src/VideoManager.App/App.xaml.cs#L104-L117) 双重清理。

### Q6：深色主题下背景仍为浅色

**原因**：[AppTheme.xaml](file:///k:/VideoManager/src/VideoManager.App/Themes/AppTheme.xaml) 早期版本只有 Light 主题色。

**修复**：已使用 `ResourceDictionary.ThemeDictionaries` 区分 Light/Dark。

### Q7：搜索框输入字符后无补全建议

**排查步骤**：
1. 确认已扫描至少 1 个视频目录（主界面顶部应显示「共 N 个视频」）
2. 检查 [MainWindow.SearchBox_TextChanged](file:///k:/VideoManager/src/VideoManager.App/MainWindow.xaml.cs#L168) 防抖延迟是否过长（300ms）
3. 查看日志是否有 `搜索失败` Warning

### Q8：MSIX 打包后无法访问非视频库目录

**原因**：MSIX 沙箱默认限制文件访问。

**修复**：`Package.appxmanifest` 已声明 `broadFileSystemAccess` 能力。首次运行后到「设置 → 隐私 → 文件系统」中为 VideoManager 启用权限。

### Q9：`dotnet build` 报 `找不到 WindowsAppSDK`

**原因**：未安装 Windows App SDK workload。

**修复**：
```powershell
# 安装 workload
dotnet workload install microsoft-windows-sdk-win10-x64

# 或在 VS Installer 中勾选「Windows 应用程序开发」工作负载
```

### Q10：日志文件过大

**调整**：[App.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/App.xaml.cs#L33-L37) 中：
- `retainedFileCountLimit: 14` → 改为 `7` 保留 7 天
- `MinimumLevel.Information()` → 改为 `Warning()` 减少输出

### Q11：单元测试编译错误（FluentAssertions / xunit 找不到）

**原因**：测试项目 NuGet 包未还原。

**修复**：
```powershell
dotnet restore tests\VideoManager.Core.Tests\VideoManager.Core.Tests.csproj
dotnet build tests\VideoManager.Core.Tests\VideoManager.Core.Tests.csproj
```

### Q12：Windows 10 上 Mica 背景不可用

**预期行为**：Windows 10 上自动回退到默认背景（已 try-catch 兜底，见 [App.xaml.cs](file:///k:/VideoManager/src/VideoManager.App/App.xaml.cs#L120-L135)）。

---

## 开发约定

### 代码风格

- **命名**：PascalCase（公共成员）、_camelCase（私有字段）
- **可空**：`<Nullable>enable</Nullable>`，所有公共 API 显式标注 `?` 或非空
- **异步**：所有 IO 操作返回 `Task` / `Task<T>` / `ValueTask`，命名以 `Async` 结尾
- **取消令牌**：所有长时间操作必须接收 `CancellationToken`，命名 `ct` 或 `cancellationToken`
- **DI**：构造函数注入，禁止服务定位（除 `App.Services` 静态访问用于 XAML 设计时支持）

### 错误处理

| 场景 | 策略 |
|---|---|
| 用户输入校验 | 抛 `ArgumentException` |
| 业务异常 | 捕获并展示 `ContentDialog`，记录 Warning |
| `OperationCanceledException` | 单独 catch 并 rethrow，禁止被 `catch (Exception)` 吞掉 |
| 系统 API 异常 | 捕获、记录、降级（如 Mica 不可用回退默认背景） |
| 未捕获异常 | `App.UnhandledException` 兜底，写日志并 `e.Handled = true` |

### 资源释放

- 实现 `IDisposable` / `IAsyncDisposable` 的服务在 `MainWindow.OnClosed` 中显式清理
- 事件订阅必须在 `OnNavigatedFrom` 或 `Unloaded` 中取消订阅
- `CancellationTokenSource` 使用完毕必须 `Dispose`，避免 finalizer 队列累积

### Git 提交规范

```
<type>: <subject>

<body>
```

- `type`：feat / fix / refactor / docs / test / chore
- `subject`：祈使句、不超过 50 字符
- 示例：`fix: PlayerPage 调用 SetMediaPlayer 修复播放器无响应`

### 测试

- 单元测试位于 `tests\VideoManager.Core.Tests\`
- 框架：xUnit + FluentAssertions
- 命名：`<被测类>_<场景>_<期望结果>`，如 `Search_ByKeyword_ReturnsMatches`
- 集成测试使用内存 SQLite（`Mode=Memory&Cache=Shared`）

---

## 许可证

私有项目，未授权不可分发。
