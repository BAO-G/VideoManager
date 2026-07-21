using Microsoft.Extensions.Logging;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data.Repositories;

namespace VideoManager.App.Services;

/// <summary>
/// 标签服务实现：将调用委托给 <see cref="ITagRepository"/>。
/// </summary>
public sealed class TagService : ITagService
{
    private readonly ITagRepository _repository;
    private readonly ILogger<TagService> _logger;

    public TagService(ITagRepository repository, ILogger<TagService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Tag>> GetAllAsync(CancellationToken ct = default)
    {
        return await _repository.GetAllAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Tag?> GetAsync(long id, CancellationToken ct = default)
    {
        return await _repository.GetAsync(id, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Tag> CreateAsync(string name, string? color = null, CancellationToken ct = default)
    {
        var tag = await _repository.CreateAsync(name, color, ct).ConfigureAwait(false);
        _logger.LogInformation("创建标签 [{Id}] {Name}", tag.Id, tag.Name);
        return tag;
    }

    /// <inheritdoc />
    public async Task<Tag?> RenameAsync(long id, string newName, CancellationToken ct = default)
    {
        return await _repository.RenameAsync(id, newName, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var ok = await _repository.DeleteAsync(id, ct).ConfigureAwait(false);
        if (ok)
        {
            _logger.LogInformation("删除标签 [{Id}]", id);
        }
        return ok;
    }

    /// <inheritdoc />
    public async Task AssignTagAsync(long videoId, long tagId, CancellationToken ct = default)
    {
        await _repository.AssignTagAsync(videoId, tagId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UnassignTagAsync(long videoId, long tagId, CancellationToken ct = default)
    {
        await _repository.UnassignTagAsync(videoId, tagId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Tag>> GetTagsForVideoAsync(long videoId, CancellationToken ct = default)
    {
        return await _repository.GetTagsForVideoAsync(videoId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<long>> GetVideoIdsForTagAsync(long tagId, CancellationToken ct = default)
    {
        return await _repository.GetVideoIdsForTagAsync(tagId, ct).ConfigureAwait(false);
    }
}
