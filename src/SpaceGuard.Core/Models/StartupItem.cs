namespace SpaceGuard.Core.Models;

public enum StartupSource
{
    RegistryCurrentUser,
    RegistryLocalMachine,
    RegistryLocalMachine32,
    StartupFolderUser,
    StartupFolderCommon,
}

public enum StartupImpact
{
    Unknown,
    Low,
    Medium,
    High,
}

public sealed record StartupItem
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required StartupSource Source { get; init; }
    public string? ExecutablePath { get; init; }
    public string? Publisher { get; init; }
    public bool IsEnabled { get; init; }
    public StartupImpact Impact { get; init; }
    public bool RequiresAdmin => Source is StartupSource.RegistryLocalMachine or StartupSource.RegistryLocalMachine32 or StartupSource.StartupFolderCommon;

    public string SourceText => Source switch
    {
        StartupSource.RegistryCurrentUser => "Registry (current user)",
        StartupSource.RegistryLocalMachine => "Registry (all users)",
        StartupSource.RegistryLocalMachine32 => "Registry (all users, 32-bit)",
        StartupSource.StartupFolderUser => "Startup folder",
        StartupSource.StartupFolderCommon => "Startup folder (all users)",
        _ => Source.ToString(),
    };
}
