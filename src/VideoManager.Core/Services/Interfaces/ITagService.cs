using VideoManager.Core.Models.Entities;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 标签管理服务。
/// </summary>
public interface ITagService
{
    Task<IReadOnlyList<Tag>> GetAllAsync(CancellationToken ct = default);
    Task<Tag?> GetAsync(long id, CancellationToken ct = default);
    Task<Tag> CreateAsync(string name, string? color = null, CancellationToken ct = default);
    Task<Tag?> RenameAsync(long id, string newName, CancellationToken ct = default);
    Task<bool> DeleteAsync(long id, CancellationToken ct = default);
    Task AssignTagAsync(long videoId, long tagId, CancellationToken ct = default);
    Task UnassignTagAsync(long videoId, long tagId, CancellationToken ct = default);
    Task<IReadOnlyList<Tag>> GetTagsForVideoAsync(long videoId, CancellationToken ct = default);
    Task<IReadOnlyList<long>> GetVideoIdsForTagAsync(long tagId, CancellationToken ct = default);
}
