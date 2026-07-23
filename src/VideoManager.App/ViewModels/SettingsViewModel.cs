using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using VideoManager.App.Services;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data.Repositories;

namespace VideoManager.App.ViewModels;

/// <summary>
/// 设置视图模型：扫描根目录管理、缩略图重建。
/// </summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly IThumbnailService _thumbnailService;
    private readonly ISearchService _searchService;
    private readonly IDialogService _dialog;
    private readonly ILocalSettingsService _localSettings;
    private readonly IScanRootRepository _scanRootRepository;
    private readonly ILogger<SettingsViewModel> _logger;

    private const string ExternalPlayerPathKey = "ExternalPlayerPath";
    private const string BlurEnabledKey = "WindowBlurEnabled";

    /// <summary>扫描根目录集合。</summary>
    [ObservableProperty]
    private ObservableCollection<string> _scanRoots = new();

    /// <summary>新增根目录的输入文本。</summary>
    [ObservableProperty]
    private string _newRootPath = string.Empty;

    /// <summary>重建缩略图进度文本。</summary>
    [ObservableProperty]
    private string _rebuildProgressText = string.Empty;

    /// <summary>是否正在重建缩略图。</summary>
    [ObservableProperty]
    private bool _isRebuilding;

    /// <summary>请求弹出文件夹选择器（View 订阅并返回所选路径）。</summary>
    public event Func<Task<string?>>? RequestFolderPicker;

    /// <summary>请求弹出文件选择器（View 订阅并返回所选文件路径）。</summary>
    public event Func<Task<string?>>? RequestFilePicker;

    /// <summary>是否有已配置的外部播放器。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExternalPlayerConfigured))]
    private string _externalPlayerPath = string.Empty;

    /// <summary>是否已配置外部播放器（路径非空且文件存在）。</summary>
    public bool IsExternalPlayerConfigured
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ExternalPlayerPath)) return false;
            try { return File.Exists(ExternalPlayerPath); }
            catch { return false; }
        }
    }

    /// <summary>窗口模糊效果是否启用。</summary>
    [ObservableProperty]
    private bool _isBlurEnabled = true; // 默认值，LoadAsync 中覆盖

    private CancellationTokenSource? _rebuildCts;

    public SettingsViewModel(
        IThumbnailService thumbnailService,
        ISearchService searchService,
        IDialogService dialog,
        ILocalSettingsService localSettings,
        IScanRootRepository scanRootRepository,
        ILogger<SettingsViewModel> logger)
    {
        _thumbnailService = thumbnailService;
        _searchService = searchService;
        _dialog = dialog;
        _localSettings = localSettings;
        _scanRootRepository = scanRootRepository;
        _logger = logger;
    }

    /// <summary>加载扫描根目录、外部播放器与模糊效果配置。</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        ScanRoots.Clear();

        try
        {
            // 从数据库加载已保存的扫描根目录
            var roots = await _scanRootRepository.GetAllAsync();
            foreach (var root in roots)
            {
                ScanRoots.Add(root.Path);
            }

            var path = await _localSettings.ReadAsync<string>(ExternalPlayerPathKey);
            if (!string.IsNullOrWhiteSpace(path))
            {
                ExternalPlayerPath = path;
            }

            // 加载模糊效果偏好（默认 true）
            var blur = await _localSettings.ReadAsync<bool>(BlurEnabledKey);
            IsBlurEnabled = blur; // bool 默认 false，首次运行时 IsBlurEnabled 为 false 但应为 true
            if (!blur)
            {
                // 从未保存过则默认为 true
                var raw = await _localSettings.ReadAsync<string>(BlurEnabledKey);
                if (raw is null)
                {
                    IsBlurEnabled = true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载设置失败");
        }

        await Task.CompletedTask;
    }

    /// <summary>模糊效果开关切换时持久化并通知主窗口。</summary>
    partial void OnIsBlurEnabledChanged(bool value)
    {
        try
        {
            _ = _localSettings.WriteAsync(BlurEnabledKey, value);
        }
        catch { }

        App.MainWindow?.SetBlurEnabled(value);
    }

    /// <summary>新增扫描根目录（基于 NewRootPath 输入框）。</summary>
    [RelayCommand]
    public async Task AddScanRootAsync()
    {
        var path = NewRootPath?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (!Directory.Exists(path))
        {
            await _dialog.ShowMessageAsync("路径无效", "指定的目录不存在。");
            return;
        }

        if (!ScanRoots.Contains(path))
        {
            ScanRoots.Add(path);
            await _scanRootRepository.AddAsync(path);
        }

        NewRootPath = string.Empty;
    }

    /// <summary>移除指定扫描根目录。</summary>
    [RelayCommand]
    public async Task RemoveScanRootAsync(string path)
    {
        if (!string.IsNullOrWhiteSpace(path) && ScanRoots.Contains(path))
        {
            ScanRoots.Remove(path);
            await _scanRootRepository.RemoveAsync(path);
        }
    }

    /// <summary>触发文件夹选择器（由 View 实现），将结果填入 NewRootPath。</summary>
    [RelayCommand]
    public async Task PickFolderAsync()
    {
        var handler = RequestFolderPicker;
        if (handler is null)
        {
            return;
        }

        var path = await handler();
        if (!string.IsNullOrWhiteSpace(path))
        {
            NewRootPath = path;
            await AddScanRootAsync();
        }
    }

    /// <summary>重建所有视频的缩略图（批量）。</summary>
    [RelayCommand]
    public async Task RebuildAllThumbnailsAsync()
    {
        var confirmed = await _dialog.ConfirmAsync(
            "重建缩略图",
            "将清除所有缩略图缓存并重新生成。此操作可能需要较长时间，是否继续？");
        if (!confirmed) return;

        _rebuildCts?.Cancel();
        _rebuildCts = new CancellationTokenSource();
        var ct = _rebuildCts.Token;

        IsRebuilding = true;
        try
        {
            // 获取所有视频路径
            RebuildProgressText = "正在获取视频列表...";
            var videos = await _searchService.SearchAsync(new Core.Models.VideoSearchQuery { Limit = int.MaxValue }, ct);

            if (videos.Count == 0)
            {
                await _dialog.ShowMessageAsync("提示", "视频库中没有视频，无需重建。");
                return;
            }

            RebuildProgressText = $"共 {videos.Count} 个视频，开始重建缩略图...";

            var progress = new Progress<RebuildThumbnailProgress>(p =>
            {
                int pct = p.Total > 0 ? (int)(p.Completed * 100.0 / p.Total) : 0;
                RebuildProgressText = $"重建中：{p.Completed}/{p.Total} ({pct}%) — 成功 {p.Succeeded}，失败 {p.Failed}";
            });

            var result = await _thumbnailService.RebuildAllAsync(
                videos.Select(v => v.Path), progress, ct);

            if (result.Failed > 0)
            {
                await _dialog.ShowErrorAsync(
                    "重建完成（部分失败）",
                    $"成功 {result.Succeeded}/{result.Total}，失败 {result.Failed} 个。\n\n部分视频可能因格式不支持或文件已移动而无法生成缩略图。",
                    new Exception(string.Join("\n", result.FailedPaths.Take(10))));
            }
            else
            {
                await _dialog.ShowMessageAsync(
                    "重建完成",
                    $"已成功重建 {result.Succeeded} 个视频的缩略图。");
            }
        }
        catch (OperationCanceledException)
        {
            RebuildProgressText = "重建已取消。";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批量重建缩略图失败");
            await _dialog.ShowMessageAsync("重建失败", ex.Message);
        }
        finally
        {
            IsRebuilding = false;
        }
    }

    /// <summary>取消正在进行的缩略图重建。</summary>
    [RelayCommand]
    public void CancelRebuild()
    {
        _rebuildCts?.Cancel();
    }

    /// <summary>清空所有缩略图缓存。</summary>
    [RelayCommand]
    public async Task ClearAllThumbnailsAsync()
    {
        var confirmed = await _dialog.ConfirmAsync(
            "清空缩略图缓存",
            "将删除所有已生成的缩略图文件。视频重新播放时会自动重新生成。是否继续？");
        if (!confirmed) return;

        try
        {
            await _thumbnailService.ClearAllAsync();
            await _dialog.ShowMessageAsync("完成", "已清空所有缩略图缓存。");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "清空缩略图缓存失败");
            await _dialog.ShowMessageAsync("失败", ex.Message);
        }
    }

    /// <summary>将外部播放器路径持久化到本地设置。</summary>
    [RelayCommand]
    public async Task SaveExternalPlayerConfigAsync()
    {
        try
        {
            var path = ExternalPlayerPath?.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                await _dialog.ShowMessageAsync("路径为空", "请输入有效的播放器可执行文件路径。");
                return;
            }

            if (!File.Exists(path))
            {
                var confirmed = await _dialog.ConfirmAsync("路径无效",
                    $"未找到文件：\n{path}\n\n是否仍然保存此路径？");
                if (!confirmed) return;
            }

            await _localSettings.WriteAsync(ExternalPlayerPathKey, path);
            OnPropertyChanged(nameof(IsExternalPlayerConfigured));
            await _dialog.ShowMessageAsync("已保存", "外部播放器路径已保存。");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "保存外部播放器配置失败");
            await _dialog.ShowMessageAsync("保存失败", ex.Message);
        }
    }

    /// <summary>触发文件选择器（由 View 实现），选定后自动保存路径。</summary>
    [RelayCommand]
    public async Task PickExternalPlayerAsync()
    {
        var handler = RequestFilePicker;
        if (handler is null)
        {
            await _dialog.ShowMessageAsync("不可用", "未配置文件选择器。");
            return;
        }

        var path = await handler();
        if (string.IsNullOrWhiteSpace(path))
        {
            return; // 用户取消
        }

        ExternalPlayerPath = path;

        // 直接写入本地设置，不弹窗
        try
        {
            await _localSettings.WriteAsync(ExternalPlayerPathKey, path);
            OnPropertyChanged(nameof(IsExternalPlayerConfigured));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "自动保存外部播放器路径失败");
        }
    }
}
