using SpaceGuard.Core.Models;

namespace SpaceGuard.ViewModels.Dialogs;

public sealed record ConfirmationLine(string Name, int Items, long Bytes, RiskLevel Risk, string Icon = "File", bool IsEstimate = false);

/// <summary>Everything the user needs to see before anything is removed.</summary>
public sealed record ConfirmationRequest
{
    public required string Title { get; init; }
    public required string Message { get; init; }
    public IReadOnlyList<ConfirmationLine> Lines { get; init; } = Array.Empty<ConfirmationLine>();
    public long TotalBytes { get; init; }
    public int TotalItems { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public bool RequireAcknowledgement { get; init; }
    public string AcknowledgementText { get; init; } = "I understand these changes can't be undone.";
    public string ConfirmText { get; init; } = "Clean now";
    public string CancelText { get; init; } = "Cancel";
    public bool IsDestructive { get; init; } = true;
    public bool IsDryRun { get; init; }
    /// <summary>"Permanently deleted" / "Moved to the Recycle Bin" etc.</summary>
    public string? ModeDescription { get; init; }
}

public enum MessageKind
{
    Info,
    Success,
    Warning,
    Error,
}
