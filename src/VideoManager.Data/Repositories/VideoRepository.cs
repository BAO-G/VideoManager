using Microsoft.EntityFrameworkCore;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Models.Enums;

namespace VideoManager.Data.Repositories;

public interface IVideoRepository
{
    Task<Video?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Video?> GetByPathAsync(string path, CancellationToken ct = default);
    Task<Video> UpsertAsync(Video video, CancellationToken ct = default);
    Task<IReadOnlyList<Video>> QueryAsync(VideoSearchQuery query, CancellationToken ct = default);
    Task<int> CountAsync(VideoSearchQuery query, CancellationToken ct = default);
    Task<int> GetTotalCountAsync(CancellationToken ct = default);
    Task MarkUnavailableAsync(IEnumerable<long> ids, CancellationToken ct = default);
    Task<int> DeleteMissingAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Video>> GetAllAvailableAsync(CancellationToken ct = default);
    Task<int> DeleteByIdsAsync(IReadOnlyList<long> ids, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDistinctFoldersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDistinctExtensionsAsync(CancellationToken ct = default);
    /// <summary>按文件夹路径分组统计可用视频数量（IsAvailable=true），用于文件夹树显示真实视频数。</summary>
    Task<IReadOnlyDictionary<string, int>> GetFolderVideoCountsAsync(CancellationToken ct = default);

    /// <summary>仅更新指定视频的缩略图路径字段（用于自定义缩略图场景）。</summary>
    Task UpdateThumbnailPathAsync(long videoId, string? thumbnailPath, CancellationToken ct = default);

    /// <summary>获取所有视频路径（包含已标记不可用的），用于刷新时去重。</summary>
    Task<IReadOnlyList<string>> GetAllPathsAsync(CancellationToken ct = default);
}

public class VideoRepository : IVideoRepository
{
    private readonly IDbContextFactory<LibraryDbContext> _factory;

    public VideoRepository(IDbContextFactory<LibraryDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<Video?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos.Include(v => v.VideoTags!).ThenInclude(vt => vt.Tag)
            .FirstOrDefaultAsync(v => v.Id == id, ct);
    }

    public async Task<Video?> GetByPathAsync(string path, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos.Include(v => v.VideoTags!).ThenInclude(vt => vt.Tag)
            .FirstOrDefaultAsync(v => v.Path == path, ct);
    }

    public async Task<Video> UpsertAsync(Video video, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var existing = await db.Videos.FirstOrDefaultAsync(v => v.Path == video.Path, ct);
        if (existing is null)
        {
            db.Videos.Add(video);
            await db.SaveChangesAsync(ct);
            return video;
        }

        existing.FileName = video.FileName;
        existing.Extension = video.Extension;
        existing.FolderPath = video.FolderPath;
        existing.SizeBytes = video.SizeBytes;
        existing.CreatedAt = video.CreatedAt;
        existing.ModifiedAt = video.ModifiedAt;
        existing.DurationMs = video.DurationMs ?? existing.DurationMs;
        existing.Width = video.Width ?? existing.Width;
        existing.Height = video.Height ?? existing.Height;
        existing.VideoCodec = video.VideoCodec ?? existing.VideoCodec;
        existing.AudioCodec = video.AudioCodec ?? existing.AudioCodec;
        existing.BitRate = video.BitRate ?? existing.BitRate;
        existing.ThumbnailPath = video.ThumbnailPath ?? existing.ThumbnailPath;
        existing.LastIndexedAt = video.LastIndexedAt;
        existing.IsAvailable = true;

        db.Videos.Update(existing);
        await db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task<IReadOnlyList<Video>> QueryAsync(VideoSearchQuery query, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var q = BuildQuery(db, query);
        q = ApplySort(q, query.SortBy);
        q = q.Skip(query.Offset).Take(query.Limit);
        return await q.ToListAsync(ct);
    }

    public async Task<int> CountAsync(VideoSearchQuery query, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await BuildQuery(db, query).CountAsync(ct);
    }

    public async Task<int> GetTotalCountAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos.CountAsync(v => v.IsAvailable, ct);
    }

    public async Task MarkUnavailableAsync(IEnumerable<long> ids, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var idList = ids.ToList();
        if (idList.Count == 0) return;
        await db.Videos
            .Where(v => idList.Contains(v.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.IsAvailable, false), ct);
    }

    public async Task<int> DeleteMissingAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var missing = await db.Videos.Where(v => !v.IsAvailable).ToListAsync(ct);
        db.Videos.RemoveRange(missing);
        return await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<Video>> GetAllAvailableAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos
            .AsNoTracking()
            .Include(v => v.VideoTags!)
            .ThenInclude(vt => vt.Tag)
            .Where(v => v.IsAvailable)
            .ToListAsync(ct);
    }

    public async Task<int> DeleteByIdsAsync(IReadOnlyList<long> ids, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var videos = await db.Videos
            .Where(v => ids.Contains(v.Id))
            .ToListAsync(ct);

        db.Videos.RemoveRange(videos);
        return await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<string>> GetDistinctFoldersAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos
            .Where(v => v.IsAvailable)
            .Select(v => v.FolderPath)
            .Distinct()
            .OrderBy(f => f)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> GetFolderVideoCountsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // 按 FolderPath 分组计数，返回路径到视频数的映射（不区分大小写键）
        var groups = await db.Videos
            .Where(v => v.IsAvailable)
            .GroupBy(v => v.FolderPath)
            .Select(g => new { Folder = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            if (!string.IsNullOrEmpty(g.Folder))
            {
                dict[g.Folder] = g.Count;
            }
        }
        return dict;
    }

    public async Task<IReadOnlyList<string>> GetDistinctExtensionsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos
            .Where(v => v.IsAvailable)
            .Select(v => v.Extension)
            .Distinct()
            .OrderBy(e => e)
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task UpdateThumbnailPathAsync(long videoId, string? thumbnailPath, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var existing = await db.Videos.FirstOrDefaultAsync(v => v.Id == videoId, ct);
        if (existing is null)
        {
            return;
        }

        db.Attach(existing);
        existing.ThumbnailPath = thumbnailPath;
        await db.SaveChangesAsync(ct);
    }

    private static IQueryable<Video> BuildQuery(LibraryDbContext db, VideoSearchQuery query)
    {
        var q = db.Videos.Include(v => v.VideoTags!).ThenInclude(vt => vt.Tag)
            .Where(v => v.IsAvailable)  // 排除已从库中移除的项
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            q = q.Where(v => v.FileName.Contains(kw) || v.FolderPath.Contains(kw));
        }
        if (!string.IsNullOrWhiteSpace(query.FolderPath))
        {
            if (query.FolderPathRecursive)
            {
                var prefix = query.FolderPath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)
                    + System.IO.Path.DirectorySeparatorChar;
                q = q.Where(v => v.FolderPath == query.FolderPath || v.FolderPath.StartsWith(prefix));
            }
            else
            {
                q = q.Where(v => v.FolderPath == query.FolderPath);
            }
        }
        if (!string.IsNullOrWhiteSpace(query.Extension))
            q = q.Where(v => v.Extension == query.Extension);
        if (query.MinSizeBytes.HasValue)
            q = q.Where(v => v.SizeBytes >= query.MinSizeBytes.Value);
        if (query.MaxSizeBytes.HasValue)
            q = q.Where(v => v.SizeBytes <= query.MaxSizeBytes.Value);
        if (query.CreatedFrom.HasValue)
            q = q.Where(v => v.CreatedAt >= query.CreatedFrom.Value);
        if (query.CreatedTo.HasValue)
            q = q.Where(v => v.CreatedAt <= query.CreatedTo.Value);
        if (query.MinDurationMs.HasValue)
            q = q.Where(v => v.DurationMs >= query.MinDurationMs.Value);
        if (query.MaxDurationMs.HasValue)
            q = q.Where(v => v.DurationMs <= query.MaxDurationMs.Value);
        if (query.TagIds is { Count: > 0 })
        {
            var tagIds = query.TagIds.ToList();
            q = q.Where(v => v.VideoTags!.Any(vt => tagIds.Contains(vt.TagId)));
        }
        return q;
    }

    private static IQueryable<Video> ApplySort(IQueryable<Video> q, VideoSortCriteria? sort)
    {
        if (sort is null) return q.OrderBy(v => v.FileName);

        bool asc = sort.Direction == SortDirection.Ascending;
        return sort.Field switch
        {
            VideoSortField.FileName => asc ? q.OrderBy(v => v.FileName) : q.OrderByDescending(v => v.FileName),
            VideoSortField.SizeBytes => asc ? q.OrderBy(v => v.SizeBytes) : q.OrderByDescending(v => v.SizeBytes),
            VideoSortField.CreatedAt => asc ? q.OrderBy(v => v.CreatedAt) : q.OrderByDescending(v => v.CreatedAt),
            VideoSortField.ModifiedAt => asc ? q.OrderBy(v => v.ModifiedAt) : q.OrderByDescending(v => v.ModifiedAt),
            VideoSortField.DurationMs => asc ? q.OrderBy(v => v.DurationMs) : q.OrderByDescending(v => v.DurationMs),
            VideoSortField.FolderPath => asc ? q.OrderBy(v => v.FolderPath) : q.OrderByDescending(v => v.FolderPath),
            _ => q.OrderBy(v => v.FileName)
        };
    }

    public async Task<IReadOnlyList<string>> GetAllPathsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Videos
            .AsNoTracking()
            .Select(v => v.Path)
            .ToListAsync(ct);
    }
}
