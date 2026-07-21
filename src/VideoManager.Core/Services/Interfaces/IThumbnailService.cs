namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 缩略图生成与重建服务。
/// </summary>
public interface IThumbnailService
{
    /// <summary>获取或生成缩略图本地路径。失败返回 null。</summary>
    Task<string?> GetOrCreateThumbnailAsync(string videoPath, CancellationToken ct = default);

    /// <summary>强制重建单个视频的缩略图（先删旧再生新）。</summary>
    Task<string?> RebuildAsync(string videoPath, CancellationToken ct = default);

    /// <summary>批量重建所有视频的缩略图。</summary>
    Task<RebuildThumbnailResult> RebuildAllAsync(
        IEnumerable<string> videoPaths,
        IProgress<RebuildThumbnailProgress>? progress = null,
        CancellationToken ct = default);

    /// <summary>清除指定视频的缩略图缓存。</summary>
    Task InvalidateAsync(string videoPath, CancellationToken ct = default);

    /// <summary>清除所有缩略图缓存。</summary>
    Task ClearAllAsync(CancellationToken ct = default);

    /// <summary>
    /// 在视频指定时间点（秒）截取单帧画面，按系统统一尺寸保存为 JPEG，
    /// 返回自定义缩略图文件路径。失败返回 null。
    /// </summary>
    /// <param name="videoPath">视频文件绝对路径。</param>
    /// <param name="positionSeconds">截取位置（秒，必须 &gt;= 0）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string?> CaptureFrameAsync(string videoPath, double positionSeconds, CancellationToken ct = default);

    /// <summary>
    /// 导入外部图片作为自定义缩略图（自动缩放/重编码为统一尺寸 JPEG）。
    /// 返回自定义缩略图文件路径。失败返回 null。
    /// </summary>
    Task<string?> ImportCustomThumbnailAsync(string videoPath, string sourceImagePath, CancellationToken ct = default);

    /// <summary>
    /// 导入外部 GIF 动图作为自定义缩略图，保留动画播放能力。
    /// 直接复制源 GIF 文件全部帧与元数据，不进行转码（Windows BitmapEncoder.GifEncoderId
    /// 不支持动画 GIF）。Image 控件通过 Stretch="UniformToFill" 自动适配显示尺寸。
    /// 返回自定义缩略图文件路径。失败返回 null。
    /// </summary>
    Task<string?> ImportGifThumbnailAsync(string videoPath, string sourceGifPath, CancellationToken ct = default);

    /// <summary>
    /// 重置自定义缩略图：删除已存在的自定义缩略图文件，并重新生成默认缩略图。
    /// 返回新生成的默认缩略图路径。失败返回 null。
    /// </summary>
    Task<string?> ResetCustomThumbnailAsync(string videoPath, CancellationToken ct = default);

    /// <summary>获取指定视频当前的自定义缩略图文件路径（若存在）。</summary>
    string? GetCustomThumbnailPath(string videoPath);
}

/// <summary>单个缩略图重建进度。</summary>
public class RebuildThumbnailProgress
{
    public int Total { get; init; }
    public int Completed { get; init; }
    public int Succeeded { get; init; }
    public int Failed { get; init; }
    public string? CurrentPath { get; init; }
}

/// <summary>批量重建缩略图结果。</summary>
public class RebuildThumbnailResult
{
    public int Total { get; init; }
    public int Succeeded { get; init; }
    public int Failed { get; init; }
    public IReadOnlyList<string> FailedPaths { get; init; } = Array.Empty<string>();
}
