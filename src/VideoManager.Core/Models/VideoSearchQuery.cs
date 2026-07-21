namespace VideoManager.Core.Models;

/// <summary>
/// 视频搜索查询条件。
/// </summary>
public sealed class VideoSearchQuery
{
    public string? Keyword { get; set; }
    public string? FolderPath { get; set; }
    public bool FolderPathRecursive { get; set; }
    public string? Extension { get; set; }
    public long? MinSizeBytes { get; set; }
    public long? MaxSizeBytes { get; set; }
    public DateTimeOffset? CreatedFrom { get; set; }
    public DateTimeOffset? CreatedTo { get; set; }
    public long? MinDurationMs { get; set; }
    public long? MaxDurationMs { get; set; }
    public IReadOnlyCollection<long>? TagIds { get; set; }
    public VideoSortCriteria? SortBy { get; set; }
    public int Offset { get; set; }
    public int Limit { get; set; } = 200;
}
