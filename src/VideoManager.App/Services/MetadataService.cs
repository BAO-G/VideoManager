using Microsoft.Extensions.Logging;
using Windows.Storage;
using VideoManager.Core.Services.Interfaces;

namespace VideoManager.App.Services;

/// <summary>
/// 视频元数据提取服务：使用 Windows 原生 VideoProperties 提取时长/分辨率/比特率。
/// </summary>
public sealed class MetadataService : IMetadataService
{
    private readonly ILogger<MetadataService> _logger;

    public MetadataService(ILogger<MetadataService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<VideoMetadata?> ExtractAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(filePath).AsTask(ct).ConfigureAwait(false);
            return await TryExtractNativeAsync(file, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "提取元数据失败：{Path}", filePath);
            return null;
        }
    }

    /// <summary>
    /// 使用 Windows 原生 VideoProperties 提取（适用于 MP4/MOV/WMV/MKV 等常见格式）。
    /// 对于 FFmpegInteropX 可解码但原生不支持的格式，返回基本信息（无 codec 数据）。
    /// </summary>
    private async Task<VideoMetadata?> TryExtractNativeAsync(StorageFile file, CancellationToken ct)
    {
        try
        {
            var props = await file.Properties.GetVideoPropertiesAsync().AsTask(ct).ConfigureAwait(false);
            return new VideoMetadata(
                DurationMs: props.Duration.TotalMilliseconds > 0
                    ? (long?)props.Duration.TotalMilliseconds
                    : null,
                Width: props.Width > 0 ? (int?)props.Width : null,
                Height: props.Height > 0 ? (int?)props.Height : null,
                VideoCodec: null,
                AudioCodec: null,
                BitRate: props.Bitrate > 0 ? (long?)props.Bitrate : null);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "原生 VideoProperties 提取失败：{Path}", file.Path);
            return null;
        }
    }
}
