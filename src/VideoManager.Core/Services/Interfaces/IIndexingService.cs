using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 索引服务：维护视频元数据与可访问性。
/// </summary>
public interface IIndexingService
{
    Task<Video?> UpsertVideoAsync(Video video, CancellationToken ct = default);
    Task<Video?> GetByPathAsync(string path, CancellationToken ct = default);
    Task<IReadOnlyList<Video>> QueryAsync(VideoSearchQuery query, CancellationToken ct = default);
    Task<int> CountAsync(VideoSearchQuery query, CancellationToken ct = default);
    Task MarkUnavailableAsync(IEnumerable<long> videoIds, CancellationToken ct = default);
    Task<int> GetTotalCountAsync(CancellationToken ct = default);
    Task PruneMissingAsync(CancellationToken ct = default);

    /// <summary>获取库中所有可用的视频记录（用于全量刷新）。</summary>
    Task<IReadOnlyList<Video>> GetAllAvailableAsync(CancellationToken ct = default);

    /// <summary>获取所有视频路径（包含已标记不可用的），用于刷新时去重。</summary>
    Task<IReadOnlyList<string>> GetAllPathsAsync(CancellationToken ct = default);

    /// <summary>按 ID 删除视频记录（会级联删除关联标签关系）。</summary>
    Task<int> DeleteByIdsAsync(IEnumerable<long> videoIds, CancellationToken ct = default);

    /// <summary>仅更新指定视频的缩略图路径字段，用于自定义缩略图场景。</summary>
    Task UpdateThumbnailPathAsync(long videoId, string? thumbnailPath, CancellationToken ct = default);
}
