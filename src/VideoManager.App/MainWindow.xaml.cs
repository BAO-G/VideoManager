using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VideoManager.App.Services;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Enums;
using VideoManager.Core.Services.Interfaces;
using Windows.UI;
using WinRT;

namespace VideoManager.App;

/// <summary>
/// 主窗口逻辑：导航视图、搜索框交互、主题应用与监听服务清理。
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly INavigationService _navigation;
    private readonly IThemeService _themeService;
    private readonly IWatcherService? _watcherService;
    private readonly ISearchService? _searchService;
    private readonly ILogger<MainWindow> _logger;
    private CancellationTokenSource? _searchCts;
    private bool _initialized;

    public MainWindow()
    {
        InitializeComponent();
        Title = "VideoManager";

        _navigation = App.Services.GetRequiredService<INavigationService>();
        _themeService = App.Services.GetRequiredService<IThemeService>();
        _logger = App.Services.GetRequiredService<ILogger<MainWindow>>();

        // 设置窗口标题栏图标（左上角）
        TrySetWindowIcon();

        // 从本地设置读取透明效果偏好，默认开启
        _blurEnabled = ReadBlurPreference();
        if (_blurEnabled)
        {
            TryEnableTransparentBackdrop();
        }

        // 监听服务与搜索服务为可选依赖
        _watcherService = App.Services.GetService<IWatcherService>();
        _searchService = App.Services.GetService<ISearchService>();

        // 将内容 Frame 绑定到导航服务
        _navigation.AttachFrame(ContentFrame);
        _navigation.Navigated += OnNavigated;

        // 主题变更
        _themeService.ThemeChanged += OnThemeChanged;

        // WinUI 3 的 Window 没有 Loaded 事件，用 Activated 代替（仅首次触发）
        Activated += OnActivated;
        Closed += OnClosed;
    }

    private bool _blurEnabled;
    private DesktopAcrylicController? _acrylicController;

    /// <summary>启用或禁用窗口透明效果，并持久化到本地设置。</summary>
    public void SetBlurEnabled(bool enabled)
    {
        try
        {
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
            settings.Values["WindowBlurEnabled"] = enabled;
        }
        catch { /* 持久化失败不阻塞 */ }

        DispatcherQueue.TryEnqueue(() =>
        {
            _blurEnabled = enabled;
            if (enabled)
            {
                TryEnableTransparentBackdrop();
            }
            else
            {
                DisableBackdrop();
            }
        });
    }

    /// <summary>设置窗口标题栏图标（左上角），失败时不阻塞启动。</summary>
    private void TrySetWindowIcon()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var windowId = new Microsoft.UI.WindowId((ulong)hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);

            // 使用绝对路径，兼容打包与解包部署
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            appWindow.SetIcon(iconPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "设置窗口图标失败");
        }
    }

    /// <summary>使用 DesktopAcrylicController 实现更高透明度的亚克力效果。</summary>
    private bool TryEnableTransparentBackdrop()
    {
        DisableBackdrop();

        if (!DesktopAcrylicController.IsSupported())
        {
            // 回退到 SystemBackdrop
            SystemBackdrop = new DesktopAcrylicBackdrop();
            return true;
        }

        try
        {
            var controller = new DesktopAcrylicController
            {
                Kind = DesktopAcrylicKind.Thin,
                TintColor = Color.FromArgb(0x08, 0x00, 0x00, 0x00),
                FallbackColor = Color.FromArgb(0, 0, 0, 0),
                LuminosityOpacity = 0.05f
            };

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(controller, hwnd);

            var compositorBackdrop = this.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>();
            controller.AddSystemBackdropTarget(compositorBackdrop);

            _acrylicController = controller;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DesktopAcrylicController 初始化失败，回退到 SystemBackdrop");
            SystemBackdrop = new DesktopAcrylicBackdrop();
            return false;
        }
    }

    /// <summary>清理当前亚克力控制器。</summary>
    private void DisableBackdrop()
    {
        SystemBackdrop = null;

        if (_acrylicController is not null)
        {
            try
            {
                var compositorBackdrop = this.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>();
                _acrylicController.RemoveSystemBackdropTarget(compositorBackdrop);
            }
            catch { }
            _acrylicController.Dispose();
            _acrylicController = null;
        }
    }

    /// <summary>读取已保存的模糊效果偏好（默认 true）。</summary>
    private static bool ReadBlurPreference()
    {
        try
        {
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
            if (settings.Values["WindowBlurEnabled"] is bool saved)
                return saved;
        }
        catch { }
        return true; // 默认开启
    }

    /// <summary>当前活动 XamlRoot，供 DialogService 等组件使用。</summary>
    public static XamlRoot? ActiveXamlRoot { get; private set; }

    /// <summary>暴露内容 Frame 供导航服务初始化时访问。</summary>
    public Frame ContentFrameView => ContentFrame;

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_initialized) return;
        _initialized = true;

        ActiveXamlRoot = Content.XamlRoot;
        ApplyTheme(_themeService.CurrentMode);

        // 默认进入"全部视频"
        if (RootNav.SelectedItem is null)
        {
            RootNav.SelectedItem = RootNav.MenuItems[0];
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _themeService.ThemeChanged -= OnThemeChanged;
        _navigation.Navigated -= OnNavigated;

        // 清理亚克力控制器
        DisableBackdrop();

        // 取消并释放搜索 CTS
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;

        // 清理文件系统监听服务
        if (_watcherService is not null)
        {
            try
            {
                _watcherService.StopAllAsync().GetAwaiter().GetResult();
                _watcherService.DisposeAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "清理 IWatcherService 失败");
            }
        }
    }

    private void OnThemeChanged(object? sender, AppThemeMode mode) => ApplyTheme(mode);

    private void ApplyTheme(AppThemeMode mode)
    {
        var theme = mode switch
        {
            AppThemeMode.Light => ElementTheme.Light,
            AppThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = theme;
        }
    }

    private void RootNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        // 由 ItemInvoked 统一处理
    }

    private void RootNav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        string? tag = args.InvokedItemContainer?.Tag as string;
        if (string.IsNullOrEmpty(tag)) return;

        switch (tag)
        {
            case "all":
                _navigation.NavigateTo("library", VideoGroupKind.None);
                break;
            case "folder":
                _navigation.NavigateTo("library", VideoGroupKind.Folder);
                break;
            case "format":
                _navigation.NavigateTo("library", VideoGroupKind.Format);
                break;
            case "date":
                _navigation.NavigateTo("library", VideoGroupKind.CreatedDate);
                break;
            case "size":
                _navigation.NavigateTo("library", VideoGroupKind.Size);
                break;
            case "settings":
                _navigation.NavigateTo("settings");
                break;
        }
    }

    private void OnNavigated(object? sender, string pageKey)
    {
        // 仅"设置"页需要手动同步选中项（位于 FooterMenuItems，不受 MenuItems 自动管理）
        if (pageKey == "settings")
        {
            var settingsItem = FindItemByTag("settings");
            if (settingsItem is not null && !ReferenceEquals(RootNav.SelectedItem, settingsItem))
            {
                RootNav.SelectedItem = settingsItem;
            }
        }
    }

    private object? FindItemByTag(string tag)
    {
        var allItems = RootNav.MenuItems.OfType<NavigationViewItem>()
            .Concat(RootNav.FooterMenuItems.OfType<NavigationViewItem>());
        return allItems.FirstOrDefault(i => (i.Tag as string) == tag);
    }

    private async void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // 仅在用户输入时触发（Reason=0 即 UserInput，避免程序赋值触发搜索）
        if (args.Reason != 0)
            return;

        if (_searchService is null) return;

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        try
        {
            await Task.Delay(300, ct);
            if (ct.IsCancellationRequested) return;

            var keyword = sender.Text?.Trim();
            var query = new VideoSearchQuery
            {
                Keyword = string.IsNullOrEmpty(keyword) ? null : keyword,
                Limit = 50
            };

            var results = await _searchService.SearchAsync(query, ct);
            sender.ItemsSource = results
                .Select(v => v.FileName)
                .ToList();
        }
        catch (OperationCanceledException)
        {
            // 防抖取消
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "搜索失败");
        }
    }

    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string fileName)
        {
            sender.Text = fileName;
        }
    }

    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var keyword = args.QueryText?.Trim();
        if (string.IsNullOrEmpty(keyword)) return;

        // 从搜索框导航时，同步侧栏选中为"全部视频"
        RootNav.SelectedItem = RootNav.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(i => (i.Tag as string) == "all");
        _navigation.NavigateTo("library", keyword);
    }

    /// <summary>
    /// 切换侧栏可见性（播放器沉浸模式调用）。
    /// </summary>
    public void SetPaneVisible(bool visible)
    {
        RootNav.IsPaneVisible = visible;
    }
}
