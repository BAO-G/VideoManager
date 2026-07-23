using Microsoft.Extensions.Logging;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data.Repositories;

namespace VideoManager.App.Services;

/// <summary>
/// 索引服务实现：将调用委托给 <see cref="IVideoRepository"/>。
/// </summary>
public sealed class IndexingService : IIndexingService
{
    private readonly IVideoRepository _repository;
    private readonly ILogger<IndexingService> _logger;

    public IndexingService(IVideoRepository repository, ILogger<IndexingService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Video?> UpsertVideoAsync(Video video, CancellationToken ct = default)
    {
        try
        {
            return await _repository.UpsertAsync(video, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Upsert 视频失败：{Path}", video.Path);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<Video?> GetByPathAsync(string path, CancellationToken ct = default)
    {
        return await _repository.GetByPathAsync(path, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Video>> QueryAsync(VideoSearchQuery query, CancellationToken ct = default)
    {
        return await _repository.QueryAsync(query, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> CountAsync(VideoSearchQuery query, CancellationToken ct = default)
    {
        return await _repository.CountAsync(query, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> GetTotalCountAsync(CancellationToken ct = default)
    {
        return await _repository.GetTotalCountAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task MarkUnavailableAsync(IEnumerable<long> videoIds, CancellationToken ct = default)
    {
        await _repository.MarkUnavailableAsync(videoIds, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task PruneMissingAsync(CancellationToken ct = default)
    {
        var deleted = await _repository.DeleteMissingAsync(ct).ConfigureAwait(false);
        _logger.LogInformation("已清理失效索引 {Count} 条", deleted);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Video>> GetAllAvailableAsync(CancellationToken ct = default)
    {
        return await _repository.GetAllAvailableAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetAllPathsAsync(CancellationToken ct = default)
    {
        return await _repository.GetAllPathsAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> DeleteByIdsAsync(IEnumerable<long> videoIds, CancellationToken ct = default)
    {
        var ids = videoIds.ToList();
        if (ids.Count == 0)
        {
            return 0;
        }

        var deleted = await _repository.DeleteByIdsAsync(ids, ct).ConfigureAwait(false);
        _logger.LogInformation("已删除视频记录 {Deleted} 条", deleted);
        return deleted;
    }

    /// <inheritdoc />
    public async Task UpdateThumbnailPathAsync(long videoId, string? thumbnailPath, CancellationToken ct = default)
    {
        try
        {
            await _repository.UpdateThumbnailPathAsync(videoId, thumbnailPath, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "更新缩略图路径失败：VideoId={VideoId}", videoId);
            throw;
        }
    }
}
