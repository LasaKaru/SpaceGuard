using System.ServiceProcess;
using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Optimization;

public interface IOptimizationService
{
    Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> ApplyAsync(Recommendation recommendation, CancellationToken ct = default);
    Task<(bool Success, string Message)> RevertAsync(Recommendation recommendation, CancellationToken ct = default);
}

/// <summary>
/// Conservative, reversible tweaks only. Every service change remembers the original start type
/// so it can be undone with one click.
/// </summary>
public sealed class OptimizationService : IOptimizationService
{
    private sealed record ServiceTweak(string Name, string Title, string Description, string Target, bool Recommended, RiskLevel Risk);

    private static readonly ServiceTweak[] Services =
    {
        new("Fax", "Fax service", "Only needed if you send or receive faxes from this PC.", "disabled", true, RiskLevel.Safe),
        new("RetailDemo", "Retail Demo service", "Powers the store demo mode on display PCs. Never needed at home or work.", "disabled", true, RiskLevel.Safe),
        new("RemoteRegistry", "Remote Registry", "Lets other computers edit this PC's registry. Disabling it is a recommended security hardening.", "disabled", true, RiskLevel.Safe),
        new("WMPNetworkSvc", "Windows Media Player network sharing", "Shares your media library over the network with Windows Media Player.", "disabled", true, RiskLevel.Safe),
        new("MapsBroker", "Downloaded Maps Manager", "Keeps offline maps up to date. Set to start only when the Maps app needs it.", "demand", true, RiskLevel.Safe),
        new("DiagTrack", "Connected User Experiences and Telemetry", "Sends diagnostic data to Microsoft. Disabling is a privacy preference; some feedback features stop working.", "disabled", false, RiskLevel.Review),
        new("dmwappushservice", "Device Management WAP Push", "Routes device-management push messages. Needed on work PCs managed by Intune/MDM.", "disabled", false, RiskLevel.Review),
        new("lfsvc", "Geolocation service", "Provides location to apps. Disable only if you don't use location features (Maps, Find my device, weather).", "demand", false, RiskLevel.Review),
        new("XblGameSave", "Xbox Live Game Save", "Syncs Xbox game saves. Safe to disable if you don't play Xbox / Game Pass games on PC.", "disabled", false, RiskLevel.Review),
    };

    private const string StorageSenseKey = @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";

    private readonly ISettingsService _settings;
    private readonly ILogService _log;

    public OptimizationService(ISettingsService settings, ILogService log)
    {
        _settings = settings;
        _log = log;
    }

    public Task<IReadOnlyList<Recommendation>> GetRecommendationsAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<Recommendation>>(() =>
    {
        var list = new List<Recommendation>();
        if (!OperatingSystem.IsWindows()) return list;

        list.Add(StorageSenseRecommendation());

        Dictionary<string, ServiceController> installed;
        try
        {
            installed = ServiceController.GetServices().ToDictionary(s => s.ServiceName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _log.Warn($"Could not list services: {ex.Message}");
            installed = new Dictionary<string, ServiceController>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var tweak in Services)
        {
            ct.ThrowIfCancellationRequested();
            if (!installed.TryGetValue(tweak.Name, out var svc))
            {
                continue; // not present on this edition of Windows
            }

            string current;
            try { current = svc.StartType.ToString(); }
            catch { current = "Unknown"; }

            var applied = tweak.Target == "disabled"
                ? current == nameof(ServiceStartMode.Disabled)
                : current is nameof(ServiceStartMode.Manual) or nameof(ServiceStartMode.Disabled);

            list.Add(new Recommendation
            {
                Id = "svc:" + tweak.Name,
                Title = tweak.Title,
                Description = tweak.Description,
                Kind = RecommendationKind.Service,
                Risk = tweak.Risk,
                IsRecommended = tweak.Recommended,
                RequiresAdmin = true,
                State = applied ? RecommendationState.Applied : RecommendationState.NotApplied,
                CurrentValue = current,
                TargetValue = tweak.Target == "disabled" ? "Disabled" : "Manual",
            });
        }

        foreach (var svc in installed.Values) svc.Dispose();
        return list;
    }, ct);

    private static Recommendation StorageSenseRecommendation()
    {
        var enabled = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StorageSenseKey);
            enabled = key?.GetValue("01") is int v && v == 1;
        }
        catch
        {
            // ignored
        }

        return new Recommendation
        {
            Id = "setting:storage-sense",
            Title = "Turn on Storage Sense",
            Description = "Lets Windows automatically remove temporary files and empty the Recycle Bin's oldest items when space runs low.",
            Kind = RecommendationKind.Setting,
            Risk = RiskLevel.Safe,
            IsRecommended = true,
            State = enabled ? RecommendationState.Applied : RecommendationState.NotApplied,
            CurrentValue = enabled ? "On" : "Off",
            TargetValue = "On",
        };
    }

    public async Task<(bool Success, string Message)> ApplyAsync(Recommendation rec, CancellationToken ct = default)
    {
        if (rec.Id == "setting:storage-sense") return SetStorageSense(true);

        if (rec.Id.StartsWith("svc:", StringComparison.Ordinal))
        {
            var name = rec.Id[4..];
            var tweak = Services.FirstOrDefault(s => s.Name == name);
            if (tweak is null) return (false, "Unknown service.");
            if (!ElevationHelper.IsElevated) return (false, "Administrator rights are required to change services.");

            var original = rec.CurrentValue ?? "Manual";
            var result = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("sc.exe"), $"config \"{name}\" start= {tweak.Target}", TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            if (!result.Success) return (false, $"Windows refused the change: {result.Output.Trim()} {result.Error.Trim()}".Trim());

            _settings.Update(s => s.ServiceBackups.TryAdd(name, original));
            _log.Info($"Service {name} start type {original} -> {tweak.Target}.");
            return (true, $"{rec.Title} set to {rec.TargetValue}.");
        }

        return (false, "Unknown recommendation.");
    }

    public async Task<(bool Success, string Message)> RevertAsync(Recommendation rec, CancellationToken ct = default)
    {
        if (rec.Id == "setting:storage-sense") return SetStorageSense(false);

        if (rec.Id.StartsWith("svc:", StringComparison.Ordinal))
        {
            var name = rec.Id[4..];
            if (!ElevationHelper.IsElevated) return (false, "Administrator rights are required to change services.");
            var original = _settings.Current.ServiceBackups.TryGetValue(name, out var o) ? o : "Manual";
            var scMode = original switch
            {
                nameof(ServiceStartMode.Automatic) => "auto",
                nameof(ServiceStartMode.Disabled) => "disabled",
                _ => "demand",
            };
            var result = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("sc.exe"), $"config \"{name}\" start= {scMode}", TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            if (!result.Success) return (false, $"Windows refused the change: {result.Output.Trim()}".Trim());
            _settings.Update(s => s.ServiceBackups.Remove(name));
            return (true, $"{rec.Title} restored to {original}.");
        }

        return (false, "Unknown recommendation.");
    }

    private (bool, string) SetStorageSense(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(StorageSenseKey, writable: true);
            key.SetValue("01", on ? 1 : 0, RegistryValueKind.DWord);
            _log.Info($"Storage Sense {(on ? "enabled" : "disabled")}.");
            return (true, on ? "Storage Sense is on." : "Storage Sense is off.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
