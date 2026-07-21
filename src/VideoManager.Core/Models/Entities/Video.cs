namespace VideoManager.Core.Models.Entities;

/// <summary>
/// 视频文件索引实体。
/// </summary>
public sealed class Video
{
    public long Id { get; set; }
    public string Path { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ModifiedAt { get; set; }

    /// <summary>时长（毫秒），未提取时为 null。</summary>
    public long? DurationMs { get; set; }

    /// <summary>视频宽度（像素）。</summary>
    public int? Width { get; set; }

    /// <summary>视频高度（像素）。</summary>
    public int? Height { get; set; }

    public string? VideoCodec { get; set; }
    public string? AudioCodec { get; set; }
    public long? BitRate { get; set; }

    /// <summary>缩略图本地缓存路径。</summary>
    public string? ThumbnailPath { get; set; }

    public DateTimeOffset LastIndexedAt { get; set; }

    /// <summary>文件是否仍可访问（用于检测失效索引）。</summary>
    public bool IsAvailable { get; set; } = true;

    public List<VideoTag> VideoTags { get; set; } = new();

    public string DisplaySize => FormatBytes(SizeBytes);

    public string DisplayDuration => DurationMs is { } ms && ms > 0
        ? $"{(ms / 60000):0}:{((ms % 60000) / 1000):00}"
        : "--:--";

    public string DisplayResolution => Width.HasValue && Height.HasValue
        ? $"{Width}x{Height}"
        : string.Empty;

    private static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }
        return $"{size:0.##} {units[unitIndex]}";
    }
}
