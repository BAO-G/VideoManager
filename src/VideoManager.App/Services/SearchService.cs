using Microsoft.Extensions.Logging;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data.Repositories;

namespace VideoManager.App.Services;

/// <summary>
/// 搜索服务实现：转发至 <see cref="IVideoRepository"/>，并暴露去重后的文件夹与扩展名。
/// </summary>
public sealed class SearchService : ISearchService
{
    private readonly IVideoRepository _repository;
    private readonly ILogger<SearchService> _logger;

    public SearchService(IVideoRepository repository, ILogger<SearchService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Video>> SearchAsync(VideoSearchQuery query, CancellationToken ct = default)
    {
        return await _repository.QueryAsync(query, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> CountAsync(VideoSearchQuery query, CancellationToken ct = default)
    {
        return await _repository.CountAsync(query, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetFoldersAsync(CancellationToken ct = default)
    {
        return await _repository.GetDistinctFoldersAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetExtensionsAsync(CancellationToken ct = default)
    {
        return await _repository.GetDistinctExtensionsAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> GetFolderVideoCountsAsync(CancellationToken ct = default)
    {
        return await _repository.GetFolderVideoCountsAsync(ct).ConfigureAwait(false);
    }
}
