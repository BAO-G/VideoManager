using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VideoManager.Core.Models;
using VideoManager.Core.Models.Entities;
using VideoManager.Core.Models.Enums;
using VideoManager.Data;
using VideoManager.Data.Repositories;
using Xunit;

namespace VideoManager.Core.Tests;

/// <summary>
/// VideoRepository 集成测试：使用内存 SQLite 验证查询、筛选、排序、更新等核心数据访问逻辑。
/// </summary>
public class VideoRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly IDbContextFactory<LibraryDbContext> _factory;
    private readonly VideoRepository _repository;

    public VideoRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _factory = new DbContextFactory(_connection);

        _repository = new VideoRepository(_factory);

        // 初始化架构
        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
    }

    [Fact]
    public async Task UpsertAsync_NewVideo_ShouldInsert()
    {
        // Arrange
        var video = CreateSampleVideo("C:\\Videos\\sample.mp4", "sample.mp4");

        // Act
        var result = await _repository.UpsertAsync(video);

        // Assert
        result.Id.Should().BeGreaterThan(0);
        var loaded = await _repository.GetByPathAsync("C:\\Videos\\sample.mp4");
        loaded.Should().NotBeNull();
        loaded!.FileName.Should().Be("sample.mp4");
    }

    [Fact]
    public async Task UpsertAsync_ExistingVideo_ShouldUpdate()
    {
        // Arrange
        var video = CreateSampleVideo("C:\\Videos\\existing.mp4", "existing.mp4", sizeBytes: 1024);
        await _repository.UpsertAsync(video);

        // Act
        video.SizeBytes = 2048;
        video.LastIndexedAt = DateTimeOffset.UtcNow;
        await _repository.UpsertAsync(video);

        // Assert
        var total = await _repository.GetTotalCountAsync();
        total.Should().Be(1);
        var loaded = await _repository.GetByPathAsync("C:\\Videos\\existing.mp4");
        loaded!.SizeBytes.Should().Be(2048);
    }

    [Fact]
    public async Task QueryAsync_WithKeyword_ShouldMatchFileNameOrFolder()
    {
        // Arrange
        await _repository.UpsertAsync(CreateSampleVideo("C:\\Movies\\action.mp4", "action.mp4"));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\Movies\\comedy.mp4", "comedy.mp4"));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\TV\\episode.mp4", "episode.mp4"));

        // Act
        var results = await _repository.QueryAsync(new VideoSearchQuery
        {
            Keyword = "Movies"
        });

        // Assert
        results.Should().HaveCount(2);
        results.All(v => v.FolderPath.Contains("Movies")).Should().BeTrue();
    }

    [Fact]
    public async Task QueryAsync_WithExtensionFilter_ShouldReturnMatchingOnly()
    {
        // Arrange
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\a.mp4", "a.mp4", extension: ".mp4"));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\b.mkv", "b.mkv", extension: ".mkv"));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\c.mp4", "c.mp4", extension: ".mp4"));

        // Act
        var results = await _repository.QueryAsync(new VideoSearchQuery
        {
            Extension = ".mp4"
        });

        // Assert
        results.Should().HaveCount(2);
    }

    [Fact]
    public async Task QueryAsync_WithSizeRange_ShouldFilterCorrectly()
    {
        // Arrange
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\small.mp4", "small.mp4", sizeBytes: 100));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\medium.mp4", "medium.mp4", sizeBytes: 5_000));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\large.mp4", "large.mp4", sizeBytes: 50_000));

        // Act
        var results = await _repository.QueryAsync(new VideoSearchQuery
        {
            MinSizeBytes = 1_000,
            MaxSizeBytes = 10_000
        });

        // Assert
        results.Should().HaveCount(1);
        results[0].FileName.Should().Be("medium.mp4");
    }

    [Fact]
    public async Task QueryAsync_WithSortBySizeDesc_ShouldReturnInOrder()
    {
        // Arrange
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\a.mp4", "a.mp4", sizeBytes: 100));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\b.mp4", "b.mp4", sizeBytes: 5_000));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\c.mp4", "c.mp4", sizeBytes: 1_000));

        // Act
        var results = await _repository.QueryAsync(new VideoSearchQuery
        {
            SortBy = new VideoSortCriteria(VideoSortField.SizeBytes, SortDirection.Descending)
        });

        // Assert
        results.Should().HaveCount(3);
        results[0].SizeBytes.Should().Be(5_000);
        results[1].SizeBytes.Should().Be(1_000);
        results[2].SizeBytes.Should().Be(100);
    }

    [Fact]
    public async Task MarkUnavailableAsync_ShouldSetFlag()
    {
        // Arrange
        var v = await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\x.mp4", "x.mp4"));

        // Act
        await _repository.MarkUnavailableAsync(new[] { v.Id });
        var loaded = await _repository.GetByPathAsync(v.Path);

        // Assert
        loaded!.IsAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteMissingAsync_ShouldRemoveOnlyUnavailable()
    {
        // Arrange
        var v1 = await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\a.mp4", "a.mp4"));
        var v2 = await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\b.mp4", "b.mp4"));
        await _repository.MarkUnavailableAsync(new[] { v1.Id });

        // Act
        int deleted = await _repository.DeleteMissingAsync();

        // Assert
        deleted.Should().Be(1);
        (await _repository.GetTotalCountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task GetDistinctExtensionsAsync_ShouldReturnUniqueSorted()
    {
        // Arrange
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\a.mp4", "a.mp4", extension: ".mp4"));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\b.mkv", "b.mkv", extension: ".mkv"));
        await _repository.UpsertAsync(CreateSampleVideo("C:\\V\\c.mp4", "c.mp4", extension: ".mp4"));

        // Act
        var exts = await _repository.GetDistinctExtensionsAsync();

        // Assert
        exts.Should().BeEquivalentTo(new[] { ".mkv", ".mp4" }, opts => opts.WithStrictOrdering());
    }

    private static Video CreateSampleVideo(
        string path,
        string fileName,
        string extension = ".mp4",
        long sizeBytes = 1_000)
    {
        return new Video
        {
            Path = path,
            FileName = fileName,
            Extension = extension,
            FolderPath = Path.GetDirectoryName(path) ?? string.Empty,
            SizeBytes = sizeBytes,
            CreatedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow,
            LastIndexedAt = DateTimeOffset.UtcNow,
            IsAvailable = true
        };
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    /// <summary>
    /// 自定义 DbContextFactory，注入共享的 SQLite 连接以确保内存库跨请求保留。
    /// 嵌套类需通过构造函数接收外部 connection（C# 嵌套类不持有外部实例引用）。
    /// </summary>
    private sealed class DbContextFactory : IDbContextFactory<LibraryDbContext>
    {
        private readonly SqliteConnection _connection;

        public DbContextFactory(SqliteConnection connection)
        {
            _connection = connection;
        }

        public LibraryDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<LibraryDbContext>()
                .UseSqlite(_connection)
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                .Options;
            return new LibraryDbContext(options);
        }
    }
}
