using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using VideoManager.App.Views;

namespace VideoManager.App.Services;

/// <summary>
/// 导航服务实现：维护 pageKey -> Type 映射，并将页面导航委托给绑定 Frame。
/// 启动时默认注册 VideoLibraryPage="library"、PlayerPage="player"、SettingsPage="settings"。
/// </summary>
public sealed class NavigationService : INavigationService
{
    private readonly Dictionary<string, Type> _pageRegistry = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Type, string> _typeToKey = new();
    private readonly ILogger<NavigationService> _logger;
    private Frame? _frame;

    public NavigationService(ILogger<NavigationService> logger)
    {
        _logger = logger;

        // 使用 typeof() 直接引用页面类型，编译期检查，避免运行时反射失败
        Register("library", typeof(VideoLibraryPage));
        Register("player", typeof(PlayerPage));
        Register("settings", typeof(SettingsPage));
        Register("thumbnail_editor", typeof(ThumbnailEditorPage));
    }

    /// <inheritdoc />
    public bool CanGoBack => _frame?.CanGoBack ?? false;

    /// <inheritdoc />
    public event EventHandler<string>? Navigated;

    /// <inheritdoc />
    public void AttachFrame(Frame frame)
    {
        _frame = frame;
        frame.Navigated += OnFrameNavigated;
    }

    /// <inheritdoc />
    public void Register(string pageKey, Type pageType)
    {
        if (string.IsNullOrWhiteSpace(pageKey))
            throw new ArgumentException("页面 Key 不能为空。", nameof(pageKey));
        if (pageType is null)
            throw new ArgumentNullException(nameof(pageType));

        _pageRegistry[pageKey] = pageType;
        _typeToKey[pageType] = pageKey;
    }

    /// <inheritdoc />
    public void NavigateTo(string pageKey, object? parameter = null)
    {
        if (string.IsNullOrWhiteSpace(pageKey))
            throw new ArgumentException("页面 Key 不能为空。", nameof(pageKey));

        if (_frame is null)
        {
            _logger.LogWarning("Frame 未绑定，无法导航到 {PageKey}", pageKey);
            return;
        }

        if (!_pageRegistry.TryGetValue(pageKey, out var pageType))
        {
            _logger.LogWarning("未注册页面 Key: {PageKey}", pageKey);
            return;
        }

        _frame.Navigate(pageType, parameter, new EntranceNavigationTransitionInfo());
    }

    /// <inheritdoc />
    public void GoBack()
    {
        if (_frame is not null && _frame.CanGoBack)
        {
            _frame.GoBack();
        }
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        // 反查 pageKey
        if (_typeToKey.TryGetValue(e.SourcePageType, out var key))
        {
            Navigated?.Invoke(this, key);
        }
    }
}
