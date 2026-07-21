using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Serilog;
using VideoManager.App.Hosting;
using VideoManager.Core.Constants;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data;
using Application = Microsoft.UI.Xaml.Application;

namespace VideoManager.App;

/// <summary>
/// 应用程序入口：负责 DI 容器构建、主题加载、主窗口创建与异常兜底。
/// </summary>
public partial class App : Application
{
    private readonly IHost _host;
    private MainWindow? _mainWindow;

    /// <summary>全局 DI 服务提供者，便于静态访问（如设计时数据、DialogService 等）。</summary>
    public static IServiceProvider Services { get; private set; } = default!;

    public App()
    {
        // 初始化 Serilog 日志（早期阶段，避免后续启动异常丢失）
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.WithProperty("App", AppConstants.AppName)
            .WriteTo.Debug()
            .WriteTo.File(
                Path.Combine(DatabasePathProvider.GetLogsDirectory(), "app-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();

        InitializeComponent();

        try
        {
            // 构建 Generic Host，并通过 Hosting.ServiceCollectionExtensions 注册所有服务
            _host = Host.CreateDefaultBuilder()
                .UseSerilog()
                .ConfigureServices((context, services) => ServiceCollectionExtensions.ConfigureServices(services))
                .Build();

            Services = _host.Services;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "DI 容器构建失败");
            throw;
        }

        // 全局未捕获异常兜底：写入日志，避免静默崩溃
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    /// <summary>当前活动主窗口实例（导航服务、对话框服务等可访问其 XamlRoot）。</summary>
    public static MainWindow? MainWindow => Current is App app ? app._mainWindow : null;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            // 初始化数据库：创建表与 FTS5 全文索引（必须先于 Host 启动，
            // 否则 WatcherService 等后台服务可能在写入时报 SqliteException: no such table）
            var dbInit = Services.GetRequiredService<DatabaseInitializer>();
            await dbInit.InitializeAsync();

            // 启动 Host 后台服务（文件扫描器、监听器等）
            await _host.StartAsync();

            // 应用持久化的主题（在窗口创建前以避免闪烁）
            try
            {
                var theme = Services.GetRequiredService<IThemeService>();
                await theme.LoadSavedModeAsync();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "加载保存的主题模式失败，将使用系统主题。");
            }

            _mainWindow = new MainWindow();
            ApplyMicaBackdrop(_mainWindow);
            _mainWindow.Activate();
            _mainWindow.Closed += OnMainWindowClosed;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "应用启动失败");
            // 启动失败必须让进程退出，避免进入未定义状态
            throw;
        }
    }

    /// <summary>主窗口关闭时优雅停止 Host，确保 IHostedService.StopAsync 与 Singleton Dispose 被执行。</summary>
    private async void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        try
        {
            // 优雅停止 HostedService（如 WatcherService.StopAsync）
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _host.StopAsync(cts.Token);
            _host.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Host 停止过程异常");
        }
    }

    /// <summary>为窗口应用 Mica 背景效果（在 Windows 10 非 11 上静默回退）。</summary>
    private static void ApplyMicaBackdrop(Window window)
    {
        try
        {
            window.SystemBackdrop = new MicaBackdrop();
        }
        catch (Exception ex)
        {
            Log.Information(ex, "Mica 背景不可用，使用默认背景");
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "WinUI 未处理异常: {Message}", e.Message);
        // 标记已处理以避免立即崩溃；用户可手动重启应用
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            Log.Fatal(ex, "AppDomain 未处理异常，应用即将终止。");
        }
        else
        {
            Log.Fatal("AppDomain 未处理异常: {Object}", e.ExceptionObject);
        }
        Log.CloseAndFlush();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log.Error(e.Exception, "未观察的 Task 异常。");
        e.SetObserved(); // 防止进程崩溃
    }
}
