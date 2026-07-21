namespace VideoManager.Core.Models.Enums;

/// <summary>
/// 视频文件分类维度。
/// </summary>
public enum VideoGroupKind
{
    None,
    Folder,
    Format,
    CreatedDate,
    Size,
    Tag
}

/// <summary>
/// 视图模式。
/// </summary>
public enum ViewMode
{
    Grid,
    List,
    Details
}

/// <summary>
/// 排序方向。
/// </summary>
public enum SortDirection
{
    Ascending,
    Descending
}

/// <summary>
/// 应用主题模式。
/// </summary>
public enum AppThemeMode
{
    System,
    Light,
    Dark
}
