using VideoManager.Core.Models.Enums;

namespace VideoManager.Core.Models;

/// <summary>
/// 视频文件排序字段。
/// </summary>
public enum VideoSortField
{
    FileName,
    SizeBytes,
    CreatedAt,
    ModifiedAt,
    DurationMs,
    FolderPath
}

/// <summary>
/// 视频排序条件。
/// </summary>
public sealed record VideoSortCriteria(VideoSortField Field, SortDirection Direction);
