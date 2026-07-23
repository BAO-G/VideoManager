using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Windows.Storage;
using Windows.Storage.Search;
using VideoManager.Core.Constants;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data;
using VideoManager.Data.Repositories;

namespace VideoManager.App.Services;

/// <summary>
/// 视频文件扫描服务：基于 WinRT StorageFolder 查询枚举视频文件，调用 IIndexingService 入库。
/// </summary>
public sealed class FileScannerService : IFileScannerService
{
    /// <summary>每入库多少条报告一次进度。</summary>
    private const int ProgressReportInterval = 25;

    private readonly IIndexingService _indexingService;
    private readonly IMetadataService _metadataService;
    private readonly IThumbnailService _thumbnailService;
    private readonly IScanRootRepository _scanRootRepository;
    private readonly ILogger<FileScannerService> _logger;

    public FileScannerService(
        IIndexingService indexingService,
        IMetadataService metadataService,
        IThumbnailService thumbnailService,
        IScanRootRepository scanRootRepository,
        ILogger<FileScannerService> logger)
    {
        _indexingService = indexingService;
        _metadataService = metadataService;
        _thumbnailService = thumbnailService;
        _scanRootRepository = scanRootRepository;
        _logger = logger;

        CleanupPendingThumbnailDeletions();
    }

    /// <summary>清理缩略图目录中上次未成功删除的 *.pending_delete* 文件。</summary>
    private void CleanupPendingThumbnailDeletions()
    {
        try
        {
            var directories = new[]
            {
                DatabasePathProvider.GetThumbnailsDirectory(),
                DatabasePathProvider.GetCustomThumbnailsDirectory()
            };

            foreach (var dir in directories)
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                var pendingFiles = Directory.EnumerateFiles(dir, "*.pending_delete*", SearchOption.AllDirectories);
                foreach (var file in pendingFiles)
                {
                    try
                    {
                        File.Delete(file);
                        _logger.LogDebug("已清理延迟删除文件：{Path}", file);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "清理延迟删除文件失败：{Path}", file);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "清理延迟删除缩略图时发生异常");
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<string> EnumerateVideoFilesAsync(
        string rootPath,
        bool recursive = true,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            yield break;
        }

        StorageFolder folder;
        try
        {
            folder = await StorageFolder.GetFolderFromPathAsync(rootPath).AsTask(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "无法访问根目录：{Path}", rootPath);
            yield break;
        }

        var queryOptions = new QueryOptions
        {
            FolderDepth = recursive ? FolderDepth.Deep : FolderDepth.Shallow,
            IndexerOption = IndexerOption.UseIndexerWhenAvailable
        };
        queryOptions.FileTypeFilter.Clear();
        foreach (var ext in VideoFormats.SupportedExtensions)
        {
            queryOptions.FileTypeFilter.Add(ext);
        }

        var query = folder.CreateFileQueryWithOptions(queryOptions);
        uint batchSize = (uint)AppConstants.ScanBatchSize;
        uint startIndex = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<StorageFile> batch;
            try
            {
                batch = await query.GetFilesAsync(startIndex, batchSize).AsTask(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "枚举文件批次失败，startIndex={Start}", startIndex);
                yield break;
            }

            if (batch.Count == 0)
            {
                yield break;
            }

            foreach (var file in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return file.Path;
            }

            if (batch.Count < batchSize)
            {
                yield break;
            }

            startIndex += batchSize;
        }
    }

    /// <inheritdoc />
    public async Task<ScanResult> ScanAsync(
        ScanRoot root,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        int discovered = 0;
        int indexed = 0;
        int failed = 0;
        int skipped = 0;

        _logger.LogInformation("开始扫描根目录：{Path} (Recursive={Recursive})", root.Path, root.Recursive);

        await foreach (var path in EnumerateVideoFilesAsync(root.Path, root.Recursive, cancellationToken).ConfigureAwait(false))
        {
            discovered++;

            if (await TryIndexSingleFileAsync(path, cancellationToken).ConfigureAwait(false))
            {
                indexed++;
            }
            else
            {
                failed++;
            }

            if (indexed % ProgressReportInterval == 0)
            {
                progress?.Report(new ScanProgress
                {
                    DiscoveredCount = discovered,
                    IndexedCount = indexed,
                    FailedCount = failed,
                    CurrentPath = path,
                    Percent = -1 // 总数未知，百分比置 -1 表示进行中
                });
            }
        }

        var finishedAt = DateTimeOffset.UtcNow;
        _logger.LogInformation(
            "扫描完成：发现 {Discovered}，入库 {Indexed}，失败 {Failed}，耗时 {Elapsed}",
            discovered, indexed, failed, finishedAt - startedAt);

        progress?.Report(new ScanProgress
        {
            DiscoveredCount = discovered,
            IndexedCount = indexed,
            FailedCount = failed,
            CurrentPath = null,
            Percent = 100
        });

        return new ScanResult
        {
            TotalDiscovered = discovered,
            TotalIndexed = indexed,
            TotalSkipped = skipped,
            TotalFailed = failed,
            StartedAt = startedAt,
            FinishedAt = finishedAt
        };
    }

    /// <inheritdoc />
    public async Task<bool> ScanSingleFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            _logger.LogWarning("添加单个视频失败：路径为空");
            return false;
        }

        var extension = Path.GetExtension(filePath);
        if (!VideoFormats.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            _logger.LogWarning("添加单个视频失败：不支持的格式 {Extension}", extension);
            return false;
        }

        if (!File.Exists(filePath))
        {
            _logger.LogWarning("添加单个视频失败：文件不存在 {Path}", filePath);
            return false;
        }

        _logger.LogInformation("开始添加单个视频：{Path}", filePath);
        var success = await TryIndexSingleFileAsync(filePath, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("添加单个视频完成：{Success}", success);
        return success;
    }

    /// <inheritdoc />
    public async Task<RefreshResult> RefreshAsync(
        IProgress<RefreshProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        int updated = 0;
        int missing = 0;
        int failed = 0;
        int discoveredNew = 0;

        // Phase 1: 在所有已扫描的根目录中发现并索引新文件
        try
        {
            var scanRoots = await _scanRootRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            if (scanRoots.Count > 0)
            {
                var existingVideos = await _indexingService.GetAllAvailableAsync(cancellationToken).ConfigureAwait(false);
                var existingPaths = new HashSet<string>(existingVideos.Select(v => v.Path), StringComparer.OrdinalIgnoreCase);

                foreach (var root in scanRoots)
                {
                    if (!Directory.Exists(root.Path))
                    {
                        _logger.LogDebug("刷新阶段跳过不存在的扫描根目录：{Path}", root.Path);
                        continue;
                    }

                    await foreach (var path in EnumerateVideoFilesAsync(root.Path, root.Recursive, cancellationToken).ConfigureAwait(false))
                    {
                        if (existingPaths.Contains(path))
                            continue;

                        if (await TryIndexSingleFileAsync(path, cancellationToken).ConfigureAwait(false))
                        {
                            discoveredNew++;
                        }
                        else
                        {
                            failed++;
                        }
                    }
                }

                if (discoveredNew > 0)
                {
                    _logger.LogInformation("刷新阶段发现并索引 {Count} 个新视频", discoveredNew);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "刷新阶段发现新文件时出错，继续执行后续更新流程");
        }

        // Phase 2: 全量刷新已有记录
        _logger.LogInformation("开始全量刷新视频库");

        var videos = await _indexingService.GetAllAvailableAsync(cancellationToken).ConfigureAwait(false);
        int total = videos.Count;
        var missingIds = new List<long>();

        string legacyThumbDir = DatabasePathProvider.GetLegacyThumbnailsDirectory();
        string legacyCustomThumbDir = DatabasePathProvider.GetLegacyCustomThumbnailsDirectory();
        string newThumbDir = DatabasePathProvider.GetThumbnailsDirectory();
        string newCustomThumbDir = DatabasePathProvider.GetCustomThumbnailsDirectory();

        for (int i = 0; i < videos.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var video = videos[i];
            var path = video.Path;

            try
            {
                if (!File.Exists(path))
                {
                    missing++;
                    missingIds.Add(video.Id);
                    // 清理所有关联缩略图（默认缩略图、自定义 JPG/GIF 及 GIF 伴生静态 JPG）
                    await _thumbnailService.InvalidateAsync(video.Path, cancellationToken).ConfigureAwait(false);
                    _logger.LogDebug("刷新发现文件已不存在：{Path}", path);
                    continue;
                }

                // 缩略图路径迁移：从旧版 LocalAppData 迁移到应用程序目录
                if (!string.IsNullOrEmpty(video.ThumbnailPath))
                {
                    TryMigrateThumbnailPath(
                        video,
                        legacyThumbDir,
                        newThumbDir,
                        legacyCustomThumbDir,
                        newCustomThumbDir);
                }

                var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
                var basic = await file.GetBasicPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);

                bool metadataChanged = basic.DateModified != video.ModifiedAt ||
                                       (long)basic.Size != video.SizeBytes ||
                                       file.Name != video.FileName ||
                                       file.FileType != video.Extension;

                // 更新基础文件信息
                video.FileName = file.Name;
                video.Extension = file.FileType;
                video.FolderPath = Path.GetDirectoryName(file.Path) ?? string.Empty;
                video.SizeBytes = (long)basic.Size;
                video.CreatedAt = file.DateCreated;
                video.ModifiedAt = basic.DateModified;
                video.LastIndexedAt = DateTimeOffset.UtcNow;
                video.IsAvailable = true;

                // 若文件有变更或缩略图缺失，重新提取元数据并重建缩略图
                if (metadataChanged || (string.IsNullOrEmpty(video.ThumbnailPath) || !File.Exists(video.ThumbnailPath)))
                {
                    try
                    {
                        var meta = await _metadataService.ExtractAsync(file.Path, cancellationToken).ConfigureAwait(false);
                        if (meta is not null)
                        {
                            video.DurationMs = meta.DurationMs;
                            video.Width = meta.Width;
                            video.Height = meta.Height;
                            video.VideoCodec = meta.VideoCodec;
                            video.AudioCodec = meta.AudioCodec;
                            video.BitRate = meta.BitRate;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "刷新阶段提取元数据失败：{Path}", path);
                    }

                    try
                    {
                        var thumb = await _thumbnailService.RebuildAsync(file.Path, cancellationToken)
                            .ConfigureAwait(false);
                        video.ThumbnailPath = thumb ?? video.ThumbnailPath;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "刷新阶段重建缩略图失败：{Path}", path);
                    }
                }

                await _indexingService.UpsertVideoAsync(video, cancellationToken).ConfigureAwait(false);
                updated++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "刷新单个视频失败：{Path}", path);
            }

            progress?.Report(new RefreshProgress
            {
                Total = total,
                Processed = i + 1,
                UpdatedCount = updated,
                MissingCount = missing,
                FailedCount = failed,
                CurrentPath = path,
                Percent = total > 0 ? (i + 1) * 100.0 / total : 100
            });
        }

        // 批量删除本地文件已不存在的记录（会级联删除关联标签关系）
        if (missingIds.Count > 0)
        {
            await _indexingService.DeleteByIdsAsync(missingIds, cancellationToken).ConfigureAwait(false);
        }

        var finishedAt = DateTimeOffset.UtcNow;
        _logger.LogInformation(
            "全量刷新完成：总计 {Total}，新发现 {New}，更新 {Updated}，失效 {Missing}，失败 {Failed}，耗时 {Elapsed}",
            total, discoveredNew, updated, missing, failed, finishedAt - startedAt);

        return new RefreshResult
        {
            Total = total,
            UpdatedCount = updated,
            MissingCount = missing,
            FailedCount = failed,
            StartedAt = startedAt,
            FinishedAt = finishedAt
        };
    }

    /// <summary>安全删除缩略图文件（普通缩略图或自定义 GIF 缩略图），支持重试与延迟删除。</summary>
    private async Task DeleteThumbnailFileAsync(string? thumbnailPath)
    {
        if (string.IsNullOrEmpty(thumbnailPath))
        {
            return;
        }

        const int MaxRetry = 3;
        const string PendingSuffix = ".pending_delete";

        for (int i = 0; i < MaxRetry; i++)
        {
            try
            {
                if (File.Exists(thumbnailPath))
                {
                    File.Delete(thumbnailPath);
                }

                if (!File.Exists(thumbnailPath))
                {
                    return;
                }
            }
            catch (IOException)
            {
                // 文件可能被 UI 占用，稍等后重试
                if (i < MaxRetry - 1)
                {
                    await Task.Delay(100).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "删除缩略图失败：{Path}", thumbnailPath);
                break;
            }
        }

        // 若直接删除失败，重命名为待清理文件，避免长期占用磁盘
        try
        {
            if (File.Exists(thumbnailPath))
            {
                string pendingPath = thumbnailPath + PendingSuffix + Guid.NewGuid().ToString("N");
                File.Move(thumbnailPath, pendingPath);
                _logger.LogDebug("缩略图已标记为延迟删除：{Path}", pendingPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "标记缩略图延迟删除失败：{Path}", thumbnailPath);
        }
    }

    /// <summary>
    /// 尝试将缩略图文件从旧版 LocalAppData 目录迁移到新版应用程序目录。
    /// 迁移成功后更新 video.ThumbnailPath。
    /// </summary>
    private static void TryMigrateThumbnailPath(
        Video video,
        string legacyThumbDir,
        string newThumbDir,
        string legacyCustomThumbDir,
        string newCustomThumbDir)
    {
        if (string.IsNullOrEmpty(video.ThumbnailPath))
        {
            return;
        }

        string thumbPath = video.ThumbnailPath;
        string newPath = thumbPath;

        if (thumbPath.StartsWith(legacyThumbDir, StringComparison.OrdinalIgnoreCase))
        {
            string relative = thumbPath.Substring(legacyThumbDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            newPath = Path.Combine(newThumbDir, relative);
        }
        else if (thumbPath.StartsWith(legacyCustomThumbDir, StringComparison.OrdinalIgnoreCase))
        {
            string relative = thumbPath.Substring(legacyCustomThumbDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            newPath = Path.Combine(newCustomThumbDir, relative);
        }
        else
        {
            return;
        }

        try
        {
            if (File.Exists(thumbPath) && !File.Exists(newPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
                File.Move(thumbPath, newPath);
                video.ThumbnailPath = newPath;
            }
            else if (File.Exists(newPath))
            {
                // 新路径已存在，直接使用新路径并清理旧文件
                video.ThumbnailPath = newPath;
                if (File.Exists(thumbPath))
                {
                    File.Delete(thumbPath);
                }
            }
            else if (!File.Exists(thumbPath))
            {
                // 旧文件已丢失，清空缩略图路径以便后续重建
                video.ThumbnailPath = string.Empty;
            }
        }
        catch (Exception ex)
        {
            // 迁移失败不影响主流程，记录日志即可
            Debug.WriteLine($"缩略图迁移失败：{thumbPath} -> {newPath}，{ex.Message}");
        }
    }

    /// <summary>尝试将单个文件路径入库（提取元数据、生成缩略图）。</summary>
    private async Task<bool> TryIndexSingleFileAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
            var basic = await file.GetBasicPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);

            var video = new Video
            {
                Path = file.Path,
                FileName = file.Name,
                Extension = file.FileType,
                FolderPath = Path.GetDirectoryName(file.Path) ?? string.Empty,
                SizeBytes = (long)basic.Size,
                CreatedAt = file.DateCreated,
                ModifiedAt = basic.DateModified,
                LastIndexedAt = DateTimeOffset.UtcNow,
                IsAvailable = true
            };

            // 尝试提取元数据（失败不影响入库）
            try
            {
                var meta = await _metadataService.ExtractAsync(file.Path, cancellationToken).ConfigureAwait(false);
                if (meta is not null)
                {
                    video.DurationMs = meta.DurationMs;
                    video.Width = meta.Width;
                    video.Height = meta.Height;
                    video.VideoCodec = meta.VideoCodec;
                    video.AudioCodec = meta.AudioCodec;
                    video.BitRate = meta.BitRate;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "扫描阶段提取元数据失败：{Path}", path);
            }

            // 生成缩略图（失败不影响入库）
            try
            {
                var thumb = await _thumbnailService.GetOrCreateThumbnailAsync(file.Path, cancellationToken)
                    .ConfigureAwait(false);
                video.ThumbnailPath = thumb;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "生成缩略图失败：{Path}", path);
            }

            await _indexingService.UpsertVideoAsync(video, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "入库失败：{Path}", path);
            return false;
        }
    }
}
