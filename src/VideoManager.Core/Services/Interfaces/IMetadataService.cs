using VideoManager.Core.Models.Entities;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 视频元数据提取服务：时长、分辨率、编码等。
/// </summary>
public interface IMetadataService
{
    /// <summary>从视频文件提取元数据。返回 null 表示无法提取。</summary>
    Task<VideoMetadata?> ExtractAsync(string filePath, CancellationToken ct = default);
}

/// <summary>
/// 提取到的视频元数据。
/// </summary>
public sealed record VideoMetadata(
    long? DurationMs,
    int? Width,
    int? Height,
    string? VideoCodec,
    string? AudioCodec,
    long? BitRate);
