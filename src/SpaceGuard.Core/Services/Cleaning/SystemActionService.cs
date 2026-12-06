using System.Diagnostics;
using System.Management;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Cleaning;

public interface ISystemActionService
{
    Task<ProcessResult> DeleteDriverPackageAsync(string oemInf, CancellationToken ct);
    Task<ProcessResult> DisableHibernationAsync(CancellationToken ct);
    Task<(int Deleted, string? Error)> DeleteOldRestorePointsAsync(CancellationToken ct);
    void OpenInExplorer(string path);
    void OpenUri(string uri);
    void LaunchDiskCleanup();
}

public sealed class SystemActionService : ISystemActionService
{
    private readonly ILogService _log;

    public SystemActionService(ILogService log) => _log = log;

    public Task<ProcessResult> DeleteDriverPackageAsync(string oemInf, CancellationToken ct)
    {
        // Defensive: only ever pass a published oemNN.inf name to pnputil, and never /force.
        if (!System.Text.RegularExpressions.Regex.IsMatch(oemInf, @"^oem\d+\.inf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return Task.FromResult(new ProcessResult(-1, string.Empty, "Invalid driver package name."));
        _log.Info($"pnputil /delete-driver {oemInf}");
        return ProcessRunner.RunAsync(ProcessRunner.SystemTool("pnputil.exe"), $"/delete-driver {oemInf}", TimeSpan.FromMinutes(2), ct);
    }

    public Task<ProcessResult> DisableHibernationAsync(CancellationToken ct)
    {
        _log.Info("powercfg /hibernate off");
        return ProcessRunner.RunAsync(ProcessRunner.SystemTool("powercfg.exe"), "/hibernate off", TimeSpan.FromMinutes(1), ct);
    }

    public Task<(int Deleted, string? Error)> DeleteOldRestorePointsAsync(CancellationToken ct) => Task.Run<(int, string?)>(() =>
    {
        try
        {
            var shadows = new List<(ManagementObject Obj, DateTime Created)>();
            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_ShadowCopy");
            foreach (ManagementObject mo in searcher.Get())
            {
                var created = mo["InstallDate"] is string s ? ManagementDateTimeConverter.ToDateTime(s) : DateTime.MinValue;
                shadows.Add((mo, created));
            }

            var deleted = 0;
            // Always keep the newest.
            foreach (var (obj, _) in shadows.OrderByDescending(s => s.Created).Skip(1))
            {
                ct.ThrowIfCancellationRequested();
                obj.Delete();
                deleted++;
            }

            foreach (var (obj, _) in shadows) obj.Dispose();
            _log.Info($"Deleted {deleted} older restore points.");
            return (deleted, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error("Deleting restore points failed.", ex);
            return (0, ex.Message);
        }
    }, ct);

    public void OpenInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            else
            {
                var parent = PathUtil.GetDirectory(path);
                if (Directory.Exists(parent)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"Could not open Explorer for {path}: {ex.Message}");
        }
    }

    public void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { _log.Warn($"Could not open {uri}: {ex.Message}"); }
    }

    public void LaunchDiskCleanup()
    {
        try { Process.Start(new ProcessStartInfo(ProcessRunner.SystemTool("cleanmgr.exe")) { UseShellExecute = true }); }
        catch (Exception ex) { _log.Warn($"Could not launch Disk Cleanup: {ex.Message}"); }
    }
}
