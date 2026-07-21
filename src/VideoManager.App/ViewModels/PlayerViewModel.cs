using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using VideoManager.App.Services;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Services.Interfaces;

namespace VideoManager.App.ViewModels;

/// <summary>
/// 播放器视图模型：负责视频源加载与播放控制（不直接持有 MediaPlayer，由 View 订阅事件操作）。
/// </summary>
public partial class PlayerViewModel : ViewModelBase
{
    private readonly IFileOperationService _fileOperation;
    private readonly IDialogService _dialog;
    private readonly ILogger<PlayerViewModel> _logger;

    /// <summary>当前播放视频（变更后触发 VideoChanged 事件）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideo))]
    [NotifyPropertyChangedFor(nameof(VideoTitle))]
    private Video? _currentVideo;

    /// <summary>是否正在播放。</summary>
    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>当前播放位置（秒，便于 Slider 绑定）。</summary>
    [ObservableProperty]
    private double _positionSeconds;

    /// <summary>视频总时长（秒）。</summary>
    [ObservableProperty]
    private double _durationSeconds;

    /// <summary>音量（0~1）。</summary>
    [ObservableProperty]
    private double _volume = 0.8;

    /// <summary>是否静音（用于 ToggleMute 切换）。</summary>
    [ObservableProperty]
    private bool _isMuted;

    private double _volumeBeforeMute = 0.8;

    /// <summary>播放速率（0.5~2.0）。</summary>
    [ObservableProperty]
    private double _playbackRate = 1.0;

    /// <summary>是否正在刷新视频源（用于显示加载动画）。</summary>
    [ObservableProperty]
    private bool _isRefreshing;

    /// <summary>是否存在可播放的视频。</summary>
    public bool HasVideo => CurrentVideo is not null;

    /// <summary>用于显示的视频标题。</summary>
    public string VideoTitle => CurrentVideo?.FileName ?? "未加载视频";

    /// <summary>视频源发生变化（View 订阅后设置 MediaPlayerElement.Source）。</summary>
    /// <param name="resumePositionSeconds">若 &gt;= 0，则刷新操作完成后跳转到该位置（保留播放进度记忆）。</param>
    public event Action<Video, double>? VideoChanged;

    public PlayerViewModel(
        IFileOperationService fileOperation,
        IDialogService dialog,
        ILogger<PlayerViewModel> logger)
    {
        _fileOperation = fileOperation;
        _dialog = dialog;
        _logger = logger;
    }

    /// <summary>加载指定视频并通知 View。</summary>
    [RelayCommand]
    public void LoadVideo(Video? video)
    {
        if (video is null)
        {
            return;
        }

        CurrentVideo = video;
        PositionSeconds = 0;
        DurationSeconds = video.DurationMs is { } ms && ms > 0
            ? ms / 1000.0
            : 0;
        IsPlaying = false;
        VideoChanged?.Invoke(video, -1);
    }

    /// <summary>
    /// 刷新当前视频：重新加载媒体源并恢复到原播放位置。
    /// 用于解决视频画面卡住、解码失败或文件被外部修改后的恢复场景。
    /// </summary>
    [RelayCommand]
    public void RefreshVideo()
    {
        if (CurrentVideo is null)
        {
            return;
        }

        // 保留当前播放位置作为进度记忆
        var resumePosition = PositionSeconds;
        var wasPlaying = IsPlaying;
        IsPlaying = false;
        IsRefreshing = true;

        // 触发 VideoChanged 并传递 resumePosition，View 负责重新加载媒体源并跳转
        VideoChanged?.Invoke(CurrentVideo, resumePosition);

        // 如果之前在播放，刷新完成后恢复播放
        if (wasPlaying)
        {
            IsPlaying = true;
        }
    }

    /// <summary>切换播放/暂停状态。</summary>
    [RelayCommand]
    public void TogglePlay()
    {
        if (CurrentVideo is null)
        {
            return;
        }

        IsPlaying = !IsPlaying;
    }

    /// <summary>暂停。</summary>
    [RelayCommand]
    public void Pause()
    {
        IsPlaying = false;
    }

    /// <summary>播放。</summary>
    [RelayCommand]
    public void Play()
    {
        if (CurrentVideo is null)
        {
            return;
        }

        IsPlaying = true;
    }

    /// <summary>停止（重置位置）。</summary>
    [RelayCommand]
    public void Stop()
    {
        IsPlaying = false;
        PositionSeconds = 0;
    }

    /// <summary>跳转到指定秒数。</summary>
    [RelayCommand]
    public void Seek(double seconds)
    {
        if (seconds < 0)
        {
            seconds = 0;
        }

        if (DurationSeconds > 0 && seconds > DurationSeconds)
        {
            seconds = DurationSeconds;
        }

        PositionSeconds = seconds;
    }

    /// <summary>快进 10 秒。</summary>
    [RelayCommand]
    public void SkipForward()
    {
        Seek(PositionSeconds + 10);
    }

    /// <summary>快退 10 秒。</summary>
    [RelayCommand]
    public void SkipBackward()
    {
        Seek(PositionSeconds - 10);
    }

    /// <summary>提高播放速率（最高 2.0）。</summary>
    [RelayCommand]
    public void IncreaseRate()
    {
        if (PlaybackRate < 2.0)
        {
            PlaybackRate = Math.Min(2.0, Math.Round(PlaybackRate + 0.25, 2));
        }
    }

    /// <summary>降低播放速率（最低 0.5）。</summary>
    [RelayCommand]
    public void DecreaseRate()
    {
        if (PlaybackRate > 0.5)
        {
            PlaybackRate = Math.Max(0.5, Math.Round(PlaybackRate - 0.25, 2));
        }
    }

    /// <summary>切换静音状态。</summary>
    [RelayCommand]
    public void ToggleMute()
    {
        if (IsMuted)
        {
            IsMuted = false;
            Volume = _volumeBeforeMute;
        }
        else
        {
            _volumeBeforeMute = Volume > 0 ? Volume : 0.8;
            IsMuted = true;
            Volume = 0;
        }
    }
}
