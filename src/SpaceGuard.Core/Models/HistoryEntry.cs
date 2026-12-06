namespace SpaceGuard.Core.Models;

public sealed record HistoryEntry
{
    public DateTime Date { get; init; } = DateTime.Now;
    public long FreedBytes { get; init; }
    public int ItemsRemoved { get; init; }
    public int ItemsFailed { get; init; }
    public string Kind { get; init; } = "Smart Clean";
    public string Drives { get; init; } = string.Empty;
    public bool DryRun { get; init; }
    public bool Scheduled { get; init; }
    public double DurationSeconds { get; init; }
}
