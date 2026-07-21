using Microsoft.EntityFrameworkCore;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;

namespace VideoManager.Data;

/// <summary>
/// 视频库 SQLite 上下文。
/// </summary>
public class LibraryDbContext : DbContext
{
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<VideoTag> VideoTags => Set<VideoTag>();
    public DbSet<ScanRootEntity> ScanRoots => Set<ScanRootEntity>();

    /// <summary>DI 注入（IDbContextFactory 使用）。</summary>
    public LibraryDbContext(DbContextOptions<LibraryDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // ScanRoots 配置表（内部类型，同命名空间）
        modelBuilder.Entity<ScanRootEntity>(b =>
        {
            b.ToTable("ScanRoots");
            b.HasKey(e => e.Id);
            b.Property(e => e.Path).IsRequired().HasMaxLength(2048);
            b.HasIndex(e => e.Path).IsUnique();
            b.Property(e => e.Alias).IsRequired().HasMaxLength(128);
            b.Property(e => e.Recursive).IsRequired().HasDefaultValue(true);
            b.Property(e => e.LastScannedAt);
        });

        modelBuilder.Entity<Video>(b =>
        {
            b.ToTable("Videos");
            b.HasKey(v => v.Id);
            b.Property(v => v.Path).IsRequired().HasMaxLength(2048);
            b.HasIndex(v => v.Path).IsUnique();
            b.Property(v => v.FileName).IsRequired().HasMaxLength(512);
            b.Property(v => v.Extension).IsRequired().HasMaxLength(16);
            b.Property(v => v.FolderPath).IsRequired().HasMaxLength(2048);
            b.Property(v => v.SizeBytes).IsRequired();
            b.Property(v => v.CreatedAt).IsRequired();
            b.Property(v => v.ModifiedAt).IsRequired();
            b.Property(v => v.LastIndexedAt).IsRequired();
            b.Property(v => v.IsAvailable).IsRequired().HasDefaultValue(true);

            b.HasIndex(v => v.FolderPath);
            b.HasIndex(v => v.Extension);
            b.HasIndex(v => v.CreatedAt);
            b.HasIndex(v => v.ModifiedAt);
            b.HasIndex(v => v.SizeBytes);

            b.HasMany(v => v.VideoTags)
                .WithOne(vt => vt.Video!)
                .HasForeignKey(vt => vt.VideoId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Tag>(b =>
        {
            b.ToTable("Tags");
            b.HasKey(t => t.Id);
            b.Property(t => t.Name).IsRequired().HasMaxLength(64);
            b.HasIndex(t => t.Name).IsUnique();
            b.Property(t => t.Color).HasMaxLength(16);
            b.Property(t => t.CreatedAt).IsRequired();

            b.HasMany(t => t.VideoTags)
                .WithOne(vt => vt.Tag!)
                .HasForeignKey(vt => vt.TagId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VideoTag>(b =>
        {
            b.ToTable("VideoTags");
            b.HasKey(vt => new { vt.VideoId, vt.TagId });
        });
    }
}

/// <summary>
/// 扫描根目录配置实体（位于 Data 层，仅 Data 与 App 层使用）。
/// </summary>
public sealed class ScanRootEntity
{
    public int Id { get; set; }
    public string Path { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public bool Recursive { get; set; } = true;
    public DateTimeOffset? LastScannedAt { get; set; }

    public ScanRoot ToModel() => new()
    {
        Path = Path,
        Alias = Alias,
        Recursive = Recursive,
        LastScannedAt = LastScannedAt
    };
}
