using Microsoft.EntityFrameworkCore;
using VideoManager.Core.Models.Entities;

namespace VideoManager.Data.Repositories;

public interface ITagRepository
{
    Task<IReadOnlyList<Tag>> GetAllAsync(CancellationToken ct = default);
    Task<Tag?> GetAsync(long id, CancellationToken ct = default);
    Task<Tag> CreateAsync(string name, string? color, CancellationToken ct = default);
    Task<Tag?> RenameAsync(long id, string newName, CancellationToken ct = default);
    Task<bool> DeleteAsync(long id, CancellationToken ct = default);
    Task AssignTagAsync(long videoId, long tagId, CancellationToken ct = default);
    Task UnassignTagAsync(long videoId, long tagId, CancellationToken ct = default);
    Task<IReadOnlyList<Tag>> GetTagsForVideoAsync(long videoId, CancellationToken ct = default);
    Task<IReadOnlyList<long>> GetVideoIdsForTagAsync(long tagId, CancellationToken ct = default);
}

public class TagRepository : ITagRepository
{
    private readonly IDbContextFactory<LibraryDbContext> _factory;

    public TagRepository(IDbContextFactory<LibraryDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<IReadOnlyList<Tag>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Tags.OrderBy(t => t.Name).ToListAsync(ct);
    }

    public async Task<Tag?> GetAsync(long id, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Tags.FirstOrDefaultAsync(t => t.Id == id, ct);
    }

    public async Task<Tag> CreateAsync(string name, string? color, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var tag = new Tag
        {
            Name = name,
            Color = color,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Tags.Add(tag);
        await db.SaveChangesAsync(ct);
        return tag;
    }

    public async Task<Tag?> RenameAsync(long id, string newName, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var tag = await db.Tags.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tag is null) return null;
        tag.Name = newName;
        db.Tags.Update(tag);
        await db.SaveChangesAsync(ct);
        return tag;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var tag = await db.Tags.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tag is null) return false;
        db.Tags.Remove(tag);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task AssignTagAsync(long videoId, long tagId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        if (!await db.VideoTags.AnyAsync(vt => vt.VideoId == videoId && vt.TagId == tagId, ct))
        {
            db.VideoTags.Add(new VideoTag { VideoId = videoId, TagId = tagId });
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task UnassignTagAsync(long videoId, long tagId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var link = await db.VideoTags.FirstOrDefaultAsync(vt => vt.VideoId == videoId && vt.TagId == tagId, ct);
        if (link is not null)
        {
            db.VideoTags.Remove(link);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<Tag>> GetTagsForVideoAsync(long videoId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.VideoTags
            .Where(vt => vt.VideoId == videoId)
            .Select(vt => vt.Tag!)
            .OrderBy(t => t.Name)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetVideoIdsForTagAsync(long tagId, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.VideoTags
            .Where(vt => vt.TagId == tagId)
            .Select(vt => vt.VideoId)
            .ToListAsync(ct);
    }
}
