namespace VideoManager.Core.Models;

/// <summary>
/// 视频扫描根目录配置。
/// </summary>
public sealed class ScanRoot
{
    public string Path { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public bool Recursive { get; set; } = true;
    public DateTimeOffset? LastScannedAt { get; set; }
}
