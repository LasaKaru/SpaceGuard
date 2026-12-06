using System.Text.Json;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;

namespace SpaceGuard.Core.Services.Settings;

public interface IHistoryService
{
    IReadOnlyList<HistoryEntry> Entries { get; }
    event EventHandler? Changed;
    void Add(HistoryEntry entry);
    void Clear();
    long TotalFreedBytes { get; }
}

public sealed class JsonHistoryService : IHistoryService
{
    private const int MaxEntries = 500;
    private readonly object _gate = new();
    private readonly string _file;
    private readonly ILogService _log;
    private List<HistoryEntry> _entries;

    public JsonHistoryService(ILogService log, ISettingsService settings)
    {
        _log = log;
        _file = Path.Combine(settings.DataFolder, "history.json");
        _entries = Load();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<HistoryEntry> Entries
    {
        get { lock (_gate) return _entries.OrderByDescending(e => e.Date).ToList(); }
    }

    public long TotalFreedBytes
    {
        get { lock (_gate) return _entries.Where(e => !e.DryRun).Sum(e => e.FreedBytes); }
    }

    private List<HistoryEntry> Load()
    {
        try
        {
            if (File.Exists(_file))
                return JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(_file), JsonSettingsService.JsonOptions) ?? new();
        }
        catch (Exception ex)
        {
            _log.Error("History file was unreadable.", ex);
        }
        return new();
    }

    public void Add(HistoryEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
            if (_entries.Count > MaxEntries)
                _entries = _entries.OrderByDescending(e => e.Date).Take(MaxEntries).ToList();
            Persist();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            Persist();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_entries, JsonSettingsService.JsonOptions));
        }
        catch (Exception ex)
        {
            _log.Error("Failed to save history.", ex);
        }
    }
}
