using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using VideoManager.App.Converters;
using VideoManager.App.Services;
using VideoManager.App.ViewModels;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Models.Enums;
using Windows.System;

namespace VideoManager.App.Views;

/// <summary>
/// 视频库主页面：展示视频列表，处理扫描、搜索、视图切换与文件操作。
/// </summary>
public sealed partial class VideoLibraryPage : Page
{
    /// <summary>页面视图模型实例。</summary>
    public VideoLibraryViewModel ViewModel { get; } =
        App.Services.GetRequiredService<VideoLibraryViewModel>();

    public VideoLibraryPage()
    {
        InitializeComponent();
        ViewModel.RequestFolderPicker += OnRequestFolderPicker;
        ViewModel.RequestFilePicker += OnRequestFilePicker;
        ViewModel.OpenPlayerRequested += OnOpenPlayerRequested;
        ViewModel.OpenThumbnailEditorRequested += OnOpenThumbnailEditorRequested;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // 从播放器或编辑器返回时刷新列表，并恢复之前的浏览模式
        // BuildFolderTree 内部已处理文件夹节点选择、路径记忆和祖先展开
        if (e.NavigationMode == NavigationMode.Back)
        {
            var lastGroup = VideoLibraryViewModel.LastActiveGroupKind;
            if (lastGroup != VideoGroupKind.None)
            {
                await ViewModel.LoadAsync(lastGroup);
            }
            else
            {
                await ViewModel.SearchAsync();
            }
            SyncTreeViewSelection(lastGroup);
            return;
        }

        // 处理分组浏览模式参数（按文件夹/格式/日期/大小）
        if (e.Parameter is VideoGroupKind groupKind)
        {
            await ViewModel.LoadAsync(groupKind);
            SyncTreeViewSelection(groupKind);
        }
        // 处理从 MainWindow 搜索框传来的关键词参数
        else if (e.Parameter is string keyword && !string.IsNullOrWhiteSpace(keyword))
        {
            ViewModel.SearchKeyword = keyword;
            await ViewModel.LoadAsync();
        }
        else
        {
            await ViewModel.LoadAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        // 取消事件订阅，避免页面被回收后仍持有 VM 事件导致内存泄漏
        ViewModel.RequestFolderPicker -= OnRequestFolderPicker;
        ViewModel.RequestFilePicker -= OnRequestFilePicker;
        ViewModel.OpenPlayerRequested -= OnOpenPlayerRequested;
        ViewModel.OpenThumbnailEditorRequested -= OnOpenThumbnailEditorRequested;
    }


    private async Task<string?> OnRequestFolderPicker()
    {
        var window = App.MainWindow;
        if (window is null)
        {
            return null;
        }

        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch
        {
            // 用户取消或权限不足时返回 null，让 VM 静默退出流程
            return null;
        }
    }

    /// <summary>弹出单个视频文件选择器并返回路径。</summary>
    private async Task<string?> OnRequestFilePicker()
    {
        var window = App.MainWindow;
        if (window is null)
        {
            return null;
        }

        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;

            foreach (var ext in VideoManager.Core.Constants.VideoFormats.SupportedExtensions)
            {
                picker.FileTypeFilter.Add(ext);
            }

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

    /// <summary>请求打开播放器：导航到 PlayerPage。</summary>
    private void OnOpenPlayerRequested(Video video)
    {
        Frame.Navigate(typeof(PlayerPage), video);
    }

    /// <summary>请求打开自定义缩略图编辑器：导航到 ThumbnailEditorPage。</summary>
    private void OnOpenThumbnailEditorRequested(Video video)
    {
        Frame.Navigate(typeof(ThumbnailEditorPage), video);
    }

    /// <summary>右键菜单「编辑缩略图」点击：选中当前视频并请求打开编辑器。</summary>
    private void OnEditThumbnailClick(object sender, RoutedEventArgs e)
    {
        if (SelectVideoFromSender(sender) is Video video)
        {
            ViewModel.OpenThumbnailEditorCommand.Execute(video);
        }
    }

    /// <summary>双击视频项触发播放。</summary>
    private void OnItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is ListViewBase list && list.SelectedItem is Video video)
        {
            ViewModel.VideoSelectedCommand.Execute(video);
        }
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        _ = ViewModel.SearchAsync();
    }

    /// <summary>排序下拉变更：解析 Tag 字符串构建排序条件。</summary>
    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        var parts = tag.Split('_');
        if (parts.Length != 2 || !Enum.TryParse<VideoSortField>(parts[0], out var field))
        {
            return;
        }

        var direction = string.Equals(parts[1], "Descending", StringComparison.OrdinalIgnoreCase)
            ? SortDirection.Descending
            : SortDirection.Ascending;

        ViewModel.CurrentSort = new VideoSortCriteria(field, direction);
        _ = ViewModel.SearchAsync();
    }

    /// <summary>从菜单项的 DataContext 获取关联的 Video 并选中，供右键菜单操作使用。</summary>
    private Video? SelectVideoFromSender(object sender)
    {
        // 右键菜单已移至 DataTemplate 内部，MenuFlyoutItem 的 DataContext 即为对应的 Video
        var video = (sender as FrameworkElement)?.DataContext as Video;
        if (video is not null)
        {
            ViewModel.SelectedVideo = video;
        }
        return video;
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (SelectVideoFromSender(sender) is Video video)
        {
            ViewModel.VideoSelectedCommand.Execute(video);
        }
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (SelectVideoFromSender(sender) is Video video)
        {
            ViewModel.RevealInExplorerCommand.Execute(video);
        }
    }

    private async void OnCopyClick(object sender, RoutedEventArgs e)
    {
        // 多选时跳过 SelectVideoFromSender，避免 TwoWay 绑定清除已有多选
        if (ViewModel.SelectedVideos.Count == 0)
        {
            SelectVideoFromSender(sender);
        }
        await ViewModel.CopySelectedAsync();
    }

    private async void OnMoveClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVideos.Count == 0)
        {
            SelectVideoFromSender(sender);
        }
        await ViewModel.MoveSelectedAsync();
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (SelectVideoFromSender(sender) is Video video)
        {
            ViewModel.SelectedVideos.Clear();
            ViewModel.SelectedVideos.Add(video);
        }
        await ViewModel.DeleteSelectedAsync();
    }

    /// <summary>同步多选状态到 ViewModel.SelectedVideos（差量更新，避免 Clear+Add 全量重建触发多次 CollectionChanged）。</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListViewBase)
        {
            foreach (var item in e.RemovedItems)
            {
                if (item is Video v) ViewModel.SelectedVideos.Remove(v);
            }
            foreach (var item in e.AddedItems)
            {
                if (item is Video v) ViewModel.SelectedVideos.Add(v);
            }
        }
    }

    /// <summary>按文件夹分组模式下的多选同步（差量更新）。</summary>
    private void OnFolderSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListViewBase)
        {
            foreach (var item in e.RemovedItems)
            {
                if (item is Video v) ViewModel.SelectedVideos.Remove(v);
            }
            foreach (var item in e.AddedItems)
            {
                if (item is Video v) ViewModel.SelectedVideos.Add(v);
            }
        }
    }

    /// <summary>全选按钮点击：选中当前可见列表的全部视频。</summary>
    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        SelectAllInActiveList();
    }

    /// <summary>Ctrl+A 快捷键：全选当前可见列表的全部视频。</summary>
    private void OnPageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.A)
        {
            var ctrlState = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
            if ((ctrlState & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down)
            {
                SelectAllInActiveList();
                e.Handled = true;
            }
        }
    }

    /// <summary>对当前可见的列表执行全选。</summary>
    private void SelectAllInActiveList()
    {
        if (ViewModel.IsFolderGroupMode)
        {
            if (ViewModel.IsGridView && FolderGridViewControl.Items.Count > 0)
            {
                FolderGridViewControl.SelectAll();
            }
            else if (ViewModel.IsListView && FolderListViewControl.Items.Count > 0)
            {
                FolderListViewControl.SelectAll();
            }
        }
        else
        {
            if (ViewModel.IsGridView && GridViewControl.Items.Count > 0)
            {
                GridViewControl.SelectAll();
            }
            else if (ViewModel.IsListView && ListViewControl.Items.Count > 0)
            {
                ListViewControl.SelectAll();
            }
        }
    }

    /// <summary>使用外部播放器打开视频。</summary>
    private async void OnOpenExternalClick(object sender, RoutedEventArgs e)
    {
        if (SelectVideoFromSender(sender) is not Video video) return;

        try
        {
            var localSettings = App.Services.GetRequiredService<ILocalSettingsService>();
            var playerPath = await localSettings.ReadAsync<string>("ExternalPlayerPath");

            if (string.IsNullOrWhiteSpace(playerPath) || !File.Exists(playerPath))
            {
                var dialog = App.Services.GetRequiredService<IDialogService>();
                await dialog.ShowMessageAsync("未配置播放器",
                    "请在设置页面配置外部播放器路径。");
                return;
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = playerPath,
                Arguments = $"\"{video.Path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            var dialog = App.Services.GetRequiredService<IDialogService>();
            await dialog.ShowMessageAsync("播放失败",
                $"无法启动外部播放器：{ex.Message}");
        }
    }

    /// <summary>文件夹树右键：从库中移除该文件夹及其子文件夹下的所有视频（不删除本地文件）。</summary>
    private async void OnRemoveFolderClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FolderTreeNode node)
        {
            await ViewModel.DeleteFolderFromLibraryAsync(node);
        }
    }

    /// <summary>视频卡片鼠标悬停：仅对 GIF 缩略图切换动画层，非 GIF 不操作。</summary>
    private void OnVideoCardPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement card) return;
        if (card.DataContext is not Video video || string.IsNullOrEmpty(video.ThumbnailPath)) return;
        if (!video.ThumbnailPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) return;

        var staticImg = FindChildByTag<Image>(card, "StaticThumb");
        var animImg = FindChildByTag<Image>(card, "AnimatedThumb");
        if (staticImg is null || animImg is null) return;

        var converter = new ThumbnailPathToImageConverter();
        animImg.Source = converter.Convert(video.ThumbnailPath, typeof(ImageSource), string.Empty, string.Empty) as ImageSource;

        staticImg.Opacity = 0;
        animImg.Opacity = 1;
    }

    /// <summary>视频卡片鼠标离开：仅对 GIF 缩略图恢复静态层。</summary>
    private void OnVideoCardPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement card) return;
        if (card.DataContext is not Video video || string.IsNullOrEmpty(video.ThumbnailPath)) return;
        if (!video.ThumbnailPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) return;

        var staticImg = FindChildByTag<Image>(card, "StaticThumb");
        var animImg = FindChildByTag<Image>(card, "AnimatedThumb");
        if (staticImg is not null && animImg is not null)
        {
            staticImg.Opacity = 1;
            animImg.Opacity = 0;
        }
    }

    private static T? FindChildByTag<T>(DependencyObject parent, string tag) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed && typed.Tag is string t && t == tag)
                return typed;
            var result = FindChildByTag<T>(child, tag);
            if (result is not null) return result;
        }
        return null;
    }

    /// <summary>虚拟化容器复用时重置悬停状态（仅对 GIF 缩略图）。</summary>
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer is not FrameworkElement container) return;
        if (args.Item is not Video video || string.IsNullOrEmpty(video.ThumbnailPath)) return;
        if (!video.ThumbnailPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) return;

        var staticImg = FindChildByTag<Image>(container, "StaticThumb");
        var animImg = FindChildByTag<Image>(container, "AnimatedThumb");
        if (staticImg is not null && animImg is not null)
        {
            staticImg.Opacity = 1;
            animImg.Opacity = 0;
        }
    }

    /// <summary>文件夹树节点被点击/调用时同步到 ViewModel 并记住路径。</summary>
    private void OnFolderTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is FolderTreeNode node)
        {
            ViewModel.SelectedFolderNode = node;
            VideoLibraryViewModel.LastSelectedFolderPath = node.FullPath;
        }
    }

    /// <summary>低优先级强制 TreeView 高亮选中的文件夹节点。容器异步生成后绑定可能滞后。</summary>
    private void SyncTreeViewSelection(VideoGroupKind groupKind)
    {
        if (groupKind != VideoGroupKind.Folder) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (ViewModel.SelectedFolderNode is null) return;
            FolderTreeView.UpdateLayout();
            FolderTreeView.SelectedItem = ViewModel.SelectedFolderNode;
            if (FolderTreeView.ContainerFromItem(ViewModel.SelectedFolderNode) is TreeViewItem container)
                container.StartBringIntoView();
        });
    }

}
