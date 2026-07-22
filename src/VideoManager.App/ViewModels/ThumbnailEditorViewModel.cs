using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using VideoManager.App.Converters;
using VideoManager.App.Services;
using VideoManager.Core.Constants;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Services.Interfaces;

namespace VideoManager.App.ViewModels;

/// <summary>
/// 自定义缩略图编辑器视图模型：负责视频预览定位、帧截取、GIF 生成与缩略图应用。
/// 实际的帧采集由 <see cref="IThumbnailService"/> 使用独立 MediaPlayer 帧服务器完成，
/// View 仅负责展示视频预览并同步当前位置/总时长。
/// </summary>
public partial class ThumbnailEditorViewModel : ViewModelBase
{
    private readonly IThumbnailService _thumbnailService;
    private readonly IIndexingService _indexing;
    private readonly IDialogService _dialog;
    private readonly ILogger<ThumbnailEditorViewModel> _logger;

    /// <summary>当前编辑的视频。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideo))]
    [NotifyPropertyChangedFor(nameof(VideoTitle))]
    private Video? _currentVideo;

    /// <summary>当前播放位置（秒）。</summary>
    [ObservableProperty]
    private double _positionSeconds;

    /// <summary>视频总时长（秒）。</summary>
    [ObservableProperty]
    private double _durationSeconds;

    /// <summary>是否正在播放（保留给 View 控制按钮显示）。</summary>
    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>当前预览的缩略图路径（截帧 / 导入后的结果）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    [NotifyPropertyChangedFor(nameof(IsPreviewGif))]
    private string? _previewThumbnailPath;

    /// <summary>当前预览缩略图的描述（如 "JPEG 单帧 - 来自第 12.5s"）。</summary>
    [ObservableProperty]
    private string _previewDescription = string.Empty;

    /// <summary>是否正在执行耗时操作（截帧 / 应用）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    /// <summary>操作进度描述。</summary>
    [ObservableProperty]
    private string _progressText = string.Empty;

    public bool HasVideo => CurrentVideo is not null;

    /// <summary>用于显示的标题。</summary>
    public string VideoTitle => CurrentVideo?.FileName ?? "未加载视频";

    /// <summary>是否存在预览缩略图（用于绑定保存按钮的可用性）。</summary>
    public bool HasPreview => !string.IsNullOrWhiteSpace(PreviewThumbnailPath);

    /// <summary>当前预览缩略图是否为 GIF（用于决定预览区显示策略，已弃用但保留兼容）。</summary>
    public bool IsPreviewGif =>
        !string.IsNullOrWhiteSpace(PreviewThumbnailPath)
        && PreviewThumbnailPath!.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

    /// <summary>视频源发生变化（View 订阅后加载到 MediaPlayerElement）。</summary>
    public event Action<Video>? VideoChanged;

    /// <summary>缩略图已成功应用到数据库（View 订阅后可提示并刷新列表）。</summary>
    public event Action<Video>? ThumbnailApplied;

    /// <summary>请求弹出图片选择器（由 View 订阅并返回所选图片路径）。</summary>
    public event Func<Task<string?>>? RequestImagePicker;

    public ThumbnailEditorViewModel(
        IThumbnailService thumbnailService,
        IIndexingService indexing,
        IDialogService dialog,
        ILogger<ThumbnailEditorViewModel> logger)
    {
        _thumbnailService = thumbnailService;
        _indexing = indexing;
        _dialog = dialog;
        _logger = logger;
    }

    /// <summary>从导航参数加载视频。</summary>
    public void LoadVideo(Video? video)
    {
        if (video is null)
        {
            return;
        }

        CurrentVideo = video;
        PositionSeconds = 0;
        DurationSeconds = video.DurationMs is { } ms && ms > 0 ? ms / 1000.0 : 0;
        IsPlaying = false;

        // 加载已有自定义缩略图作为初始预览
        var existing = _thumbnailService.GetCustomThumbnailPath(video.Path);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            PreviewThumbnailPath = existing;
            PreviewDescription = "已存在的自定义缩略图";
        }
        else if (!string.IsNullOrWhiteSpace(video.ThumbnailPath))
        {
            // 没有自定义时显示系统自动生成的（仅预览，不会被应用为自定义）
            PreviewThumbnailPath = video.ThumbnailPath;
            PreviewDescription = "当前自动生成的缩略图（点击「保存并应用」前请先生成新的）";
        }

        VideoChanged?.Invoke(video);
    }

    /// <summary>在当前位置截取单帧并保存为 JPEG 自定义缩略图。</summary>
    [RelayCommand(CanExecute = nameof(CanCaptureOrApply))]
    public async Task CaptureFrameAsync()
    {
        if (CurrentVideo is null || IsBusy)
        {
            return;
        }

        var pos = PositionSeconds;
        if (pos < 0 || (DurationSeconds > 0 && pos >= DurationSeconds))
        {
            await _dialog.ShowMessageAsync("位置无效", "请先将进度条拖动到视频有效时间范围内。");
            return;
        }

        IsBusy = true;
        ProgressText = $"正在截取第 {pos:F1}s 帧画面...";
        try
        {
            var path = await _thumbnailService.CaptureFrameAsync(CurrentVideo.Path, pos);
            if (path is null)
            {
                await _dialog.ShowErrorAsync("截取失败",
                    "无法从该时间点截取画面，可能是视频解码失败或时间超出范围。");
                return;
            }

            PreviewThumbnailPath = path;
            PreviewDescription = $"JPEG 单帧 - 来自第 {pos:F1}s（{AppConstants.CustomThumbnailWidth}×{AppConstants.CustomThumbnailHeight}）";
        }
        catch (OperationCanceledException)
        {
            // 用户取消
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "截取帧失败");
            await _dialog.ShowErrorAsync("截取失败", ex.Message, ex);
        }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
        }
    }

    /// <summary>导入外部图片作为自定义缩略图。</summary>
    [RelayCommand(CanExecute = nameof(CanCaptureOrApply))]
    public async Task ImportImageAsync()
    {
        if (CurrentVideo is null || IsBusy)
        {
            return;
        }

        var handler = RequestImagePicker;
        if (handler is null)
        {
            await _dialog.ShowMessageAsync("不可用", "未配置图片选择器。");
            return;
        }

        var sourcePath = await handler();
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return;
        }

        IsBusy = true;
        ProgressText = "正在导入图片...";
        try
        {
            // GIF 文件走专门的 GIF 导入流程，保留动画播放能力
            string? path;
            bool isGif = sourcePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
            if (isGif)
            {
                path = await _thumbnailService.ImportGifThumbnailAsync(CurrentVideo.Path, sourcePath);
            }
            else
            {
                path = await _thumbnailService.ImportCustomThumbnailAsync(CurrentVideo.Path, sourcePath);
            }

            if (path is null)
            {
                await _dialog.ShowErrorAsync("导入失败",
                    isGif
                        ? "无法导入该 GIF 文件，请确认文件未损坏或被占用。"
                        : "无法导入该图片，请确认图片格式（支持 JPG/PNG/BMP 等）未被占用。");
                return;
            }

            PreviewThumbnailPath = path;
            PreviewDescription = isGif
                ? "导入的 GIF 动图（保留动画播放）"
                : $"导入的图片（{AppConstants.CustomThumbnailWidth}×{AppConstants.CustomThumbnailHeight}）";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "导入图片失败");
            await _dialog.ShowErrorAsync("导入失败", ex.Message, ex);
        }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
        }
    }

    /// <summary>将当前预览缩略图保存到数据库，与视频文件关联。</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    public async Task ApplyAsync()
    {
        if (CurrentVideo is null || string.IsNullOrWhiteSpace(PreviewThumbnailPath))
        {
            return;
        }

        if (!File.Exists(PreviewThumbnailPath))
        {
            await _dialog.ShowMessageAsync("文件不存在", "预览的缩略图文件不存在，请重新生成。");
            return;
        }

        IsBusy = true;
        ProgressText = "正在保存...";
        try
        {
            await _indexing.UpdateThumbnailPathAsync(CurrentVideo.Id, PreviewThumbnailPath);

            // 同步更新内存中的 Video 对象，供外部刷新
            CurrentVideo.ThumbnailPath = PreviewThumbnailPath;

            // 清空 Converter 缓存，确保新缩略图被加载而不是返回旧 BitmapImage
            ThumbnailPathToImageConverter.InvalidateCache();

            // 关键修复：触发 ThumbnailApplied 事件后由 View 自动 GoBack，
            // 不再弹对话框阻塞返回流程，让 VideoLibraryPage.OnNavigatedTo 重新加载列表。
            ThumbnailApplied?.Invoke(CurrentVideo);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "应用缩略图失败：VideoId={Id}", CurrentVideo.Id);
            await _dialog.ShowErrorAsync("保存失败", ex.Message, ex);
        }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
        }
    }

    /// <summary>重置为系统自动生成的默认缩略图。</summary>
    [RelayCommand(CanExecute = nameof(HasVideo))]
    public async Task ResetAsync()
    {
        if (CurrentVideo is null)
        {
            return;
        }

        var confirmed = await _dialog.ConfirmAsync(
            "重置缩略图",
            "确定要清除当前的自定义缩略图并恢复为系统自动生成吗？",
            primaryText: "重置",
            closeText: "取消");
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        ProgressText = "正在重置...";
        try
        {
            var path = await _thumbnailService.ResetCustomThumbnailAsync(CurrentVideo.Path);
            if (path is null)
            {
                await _dialog.ShowErrorAsync("重置失败", "无法重新生成默认缩略图，请稍后重试。");
                return;
            }

            // 更新数据库
            await _indexing.UpdateThumbnailPathAsync(CurrentVideo.Id, path);
            CurrentVideo.ThumbnailPath = path;

            // 清空 Converter 缓存，确保重置后的缩略图被重新加载
            ThumbnailPathToImageConverter.InvalidateCache();

            PreviewThumbnailPath = path;
            PreviewDescription = "已恢复为系统自动生成的缩略图";

            ThumbnailApplied?.Invoke(CurrentVideo);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "重置缩略图失败");
            await _dialog.ShowErrorAsync("重置失败", ex.Message, ex);
        }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
        }
    }

    /// <summary>跳转到指定秒数。</summary>
    [RelayCommand]
    public void Seek(double seconds)
    {
        if (seconds < 0) seconds = 0;
        if (DurationSeconds > 0 && seconds > DurationSeconds) seconds = DurationSeconds;
        PositionSeconds = seconds;
    }

    /// <summary>快进 5 秒。</summary>
    [RelayCommand]
    public void SkipForward()
    {
        Seek(PositionSeconds + 5);
    }

    /// <summary>快退 5 秒。</summary>
    [RelayCommand]
    public void SkipBackward()
    {
        Seek(PositionSeconds - 5);
    }

    /// <summary>切换播放/暂停。</summary>
    [RelayCommand]
    public void TogglePlay()
    {
        if (CurrentVideo is null) return;
        IsPlaying = !IsPlaying;
    }

    private bool CanCaptureOrApply() => HasVideo && !IsBusy;
    private bool CanApply() => HasVideo && HasPreview && !IsBusy;

    /// <summary>命令可用性手动刷新（由 View 在 Position/Duration 变化时调用）。</summary>
    public void RefreshCommands()
    {
        CaptureFrameCommand.NotifyCanExecuteChanged();
        ImportImageCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // 关键属性变化时刷新命令可用性
        if (e.PropertyName is nameof(HasVideo) or nameof(IsBusy)
            or nameof(HasPreview) or nameof(DurationSeconds))
        {
            RefreshCommands();
        }
    }
}
