using VideoManager.Core.Models;

namespace VideoManager.Core.Services.Interfaces;

/// <summary>
/// 视频文件扫描服务：递归扫描目录并发现视频文件。
/// </summary>
public interface IFileScannerService
{
    /// <summary>异步枚举指定根目录下的视频文件路径。</summary>
    IAsyncEnumerable<string> EnumerateVideoFilesAsync(
        string rootPath,
        bool recursive = true,
        CancellationToken cancellationToken = default);

    /// <summary>扫描并入库。返回扫描结果汇总。</summary>
    Task<ScanResult> ScanAsync(
        ScanRoot root,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>扫描单个视频文件并入库。成功返回 true。</summary>
    Task<bool> ScanSingleFileAsync(
        string filePath,
        CancellationToken cancellationToken = default);

    /// <summary>全量刷新库中所有可用视频：重新读取文件属性、元数据与缩略图，并清理已失效记录。</summary>
    Task<RefreshResult> RefreshAsync(
        IProgress<RefreshProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
