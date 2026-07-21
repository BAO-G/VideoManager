using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using VideoManager.App.Services;
using VideoManager.Core.Models.Enums;
using VideoManager.Core.Services.Interfaces;
using Windows.UI.ViewManagement;
using Application = Microsoft.UI.Xaml.Application;

namespace VideoManager.App.Services;

/// <summary>
/// 主题服务实现：基于 <see cref="UISettings"/> 监听系统主题变化，
/// 通过 <see cref="ILocalSettingsService"/> 持久化用户选择，
/// 并通过 <see cref="ThemeChanged"/> 事件通知视图层切换根元素的 RequestedTheme。
/// </summary>
public sealed class ThemeService : IThemeService, IDisposable
{
    private const string SettingsKey = "AppThemeMode";

    private readonly UISettings _uiSettings;
    private readonly DispatcherQueue? _dispatcherQueue;
    private readonly ILocalSettingsService _localSettings;
    private readonly ILogger<ThemeService> _logger;
    private AppThemeMode _currentMode = AppThemeMode.System;
    private bool _disposed;

    public ThemeService(ILocalSettingsService localSettings, ILogger<ThemeService> logger)
    {
        _localSettings = localSettings;
        _logger = logger;
        _uiSettings = new UISettings();
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _uiSettings.ColorValuesChanged += OnSystemColorValuesChanged;
    }

    /// <summary>当前主题模式（应用持久化后的最终生效值）。</summary>
    public AppThemeMode CurrentMode => _currentMode;

    /// <summary>主题变更事件，订阅者应据此重设根 FrameworkElement.RequestedTheme。</summary>
    public event EventHandler<AppThemeMode>? ThemeChanged;

    /// <summary>从本地设置加载已保存的主题模式（无值则返回 System）。</summary>
    public async Task<AppThemeMode> LoadSavedModeAsync()
    {
        try
        {
            var stored = await _localSettings.ReadAsync<string>(SettingsKey);
            if (!string.IsNullOrWhiteSpace(stored) &&
                Enum.TryParse(stored, ignoreCase: true, out AppThemeMode parsed))
            {
                _currentMode = parsed;
            }
            else
            {
                _currentMode = AppThemeMode.System;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取主题设置失败，回退到 System 模式");
            _currentMode = AppThemeMode.System;
        }

        // 应用根主题（启动期可写 Application.RequestedTheme）
        ApplyApplicationTheme(ResolveEffectiveTheme(_currentMode));
        return _currentMode;
    }

    /// <summary>设置并持久化主题模式，并通知订阅者。</summary>
    public async Task SetModeAsync(AppThemeMode mode)
    {
        if (_currentMode == mode) return;

        _currentMode = mode;

        try
        {
            await _localSettings.WriteAsync(SettingsKey, mode.ToString());
        }
        catch (Exception ex)
        {
            // 持久化失败不阻塞 UI，但需记录
            _logger.LogWarning(ex, "持久化主题模式失败：{Mode}", mode);
        }

        // 启动后 Application.RequestedTheme 不可写，故仅触发事件
        // 由订阅者（MainWindow）重设根 FrameworkElement.RequestedTheme
        ThemeChanged?.Invoke(this, mode);
    }

    /// <summary>系统颜色（含明暗主题）变化时回调：仅在跟随系统模式下响应。</summary>
    private void OnSystemColorValuesChanged(UISettings sender, object args)
    {
        if (_currentMode != AppThemeMode.System) return;

        // ColorValuesChanged 在非 UI 线程触发，需切回 UI 线程
        if (_dispatcherQueue is not null)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                ThemeChanged?.Invoke(this, AppThemeMode.System);
            });
        }
        else
        {
            _logger.LogWarning("DispatcherQueue 不可用，系统主题变更通知可能在非 UI 线程触发");
            ThemeChanged?.Invoke(this, AppThemeMode.System);
        }
    }

    /// <summary>应用根 Application 主题（仅启动期有效，运行后不可写）。</summary>
    private void ApplyApplicationTheme(AppThemeMode effective)
    {
        try
        {
            if (Application.Current is null) return;
            Application.Current.RequestedTheme = effective switch
            {
                AppThemeMode.Dark => ApplicationTheme.Dark,
                AppThemeMode.Light => ApplicationTheme.Light,
                _ => Application.Current.RequestedTheme // System 模式保持当前值不变
            };
        }
        catch (Exception ex)
        {
            // 启动后不可写：忽略，订阅者负责切换根元素主题
            _logger.LogDebug(ex, "Application.RequestedTheme 不可写（应用已启动后切换主题）");
        }
    }

    /// <summary>根据系统明暗偏好推导 System 模式下的实际主题。</summary>
    internal AppThemeMode ResolveEffectiveTheme(AppThemeMode mode)
    {
        if (mode != AppThemeMode.System) return mode;

        try
        {
            var uiSettings = new UISettings();
            var bg = uiSettings.GetColorValue(UIColorType.Background);
            // 系统背景亮度低于阈值 => 暗色主题
            bool systemDark = (bg.R + bg.G + bg.B) / 3 < 128;
            return systemDark ? AppThemeMode.Dark : AppThemeMode.Light;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "解析系统主题失败，回退到 Light");
            return AppThemeMode.Light;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _uiSettings.ColorValuesChanged -= OnSystemColorValuesChanged;
    }
}
