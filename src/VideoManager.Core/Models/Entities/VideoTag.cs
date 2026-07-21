namespace VideoManager.Core.Models.Entities;

/// <summary>
/// 视频-标签关联表。
/// </summary>
public sealed class VideoTag
{
    public long VideoId { get; set; }
    public long TagId { get; set; }

    public Video? Video { get; set; }
    public Tag? Tag { get; set; }
}
