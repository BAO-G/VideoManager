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
/// 自定义缩略图编辑页面：托管 MediaPlayerElement 进行视频预览与定位，
/// 通过 VM 命令调用 ThumbnailService 完成帧截取 / GIF 生成 / 应用等操作。
/// </summary>
public sealed partial class ThumbnailEditorPage : Page
{
    /// <summary>页面视图模型实例。</summary>
    public ThumbnailEditorViewModel ViewModel { get; } =
        App.Services.GetRequiredService<ThumbnailEditorViewModel>();

    private readonly ILogger<ThumbnailEditorPage> _logger =
        App.Services.GetRequiredService<ILogger<ThumbnailEditorPage>>();

    private bool _isInternalSeek;
    private bool _mediaPlayerAttached;

    public ThumbnailEditorPage()
    {
        InitializeComponent();

        // MediaPlayerElement.MediaPlayer 默认为 null，必须显式创建实例
        PlayerElement.SetMediaPlayer(new MediaPlayer());

        ViewModel.VideoChanged += OnVideoChanged;
        ViewModel.RequestImagePicker += OnRequestImagePicker;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        // 关键修复：订阅 ThumbnailApplied 事件，保存成功后自动返回视频库以触发列表刷新
        ViewModel.ThumbnailApplied += OnThumbnailApplied;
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

        // 取消 VM 事件订阅，避免页面被回收后仍持有 VM 事件导致内存泄漏
        ViewModel.VideoChanged -= OnVideoChanged;
        ViewModel.RequestImagePicker -= OnRequestImagePicker;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.ThumbnailApplied -= OnThumbnailApplied;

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
    private async void OnVideoChanged(Video video)
    {
        if (PlayerElement.MediaPlayer is not { } player)
        {
            _logger.LogWarning("MediaPlayer 未初始化，无法加载视频：{Path}", video.Path);
            return;
        }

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

            player.Source = source;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载视频源失败：{Path}", video.Path);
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
            case nameof(ThumbnailEditorViewModel.IsPlaying):
                if (ViewModel.IsPlaying)
                {
                    player.Play();
                }
                else
                {
                    player.Pause();
                }
                break;

            case nameof(ThumbnailEditorViewModel.PositionSeconds) when !_isInternalSeek:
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

    /// <summary>MediaPlayer 媒体打开后：同步总时长。</summary>
    private void OnMediaOpened(MediaPlayer sender, object args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (sender.PlaybackSession?.NaturalDuration is { } duration && duration.TotalSeconds > 0)
            {
                ViewModel.DurationSeconds = duration.TotalSeconds;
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

    /// <summary>请求弹出图片选择器，返回所选图片路径。</summary>
    private async Task<string?> OnRequestImagePicker()
    {
        var window = App.MainWindow;
        if (window is null)
        {
            return null;
        }

        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".webp");
            // 关键：支持 GIF 文件，导入后保留动画播放能力
            picker.FileTypeFilter.Add(".gif");
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>缩略图已成功应用到数据库：自动返回视频库以触发列表刷新。</summary>
    private void OnThumbnailApplied(Video video)
    {
        // 关键修复：保存并应用后立即返回，确保 VideoLibraryPage 的 OnNavigatedTo 被触发，
        // 进而调用 LoadAsync() 重新从数据库读取最新的 ThumbnailPath。
        // BitmapImage 已配置 IgnoreImageCache，所以即使路径相同也会重新加载图像内容。
        DispatcherQueue.TryEnqueue(() =>
        {
            if (Frame.CanGoBack)
            {
                Frame.GoBack();
            }
        });
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }
}
