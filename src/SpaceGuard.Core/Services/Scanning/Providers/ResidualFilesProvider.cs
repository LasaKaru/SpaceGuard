using System.Text;
using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

/// <summary>
/// Folders in AppData / ProgramData that don't match any installed program and haven't been
/// touched for 90+ days. Heuristic by nature, so it is Review-level and never pre-selected.
/// </summary>
public sealed class ResidualFilesProvider : IScanProvider
{
    private static readonly HashSet<string> KnownSystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Temp", "Comms", "ConnectedDevicesPlatform", "CrashDumps", "D3DSCache", "Package Cache",
        "Programs", "Publishers", "PlaceholderTileLogoFolder", "VirtualStore", "Windows", "Application Data", "ssh",
        "USOPrivate", "USOShared", "SoftwareDistribution", "Desktop", "Documents", "Start Menu", "Templates", "regid.1991-06.com.microsoft",
        "IsolatedStorage", "assembly", "Identities", "History", "Diagnostics", "Media Center Programs", "Microsoft Help",
        "NVIDIA", "NVIDIA Corporation", "AMD", "ATI", "Intel", "Realtek", "Dell", "HP", "Lenovo", "ASUS", "Acer",
        "Google", "Mozilla", "BraveSoftware", "Adobe", "Apple", "Apple Computer", "Oracle", "Sun", "Java",
        "Docker", "DockerDesktop", "JetBrains", "npm", "npm-cache", "pip", "NuGet", "Yarn", "pnpm", ".IdentityService", "Unity",
        "GitHubDesktop", "GitHub", "Git", "Code", "Visual Studio Setup", "VisualStudio", "dotnet", "Python", "Steam", "Spotify",
        "Teams", "OneDrive", "Zoom", "Slack", "Discord", "WinGet", "Mozilla Firefox", "regid.1991-06.com.microsoft",
        "Ssh", "WindowsHolographicDevices", "Sophos", "Symantec", "McAfee", "Norton", "Avast Software", "AVG", "Kaspersky Lab",
        "Package Management", "PackageManagement", "PowerShell", "WindowsPowerShell", "Speech", "Speech Graphics", "Comms",
    };

    public CategoryInfo Info { get; } = new()
    {
        Id = "residual",
        Name = "Residual files of uninstalled apps",
        Description = "AppData and ProgramData folders that don't belong to any installed program and haven't been used in 90 days. Detection is heuristic — review before cleaning.",
        Group = CategoryGroup.User,
        Icon = "Package",
        Risk = RiskLevel.Review,
        SelectedByDefault = false,
        IncludedInQuickScan = false,
        Order = 140,
    };

    public bool AppliesTo(ScanContext ctx) => OperatingSystem.IsWindows() && ctx.IncludesPath(KnownPaths.LocalAppData);

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        var tokens = InstalledProgramTokens();
        if (tokens.Count < 5)
        {
            result.Note = "Couldn't read the list of installed programs, so residual detection was skipped for safety.";
            return Task.FromResult(result);
        }

        var cutoff = ctx.NowUtc - TimeSpan.FromDays(90);
        foreach (var root in new[] { KnownPaths.LocalAppData, KnownPaths.RoamingAppData, KnownPaths.ProgramData })
        {
            foreach (var dir in FastFileEnumerator.EnumerateDirectories(root, ct))
            {
                ct.ThrowIfCancellationRequested();
                var name = PathUtil.GetFileName(dir.Path);
                if ((dir.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (!IsLikelyOrphan(name, tokens)) continue;
                if (ctx.Protection.Check(dir.Path, isDirectory: true).IsProtected) { result.ProtectedSkipped++; continue; }

                ctx.ReportVisiting(dir.Path);
                var (bytes, files, last) = FastFileEnumerator.Measure(dir.Path, ctx.Protection.ShouldRecurse, ct);
                var lastActivity = last > dir.LastWriteTimeUtc ? last : dir.LastWriteTimeUtc;
                if (lastActivity > cutoff || bytes == 0) continue;

                result.Items.Add(new ScanItem
                {
                    Path = dir.Path,
                    CategoryId = Info.Id,
                    Size = bytes,
                    FileCount = files,
                    LastModifiedUtc = lastActivity,
                    Action = ItemActionKind.DeleteDirectory,
                    Detail = $"{files:N0} files · last used {lastActivity.ToLocalTime():d}",
                });
                ctx.ReportFound(dir.Path, bytes);
            }
        }

        return Task.FromResult(result);
    }

    /// <summary>True when a folder name matches no installed program/publisher token.</summary>
    internal static bool IsLikelyOrphan(string folderName, IReadOnlyCollection<string> installedTokens)
    {
        if (KnownSystemFolders.Contains(folderName)) return false;
        if (folderName.StartsWith('.') || folderName.StartsWith('{')) return false;
        var key = Simplify(folderName);
        if (key.Length < 3) return false;

        foreach (var token in installedTokens)
        {
            if (token.Length < 3) continue;
            if (token.Contains(key, StringComparison.Ordinal)) return false;
            if (key.Length >= 4 && token.Length >= 4 && key.Contains(token, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    internal static string Simplify(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static HashSet<string> InstalledProgramTokens()
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        if (!OperatingSystem.IsWindows()) return tokens;

        void Read(RegistryKey hive, RegistryView view)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive == Registry.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, view);
                using var uninstall = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) return;
                foreach (var sub in uninstall.GetSubKeyNames())
                {
                    using var app = uninstall.OpenSubKey(sub);
                    if (app is null) continue;
                    foreach (var value in new[] { app.GetValue("DisplayName") as string, app.GetValue("Publisher") as string })
                    {
                        if (string.IsNullOrWhiteSpace(value)) continue;
                        tokens.Add(Simplify(value));
                        foreach (var word in value.Split(' ', '-', '_', '.', ','))
                            if (word.Length >= 4) tokens.Add(Simplify(word));
                    }
                    if (app.GetValue("InstallLocation") is string loc && !string.IsNullOrWhiteSpace(loc))
                        tokens.Add(Simplify(PathUtil.GetFileName(loc)));
                }
            }
            catch
            {
                // Missing view / access denied: ignore.
            }
        }

        Read(Registry.LocalMachine, RegistryView.Registry64);
        Read(Registry.LocalMachine, RegistryView.Registry32);
        Read(Registry.CurrentUser, RegistryView.Default);
        tokens.Remove(string.Empty);
        return tokens;
    }
}
