using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using VideoManager.App.ViewModels;
using VideoManager.Core.Models.Entities;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace VideoManager.App.Views;

/// <summary>
/// 视频播放页面：托管 MediaPlayerElement，订阅 VM 事件驱动播放。
/// </summary>
public sealed partial class PlayerPage : Page
{
    /// <summary>页面视图模型实例。</summary>
    public PlayerViewModel ViewModel { get; } =
        App.Services.GetRequiredService<PlayerViewModel>();

    private readonly ILogger<PlayerPage> _logger =
        App.Services.GetRequiredService<ILogger<PlayerPage>>();

    private bool _isInternalSeek;
    private bool _mediaPlayerAttached;
    private double? _pendingResumePosition;

    public PlayerPage()
    {
        InitializeComponent();

        // 关键修复：MediaPlayerElement.MediaPlayer 默认为 null，必须显式创建实例。
        // 在 InitializeComponent 后立即设置，确保后续事件处理能拿到 player。
        PlayerElement.SetMediaPlayer(new MediaPlayer());

        ViewModel.VideoChanged += OnVideoChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnPageLoaded;
        Unloaded += OnPageUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (e.Parameter is Video video)
        {
            ViewModel.LoadVideo(video);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        // 离开页面时停止播放并清理事件订阅，避免 MediaPlayer 后台继续占用资源
        ViewModel.VideoChanged -= OnVideoChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;

        try
        {
            if (PlayerElement.MediaPlayer is { } player)
            {
                player.Pause();
                player.Source = null;
                if (_mediaPlayerAttached)
                {
                    player.PlaybackSession.PositionChanged -= OnMediaPlayerPositionChanged;
                    player.MediaOpened -= OnMediaOpened;
                    _mediaPlayerAttached = false;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OnNavigatedFrom 清理 MediaPlayer 失败");
        }
    }

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        AttachMediaPlayerHandlers();
    }

    private void OnPageUnloaded(object sender, RoutedEventArgs e)
    {
        // 兜底：Unloaded 时再次清理，防止 OnNavigatedFrom 未触发
        DetachMediaPlayerHandlers();
    }

    private void AttachMediaPlayerHandlers()
    {
        if (PlayerElement.MediaPlayer is not { } player || _mediaPlayerAttached)
        {
            return;
        }

        player.PlaybackSession.PositionChanged += OnMediaPlayerPositionChanged;
        player.MediaOpened += OnMediaOpened;
        _mediaPlayerAttached = true;
    }

    private void DetachMediaPlayerHandlers()
    {
        if (PlayerElement.MediaPlayer is not { } player || !_mediaPlayerAttached)
        {
            return;
        }

        player.PlaybackSession.PositionChanged -= OnMediaPlayerPositionChanged;
        player.MediaOpened -= OnMediaOpened;
        _mediaPlayerAttached = false;
    }

    /// <summary>VM 通知视频源变更：创建 MediaSource 并设置给 PlayerElement。</summary>
    /// <param name="video">要加载的视频。</param>
    /// <param name="resumePositionSeconds">若 &gt;= 0，则加载完成后跳转到该位置（保留播放进度）。</param>
    private async void OnVideoChanged(Video video, double resumePositionSeconds)
    {
        if (PlayerElement.MediaPlayer is not { } player)
        {
            _logger.LogWarning("MediaPlayer 未初始化，无法加载视频：{Path}", video.Path);
            return;
        }

        try
        {
            // 优先使用 StorageFile 加载，避免 MSIX 沙箱下 Uri 访问受限
            MediaSource? source = null;
            try
            {
                var file = await StorageFile.GetFileFromPathAsync(video.Path);
                source = MediaSource.CreateFromStorageFile(file);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "StorageFile 加载失败，回退到 Uri：{Path}", video.Path);
                source = MediaSource.CreateFromUri(new Uri(video.Path, UriKind.Absolute));
            }

            // 关键：先暂停并清除旧源，避免 MediaPlayer 状态混乱
            player.Pause();
            player.Source = source;
            player.Volume = ViewModel.Volume;
            player.PlaybackRate = ViewModel.PlaybackRate;

            // 若指定了 resumePosition，等待 MediaOpened 后跳转
            if (resumePositionSeconds >= 0)
            {
                _pendingResumePosition = resumePositionSeconds;
            }

            // 若之前在播放或刷新操作要求恢复播放，调用 Play
            if (ViewModel.IsPlaying)
            {
                player.Play();
            }

            // 刷新完成：清除刷新状态
            ViewModel.IsRefreshing = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载视频源失败：{Path}", video.Path);
            ViewModel.IsRefreshing = false;
        }
    }

    /// <summary>VM 属性变化时同步到 MediaPlayer。</summary>
    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (PlayerElement.MediaPlayer is not { } player)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.IsPlaying):
                if (ViewModel.IsPlaying)
                {
                    player.Play();
                }
                else
                {
                    player.Pause();
                }
                break;

            case nameof(PlayerViewModel.Volume):
                player.Volume = ViewModel.Volume;
                break;

            case nameof(PlayerViewModel.PlaybackRate):
                player.PlaybackRate = ViewModel.PlaybackRate;
                UpdateRateComboBox();
                break;

            case nameof(PlayerViewModel.PositionSeconds) when !_isInternalSeek:
                _isInternalSeek = true;
                try
                {
                    player.PlaybackSession.Position = TimeSpan.FromSeconds(ViewModel.PositionSeconds);
                }
                finally
                {
                    _isInternalSeek = false;
                }
                break;
        }
    }

    /// <summary>MediaPlayer 媒体打开后：同步总时长，并应用待恢复的播放位置。</summary>
    private void OnMediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var session = sender.PlaybackSession;
            if (session is null)
            {
                return;
            }

            if (session.NaturalDuration is { } duration && duration.TotalSeconds > 0)
            {
                ViewModel.DurationSeconds = duration.TotalSeconds;
            }

            // 应用待恢复的播放位置（刷新场景：保留进度记忆）
            if (_pendingResumePosition.HasValue && _pendingResumePosition.Value >= 0)
            {
                var pos = _pendingResumePosition.Value;
                if (ViewModel.DurationSeconds > 0 && pos >= ViewModel.DurationSeconds)
                {
                    pos = Math.Max(0, ViewModel.DurationSeconds - 0.5);
                }

                try
                {
                    _isInternalSeek = true;
                    session.Position = TimeSpan.FromSeconds(pos);
                    ViewModel.PositionSeconds = pos;
                }
                finally
                {
                    _isInternalSeek = false;
                }

                _pendingResumePosition = null;
            }
        });
    }

    /// <summary>MediaPlayer 位置变化时反向同步到 VM。</summary>
    private void OnMediaPlayerPositionChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isInternalSeek)
            {
                return;
            }

            _isInternalSeek = true;
            try
            {
                ViewModel.PositionSeconds = sender.Position.TotalSeconds;
            }
            finally
            {
                _isInternalSeek = false;
            }
        });
    }

    /// <summary>用户拖动进度条后通知 VM 进行 Seek。</summary>
    private void OnPositionManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
    {
        ViewModel.SeekCommand.Execute(ViewModel.PositionSeconds);
    }

    /// <summary>倍速下拉变更：更新 VM.PlaybackRate。</summary>
    private void OnRateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RateComboBox.SelectedValue is string valueStr
            && double.TryParse(valueStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var rate))
        {
            ViewModel.PlaybackRate = rate;
        }
    }

    /// <summary>同步倍速下拉选中项。</summary>
    private void UpdateRateComboBox()
    {
        var target = ViewModel.PlaybackRate.ToString("0.##", CultureInfo.InvariantCulture);
        foreach (var item in RateComboBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && string.Equals(tag, target, StringComparison.OrdinalIgnoreCase))
            {
                RateComboBox.SelectedItem = item;
                return;
            }
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }
}
