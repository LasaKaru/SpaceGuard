using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Duplicates;

/// <summary>
/// Remembers file hashes between duplicate scans. An entry is only reused when the path, size and
/// last-write time all match, so a changed file is always hashed again. Hashes are only a speed-up:
/// the cache never decides on its own that two files are equal without a matching full hash.
/// </summary>
public interface IFileHashCache
{
    bool TryGetQuick(string path, long size, DateTime lastWriteUtc, out ulong hash);
    bool TryGetFull(string path, long size, DateTime lastWriteUtc, out UInt128 hash);
    void SetQuick(string path, long size, DateTime lastWriteUtc, ulong hash);
    void SetFull(string path, long size, DateTime lastWriteUtc, UInt128 hash);
    int Count { get; }
    void Save();
    void Clear();
}

public sealed class FileHashCache : IFileHashCache
{
    internal const int MaxEntries = 250_000;
    internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(120);

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly ConcurrentDictionary<string, Entry> _entries = new(PathUtil.Comparer);
    private readonly string _file;
    private readonly ILogService _log;
    private readonly Func<DateTime> _clock;
    private readonly object _saveGate = new();
    private int _dirty;

    public FileHashCache(ISettingsService settings, ILogService log)
        : this(Path.Combine(settings.DataFolder, "hash-cache.json"), log, () => DateTime.UtcNow)
    {
    }

    internal FileHashCache(string file, ILogService log, Func<DateTime> clock)
    {
        _file = file;
        _log = log;
        _clock = clock;
        Load();
    }

    public int Count => _entries.Count;

    public bool TryGetQuick(string path, long size, DateTime lastWriteUtc, out ulong hash)
    {
        hash = 0;
        if (!TryGet(path, size, lastWriteUtc, out var e) || e.Quick is null) return false;
        hash = e.Quick.Value;
        return true;
    }

    public bool TryGetFull(string path, long size, DateTime lastWriteUtc, out UInt128 hash)
    {
        hash = default;
        if (!TryGet(path, size, lastWriteUtc, out var e) || e.Full is null) return false;
        return UInt128.TryParse(e.Full, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hash);
    }

    public void SetQuick(string path, long size, DateTime lastWriteUtc, ulong hash) =>
        Upsert(path, size, lastWriteUtc, e => e with { Quick = hash });

    public void SetFull(string path, long size, DateTime lastWriteUtc, UInt128 hash) =>
        Upsert(path, size, lastWriteUtc, e => e with { Full = hash.ToString("X32", CultureInfo.InvariantCulture) });

    private bool TryGet(string path, long size, DateTime lastWriteUtc, out Entry entry)
    {
        if (!_entries.TryGetValue(path, out entry!)) return false;
        if (entry.Size != size || entry.Ticks != lastWriteUtc.Ticks) return false;
        var today = Today();
        if (entry.Seen != today)
        {
            entry = entry with { Seen = today };
            _entries[path] = entry;
            Interlocked.Exchange(ref _dirty, 1);
        }
        return true;
    }

    private void Upsert(string path, long size, DateTime lastWriteUtc, Func<Entry, Entry> change)
    {
        var fresh = new Entry(size, lastWriteUtc.Ticks, null, null, Today());
        _entries.AddOrUpdate(path,
            _ => change(fresh),
            (_, old) => change(old.Size == size && old.Ticks == lastWriteUtc.Ticks ? old with { Seen = fresh.Seen } : fresh));
        Interlocked.Exchange(ref _dirty, 1);
    }

    private int Today() => (int)(_clock().Date - DateTime.UnixEpoch).TotalDays;

    public void Clear()
    {
        _entries.Clear();
        Interlocked.Exchange(ref _dirty, 1);
        Save();
    }

    public void Save()
    {
        if (Interlocked.Exchange(ref _dirty, 0) == 0) return;
        lock (_saveGate)
        {
            try
            {
                Prune();
                var list = _entries.Select(kv => new StoredEntry(kv.Key, kv.Value.Size, kv.Value.Ticks, kv.Value.Quick, kv.Value.Full, kv.Value.Seen)).ToList();
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                var temp = _file + ".tmp";
                using (var stream = File.Create(temp))
                    JsonSerializer.Serialize(stream, list, Options);
                File.Move(temp, _file, overwrite: true);
            }
            catch (Exception ex)
            {
                _log.Warn($"Couldn't save the duplicate hash cache: {ex.Message}");
            }
        }
    }

    /// <summary>Drops entries not used recently and keeps the cache under <see cref="MaxEntries"/>.</summary>
    internal void Prune()
    {
        var oldest = Today() - (int)MaxAge.TotalDays;
        foreach (var kv in _entries.Where(kv => kv.Value.Seen < oldest).ToList()) _entries.TryRemove(kv.Key, out _);

        var excess = _entries.Count - MaxEntries;
        if (excess <= 0) return;
        foreach (var kv in _entries.OrderBy(kv => kv.Value.Seen).Take(excess).ToList()) _entries.TryRemove(kv.Key, out _);
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            using var stream = File.OpenRead(_file);
            var list = JsonSerializer.Deserialize<List<StoredEntry>>(stream, Options);
            if (list is null) return;
            foreach (var e in list)
                if (!string.IsNullOrEmpty(e.P)) _entries[e.P] = new Entry(e.S, e.T, e.Q, e.H, e.D);
        }
        catch (Exception ex)
        {
            _log.Warn($"Ignoring unreadable duplicate hash cache: {ex.Message}");
            _entries.Clear();
        }
    }

    private sealed record Entry(long Size, long Ticks, ulong? Quick, string? Full, int Seen);

    // Short property names keep the file small (it can hold many thousands of entries).
    internal sealed record StoredEntry(string P, long S, long T, ulong? Q, string? H, int D);
}
