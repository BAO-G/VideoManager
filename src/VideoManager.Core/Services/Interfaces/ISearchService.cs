using VideoManager.Core.Models;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 搜索服务：基于关键词与多维度筛选查询视频库。
/// </summary>
public interface ISearchService
{
    Task<IReadOnlyList<Models.Entities.Video>> SearchAsync(VideoSearchQuery query, CancellationToken ct = default);
    Task<int> CountAsync(VideoSearchQuery query, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetFoldersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetExtensionsAsync(CancellationToken ct = default);
    /// <summary>按文件夹分组统计实际视频数量，用于文件夹树显示真实计数。</summary>
    Task<IReadOnlyDictionary<string, int>> GetFolderVideoCountsAsync(CancellationToken ct = default);
}
