using Microsoft.EntityFrameworkCore;
using VideoManager.Core.Models;

namespace VideoManager.Data.Repositories;

public interface IScanRootRepository
{
    Task<IReadOnlyList<ScanRoot>> GetAllAsync(CancellationToken ct = default);
    Task<ScanRoot?> AddAsync(string path, string? alias = null, bool recursive = true, CancellationToken ct = default);
    Task<bool> RemoveAsync(string path, CancellationToken ct = default);
    Task UpdateLastScannedAsync(string path, DateTimeOffset scannedAt, CancellationToken ct = default);
}

/// <summary>
/// 扫描根目录配置仓储。
/// </summary>
public class ScanRootRepository : IScanRootRepository
{
    private readonly IDbContextFactory<LibraryDbContext> _factory;

    public ScanRootRepository(IDbContextFactory<LibraryDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<IReadOnlyList<ScanRoot>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var rows = await db.ScanRoots.OrderBy(r => r.Alias).ToListAsync(ct);
        return rows.Select(r => r.ToModel()).ToList();
    }

    public async Task<ScanRoot?> AddAsync(string path, string? alias = null, bool recursive = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        await using var db = await _factory.CreateDbContextAsync(ct);
        if (await db.ScanRoots.AnyAsync(r => r.Path == path, ct))
            return null;

        // 兼容正反斜杠；根目录（如 C:\）特殊处理
        string trimmed = path.TrimEnd('\\', '/');
        string name = System.IO.Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name)) name = path;

        var entity = new ScanRootEntity
        {
            Path = path,
            Alias = alias ?? name,
            Recursive = recursive
        };
        db.ScanRoots.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity.ToModel();
    }

    public async Task<bool> RemoveAsync(string path, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var entity = await db.ScanRoots.FirstOrDefaultAsync(r => r.Path == path, ct);
        if (entity is null) return false;
        db.ScanRoots.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task UpdateLastScannedAsync(string path, DateTimeOffset scannedAt, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await db.ScanRoots
            .Where(r => r.Path == path)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.LastScannedAt, scannedAt), ct);
    }
}
