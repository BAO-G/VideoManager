using VideoManager.Core.Models.Enums;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 主题切换服务。
/// </summary>
public interface IThemeService
{
    AppThemeMode CurrentMode { get; }
    event EventHandler<AppThemeMode>? ThemeChanged;
    Task SetModeAsync(AppThemeMode mode);
    Task<AppThemeMode> LoadSavedModeAsync();
}
