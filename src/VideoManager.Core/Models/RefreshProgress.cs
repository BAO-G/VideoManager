namespace VideoManager.Core.Models;

/// <summary>
/// 全量刷新进度信息。
/// </summary>
public sealed class RefreshProgress
{
    public int Total { get; init; }
    public int Processed { get; init; }
    public int UpdatedCount { get; init; }
    public int MissingCount { get; init; }
    public int FailedCount { get; init; }
    public string? CurrentPath { get; init; }
    public double Percent { get; init; }
}

/// <summary>
/// 全量刷新结果汇总。
/// </summary>
public sealed class RefreshResult
{
    public int Total { get; init; }
    public int UpdatedCount { get; init; }
    public int MissingCount { get; init; }
    public int FailedCount { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public TimeSpan Elapsed => FinishedAt - StartedAt;
}
