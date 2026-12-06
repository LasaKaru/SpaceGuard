namespace SpaceGuard.Core.Models;

public enum RecommendationKind
{
    Service,
    Setting,
}

public enum RecommendationState
{
    NotApplied,
    Applied,
    NotAvailable,
}

public sealed record Recommendation
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required RecommendationKind Kind { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    /// <summary>Part of the one-click "Safe Optimize".</summary>
    public bool IsRecommended { get; init; }
    public bool RequiresAdmin { get; init; }
    public RecommendationState State { get; init; }
    public string? CurrentValue { get; init; }
    public string? TargetValue { get; init; }
}

public enum DiskHealthStatus
{
    Unknown,
    Healthy,
    Warning,
    Unhealthy,
}

public sealed record DiskHealthInfo(
    string Name,
    string MediaType,
    string BusType,
    long SizeBytes,
    DiskHealthStatus Health,
    string StatusText);
