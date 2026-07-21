using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace VideoManager.Data;

/// <summary>
/// 数据库初始化与迁移协调器。
/// </summary>
public class DatabaseInitializer
{
    private readonly IDbContextFactory<LibraryDbContext> _factory;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(
        IDbContextFactory<LibraryDbContext> factory,
        ILogger<DatabaseInitializer> logger)
    {
        _factory = factory;
        _logger = logger;
    }

    /// <summary>确保数据库已创建并应用最新架构。</summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        await EnsureFtsIndexAsync(db, ct);
        _logger.LogInformation("数据库已就绪：{Path}", DatabasePathProvider.GetDatabaseFilePath());
    }

    /// <summary>校验数据库完整性。返回 false 表示需要重建。</summary>
    public async Task<bool> CheckIntegrityAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        try
        {
            // PRAGMA integrity_check 返回结果集（"ok" 或错误行），需用 SqlQueryRaw 读取
            var result = await db.Database
                .SqlQueryRaw<string>("PRAGMA integrity_check;")
                .FirstOrDefaultAsync(ct);
            bool ok = string.Equals(result?.Trim(), "ok", StringComparison.OrdinalIgnoreCase);
            if (!ok)
            {
                _logger.LogWarning("数据库完整性检查失败：{Result}", result);
            }
            return ok;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "完整性检查执行异常");
            return false;
        }
    }

    /// <summary>重建数据库（会清空所有数据，请谨慎调用）。</summary>
    public async Task RebuildAsync(CancellationToken ct = default)
    {
        _logger.LogWarning("开始重建数据库，所有数据将被清除");
        await using var db = await _factory.CreateDbContextAsync(ct);
        await db.Database.EnsureDeletedAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        await EnsureFtsIndexAsync(db, ct);
        _logger.LogInformation("数据库已重建");
    }

    private async Task EnsureFtsIndexAsync(LibraryDbContext db, CancellationToken ct)
    {
        // FTS5 虚拟表用于全文搜索；若 SQLite 未启用 FTS5 扩展会静默降级到 LIKE 查询
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE VIRTUAL TABLE IF NOT EXISTS Videos_fts USING fts5(FileName, FolderPath, content='Videos', content_rowid='Id');",
                ct);
        }
        catch (Exception ex)
        {
            // FTS5 不可用属于预期降级，不阻塞启动
            _logger.LogInformation(ex, "FTS5 全文索引不可用，将回退到 LIKE 查询");
        }
    }
}
