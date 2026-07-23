using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using VideoManager.App.Services;
using VideoManager.Core.Constants;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Models.Enums;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data.Repositories;

namespace VideoManager.App.ViewModels;

/// <summary>
/// 视频库主视图模型：负责视频列表加载、搜索筛选、扫描、文件操作与标签管理。
/// </summary>
public partial class VideoLibraryViewModel : ViewModelBase
{
    private readonly IIndexingService _indexing;
    private readonly ISearchService _search;
    private readonly ITagService _tagService;
    private readonly IFileScannerService _fileScanner;
    private readonly IFileOperationService _fileOperation;
    private readonly IThumbnailService _thumbnailService;
    private readonly IScanRootRepository _scanRootRepository;
    private readonly IDialogService _dialog;
    private readonly ILogger<VideoLibraryViewModel> _logger;

    /// <summary>当前已订阅 CollectionChanged 的 Videos 集合（用于在集合替换时取消旧订阅）。</summary>
    private ObservableCollection<Video>? _subscribedVideos;

    /// <summary>
    /// 标记 BuildFolderTree 正在程序化赋值 SelectedFolderNode，用于抑制
    /// OnSelectedFolderNodeChanged 中的 fire-and-forget SearchAsync，
    /// 避免与外层 LoadAsync 内的 await SearchAsync() 并发执行导致 Videos 集合二次替换，
    /// 进而触发 Microsoft.ui.xaml.dll 的 STATUS_STOWED_EXCEPTION (0xc000027b) 闪退。
    /// </summary>
    private bool _isLoadingFolderTree;

    /// <summary>搜索防抖/取消令牌源：新的 SearchAsync 调用会取消未完成的旧搜索。</summary>
    private CancellationTokenSource? _searchCts;

    /// <summary>可用扩展名列表（用于筛选下拉）。</summary>
    public ObservableCollection<string> Extensions { get; } = new();

    /// <summary>可用文件夹列表（用于筛选下拉）。</summary>
    public ObservableCollection<string> Folders { get; } = new();

    /// <summary>所有可用标签。</summary>
    [ObservableProperty]
    private ObservableCollection<Tag> _tags = new();

    /// <summary>当前展示的视频列表。</summary>
    [ObservableProperty]
    private ObservableCollection<Video> _videos = new();

    /// <summary>当前选中的视频（单选或最后点击的项）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVideoBackgroundVisible))]
    [NotifyPropertyChangedFor(nameof(VideoBackgroundOpacity))]
    private Video? _selectedVideo;

    /// <summary>是否显示选中视频的背景预览。</summary>
    public bool IsVideoBackgroundVisible => SelectedVideo is not null;

    /// <summary>背景预览层的不透明度（0.0 或 1.0），供 XAML 隐式动画过渡。</summary>
    public double VideoBackgroundOpacity => IsVideoBackgroundVisible ? 1.0 : 0.0;

    /// <summary>多选时收集的所有选中视频，由 View 层通过 SelectionChanged 事件同步。</summary>
    public ObservableCollection<Video> SelectedVideos { get; } = new();

    /// <summary>是否有多选（选中数量 > 1）。</summary>
    public bool HasMultiSelection => SelectedVideos.Count > 1;

    /// <summary>搜索关键词。</summary>
    [ObservableProperty]
    private string _searchKeyword = string.Empty;

    /// <summary>选中的扩展名筛选。</summary>
    [ObservableProperty]
    private string? _selectedExtension;

    /// <summary>选中的文件夹筛选。</summary>
    [ObservableProperty]
    private string? _selectedFolder;

    /// <summary>是否正在加载列表。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotLoading))]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    private bool _isLoading;

    /// <summary>非加载状态（便于反向绑定）。</summary>
    public bool IsNotLoading => !IsLoading;

    /// <summary>是否显示空状态提示（不在加载中且当前无视频）。</summary>
    public bool IsEmptyStateVisible => !IsLoading && Videos.Count == 0;

    /// <summary>视频总数。</summary>
    [ObservableProperty]
    private int _totalCount;

    /// <summary>扫描进度描述文本。</summary>
    [ObservableProperty]
    private string _scanProgressText = string.Empty;

    /// <summary>是否正在扫描。</summary>
    [ObservableProperty]
    private bool _isScanning;

    /// <summary>视图模式（网格/列表/详细信息）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGridView))]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    private ViewMode _viewMode = ViewMode.Grid;

    /// <summary>当前分组浏览模式。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFolderGroupMode))]
    private VideoGroupKind _groupKind = VideoGroupKind.None;

    /// <summary>跨页面实例记住上次的分组模式，从播放器/编辑器返回时恢复。</summary>
    public static VideoGroupKind LastActiveGroupKind { get; set; } = VideoGroupKind.None;

    /// <summary>跨页面实例记住上次选中的文件夹节点路径（FullPath）。</summary>
    public static string? LastSelectedFolderPath { get; set; }

    /// <summary>跨页面实例记住用户展开过的文件夹节点路径（FullPath）。</summary>
    public static HashSet<string> ExpandedFolderPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>是否处于按文件夹分组浏览模式。</summary>
    public bool IsFolderGroupMode => GroupKind == VideoGroupKind.Folder;

    /// <summary>文件夹树节点集合（仅在按文件夹分组模式下使用）。</summary>
    public ObservableCollection<FolderTreeNode> FolderTreeNodes { get; } = new();

    /// <summary>当前选中的文件夹树节点。</summary>
    [ObservableProperty]
    private FolderTreeNode? _selectedFolderNode;

    /// <summary>当前排序条件。</summary>
    [ObservableProperty]
    private VideoSortCriteria _currentSort = new(VideoSortField.FileName, SortDirection.Ascending);

    /// <summary>是否处于网格视图。</summary>
    public bool IsGridView => ViewMode == ViewMode.Grid;

    /// <summary>是否处于列表视图。</summary>
    public bool IsListView => ViewMode == ViewMode.List;

    /// <summary>请求弹出文件夹选择器（由 View 订阅并返回所选路径）。</summary>
    public event Func<Task<string?>>? RequestFolderPicker;

    /// <summary>请求弹出单个视频文件选择器（由 View 订阅并返回所选路径）。</summary>
    public event Func<Task<string?>>? RequestFilePicker;

    /// <summary>请求导航到播放器并打开指定视频。</summary>
    public event Action<Video>? OpenPlayerRequested;

    /// <summary>请求导航到自定义缩略图编辑器并打开指定视频。</summary>
    public event Action<Video>? OpenThumbnailEditorRequested;

    public VideoLibraryViewModel(
        IIndexingService indexing,
        ISearchService search,
        ITagService tagService,
        IFileScannerService fileScanner,
        IFileOperationService fileOperation,
        IThumbnailService thumbnailService,
        IScanRootRepository scanRootRepository,
        IDialogService dialog,
        ILogger<VideoLibraryViewModel> logger)
    {
        _indexing = indexing;
        _search = search;
        _tagService = tagService;
        _fileScanner = fileScanner;
        _fileOperation = fileOperation;
        _thumbnailService = thumbnailService;
        _scanRootRepository = scanRootRepository;
        _dialog = dialog;
        _logger = logger;

        // 集合数量变化会影响空状态可见性
        // 注意：后续 SearchAsync 会整体替换 Videos 集合，需要通过 OnVideosChanged 重新订阅
        _subscribedVideos = Videos;
        Videos.CollectionChanged += OnVideosCollectionChanged;
    }

    /// <summary>Videos 属性被替换时（通过 [ObservableProperty] setter）：
    /// 取消旧集合的 CollectionChanged 订阅，订阅新集合，并刷新 IsEmptyStateVisible。
    /// </summary>
    partial void OnVideosChanged(ObservableCollection<Video> value)
    {
        if (_subscribedVideos is not null)
        {
            _subscribedVideos.CollectionChanged -= OnVideosCollectionChanged;
        }
        _subscribedVideos = value;
        value.CollectionChanged += OnVideosCollectionChanged;
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }

    /// <summary>Videos 集合变化时刷新空状态可见性。</summary>
    private void OnVideosCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }

    /// <summary>加载视频列表与筛选选项。</summary>
    [RelayCommand]
    public async Task LoadAsync(VideoGroupKind? groupKind = null)
    {
        IsLoading = true;
        try
        {
            // 清除历史选中状态，避免旧的多选数据影响后续操作
            SelectedVideos.Clear();
            SelectedVideo = null;

            if (groupKind.HasValue)
            {
                GroupKind = groupKind.Value;
                LastActiveGroupKind = groupKind.Value;
            }

            // 加载扩展名与文件夹
            var extensions = await _search.GetExtensionsAsync();
            var folders = await _search.GetFoldersAsync();
            // 按文件夹分组统计实际视频数（用于文件夹树真实计数）
            var folderCounts = await _search.GetFolderVideoCountsAsync();

            Extensions.Clear();
            Extensions.Add("全部");
            foreach (var ext in extensions)
            {
                Extensions.Add(ext);
            }

            Folders.Clear();
            Folders.Add("全部");
            foreach (var folder in folders)
            {
                Folders.Add(folder);
            }

            // 按文件夹分组模式下构建文件夹树
            if (GroupKind == VideoGroupKind.Folder)
            {
                BuildFolderTree(folderCounts, LastSelectedFolderPath);
            }
            else
            {
                FolderTreeNodes.Clear();
            }

            await SearchAsync();
            TotalCount = await _indexing.GetTotalCountAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载视频库失败");
            await _dialog.ShowMessageAsync("加载失败", $"无法加载视频库：{ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>触发搜索（基于关键词与筛选条件）。</summary>
    /// <remarks>
    /// 并发防御：每次调用取消上一次未完成的搜索，避免两个 SearchAsync 同时修改 Videos 集合，
    /// 触发 GridView 在 ItemsSource 二次替换期间抛出 STATUS_STOWED_EXCEPTION (0xc000027b)。
    /// </remarks>
    [RelayCommand]
    public async Task SearchAsync()
    {
        // 取消上一次搜索（防抖/防并发）
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        IsLoading = true;
        try
        {
            var query = BuildQuery();
            var results = await _search.SearchAsync(query, ct);

            // 已被后续搜索取消，丢弃本次结果
            if (ct.IsCancellationRequested)
            {
                return;
            }

            // 关键修复：直接替换整个 ObservableCollection，
            // 强制 GridView/ListView 的 ItemsSource 绑定重新评估（Mode=OneWay），
            // 从而重建所有 DataTemplate 容器并重新评估 x:Bind 绑定。
            // 这能确保 Video.ThumbnailPath 等 POCO 属性（无 INotifyPropertyChanged）
            // 在自定义缩略图更新后能重新走 Converter 拉取新图像。
            // CollectionChanged 订阅通过 OnVideosChanged partial 方法自动迁移到新集合。
            var newVideos = new ObservableCollection<Video>(results);

            // 同步更新 SelectedVideo：若旧选中项在新的搜索结果中存在（按 Id 匹配），
            // 则替换为新实例，使背景预览的 ThumbnailPath 绑定也获得最新值。
            if (SelectedVideo is not null)
            {
                var matched = newVideos.FirstOrDefault(v => v.Id == SelectedVideo.Id);
                if (matched is not null)
                {
                    SelectedVideo = matched;
                }
                else
                {
                    // 选中项不在新结果中（如被过滤），清空选择避免背景预览显示旧图
                    SelectedVideo = null;
                }
            }

            Videos = newVideos;
        }
        catch (OperationCanceledException)
        {
            // 防抖取消，正常退出
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "搜索失败");
        }
        finally
        {
            // 仅当本次搜索未被取消时才结束 Loading 状态，
            // 避免后续搜索还在进行中被错误地置为 IsNotLoading
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>
    /// 全量刷新视频库：重新读取每个视频的文件属性、元数据与缩略图，
    /// 清理已失效记录，并重新加载列表、扩展名、文件夹与统计信息。
    /// </summary>
    [RelayCommand]
    public async Task RefreshLibraryAsync()
    {
        IsScanning = true;
        ScanProgressText = "正在刷新...";
        try
        {
            var progress = new Progress<RefreshProgress>(p =>
            {
                ScanProgressText = $"刷新 {p.Processed}/{p.Total} - 更新 {p.UpdatedCount} / 失效 {p.MissingCount} / 失败 {p.FailedCount}";
            });

            var result = await _fileScanner.RefreshAsync(progress);
            ScanProgressText =
                $"刷新完成：总计 {result.Total}，更新 {result.UpdatedCount}，失效 {result.MissingCount}，失败 {result.FailedCount}";

            await LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "全量刷新视频库失败");
            ScanProgressText = $"刷新失败：{ex.Message}";
            await _dialog.ShowMessageAsync("刷新失败", ex.Message);
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>应用当前筛选条件（与 SearchAsync 等效，单独提供以便 UI 区分语义）。</summary>
    [RelayCommand]
    public Task ApplyFilterAsync() => SearchAsync();

    /// <summary>触发扫描：请求 View 弹出文件夹选择器，再调用实际扫描逻辑。</summary>
    [RelayCommand]
    public async Task ScanLibraryAsync()
    {
        var handler = RequestFolderPicker;
        if (handler is null)
        {
            await _dialog.ShowMessageAsync("不可用", "未配置文件夹选择器。");
            return;
        }

        var path = await handler();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await ScanByPathAsync(path, recursive: true);
    }

    /// <summary>触发单个视频文件选择并入库。</summary>
    [RelayCommand]
    public async Task AddSingleVideoAsync()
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
            return;
        }

        IsScanning = true;
        ScanProgressText = "正在添加视频...";
        try
        {
            var success = await _fileScanner.ScanSingleFileAsync(path);
            if (success)
            {
                await LoadAsync();
                ScanProgressText = "添加成功";
            }
            else
            {
                ScanProgressText = "添加失败";
                await _dialog.ShowMessageAsync("添加失败", "无法将所选文件添加到视频库，请检查文件格式或路径是否有效。");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "添加单个视频失败：{Path}", path);
            ScanProgressText = $"添加失败：{ex.Message}";
            await _dialog.ShowMessageAsync("添加失败", ex.Message);
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>对指定根目录执行扫描。</summary>
    public async Task ScanByPathAsync(string rootPath, bool recursive)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return;
        }

        IsScanning = true;
        ScanProgressText = "正在扫描...";
        try
        {
            var root = new ScanRoot
            {
                Path = rootPath,
                Recursive = recursive
            };

            // 将扫描根目录持久化到数据库，供后续刷新发现新文件使用
            await _scanRootRepository.AddAsync(rootPath, recursive: recursive);

            var progress = new Progress<ScanProgress>(p =>
            {
                ScanProgressText = $"发现 {p.DiscoveredCount} / 索引 {p.IndexedCount} / 失败 {p.FailedCount}";
            });

            var result = await _fileScanner.ScanAsync(root, progress);
            ScanProgressText = $"扫描完成：发现 {result.TotalDiscovered}，已索引 {result.TotalIndexed}，跳过 {result.TotalSkipped}，失败 {result.TotalFailed}";

            await LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "扫描目录失败：{Path}", rootPath);
            ScanProgressText = $"扫描失败：{ex.Message}";
            await _dialog.ShowMessageAsync("扫描失败", ex.Message);
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>从应用库中移除选中的视频（支持多选批量移除，仅移除索引记录，不删除原始文件）。</summary>
    [RelayCommand]
    public async Task DeleteSelectedAsync()
    {
        // 优先处理多选，否则回退到单选
        var targets = SelectedVideos.Count > 0
            ? SelectedVideos.ToList()
            : SelectedVideo is not null ? new List<Video> { SelectedVideo } : null;

        if (targets is null || targets.Count == 0)
        {
            return;
        }

        var count = targets.Count;
        var confirmed = await _dialog.ConfirmAsync(
            "从库中移除",
            count == 1
                ? $"确定要将 \"{targets[0].FileName}\" 从视频库中移除吗？\n\n原始文件不会被删除。"
                : $"确定要将 {count} 个视频从视频库中移除吗？\n\n原始文件不会被删除。");
        if (!confirmed)
        {
            return;
        }

        try
        {
            // 先捕获列表，避免 Remove 后集合被修改影响遍历
            foreach (var video in targets)
            {
                Videos.Remove(video);
            }

            // 批量数据库软删除
            await _indexing.MarkUnavailableAsync(targets.Select(v => v.Id));

            // 清除缩略图缓存
            foreach (var video in targets)
            {
                await _thumbnailService.InvalidateAsync(video.Path);
            }

            // 同步更新总数
            TotalCount -= count;

            SelectedVideos.Clear();
            SelectedVideo = null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "从库中移除 {Count} 个视频失败", count);
            await _dialog.ShowMessageAsync("移除失败", ex.Message);
        }
    }

    /// <summary>从应用库中移除指定文件夹及其子文件夹下的所有视频（仅移除索引记录，不删除原始文件）。</summary>
    [RelayCommand]
    public async Task DeleteFolderFromLibraryAsync(FolderTreeNode? node)
    {
        if (node is null)
        {
            return;
        }

        // 查询该文件夹及其子文件夹下的所有视频
        var query = new VideoSearchQuery
        {
            FolderPath = node.FullPath,
            FolderPathRecursive = true,
            Limit = int.MaxValue
        };

        IReadOnlyList<Video> targets;
        try
        {
            targets = await _search.SearchAsync(query);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "查询文件夹视频失败：{Path}", node.FullPath);
            await _dialog.ShowMessageAsync("失败", $"无法获取文件夹视频：{ex.Message}");
            return;
        }

        if (targets.Count == 0)
        {
            return;
        }

        var confirmed = await _dialog.ConfirmAsync(
            "从库中移除",
            $"确定要将 \"{node.FolderName}\" 及其子文件夹下的 {targets.Count} 个视频从视频库中移除吗？\n\n原始文件不会被删除。");
        if (!confirmed)
        {
            return;
        }

        try
        {
            // 从当前展示集合中移除
            foreach (var video in targets)
            {
                Videos.Remove(video);
            }

            // 批量数据库软删除
            await _indexing.MarkUnavailableAsync(targets.Select(v => v.Id));

            // 清除缩略图缓存
            foreach (var video in targets)
            {
                await _thumbnailService.InvalidateAsync(video.Path);
            }

            // 同步更新总数
            TotalCount -= targets.Count;
            SelectedVideos.Clear();
            SelectedVideo = null;

            // 刷新文件夹树与列表
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "从库中移除文件夹失败：{Path}", node.FullPath);
            await _dialog.ShowMessageAsync("移除失败", ex.Message);
        }
    }

    /// <summary>移动选中的视频到指定文件夹（支持多选批量移动）。</summary>
    [RelayCommand]
    public async Task MoveSelectedAsync()
    {
        var targets = SelectedVideos.Count > 0
            ? SelectedVideos.ToList()
            : SelectedVideo is not null ? new List<Video> { SelectedVideo } : null;

        if (targets is null || targets.Count == 0)
        {
            return;
        }

        var handler = RequestFolderPicker;
        if (handler is null)
        {
            return;
        }

        var dest = await handler();
        if (string.IsNullOrWhiteSpace(dest))
        {
            return;
        }

        try
        {
            var paths = targets.Select(v => v.Path).ToList();
            int succeeded = 0;
            await foreach (var result in _fileOperation.BatchCopyOrMoveAsync(paths, dest, isMove: true))
            {
                if (result.Success) succeeded++;
            }
            await LoadAsync();
            SelectedVideos.Clear();
            await _dialog.ShowMessageAsync("完成", $"{succeeded}/{targets.Count} 个视频移动成功");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批量移动视频失败");
            await _dialog.ShowMessageAsync("移动失败", ex.Message);
        }
    }

    /// <summary>复制选中的视频到指定文件夹（支持多选批量复制）。</summary>
    [RelayCommand]
    public async Task CopySelectedAsync()
    {
        var targets = SelectedVideos.Count > 0
            ? SelectedVideos.ToList()
            : SelectedVideo is not null ? new List<Video> { SelectedVideo } : null;

        if (targets is null || targets.Count == 0)
        {
            return;
        }

        var handler = RequestFolderPicker;
        if (handler is null)
        {
            return;
        }

        var dest = await handler();
        if (string.IsNullOrWhiteSpace(dest))
        {
            return;
        }

        try
        {
            var paths = targets.Select(v => v.Path).ToList();
            int succeeded = 0;
            await foreach (var result in _fileOperation.BatchCopyOrMoveAsync(paths, dest, isMove: false))
            {
                if (result.Success) succeeded++;
            }
            await _dialog.ShowMessageAsync("完成", $"{succeeded}/{targets.Count} 个视频复制成功");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批量复制视频失败");
            await _dialog.ShowMessageAsync("复制失败", ex.Message);
        }
    }

    /// <summary>在资源管理器中显示指定视频。</summary>
    [RelayCommand]
    public async Task RevealInExplorerAsync(Video? video)
    {
        if (video is null)
        {
            return;
        }

        try
        {
            await _fileOperation.RevealInExplorerAsync(video.Path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "在资源管理器中显示失败");
            await _dialog.ShowMessageAsync("失败", ex.Message);
        }
    }

    /// <summary>给指定视频打标签。</summary>
    public async Task AssignTagAsync(Video? video, Tag? tag)
    {
        if (video is null || tag is null)
        {
            return;
        }

        try
        {
            await _tagService.AssignTagAsync(video.Id, tag.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "打标签失败");
            await _dialog.ShowMessageAsync("失败", ex.Message);
        }
    }

    /// <summary>移除指定视频的标签。</summary>
    public async Task RemoveTagAsync(Video? video, Tag? tag)
    {
        if (video is null || tag is null)
        {
            return;
        }

        try
        {
            await _tagService.UnassignTagAsync(video.Id, tag.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "移除标签失败");
            await _dialog.ShowMessageAsync("失败", ex.Message);
        }
    }

    /// <summary>创建新标签并刷新列表。</summary>
    [RelayCommand]
    public async Task CreateTagAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            await _tagService.CreateAsync(name);
            await RefreshTagsAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建标签失败");
            await _dialog.ShowMessageAsync("失败", ex.Message);
        }
    }

    /// <summary>切换网格/列表视图模式。</summary>
    [RelayCommand]
    public void ToggleViewMode()
    {
        ViewMode = ViewMode switch
        {
            ViewMode.Grid => ViewMode.List,
            ViewMode.List => ViewMode.Details,
            _ => ViewMode.Grid
        };
    }

    /// <summary>视频被选中（双击）时触发，请求打开播放器。</summary>
    [RelayCommand]
    public void VideoSelected(Video? video)
    {
        if (video is null)
        {
            return;
        }

        OpenPlayerRequested?.Invoke(video);
    }

    /// <summary>请求打开缩略图编辑器（从右键菜单触发）。</summary>
    [RelayCommand]
    public void OpenThumbnailEditor(Video? video)
    {
        if (video is null)
        {
            return;
        }

        OpenThumbnailEditorRequested?.Invoke(video);
    }

    /// <summary>刷新标签列表。</summary>
    public async Task RefreshTagsAsync()
    {
        try
        {
            var tags = await _tagService.GetAllAsync();
            Tags = new ObservableCollection<Tag>(tags);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载标签失败");
        }
    }

    /// <summary>基于"文件夹路径 → 视频数"映射构建层级树。</summary>
    private void BuildFolderTree(IReadOnlyDictionary<string, int> folderCounts, string? restorePath = null)
    {
        // 抑制 SelectedFolderNode 程序化赋值时触发的 fire-and-forget SearchAsync，
        // 搜索统一由调用方 LoadAsync 末尾的 await SearchAsync() 触发一次
        _isLoadingFolderTree = true;
        try
        {
        FolderTreeNodes.Clear();

        // 统一去除路径末尾分隔符，保证与字典键匹配
        var normalizedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in folderCounts)
        {
            var key = kv.Key?.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrEmpty(key))
            {
                normalizedCounts[key] = kv.Value;
            }
        }

        // "全部文件夹"虚拟根节点
        var root = new FolderTreeNode
        {
            FolderName = "全部文件夹",
            FullPath = string.Empty,
            VideoCount = normalizedCounts.Values.Sum(),
            IsExpanded = true
        };
        FolderTreeNodes.Add(root);

        if (normalizedCounts.Count == 0)
        {
            return;
        }

        // 将文件夹路径分组为盘符/根目录
        var driveGroups = normalizedCounts.Keys
            .Select(p => p.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(p => p.Substring(0, p.IndexOf(System.IO.Path.DirectorySeparatorChar) > 0
                ? p.IndexOf(System.IO.Path.DirectorySeparatorChar)
                : (p.IndexOf(System.IO.Path.AltDirectorySeparatorChar) > 0
                    ? p.IndexOf(System.IO.Path.AltDirectorySeparatorChar)
                    : p.Length)))
            .OrderBy(g => g.Key);

        foreach (var driveGroup in driveGroups)
        {
            // 构建此盘符下的子树
            var driveRoot = new FolderTreeNode
            {
                FolderName = driveGroup.Key,
                FullPath = driveGroup.Key + System.IO.Path.DirectorySeparatorChar,
                VideoCount = 0,
                IsExpanded = false
            };

            var trie = new Dictionary<string, FolderTreeNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var fullPath in driveGroup.OrderBy(p => p))
            {
                // 去掉盘符前缀，按分隔符拆分
                var relative = fullPath.Substring(driveGroup.Key.Length + 1);
                if (string.IsNullOrEmpty(relative)) continue;

                var parts = relative.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar,
                    StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                // 确保根节点层级存在
                var currentParent = driveRoot;
                var accumulatedPath = driveRoot.FullPath;
                for (int i = 0; i < parts.Length; i++)
                {
                    accumulatedPath = System.IO.Path.Combine(accumulatedPath, parts[i]);
                    var key = accumulatedPath.ToLowerInvariant();

                    if (!trie.TryGetValue(key, out var node))
                    {
                        node = new FolderTreeNode
                        {
                            FolderName = parts[i],
                            FullPath = accumulatedPath,
                            VideoCount = 0,
                            IsExpanded = false
                        };
                        currentParent.Children.Add(node);
                        trie[key] = node;
                    }

                    currentParent = node;
                }
            }

            // 使用实际视频计数修正所有节点
            RecalculateCounts(driveRoot, normalizedCounts);

            FolderTreeNodes.Add(driveRoot);
        }

        // 恢复用户上次展开过的文件夹节点
        RestoreExpandedStates(FolderTreeNodes);

        // 选择要显示的节点：有恢复路径时选恢复节点，否则选根
        FolderTreeNode? targetNode = root;
        if (!string.IsNullOrEmpty(restorePath))
        {
            var found = FindNodeByPath(FolderTreeNodes, restorePath);
            if (found is not null)
            {
                targetNode = found;
                // 展开祖先节点使得目标节点的 TreeView 容器能被生成
                ExpandAncestors(FolderTreeNodes, found);
            }
        }

        SelectedFolderNode = targetNode;
        }
        finally
        {
            _isLoadingFolderTree = false;
        }
    }

    /// <summary>在文件夹树中递归查找指定 FullPath 的节点。</summary>
    private static FolderTreeNode? FindNodeByPath(IEnumerable<FolderTreeNode> nodes, string fullPath)
    {
        foreach (var node in nodes)
        {
            if (string.Equals(node.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                return node;
            var found = FindNodeByPath(node.Children, fullPath);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>递归展开目标节点的所有祖先，确保 TreeView 可以生成其容器并高亮选中。</summary>
    private static void ExpandAncestors(IEnumerable<FolderTreeNode> nodes, FolderTreeNode target)
    {
        foreach (var node in nodes)
        {
            if (node == target) return;
            if (ContainsDescendant(node, target))
            {
                node.IsExpanded = true;
                ExpandAncestors(node.Children, target);
                return;
            }
        }
    }

    private static bool ContainsDescendant(FolderTreeNode parent, FolderTreeNode target)
    {
        foreach (var child in parent.Children)
        {
            if (child == target || ContainsDescendant(child, target))
                return true;
        }
        return false;
    }

    /// <summary>递归修正树节点视频计数：叶子节点查表得实际视频数，父节点为子节点之和。</summary>
    private static void RecalculateCounts(FolderTreeNode node, IReadOnlyDictionary<string, int> folderCounts)
    {
        int count = 0;
        foreach (var child in node.Children)
        {
            RecalculateCounts(child, folderCounts);
            count += child.VideoCount;
        }

        // 叶子节点：查表取实际视频数（未在表中视为 0）
        if (node.Children.Count == 0)
        {
            count = folderCounts.TryGetValue(node.FullPath, out var c) ? c : 0;
        }

        node.VideoCount = count;
    }

    /// <summary>递归恢复文件夹树节点的展开状态。</summary>
    private static void RestoreExpandedStates(IEnumerable<FolderTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (ExpandedFolderPaths.Contains(node.FullPath))
            {
                node.IsExpanded = true;
            }

            if (node.Children.Count > 0)
            {
                RestoreExpandedStates(node.Children);
            }
        }
    }

    /// <summary>文件夹树节点选中变更时重新搜索。</summary>
    /// <remarks>
    /// 仅在用户交互（TreeView 选中）时触发；BuildFolderTree 内部程序化赋值时通过
    /// <see cref="_isLoadingFolderTree"/> 标记抑制，避免与外层 LoadAsync 的
    /// await SearchAsync() 并发执行导致 Videos 集合二次替换引发原生崩溃。
    /// </remarks>
    partial void OnSelectedFolderNodeChanged(FolderTreeNode? value)
    {
        if (value is null || _isLoadingFolderTree)
        {
            return;
        }

        LastSelectedFolderPath = value.FullPath;

        // 选中节点时自动展开其所有祖先，确保返回后该节点可见
        var current = value.FullPath;
        while (!string.IsNullOrEmpty(current))
        {
            ExpandedFolderPaths.Add(current);
            var parent = System.IO.Path.GetDirectoryName(current);
            if (parent is null) break;
            current = parent.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        }

        _ = SearchAsyncSafe();
    }

    /// <summary>
    /// 包装 SearchAsync 的异常处理，防止 fire-and-forget 调用中的异常未被观察
    /// 触发 UnobservedTaskException 或 STATUS_STOWED_EXCEPTION。
    /// </summary>
    private async Task SearchAsyncSafe()
    {
        try
        {
            await SearchAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "文件夹切换触发的搜索失败");
        }
    }

    /// <summary>基于当前筛选状态构建搜索查询。</summary>
    private VideoSearchQuery BuildQuery()
    {
        var query = new VideoSearchQuery
        {
            SortBy = CurrentSort,
            Limit = AppConstants.SearchDefaultLimit
        };

        if (!string.IsNullOrWhiteSpace(SearchKeyword))
        {
            query.Keyword = SearchKeyword.Trim();
        }

        if (!string.IsNullOrWhiteSpace(SelectedExtension)
            && !string.Equals(SelectedExtension, "全部", StringComparison.OrdinalIgnoreCase))
        {
            query.Extension = SelectedExtension;
        }

        // 按文件夹分组模式：使用树节点选中路径；普通模式：使用下拉筛选
        if (GroupKind == VideoGroupKind.Folder && SelectedFolderNode is not null)
        {
            query.FolderPath = SelectedFolderNode.FullPath;
            // 文件夹树中选中父级节点时，递归显示其所有子目录中的视频
            query.FolderPathRecursive = !string.IsNullOrWhiteSpace(SelectedFolderNode.FullPath);
        }
        else if (!string.IsNullOrWhiteSpace(SelectedFolder)
            && !string.Equals(SelectedFolder, "全部", StringComparison.OrdinalIgnoreCase))
        {
            query.FolderPath = SelectedFolder;
        }

        return query;
    }
}

/// <summary>
/// 文件夹树节点，用于按文件夹分组浏览的视频库层级导航。
/// </summary>
public partial class FolderTreeNode : ObservableObject
{
    /// <summary>仅文件夹名（非完整路径）。</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>完整文件夹路径。</summary>
    public string FullPath { get; set; } = string.Empty;

    /// <summary>该文件夹及其子文件夹下的视频数量。</summary>
    [ObservableProperty]
    private int _videoCount;

    /// <summary>子节点集合。</summary>
    public ObservableCollection<FolderTreeNode> Children { get; } = new();

    /// <summary>是否已展开。</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>展开/折叠状态变更时同步到 ViewModel 的静态记忆集合。</summary>
    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            VideoLibraryViewModel.ExpandedFolderPaths.Add(FullPath);
        }
        else
        {
            VideoLibraryViewModel.ExpandedFolderPaths.Remove(FullPath);
        }
    }
}
