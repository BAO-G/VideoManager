using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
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

public sealed partial class PlayerPage : Page
{
    public PlayerViewModel ViewModel { get; } =
        App.Services.GetRequiredService<PlayerViewModel>();

    private readonly ILogger<PlayerPage> _logger =
        App.Services.GetRequiredService<ILogger<PlayerPage>>();

    private bool _isInternalSeek;
    private bool _mediaPlayerAttached;
    private double? _pendingResumePosition;
    private bool _isCinemaMode;
    private bool _isPlaying;
    private DispatcherQueueTimer? _hideControlsTimer;
    private CancellationTokenSource? _hideControlsCts;

    /// <summary>跨会话记住每个视频的播放进度。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double>
        PlaybackPositions = new();

    /// <summary>全局音量（所有视频共享）。</summary>
    private static double _globalVolume = 0.8;

    public PlayerPage()
    {
        InitializeComponent();
        PlayerElement.SetMediaPlayer(new MediaPlayer());

        ViewModel.Volume = _globalVolume;
        ViewModel.VideoChanged += OnVideoChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ControlOverlay.PointerEntered += OnControlOverlayPointerEntered;
        Loaded += OnPageLoaded;
        Unloaded += OnPageUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (e.Parameter is Video video)
        {
            ViewModel.Volume = _globalVolume;
            if (PlaybackPositions.TryGetValue(video.Path, out var pos))
            {
                ViewModel.LoadVideo(video);
                _pendingResumePosition = pos;
            }
            else
            {
                ViewModel.LoadVideo(video);
            }
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        var video = ViewModel.CurrentVideo;
        if (video is not null && ViewModel.PositionSeconds > 0)
        {
            PlaybackPositions[video.Path] = ViewModel.PositionSeconds;
        }
        _globalVolume = ViewModel.Volume;

        DisableCinemaMode();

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
        DetachMediaPlayerHandlers();
    }

    // ─── MediaPlayer event wiring ───

    private void AttachMediaPlayerHandlers()
    {
        if (PlayerElement.MediaPlayer is not { } player || _mediaPlayerAttached) return;
        player.PlaybackSession.PositionChanged += OnMediaPlayerPositionChanged;
        player.MediaOpened += OnMediaOpened;
        _mediaPlayerAttached = true;
    }

    private void DetachMediaPlayerHandlers()
    {
        if (PlayerElement.MediaPlayer is not { } player || !_mediaPlayerAttached) return;
        player.PlaybackSession.PositionChanged -= OnMediaPlayerPositionChanged;
        player.MediaOpened -= OnMediaOpened;
        _mediaPlayerAttached = false;
    }

    // ─── Video source loading ───

    private async void OnVideoChanged(Video video, double resumePositionSeconds)
    {
        if (PlayerElement.MediaPlayer is not { } player) return;

        try
        {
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

            player.Pause();
            player.Source = source;
            player.Volume = ViewModel.Volume;
            player.PlaybackRate = ViewModel.PlaybackRate;

            if (resumePositionSeconds >= 0)
                _pendingResumePosition = resumePositionSeconds;

            if (ViewModel.IsPlaying)
                player.Play();

            ViewModel.IsRefreshing = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载视频源失败：{Path}", video.Path);
            ViewModel.IsRefreshing = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (PlayerElement.MediaPlayer is not { } player) return;

        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.IsPlaying):
                _isPlaying = ViewModel.IsPlaying;
                if (_isPlaying) { player.Play(); StartHideTimer(); }
                else { player.Pause(); StopHideTimer(); ShowControls(); }
                break;
            case nameof(PlayerViewModel.Volume):
                _globalVolume = ViewModel.Volume;
                player.Volume = ViewModel.Volume;
                break;
            case nameof(PlayerViewModel.PlaybackRate):
                player.PlaybackRate = ViewModel.PlaybackRate;
                UpdateRateComboBox();
                break;
            case nameof(PlayerViewModel.PositionSeconds) when !_isInternalSeek:
                _isInternalSeek = true;
                try { player.PlaybackSession.Position = TimeSpan.FromSeconds(ViewModel.PositionSeconds); }
                finally { _isInternalSeek = false; }
                break;
        }
    }

    // ─── MediaPlayer callbacks ───

    private void OnMediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var session = sender.PlaybackSession;
            if (session is null) return;
            if (session.NaturalDuration is { } d && d.TotalSeconds > 0)
                ViewModel.DurationSeconds = d.TotalSeconds;

            if (_pendingResumePosition.HasValue && _pendingResumePosition.Value >= 0)
            {
                var pos = _pendingResumePosition.Value;
                if (ViewModel.DurationSeconds > 0 && pos >= ViewModel.DurationSeconds)
                    pos = Math.Max(0, ViewModel.DurationSeconds - 0.5);
                try
                {
                    _isInternalSeek = true;
                    session.Position = TimeSpan.FromSeconds(pos);
                    ViewModel.PositionSeconds = pos;
                }
                finally { _isInternalSeek = false; }
                _pendingResumePosition = null;
            }
        });
    }

    private void OnMediaPlayerPositionChanged(MediaPlaybackSession sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isInternalSeek) return;
            _isInternalSeek = true;
            try { ViewModel.PositionSeconds = sender.Position.TotalSeconds; }
            finally { _isInternalSeek = false; }
        });
    }

    private void OnPositionManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
    {
        ViewModel.SeekCommand.Execute(ViewModel.PositionSeconds);
    }

    private void OnRateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RateComboBox.SelectedValue is string s
            && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var r))
            ViewModel.PlaybackRate = r;
    }

    private void UpdateRateComboBox()
    {
        var target = ViewModel.PlaybackRate.ToString("0.##", CultureInfo.InvariantCulture);
        foreach (var item in RateComboBox.Items.OfType<ComboBoxItem>())
            if (item.Tag is string t && string.Equals(t, target, StringComparison.OrdinalIgnoreCase))
                { RateComboBox.SelectedItem = item; return; }
    }

    // ─── Navigation ───

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    // ─── Cinema mode (embedded fullscreen) ───

    private void OnVideoSurfaceDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        OnCinemaModeToggle(sender, e);
    }

    private void OnCinemaModeToggle(object sender, RoutedEventArgs e)
    {
        _isCinemaMode = !_isCinemaMode;
        if (_isCinemaMode) EnableCinemaMode(); else DisableCinemaMode();
    }

    private void EnableCinemaMode()
    {
        App.MainWindow?.SetPaneVisible(false);
        StartHideTimer();
    }

    private void DisableCinemaMode()
    {
        _isCinemaMode = false;
        App.MainWindow?.SetPaneVisible(true);
        StopHideTimer();
        ShowControls();
    }

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        ShowControlsAnimated();
        ResetHideTimer();
    }

    // ─── Control overlay auto-hide helpers ───

    private void ShowControls()
    {
        ControlOverlay.Opacity = 1;
    }

    private async void HideControlsAnimated()
    {
        if (_isCinemaMode || !_isPlaying) return;
        _hideControlsCts?.Cancel();
        _hideControlsCts = new CancellationTokenSource();
        var token = _hideControlsCts.Token;
        try
        {
            var steps = 10;
            var stepDelay = 30;
            var startOpacity = ControlOverlay.Opacity;
            for (int i = 0; i < steps; i++)
            {
                if (token.IsCancellationRequested) return;
                ControlOverlay.Opacity = startOpacity * (1.0 - (double)(i + 1) / steps);
                await Task.Delay(stepDelay, token);
            }
            ControlOverlay.Opacity = 0;
        }
        catch (OperationCanceledException) { }
    }

    private async void ShowControlsAnimated()
    {
        _hideControlsCts?.Cancel();
        _hideControlsCts = new CancellationTokenSource();
        var token = _hideControlsCts.Token;
        try
        {
            var steps = 5;
            var stepDelay = 30;
            var startOpacity = ControlOverlay.Opacity;
            for (int i = 0; i < steps; i++)
            {
                if (token.IsCancellationRequested) return;
                ControlOverlay.Opacity = startOpacity + (1.0 - startOpacity) * (double)(i + 1) / steps;
                await Task.Delay(stepDelay, token);
            }
            ControlOverlay.Opacity = 1;
        }
        catch (OperationCanceledException) { }
    }

    private void ResetHideTimer()
    {
        _hideControlsTimer?.Stop();
        if (_hideControlsTimer is null)
        {
            _hideControlsTimer = DispatcherQueue.CreateTimer();
            _hideControlsTimer.Tick += OnHideTimerTick;
        }
        _hideControlsTimer.Interval = _isCinemaMode ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(2);
        _hideControlsTimer.Start();
    }

    private void OnHideTimerTick(object? sender, object e)
    {
        _hideControlsTimer?.Stop();
        if (_isCinemaMode)
        {
            ControlOverlay.Opacity = 0;
        }
        else
        {
            HideControlsAnimated();
        }
    }

    private void StartHideTimer()
    {
        ResetHideTimer();
    }

    private void StopHideTimer()
    {
        _hideControlsTimer?.Stop();
    }

    private void OnControlOverlayPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        ShowControlsAnimated();
        ResetHideTimer();
    }
}
