using System.Diagnostics;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Cleaning;

public interface ICleaningService
{
    /// <summary>
    /// Removes exactly the items given (nothing else). Every path is re-validated against the
    /// protection rules right before deletion. Locked files are skipped, never forced.
    /// </summary>
    Task<CleanResult> CleanAsync(IReadOnlyList<ScanItem> items, CleanOptions options, IProgress<CleanProgress>? progress, CancellationToken ct);
}

public sealed class CleaningService : ICleaningService
{
    private readonly IProtectionService _protection;
    private readonly ISystemActionService _system;
    private readonly ILogService _log;

    public CleaningService(IProtectionService protection, ISystemActionService system, ILogService log)
    {
        _protection = protection;
        _system = system;
        _log = log;
    }

    /// <summary>Folders younger than this are never pruned from temp roots (another program may have just created them).</summary>
    internal TimeSpan PruneMinimumAge { get; init; } = TimeSpan.FromMinutes(30);

    public Task<CleanResult> CleanAsync(IReadOnlyList<ScanItem> items, CleanOptions options, IProgress<CleanProgress>? progress, CancellationToken ct) =>
        Task.Run(() => CleanCoreAsync(items, options, progress, ct), CancellationToken.None);

    private async Task<CleanResult> CleanCoreAsync(IReadOnlyList<ScanItem> items, CleanOptions options, IProgress<CleanProgress>? progress, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var outcomes = new List<ItemOutcome>(items.Count);
        var throttle = new ProgressThrottle(TimeSpan.FromMilliseconds(70));
        long freed = 0;
        var cancelled = false;
        _log.Info($"Clean started: {items.Count} items, mode {options.Mode}, dry run {options.DryRun}.");

        for (var i = 0; i < items.Count; i++)
        {
            if (ct.IsCancellationRequested) { cancelled = true; break; }
            var item = items[i];
            ItemOutcome outcome;
            try
            {
                outcome = await ProcessAsync(item, options, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                break;
            }
            catch (Exception ex)
            {
                outcome = new ItemOutcome(item, ItemStatus.Failed, 0, ex.Message);
            }

            outcomes.Add(outcome);
            freed += outcome.FreedBytes;
            if (progress is not null && (throttle.ShouldReport() || i == items.Count - 1))
                progress.Report(new CleanProgress((i + 1) * 100d / items.Count, i + 1, items.Count, freed, item.Path));
        }

        if (!options.DryRun && !cancelled)
        {
            foreach (var root in options.PruneRoots) PruneEmptyDirectories(root, respectAge: true);
        }

        sw.Stop();
        var result = new CleanResult { Outcomes = outcomes, Duration = sw.Elapsed, DryRun = options.DryRun, WasCancelled = cancelled };
        _log.Info($"Clean finished: removed {result.RemovedCount}, failed {result.FailedCount}, skipped {result.SkippedCount}, freed {result.FreedBytes} bytes{(cancelled ? " (cancelled)" : string.Empty)}.");
        return result;
    }

    private async Task<ItemOutcome> ProcessAsync(ScanItem item, CleanOptions options, CancellationToken ct)
    {
        switch (item.Action)
        {
            case ItemActionKind.InfoOnly:
                return new ItemOutcome(item, ItemStatus.Skipped, 0, "Informational item");

            case ItemActionKind.DeleteFile:
            {
                var guard = _protection.Check(item.Path);
                if (guard.IsProtected) return new ItemOutcome(item, ItemStatus.Skipped, 0, guard.Reason);
                return DeleteFile(item, item.Path, options);
            }

            case ItemActionKind.DeleteDirectory:
            {
                var guard = _protection.Check(item.Path, isDirectory: true);
                if (guard.IsProtected) return new ItemOutcome(item, ItemStatus.Skipped, 0, guard.Reason);
                return DeleteDirectory(item, options, ct);
            }

            case ItemActionKind.RecycleBinEntry:
                return DeleteRecycleBinEntry(item, options);

            case ItemActionKind.DriverPackage:
            {
                if (string.IsNullOrEmpty(item.ActionArgument)) return new ItemOutcome(item, ItemStatus.Skipped, 0, "Not removable");
                if (options.DryRun) return new ItemOutcome(item, ItemStatus.Simulated, item.Size);
                var r = await _system.DeleteDriverPackageAsync(item.ActionArgument, ct).ConfigureAwait(false);
                return r.Success
                    ? new ItemOutcome(item, ItemStatus.Removed, item.Size)
                    : new ItemOutcome(item, ItemStatus.Failed, 0, "Windows kept this driver (it may be in use).");
            }

            case ItemActionKind.DisableHibernation:
            {
                if (options.DryRun) return new ItemOutcome(item, ItemStatus.Simulated, item.Size);
                var r = await _system.DisableHibernationAsync(ct).ConfigureAwait(false);
                return r.Success
                    ? new ItemOutcome(item, ItemStatus.Removed, item.Size)
                    : new ItemOutcome(item, ItemStatus.Failed, 0, string.IsNullOrWhiteSpace(r.Error) ? "powercfg failed (administrator rights required)." : r.Error.Trim());
            }

            case ItemActionKind.DeleteOldRestorePoints:
            {
                if (options.DryRun) return new ItemOutcome(item, ItemStatus.Simulated, item.Size);
                var (deleted, error) = await _system.DeleteOldRestorePointsAsync(ct).ConfigureAwait(false);
                return error is null
                    ? new ItemOutcome(item, ItemStatus.Removed, deleted > 0 ? item.Size : 0, $"{deleted} restore points removed")
                    : new ItemOutcome(item, ItemStatus.Failed, 0, error);
            }

            default:
                return new ItemOutcome(item, ItemStatus.Skipped, 0, "Unsupported action");
        }
    }

    private ItemOutcome DeleteFile(ScanItem item, string path, CleanOptions options)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) return new ItemOutcome(item, ItemStatus.Removed, 0, "Already gone");
        var length = fi.Length;
        if (options.DryRun) return new ItemOutcome(item, ItemStatus.Simulated, length);

        try
        {
            switch (options.Mode)
            {
                case DeleteMode.RecycleBin:
                    RecycleBinNative.SendToRecycleBin(path);
                    break;
                case DeleteMode.MoveToFolder:
                    MoveToReview(path, options.MoveDestination);
                    break;
                default:
                    if ((fi.Attributes & FileAttributes.ReadOnly) != 0) fi.Attributes &= ~FileAttributes.ReadOnly;
                    fi.Delete();
                    break;
            }
            return new ItemOutcome(item, ItemStatus.Removed, length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return new ItemOutcome(item, ItemStatus.Failed, 0, Friendly(ex));
        }
    }

    /// <summary>Deletes a tree file by file so protected descendants survive, then removes now-empty folders bottom-up.</summary>
    private ItemOutcome DeleteDirectory(ScanItem item, CleanOptions options, CancellationToken ct)
    {
        if (!Directory.Exists(item.Path)) return new ItemOutcome(item, ItemStatus.Removed, 0, "Already gone");

        long freed = 0;
        var failures = 0;
        string? firstError = null;
        foreach (var file in FastFileEnumerator.EnumerateFiles(item.Path, true, _protection.ShouldRecurse, null, ct))
        {
            if (_protection.Check(file.Path).IsProtected) { failures++; continue; }
            if (options.DryRun) { freed += file.Length; continue; }
            try
            {
                var attrs = file.Attributes;
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(file.Path, attrs & ~FileAttributes.ReadOnly);
                if (options.Mode == DeleteMode.RecycleBin) RecycleBinNative.SendToRecycleBin(file.Path);
                else if (options.Mode == DeleteMode.MoveToFolder) MoveToReview(file.Path, options.MoveDestination);
                else File.Delete(file.Path);
                freed += file.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                failures++;
                firstError ??= Friendly(ex);
            }
        }

        if (options.DryRun) return new ItemOutcome(item, ItemStatus.Simulated, freed);

        // The user explicitly selected this folder, so no age guard here.
        PruneEmptyDirectories(item.Path, respectAge: false);
        TryDeleteEmptyDirectory(item.Path, respectAge: false);

        if (!Directory.Exists(item.Path)) return new ItemOutcome(item, ItemStatus.Removed, freed);
        return freed > 0
            ? new ItemOutcome(item, ItemStatus.Removed, freed, $"Partially cleaned; {failures} files were in use or protected")
            : new ItemOutcome(item, ItemStatus.Failed, 0, firstError ?? "Files are in use or protected");
    }

    private ItemOutcome DeleteRecycleBinEntry(ScanItem item, CleanOptions options)
    {
        // Sanity: only ever operate inside a $Recycle.Bin folder.
        if (!item.Path.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase))
            return new ItemOutcome(item, ItemStatus.Skipped, 0, "Not a Recycle Bin entry");
        var critical = _protection.CheckCritical(item.Path);
        if (critical.IsProtected) return new ItemOutcome(item, ItemStatus.Skipped, 0, critical.Reason);
        if (options.DryRun) return new ItemOutcome(item, ItemStatus.Simulated, item.Size);

        try
        {
            if (Directory.Exists(item.Path))
            {
                foreach (var f in FastFileEnumerator.EnumerateFiles(item.Path))
                    if ((f.Attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(f.Path, f.Attributes & ~FileAttributes.ReadOnly);
                Directory.Delete(item.Path, recursive: true);
            }
            else if (File.Exists(item.Path))
            {
                File.SetAttributes(item.Path, FileAttributes.Normal);
                File.Delete(item.Path);
            }

            foreach (var companion in item.CompanionPaths)
                if (File.Exists(companion)) File.Delete(companion);
            return new ItemOutcome(item, ItemStatus.Removed, item.Size);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ItemOutcome(item, ItemStatus.Failed, 0, Friendly(ex));
        }
    }

    private static void MoveToReview(string path, string? destinationRoot)
    {
        if (string.IsNullOrWhiteSpace(destinationRoot)) throw new IOException("No review folder configured.");
        var root = PathUtil.GetRoot(path);
        var relative = path[root.Length..];
        var driveFolder = root.Length >= 1 && char.IsLetter(root[0]) ? root[0] + "_drive" : "other";
        var target = Path.Combine(destinationRoot, driveFolder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (File.Exists(target))
        {
            var dir = Path.GetDirectoryName(target)!;
            var name = Path.GetFileNameWithoutExtension(target);
            var ext = Path.GetExtension(target);
            var n = 1;
            do target = Path.Combine(dir, $"{name} ({n++}){ext}"); while (File.Exists(target));
        }
        File.Move(path, target);
    }

    /// <summary>Removes empty subfolders under <paramref name="root"/> (never the root itself).</summary>
    internal void PruneEmptyDirectories(string root, bool respectAge)
    {
        if (!Directory.Exists(root)) return;
        List<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories(root, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }).ToList();
        }
        catch
        {
            return;
        }

        foreach (var dir in dirs.OrderByDescending(d => d.Length))
        {
            if (_protection.Check(dir, isDirectory: true).IsProtected) continue;
            TryDeleteEmptyDirectory(dir, respectAge);
        }
    }

    private void TryDeleteEmptyDirectory(string dir, bool respectAge)
    {
        try
        {
            if (_protection.Check(dir, isDirectory: true).IsProtected) return;
            if (!Directory.Exists(dir)) return;
            // Leave folders another program just created alone.
            if (respectAge && Directory.GetCreationTimeUtc(dir) > DateTime.UtcNow - PruneMinimumAge) return;
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir, recursive: false);
        }
        catch
        {
            // in use / access denied: leave it.
        }
    }

    private static string Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "Access denied (administrator rights may be required)",
        IOException io when io.HResult == unchecked((int)0x80070020) => "In use by another program",
        _ => ex.Message,
    };
}
