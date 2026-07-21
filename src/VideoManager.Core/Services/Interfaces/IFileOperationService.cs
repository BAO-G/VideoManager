using VideoManager.Core.Models;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 文件操作服务：复制 / 移动 / 删除（送回收站）/ 重命名。
/// </summary>
public interface IFileOperationService
{
    Task<FileOperationResult> CopyAsync(string sourcePath, string destinationFolder, CancellationToken ct = default);
    Task<FileOperationResult> MoveAsync(string sourcePath, string destinationFolder, CancellationToken ct = default);
    Task<FileOperationResult> DeleteAsync(string path, bool permanent = false, CancellationToken ct = default);
    Task<FileOperationResult> RenameAsync(string path, string newName, CancellationToken ct = default);

    /// <summary>批量执行复制/移动操作并报告进度。</summary>
    IAsyncEnumerable<FileOperationResult> BatchCopyOrMoveAsync(
        IReadOnlyList<string> sourcePaths,
        string destinationFolder,
        bool isMove,
        IProgress<double>? progress = null,
        CancellationToken ct = default);

    /// <summary>在系统资源管理器中显示指定文件。</summary>
    Task RevealInExplorerAsync(string path, CancellationToken ct = default);
}
