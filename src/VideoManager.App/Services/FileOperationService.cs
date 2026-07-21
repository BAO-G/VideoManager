using Microsoft.Extensions.Logging;
using Windows.Storage;
using VideoManager.Core.Models;
using VideoManager.Core.Services.Interfaces;

namespace VideoManager.App.Services;

/// <summary>
/// 文件操作服务：基于 WinRT StorageFile API 实现复制/移动/删除/重命名，并支持批量进度报告。
/// </summary>
public sealed class FileOperationService : IFileOperationService
{
    private readonly ILogger<FileOperationService> _logger;

    public FileOperationService(ILogger<FileOperationService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<FileOperationResult> CopyAsync(string sourcePath, string destinationFolder, CancellationToken ct = default)
    {
        try
        {
            var source = await StorageFile.GetFileFromPathAsync(sourcePath).AsTask(ct).ConfigureAwait(false);
            var destFolder = await StorageFolder.GetFolderFromPathAsync(destinationFolder).AsTask(ct).ConfigureAwait(false);
            var copied = await source.CopyAsync(destFolder, source.Name, NameCollisionOption.GenerateUniqueName).AsTask(ct).ConfigureAwait(false);
            return Ok(FileOperationKind.Copy, sourcePath, copied.Path);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "复制失败：{Src} -> {Dest}", sourcePath, destinationFolder);
            return Fail(FileOperationKind.Copy, sourcePath, ex);
        }
    }

    /// <inheritdoc />
    public async Task<FileOperationResult> MoveAsync(string sourcePath, string destinationFolder, CancellationToken ct = default)
    {
        try
        {
            var source = await StorageFile.GetFileFromPathAsync(sourcePath).AsTask(ct).ConfigureAwait(false);
            var destFolder = await StorageFolder.GetFolderFromPathAsync(destinationFolder).AsTask(ct).ConfigureAwait(false);
            await source.MoveAsync(destFolder, source.Name, NameCollisionOption.GenerateUniqueName).AsTask(ct).ConfigureAwait(false);
            return Ok(FileOperationKind.Move, sourcePath, Path.Combine(destinationFolder, source.Name));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "移动失败：{Src} -> {Dest}", sourcePath, destinationFolder);
            return Fail(FileOperationKind.Move, sourcePath, ex);
        }
    }

    /// <inheritdoc />
    public async Task<FileOperationResult> DeleteAsync(string path, bool permanent = false, CancellationToken ct = default)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct).ConfigureAwait(false);
            await file.DeleteAsync(
                permanent ? StorageDeleteOption.PermanentDelete : StorageDeleteOption.Default).AsTask(ct).ConfigureAwait(false);
            return Ok(FileOperationKind.Delete, path, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "删除失败：{Path} (Permanent={Permanent})", path, permanent);
            return Fail(FileOperationKind.Delete, path, ex);
        }
    }

    /// <inheritdoc />
    public async Task<FileOperationResult> RenameAsync(string path, string newName, CancellationToken ct = default)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct).ConfigureAwait(false);
            await file.RenameAsync(newName, NameCollisionOption.GenerateUniqueName).AsTask(ct).ConfigureAwait(false);
            // 重命名后路径可能因 NameCollisionOption 而变化，组合目录与新名仅为示意
            string? dir = Path.GetDirectoryName(path);
            string dest = string.IsNullOrEmpty(dir) ? newName : Path.Combine(dir, newName);
            return Ok(FileOperationKind.Rename, path, dest);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "重命名失败：{Path} -> {NewName}", path, newName);
            return Fail(FileOperationKind.Rename, path, ex);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<FileOperationResult> BatchCopyOrMoveAsync(
        IReadOnlyList<string> sourcePaths,
        string destinationFolder,
        bool isMove,
        IProgress<double>? progress = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        int total = sourcePaths.Count;
        int done = 0;
        var kind = isMove ? FileOperationKind.Move : FileOperationKind.Copy;

        foreach (var source in sourcePaths)
        {
            ct.ThrowIfCancellationRequested();

            FileOperationResult result;
            try
            {
                result = isMove
                    ? await MoveAsync(source, destinationFolder, ct).ConfigureAwait(false)
                    : await CopyAsync(source, destinationFolder, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = Fail(kind, source, ex);
            }

            done++;
            double percent = total > 0 ? (double)done / total * 100.0 : 100.0;
            progress?.Report(percent);

            yield return result;
        }
    }

    /// <inheritdoc />
    public async Task RevealInExplorerAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // 优先尝试用 ShellExecute 选中文件，失败时退回打开所在目录
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                if (await Windows.System.Launcher.LaunchFolderPathAsync(dir).AsTask(ct).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Launcher.LaunchFolderPathAsync 失败，尝试 explorer /select：{Path}", path);
        }

        // 回退方案：使用 explorer.exe /select,"<path>"
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "在资源管理器中显示文件失败：{Path}", path);
            throw;
        }
    }

    private static FileOperationResult Ok(FileOperationKind kind, string source, string? dest) => new()
    {
        Kind = kind,
        Success = true,
        SourcePath = source,
        DestinationPath = dest
    };

    private static FileOperationResult Fail(FileOperationKind kind, string source, Exception ex) => new()
    {
        Kind = kind,
        Success = false,
        SourcePath = source,
        ErrorMessage = ex.Message,
        Exception = ex
    };
}
