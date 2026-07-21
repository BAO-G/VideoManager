namespace VideoManager.Core.Models;

/// <summary>
/// 文件操作类型。
/// </summary>
public enum FileOperationKind
{
    Copy,
    Move,
    Delete,
    Rename
}

/// <summary>
/// 文件操作结果。
/// </summary>
public sealed class FileOperationResult
{
    public FileOperationKind Kind { get; init; }
    public bool Success { get; init; }
    public string SourcePath { get; init; } = string.Empty;
    public string? DestinationPath { get; init; }
    public string? ErrorMessage { get; init; }
    public Exception? Exception { get; init; }
}
