namespace SpaceGuard.ViewModels.Infrastructure;

/// <summary>Value/label pair for combo boxes.</summary>
public sealed record EnumOption<T>(T Value, string Label, string? Description = null)
{
    public override string ToString() => Label;
}
