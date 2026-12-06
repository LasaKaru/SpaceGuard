using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.Core;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Apps;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Duplicates;
using SpaceGuard.Core.Services.Insights;
using SpaceGuard.Core.Services.LargeFiles;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Security;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Cli;

/// <summary>
/// The <c>spaceguard</c> command line. It shares settings, protection rules and history with the app.
/// Everything is read-only except <c>clean</c>, which only touches Safe categories and always asks first
/// (or needs <c>--yes</c>).
/// </summary>
public sealed class CliApp
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int Cancelled = 130;

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IServiceProvider _services;
    private readonly CliConsole _console;
    private TextWriter Out => _console.Out;
    private TextWriter Err => _console.Error;

    public CliApp(IServiceProvider services, CliConsole console)
    {
        _services = services;
        _console = console;
    }

    private T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    public async Task<int> RunAsync(IReadOnlyList<string> argv, CancellationToken ct = default)
    {
        CliArgs args;
        try
        {
            args = CliArgs.Parse(argv);
            ValidateOptions(args);
            if (args.Errors.Count > 0) throw new CliUsageException(args.Errors[0]);

            if (args.Flag("version") || args.Command == "version")
            {
                Out.WriteLine($"SpaceGuard CLI {Version}, a product by {Brand.Company}");
                Out.WriteLine($"{Brand.Website}  ·  {Brand.SupportEmail}");
                return Ok;
            }
            if (args.Command is null || args.Command == "help" || args.Flag("help"))
            {
                Out.Write(HelpText(args.Command == "help" ? args.Positionals.FirstOrDefault() : args.Command));
                return args.Command is null && !args.Flag("help") ? Usage : Ok;
            }

            return args.Command switch
            {
                "drives" => Drives(args),
                "categories" => Categories(args),
                "scan" => await ScanAsync(args, ct),
                "clean" => await CleanAsync(args, ct),
                "large" => await LargeAsync(args, ct),
                "duplicates" or "dupes" => await DuplicatesAsync(args, ct),
                "apps" => await AppsAsync(args, ct),
                "registry" => await RegistryAsync(args, ct),
                "protect" => Protect(args),
                "insights" => await InsightsAsync(args, ct),
                "history" => History(args),
                _ => throw new CliUsageException($"Unknown command '{args.Command}'. Run 'spaceguard help' for the list."),
            };
        }
        catch (CliUsageException ex)
        {
            Err.WriteLine($"error: {ex.Message}");
            return Usage;
        }
        catch (OperationCanceledException)
        {
            Err.WriteLine("Cancelled. Nothing more was changed.");
            return Cancelled;
        }
        catch (Exception ex)
        {
            Err.WriteLine($"error: {ex.Message}");
            return Failed;
        }
    }

    private static readonly string[] GlobalOptions = { "json", "help", "quiet", "no-color" };

    private static readonly Dictionary<string, string[]> CommandOptions = new()
    {
        ["drives"] = Array.Empty<string>(),
        ["categories"] = Array.Empty<string>(),
        ["history"] = new[] { "top" },
        ["scan"] = new[] { "deep", "drive", "category", "report" },
        ["clean"] = new[] { "drive", "dry-run", "yes" },
        ["large"] = new[] { "path", "drive", "min", "older-than", "top" },
        ["duplicates"] = new[] { "path", "drive", "min", "hidden", "top" },
        ["dupes"] = new[] { "path", "drive", "min", "hidden", "top" },
        ["apps"] = new[] { "top" },
        ["registry"] = Array.Empty<string>(),
        ["insights"] = Array.Empty<string>(),
        ["protect"] = new[] { "path" },
    };

    private static void ValidateOptions(CliArgs args)
    {
        if (args.Command is null || !CommandOptions.TryGetValue(args.Command, out var allowed)) return;
        foreach (var name in args.OptionNames)
            if (!allowed.Contains(name, StringComparer.OrdinalIgnoreCase) && !GlobalOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new CliUsageException($"'{args.Command}' doesn't accept --{name}. Run 'spaceguard {args.Command} --help'.");
    }

    internal static string Version =>
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "1.0.0";

    // ------------------------------------------------------------------ help

    internal static string HelpText(string? command = null) => command switch
    {
        "scan" => """
            Usage: spaceguard scan [--deep] [--drive C:]... [--category id,...] [--report file.html|file.csv] [--json]

            Read-only. Finds what can be cleaned. Quick (Safe categories) by default, --deep for everything.

            """,
        "clean" => """
            Usage: spaceguard clean [--drive C:]... [--dry-run] [--yes] [--json]

            Scans and removes Safe categories only (temp files, caches...). Review and Advanced categories
            are never cleaned from the command line. Shows the plan and asks before deleting; --yes skips
            the question (required when input is redirected). Protection rules, the never-clean list,
            dry-run mode and the password lock from the app all apply.

            """,
        "large" => """
            Usage: spaceguard large [--path folder|drive]... [--min 500MB] [--older-than days] [--top 20] [--json]

            """,
        "duplicates" or "dupes" => """
            Usage: spaceguard duplicates [--path folder]... [--min 1MB] [--hidden] [--top 20] [--json]

            Read-only report of exact duplicates (content hash, never names). Use the app to remove copies.

            """,
        "registry" => """
            Usage: spaceguard registry [--json]

            Read-only. Lists registry entries that point at files or folders that no longer exist.
            Fixing them (with an automatic .reg backup) is done in the app: Optimize > Registry.

            """,
        "protect" => """
            Usage: spaceguard protect check <path>
                   spaceguard protect list [--json]

            """,
        _ => $"""
            SpaceGuard CLI {Version}: safe disk cleaning from the command line.

            Usage: spaceguard <command> [options]

            Commands:
              drives        Drive usage overview
              categories    List cleanup categories and their risk level
              scan          Find reclaimable space (read-only)
              clean         Clean Safe categories, after confirmation
              large         List the largest files
              duplicates    Find exact duplicate files (read-only)
              apps          Installed programs by size
              registry      Invalid registry entries (read-only)
              insights      Suggestions for freeing space
              history       Past cleanups
              protect       Check whether a path is protected, or list rules

            Common options:
              --json        Machine-readable output
              --drive, -d   Drive to work on (repeatable, e.g. -d C: -d D:)
              --path, -p    Folder to search (repeatable)
              --top, -n     Number of results
              --yes, -y     Don't ask for confirmation (clean only)
              --help, -h    Help for a command, e.g. spaceguard scan --help

            Sizes accept units: 750KB, 500MB, 2GB.

            A product by HelaO2 · https://helao2.com/
            Support, development & freelancing: support@helao2.com

            """,
    };

    // ------------------------------------------------------------------ helpers

    private bool WantsJson(CliArgs args) => args.Flag("json");

    private void WriteJson(object value) => Out.WriteLine(JsonSerializer.Serialize(value, Json));

    private void Progress(CliArgs args, string text)
    {
        if (args.Flag("json") || args.Flag("quiet") || !_console.IsInteractive) return;
        Err.Write("\r" + (text.Length > 100 ? text[..100] : text.PadRight(100)));
    }

    private void EndProgress(CliArgs args)
    {
        if (args.Flag("json") || args.Flag("quiet") || !_console.IsInteractive) return;
        Err.Write("\r" + new string(' ', 100) + "\r");
    }

    private IReadOnlyList<string> ResolveDrives(CliArgs args)
    {
        var requested = args.GetAll("drive").Select(CliArgs.NormalizeDrive).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (requested.Count > 0) return requested;
        var defaults = Get<ISettingsService>().Current.DefaultDrives;
        if (defaults.Count > 0) return defaults;
        var system = Get<IDriveService>().GetSystemDrive();
        return system is null ? throw new CliUsageException("No drive found. Pass one with --drive C:") : new[] { system.RootPath };
    }

    private IReadOnlyList<string> ResolvePaths(CliArgs args)
    {
        var paths = args.GetAll("path").Concat(args.Positionals).Select(p => CliArgs.NormalizeDrive(p)).ToList();
        if (paths.Count == 0) return ResolveDrives(args);
        foreach (var p in paths)
            if (!Directory.Exists(p)) throw new CliUsageException($"Folder not found: {p}");
        return paths;
    }

    internal static string Table(IEnumerable<string[]> rows, params bool[] rightAlign)
    {
        var list = rows.ToList();
        if (list.Count == 0) return string.Empty;
        var widths = Enumerable.Range(0, list.Max(r => r.Length)).Select(c => list.Max(r => c < r.Length ? r[c].Length : 0)).ToArray();
        var sb = new System.Text.StringBuilder();
        foreach (var row in list)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var right = c < rightAlign.Length && rightAlign[c];
                var cell = right ? row[c].PadLeft(widths[c]) : row[c].PadRight(widths[c]);
                sb.Append(c == row.Length - 1 && !right ? row[c] : cell);
                if (c < row.Length - 1) sb.Append("  ");
            }
            while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Risk(RiskLevel r) => r switch
    {
        RiskLevel.Safe => "Safe",
        RiskLevel.Review => "Review",
        _ => "Advanced",
    };

    // ------------------------------------------------------------------ drives / categories / history

    private int Drives(CliArgs args)
    {
        var drives = Get<IDriveService>().GetDrives();
        if (WantsJson(args))
        {
            WriteJson(drives.Select(d => new { d.RootPath, d.Label, d.Format, type = d.TypeText, d.TotalBytes, d.FreeBytes, d.UsedBytes, usedPercent = Math.Round(d.UsedPercent, 1), d.IsSystemDrive }));
            return Ok;
        }
        Out.Write(Table(new[] { new[] { "Drive", "Label", "Used", "Free", "Total", "" } }
            .Concat(drives.Select(d => new[]
            {
                d.RootPath, string.IsNullOrEmpty(d.Label) ? d.TypeText : d.Label, $"{d.UsedPercent:0}%", ByteSize.Format(d.FreeBytes), ByteSize.Format(d.TotalBytes),
                Bar(d.UsedPercent / 100) + (d.IsSystemDrive ? "  (system)" : string.Empty),
            })), false, false, true, true, true, false));
        return Ok;
    }

    internal static string Bar(double ratio, int width = 20)
    {
        var filled = (int)Math.Round(Math.Clamp(ratio, 0, 1) * width);
        return "[" + new string('#', filled) + new string('.', width - filled) + "]";
    }

    private int Categories(CliArgs args)
    {
        var scan = Get<IScanService>();
        var disabled = Get<ISettingsService>().Current.DisabledCategories;
        var cats = scan.Categories.OrderBy(c => c.Group).ThenBy(c => c.Name).ToList();
        if (WantsJson(args))
        {
            WriteJson(cats.Select(c => new { c.Id, c.Name, group = c.Group, risk = c.Risk, quick = c.IncludedInQuickScan && c.Risk == RiskLevel.Safe, c.RequiresAdmin, enabled = !disabled.Contains(c.Id), c.Description }));
            return Ok;
        }
        Out.Write(Table(new[] { new[] { "Id", "Name", "Risk", "Admin", "" } }
            .Concat(cats.Select(c => new[] { c.Id, c.Name, Risk(c.Risk), c.RequiresAdmin ? "yes" : "", disabled.Contains(c.Id) ? "(disabled in settings)" : "" }))));
        return Ok;
    }

    private int History(CliArgs args)
    {
        var history = Get<IHistoryService>();
        var top = args.GetInt("top", 20, 1, 1000);
        var entries = history.Entries.OrderByDescending(e => e.Date).Take(top).ToList();
        if (WantsJson(args))
        {
            WriteJson(new { totalFreedBytes = history.TotalFreedBytes, entries });
            return Ok;
        }
        if (entries.Count == 0)
        {
            Out.WriteLine("No cleanups yet.");
            return Ok;
        }
        Out.Write(Table(new[] { new[] { "Date", "Kind", "Freed", "Items", "" } }
            .Concat(entries.Select(e => new[] { e.Date.ToString("g"), e.Kind, ByteSize.Format(e.FreedBytes), e.ItemsRemoved.ToString("N0"), e.DryRun ? "(dry run)" : "" })), false, false, true, true, false));
        Out.WriteLine($"Total freed with SpaceGuard: {ByteSize.Format(history.TotalFreedBytes)}");
        return Ok;
    }

    // ------------------------------------------------------------------ scan / clean

    private async Task<ScanResult> RunScanAsync(CliArgs args, IReadOnlyList<string> drives, IReadOnlyCollection<string> ids, ScanMode mode, CancellationToken ct)
    {
        var progress = new SyncProgress<ScanProgress>(p => Progress(args, $"Scanning {p.Percent:0}%  {ByteSize.Format(p.BytesFound)} found  {p.CurrentCategory}"));
        try
        {
            return await Get<IScanService>().ScanAsync(new ScanOptions { Drives = drives, CategoryIds = ids, Mode = mode }, progress, ct);
        }
        finally
        {
            EndProgress(args);
        }
    }

    private async Task<int> ScanAsync(CliArgs args, CancellationToken ct)
    {
        var scan = Get<IScanService>();
        var settings = Get<ISettingsService>().Current;
        var drives = ResolveDrives(args);
        var requested = args.GetAll("category");
        foreach (var id in requested)
            if (scan.Categories.All(c => !c.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
                throw new CliUsageException($"Unknown category '{id}'. Run 'spaceguard categories' for the list.");

        var deep = args.Flag("deep");
        var ids = requested.Count > 0
            ? requested
            : scan.Categories
                .Where(c => !settings.DisabledCategories.Contains(c.Id) && (deep || (c.Risk == RiskLevel.Safe && c.IncludedInQuickScan)))
                .Select(c => c.Id).ToList();
        var mode = requested.Count > 0 ? ScanMode.Custom : deep ? ScanMode.Deep : ScanMode.Quick;

        var result = await RunScanAsync(args, drives, ids, mode, ct);
        Get<ISettingsService>().Update(s =>
        {
            s.LastScan = DateTime.Now;
            s.LastScanReclaimableBytes = result.TotalBytes;
        });

        if (args.Get("report") is { } report)
        {
            Get<IReportService>().ExportScan(result, Path.GetFullPath(report));
            if (!WantsJson(args)) Out.WriteLine($"Report written to {Path.GetFullPath(report)}");
        }

        var cats = result.Categories.Where(c => c.TotalBytes > 0 || c.Error is not null).OrderByDescending(c => c.TotalBytes).ToList();
        if (WantsJson(args))
        {
            WriteJson(new
            {
                mode = result.Mode,
                drives = result.Drives,
                totalBytes = result.TotalBytes,
                totalItems = result.TotalItems,
                durationSeconds = Math.Round(result.Duration.TotalSeconds, 1),
                categories = cats.Select(c => new { c.Category.Id, c.Category.Name, risk = c.Category.Risk, bytes = c.TotalBytes, items = c.ItemCount, c.ProtectedSkipped, c.Error, c.Note }),
            });
            return Ok;
        }

        if (cats.Count == 0)
        {
            Out.WriteLine("Nothing to clean. Your drive is already tidy.");
            return Ok;
        }
        Out.Write(Table(new[] { new[] { "Category", "Risk", "Size", "Items", "" } }
            .Concat(cats.Select(c => new[] { c.Category.Name, Risk(c.Category.Risk), ByteSize.Format(c.TotalBytes), c.ItemCount.ToString("N0"), c.Error ?? c.Note ?? string.Empty })), false, false, true, true, false));
        Out.WriteLine();
        Out.WriteLine($"{ByteSize.Format(result.TotalBytes)} reclaimable in {result.TotalItems:N0} items ({result.Duration.TotalSeconds:0.0}s).");
        var safe = cats.Where(c => c.Category.Risk == RiskLevel.Safe).Sum(c => c.TotalBytes);
        if (safe > 0) Out.WriteLine($"Run 'spaceguard clean' to remove the Safe part ({ByteSize.Format(safe)}). Review and Advanced items can be cleaned in the app.");
        return Ok;
    }

    private async Task<int> CleanAsync(CliArgs args, CancellationToken ct)
    {
        var settings = Get<ISettingsService>().Current;
        var scan = Get<IScanService>();
        var yes = args.Flag("yes");
        var json = WantsJson(args);

        if (!yes && !_console.IsInteractive)
            throw new CliUsageException("clean needs confirmation. Input is redirected, so pass --yes to confirm.");
        if (json && !yes)
            throw new CliUsageException("--json with clean also needs --yes (there's no way to ask in JSON mode).");
        var drives = ResolveDrives(args);

        if (settings.PasswordLockEnabled && !VerifyPassword(settings)) return Failed;

        // Only Safe, default-on categories that the user hasn't disabled: the same set as the scheduled clean.
        var ids = scan.Categories
            .Where(c => c.Risk == RiskLevel.Safe && c.SelectedByDefault && !settings.DisabledCategories.Contains(c.Id))
            .Select(c => c.Id).ToList();
        var result = await RunScanAsync(args, drives, ids, ScanMode.Quick, ct);
        var items = result.Categories.SelectMany(c => c.Items).Where(i => i.IsActionable && i.Action == ItemActionKind.DeleteFile).ToList();
        var bytes = items.Sum(i => i.Size);
        var dryRun = args.Flag("dry-run") || settings.DryRunMode;

        if (items.Count == 0)
        {
            if (json) WriteJson(new { freedBytes = 0L, removed = 0, failed = 0, skipped = 0, dryRun });
            else Out.WriteLine("Nothing to clean. Your drive is already tidy.");
            return Ok;
        }

        if (!json)
        {
            Out.WriteLine(dryRun ? "Dry run: nothing will be deleted. This would be removed:" : "This will be removed:");
            Out.Write(Table(result.Categories.Where(c => c.TotalBytes > 0).OrderByDescending(c => c.TotalBytes)
                .Select(c => new[] { "  " + c.Category.Name, ByteSize.Format(c.TotalBytes), $"{c.ItemCount:N0} items" }), false, true, true));
            Out.WriteLine($"  Total: {ByteSize.Format(bytes)} in {items.Count:N0} items, " +
                          (settings.UseRecycleBinForSystemCleanup ? "moved to the Recycle Bin." : "permanently deleted."));
        }

        if (!yes)
        {
            Out.Write(dryRun ? "Simulate now? [y/N] " : "Clean now? [y/N] ");
            var answer = _console.ReadLine()?.Trim();
            if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) && !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
            {
                Out.WriteLine("Nothing was changed.");
                return Ok;
            }
        }

        var progress = new SyncProgress<CleanProgress>(p => Progress(args, $"Cleaning {p.Percent:0}%  {ByteSize.Format(p.FreedBytes)} freed"));
        CleanResult clean;
        try
        {
            clean = await Get<ICleaningService>().CleanAsync(items, new CleanOptions
            {
                Mode = settings.UseRecycleBinForSystemCleanup ? DeleteMode.RecycleBin : DeleteMode.Permanent,
                DryRun = dryRun,
                PruneRoots = result.Categories.SelectMany(c => c.PruneRoots).ToList(),
            }, progress, ct);
        }
        finally
        {
            EndProgress(args);
        }

        Get<IHistoryService>().Add(new HistoryEntry
        {
            FreedBytes = clean.FreedBytes,
            ItemsRemoved = clean.RemovedCount,
            ItemsFailed = clean.FailedCount,
            Kind = "Command-line clean",
            Drives = string.Join(", ", drives),
            DryRun = clean.DryRun,
            DurationSeconds = clean.Duration.TotalSeconds,
        });

        if (json)
        {
            WriteJson(new { freedBytes = clean.FreedBytes, removed = clean.RemovedCount, failed = clean.FailedCount, skipped = clean.SkippedCount, dryRun = clean.DryRun, cancelled = clean.WasCancelled });
        }
        else
        {
            Out.WriteLine(clean.DryRun
                ? $"Dry run finished: {ByteSize.Format(clean.FreedBytes)} would be freed ({clean.RemovedCount:N0} items)."
                : $"Done: {ByteSize.Format(clean.FreedBytes)} freed ({clean.RemovedCount:N0} items).");
            if (clean.SkippedCount + clean.FailedCount > 0)
                Out.WriteLine($"{clean.SkippedCount + clean.FailedCount:N0} items were left in place (in use, protected or access denied).");
        }
        return clean.WasCancelled ? Cancelled : Ok;
    }

    private bool VerifyPassword(AppSettings settings)
    {
        if (!_console.IsInteractive)
        {
            Err.WriteLine("error: SpaceGuard is password-locked. Run clean from an interactive terminal.");
            return false;
        }
        Out.Write("SpaceGuard password: ");
        var password = _console.ReadSecret();
        if (password is not null && Get<IPasswordService>().Verify(password, settings.PasswordHash, settings.PasswordSalt)) return true;
        Err.WriteLine("error: Wrong password. Nothing was changed.");
        return false;
    }

    // ------------------------------------------------------------------ finders

    private async Task<int> LargeAsync(CliArgs args, CancellationToken ct)
    {
        var top = args.GetInt("top", 20, 1, 5000);
        var min = args.GetSize("min", 100 * ByteSize.MB);
        var olderDays = args.GetInt("older-than", 0, 0, 36500);
        var roots = ResolvePaths(args);
        var progress = new SyncProgress<FileSearchProgress>(p => Progress(args, $"{p.FilesSeen:N0} files checked  {p.CurrentPath}"));
        IReadOnlyList<LargeFileItem> files;
        try
        {
            files = await Get<ILargeFileService>().FindAsync(new LargeFileOptions
            {
                Roots = roots,
                MinimumSize = min,
                MaxResults = top,
                NotModifiedSinceUtc = olderDays > 0 ? DateTime.UtcNow.AddDays(-olderDays) : null,
            }, progress, ct);
        }
        finally
        {
            EndProgress(args);
        }

        if (WantsJson(args))
        {
            WriteJson(files.Select(f => new { f.Path, size = f.Size, modified = f.LastModifiedUtc.ToLocalTime(), kind = f.Kind, f.IsProtected }));
            return Ok;
        }
        if (files.Count == 0)
        {
            Out.WriteLine($"No files larger than {ByteSize.Format(min)}.");
            return Ok;
        }
        Out.Write(Table(files.Select(f => new[] { ByteSize.Format(f.Size), f.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd"), f.Path + (f.IsProtected ? "  (protected)" : string.Empty) }), true, false, false));
        Out.WriteLine($"{files.Count:N0} files, {ByteSize.Format(files.Sum(f => f.Size))} in total.");
        return Ok;
    }

    private async Task<int> DuplicatesAsync(CliArgs args, CancellationToken ct)
    {
        var top = args.GetInt("top", 20, 1, 10000);
        var min = args.GetSize("min", ByteSize.MB);
        var roots = ResolvePaths(args);
        var progress = new SyncProgress<DuplicateScanProgress>(p => Progress(args, $"{p.Phase} {p.Percent:0}%  {p.CurrentPath}"));
        IReadOnlyList<DuplicateGroup> groups;
        try
        {
            groups = await Get<IDuplicateFinderService>().FindAsync(new DuplicateScanOptions
            {
                Roots = roots,
                MinimumSize = min,
                IncludeHidden = args.Flag("hidden"),
            }, progress, ct);
        }
        finally
        {
            EndProgress(args);
        }

        var wasted = groups.Sum(g => g.WastedBytes);
        if (WantsJson(args))
        {
            WriteJson(new { groups = groups.Count, wastedBytes = wasted, top = groups.Take(top).Select(g => new { g.Hash, g.FileSize, g.WastedBytes, files = g.Files.Select(f => f.Path) }) });
            return Ok;
        }
        if (groups.Count == 0)
        {
            Out.WriteLine("No duplicates found.");
            return Ok;
        }
        foreach (var g in groups.Take(top))
        {
            Out.WriteLine($"{ByteSize.Format(g.WastedBytes)} wasted · {g.Files.Count} copies of {ByteSize.Format(g.FileSize)}");
            foreach (var f in g.Files) Out.WriteLine($"    {f.Path}");
        }
        Out.WriteLine();
        Out.WriteLine($"{groups.Count:N0} groups, {ByteSize.Format(wasted)} could be reclaimed. Open the Duplicates page in the app to choose which copies to remove.");
        return Ok;
    }

    private async Task<int> AppsAsync(CliArgs args, CancellationToken ct)
    {
        var top = args.GetInt("top", 30, 1, 10000);
        var apps = (await Get<IInstalledAppsService>().GetAppsAsync(ct)).OrderByDescending(a => a.ReportedBytes).ThenBy(a => a.Name).Take(top).ToList();
        if (WantsJson(args))
        {
            WriteJson(apps.Select(a => new { a.Name, a.Publisher, a.Version, a.InstallDate, sizeBytes = a.ReportedBytes, a.InstallLocation, scope = a.Scope }));
            return Ok;
        }
        if (apps.Count == 0)
        {
            Out.WriteLine("No installed apps found.");
            return Ok;
        }
        Out.Write(Table(apps.Select(a => new[] { a.ReportedBytes > 0 ? ByteSize.Format(a.ReportedBytes) : "?", a.Name, a.Publisher ?? string.Empty }), true, false, false));
        return Ok;
    }

    private async Task<int> RegistryAsync(CliArgs args, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new CliUsageException("The registry check only runs on Windows.");
        var issues = await Get<IRegistryCleanerService>().ScanAsync(ct);
        if (WantsJson(args))
        {
            WriteJson(issues.Select(i => new { kind = i.Kind, i.Title, key = i.FullKey, value = i.ValueName, i.MissingPath, i.RequiresAdmin }));
            return Ok;
        }
        if (issues.Count == 0)
        {
            Out.WriteLine("No invalid registry entries found.");
            return Ok;
        }
        foreach (var group in issues.GroupBy(i => i.Kind))
        {
            Out.WriteLine($"{group.Key} ({group.Count()})");
            foreach (var i in group) Out.WriteLine($"  {i.Title}{(i.MissingPath is null ? "" : $"  ->  {i.MissingPath}")}");
        }
        Out.WriteLine();
        Out.WriteLine($"{issues.Count} entries. Fix them with a backup in the app: Optimize > Registry.");
        return Ok;
    }

    private async Task<int> InsightsAsync(CliArgs args, CancellationToken ct)
    {
        var insights = await Get<IInsightsService>().GetInsightsAsync(ct);
        if (WantsJson(args))
        {
            WriteJson(insights.Select(i => new { i.Id, i.Title, i.Message, severity = i.Severity, bytes = i.Bytes > 0 ? i.Bytes : (long?)null }));
            return Ok;
        }
        if (insights.Count == 0)
        {
            Out.WriteLine("Everything looks good. No suggestions right now.");
            return Ok;
        }
        foreach (var i in insights)
        {
            var mark = i.Severity switch { InsightSeverity.Warning => "!", InsightSeverity.Suggestion => "*", _ => "-" };
            Out.WriteLine($"{mark} {i.Title}");
            Out.WriteLine($"  {i.Message}");
        }
        return Ok;
    }

    // ------------------------------------------------------------------ protection

    private int Protect(CliArgs args)
    {
        var sub = args.Positionals.FirstOrDefault()?.ToLowerInvariant();
        switch (sub)
        {
            case "check":
            {
                var path = args.Positionals.Skip(1).FirstOrDefault() ?? args.Get("path")
                           ?? throw new CliUsageException("Usage: spaceguard protect check <path>");
                var full = Path.GetFullPath(path);
                var isDir = Directory.Exists(full);
                var match = Get<IProtectionService>().Check(full, isDir);
                if (WantsJson(args))
                {
                    WriteJson(new { path = full, match.IsProtected, match.IsSystemCritical, match.Reason });
                }
                else if (match.IsProtected)
                {
                    Out.WriteLine($"Protected: {full}");
                    Out.WriteLine($"  {match.Reason}{(match.IsSystemCritical ? " (system-critical, can't be overridden)" : string.Empty)}");
                }
                else
                {
                    Out.WriteLine($"Not protected: {full}");
                }
                // Exit code makes it scriptable: 0 = protected, 1 = not protected.
                return match.IsProtected ? Ok : Failed;
            }
            case "list":
            {
                var s = Get<ISettingsService>().Current;
                if (WantsJson(args))
                {
                    WriteJson(new { rules = s.ProtectedRules, neverClean = s.NeverClean });
                    return Ok;
                }
                Out.Write(Table(new[] { new[] { "Type", "Rule", "" } }
                    .Concat(s.ProtectedRules.Select(r => new[] { r.Type.ToString(), r.Value, r.IsEnabled ? string.Empty : "(off)" }))));
                if (s.NeverClean.Count > 0)
                {
                    Out.WriteLine();
                    Out.WriteLine("Never clean:");
                    foreach (var p in s.NeverClean) Out.WriteLine($"  {p}");
                }
                return Ok;
            }
            default:
                throw new CliUsageException("Usage: spaceguard protect check <path> | spaceguard protect list");
        }
    }
}

/// <summary>Synchronous IProgress (Progress&lt;T&gt; posts to the thread pool, which garbles console output).</summary>
internal sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T> _report;
    private readonly object _gate = new();

    public SyncProgress(Action<T> report) => _report = report;

    public void Report(T value)
    {
        lock (_gate) _report(value);
    }
}
