using VideoManager.Core.Models;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 文件系统监听服务：实时跟踪视频根目录的变更。
/// </summary>
public interface IWatcherService : IAsyncDisposable
{
    /// <summary>开始监听指定根目录。</summary>
    Task StartWatchingAsync(ScanRoot root, CancellationToken ct = default);

    /// <summary>停止所有监听。</summary>
    Task StopAllAsync(CancellationToken ct = default);

    /// <summary>当文件被创建/修改/删除/重命名时触发。</summary>
    event EventHandler<FileSystemChangeEventArgs>? Changed;
}

public sealed class FileSystemChangeEventArgs : EventArgs
{
    public required string Path { get; init; }
    public required FileChangeKind Kind { get; init; }
    public string? OldPath { get; init; }
}

public enum FileChangeKind
{
    Created,
    Changed,
    Deleted,
    Renamed
}
