using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using VideoManager.Core.Models;
using VideoManager.Core.Services.Interfaces;

namespace VideoManager.App.Services;

/// <summary>
/// 文件系统监听服务：基于 <see cref="FileSystemWatcher"/> 跟踪视频根目录的变更，
/// 对 Changed 事件做 500ms 防抖。
/// </summary>
public sealed class WatcherService : IWatcherService
{
    /// <summary>Changed 事件防抖间隔（毫秒）。</summary>
    private const int DebounceMs = 500;

    private readonly ILogger<WatcherService> _logger;
    private readonly ConcurrentDictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _debounceCts = new(StringComparer.OrdinalIgnoreCase);

    public WatcherService(ILogger<WatcherService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public event EventHandler<FileSystemChangeEventArgs>? Changed;

    /// <inheritdoc />
    public Task StartWatchingAsync(ScanRoot root, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(root.Path))
        {
            return Task.CompletedTask;
        }

        if (!Directory.Exists(root.Path))
        {
            _logger.LogWarning("监听目录不存在，跳过：{Path}", root.Path);
            return Task.CompletedTask;
        }

        // 已存在则先释放，避免重复监听
        if (_watchers.TryRemove(root.Path, out var existing))
        {
            DisposeWatcher(existing);
        }

        var watcher = new FileSystemWatcher(root.Path)
        {
            IncludeSubdirectories = root.Recursive,
            Filter = "*.*",
            NotifyFilter = NotifyFilters.FileName
                         | NotifyFilters.DirectoryName
                         | NotifyFilters.Size
                         | NotifyFilters.LastWrite
                         | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };

        watcher.Created += (_, e) => OnChange(e.FullPath, FileChangeKind.Created, null);
        watcher.Changed += (_, e) => OnChangeDebounced(e.FullPath, FileChangeKind.Changed);
        watcher.Deleted += (_, e) => OnChange(e.FullPath, FileChangeKind.Deleted, null);
        watcher.Renamed += (_, e) => OnChange(e.FullPath, FileChangeKind.Renamed, e.OldFullPath);
        watcher.Error += (_, e) => _logger.LogError(e.GetException(), "FileSystemWatcher 出错：{Path}", root.Path);

        _watchers[root.Path] = watcher;
        _logger.LogInformation("开始监听：{Path} (Recursive={Recursive})", root.Path, root.Recursive);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAllAsync(CancellationToken ct = default)
    {
        foreach (var kvp in _watchers)
        {
            try
            {
                DisposeWatcher(kvp.Value);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "停止监听失败：{Path}", kvp.Key);
            }
        }
        _watchers.Clear();

        foreach (var kvp in _debounceCts)
        {
            try
            {
                kvp.Value.Cancel();
                kvp.Value.Dispose();
            }
            catch
            {
                // 忽略清理异常
            }
        }
        _debounceCts.Clear();

        _logger.LogInformation("已停止所有监听");
        return Task.CompletedTask;
    }

    /// <summary>立即触发事件（Created/Deleted/Renamed）。</summary>
    private void OnChange(string path, FileChangeKind kind, string? oldPath)
    {
        try
        {
            Changed?.Invoke(this, new FileSystemChangeEventArgs
            {
                Path = path,
                Kind = kind,
                OldPath = oldPath
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "处理文件变更事件回调异常：{Path} ({Kind})", path, kind);
        }
    }

    /// <summary>Changed 事件防抖：500ms 内多次修改只触发一次 Changed 通知。</summary>
    private void OnChangeDebounced(string path, FileChangeKind kind)
    {
        // 取消上一次未触发的防抖任务
        if (_debounceCts.TryRemove(path, out var existingCts))
        {
            try { existingCts.Cancel(); } catch (ObjectDisposedException) { /* 已释放 */ }
            try { existingCts.Dispose(); } catch (ObjectDisposedException) { /* 已释放 */ }
        }

        var cts = new CancellationTokenSource();
        _debounceCts[path] = cts;
        var ctsLocal = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(DebounceMs, ctsLocal.Token).ConfigureAwait(false);
                // 触发前再次校验，避免在 StopAllAsync 清理后仍触发回调
                if (_debounceCts.TryRemove(path, out var currentCts) && ReferenceEquals(currentCts, ctsLocal))
                {
                    OnChange(path, kind, null);
                }
            }
            catch (OperationCanceledException)
            {
                // 被后续变更或 StopAllAsync 取消，正常情况
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "防抖任务异常：{Path}", path);
            }
            finally
            {
                // 仅当当前 cts 仍为活动项时清理，避免错误释放后续新建的 cts
                if (_debounceCts.TryRemove(path, out var remaining) && ReferenceEquals(remaining, ctsLocal))
                {
                    try { ctsLocal.Dispose(); } catch (ObjectDisposedException) { /* 已释放 */ }
                }
                else
                {
                    try { ctsLocal.Dispose(); } catch (ObjectDisposedException) { /* 已释放 */ }
                }
            }
        }, ctsLocal.Token);
    }

    private static void DisposeWatcher(FileSystemWatcher watcher)
    {
        try
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        catch
        {
            // 忽略
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAllAsync().ConfigureAwait(false);
    }
}
