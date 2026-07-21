namespace VideoManager.Core.Constants;

/// <summary>
/// 支持的视频文件扩展名（小写，含点）。
/// </summary>
public static class VideoFormats
{
    public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm",
        ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".3gp", ".rmvb", ".rm"
    };

    public static bool IsSupported(string? extension)
    {
        if (string.IsNullOrEmpty(extension)) return false;
        if (!extension.StartsWith(".", StringComparison.Ordinal)) extension = "." + extension;
        return SupportedExtensions.Contains(extension);
    }
}

/// <summary>
/// 应用常量。
/// </summary>
public static class AppConstants
{
    public const string AppName = "VideoManager";
    public const string AppFamilyName = "VideoManager";

    public const string DefaultDbFileName = "library.db";
    public const string ThumbnailsFolderName = "Thumbs";
    public const string CustomThumbnailsFolderName = "CustomThumbs";

    /// <summary>应用程序基目录下的数据文件夹名称。</summary>
    public const string AppDataFolderName = "Data";

    public const int ThumbnailSize = 256;

    /// <summary>自定义缩略图统一宽度（像素），16:9 标准比例。</summary>
    public const int CustomThumbnailWidth = 200;

    /// <summary>自定义缩略图统一高度（像素）。</summary>
    public const int CustomThumbnailHeight = 112;

    public const int ScanBatchSize = 200;
    public const int SearchDefaultLimit = 200;

    /// <summary>
    /// 自定义 GIF 缩略图限制：超过任一阈值则触发 GDI+ 重编码压缩，
    /// 避免大尺寸 GIF 加载到内存时帧数×帧尺寸导致内存爆炸，
    /// 进而触发 Microsoft.ui.xaml.dll STATUS_STOWED_EXCEPTION (0xc000027b) 闪退。
    /// </summary>
    public const int GifMaxWidth = 480;
    public const int GifMaxHeight = 360;
    public const int GifMaxFrames = 100;
    public const long GifMaxFileSize = 1 * 1024 * 1024; // 1MB

    /// <summary>GIF 重编码目标宽度（与列表 DecodePixelWidth=240 保持 2 倍冗余）。</summary>
    public const int GifEncodeTargetWidth = 240;

    /// <summary>
    /// 源 GIF 文件大小硬上限：超过此值的 GIF 直接拒绝导入，
    /// 防止 GDI+ 在解码阶段就触发 OOM 或长时间阻塞。
    /// </summary>
    public const long GifSourceMaxSize = 30 * 1024 * 1024; // 30MB

    /// <summary>
    /// 单个 GIF 缩略图加载到 UI 时的硬上限：超过此值则在 Converter 中拒绝加载，
    /// 显示占位图，避免在 GridView 中加载超大 GIF 导致内存爆炸闪退。
    /// </summary>
    public const long GifDisplayMaxSize = 3 * 1024 * 1024; // 3MB

}
