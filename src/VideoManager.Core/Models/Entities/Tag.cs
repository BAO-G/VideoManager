namespace VideoManager.Core.Models.Entities;

/// <summary>
/// 标签实体。
/// </summary>
public sealed class Tag
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<VideoTag> VideoTags { get; set; } = new();
}
