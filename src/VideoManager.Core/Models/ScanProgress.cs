namespace VideoManager.Core.Models;

/// <summary>
/// 扫描进度信息。
/// </summary>
public sealed class ScanProgress
{
    public int DiscoveredCount { get; init; }
    public int IndexedCount { get; init; }
    public int FailedCount { get; init; }
    public string? CurrentPath { get; init; }
    public double Percent { get; init; }
}

/// <summary>
/// 扫描结果汇总。
/// </summary>
public sealed class ScanResult
{
    public int TotalDiscovered { get; init; }
    public int TotalIndexed { get; init; }
    public int TotalSkipped { get; init; }
    public int TotalFailed { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public TimeSpan Elapsed => FinishedAt - StartedAt;
}
