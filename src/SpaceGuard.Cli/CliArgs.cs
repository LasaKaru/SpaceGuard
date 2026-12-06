using System.Globalization;

namespace SpaceGuard.Cli;

/// <summary>Minimal, dependency-free argument parser: <c>command [sub] [positionals] [--option value] [--flag]</c>.</summary>
public sealed class CliArgs
{
    /// <summary>Options that never take a value.</summary>
    private static readonly HashSet<string> Flags = new(StringComparer.OrdinalIgnoreCase)
    {
        "json", "yes", "dry-run", "deep", "help", "version", "hidden", "no-color", "quiet",
    };

    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.Ordinal)
    {
        ["-y"] = "yes", ["-h"] = "help", ["-?"] = "help", ["-p"] = "path", ["-n"] = "top", ["-d"] = "drive", ["-q"] = "quiet",
    };

    private readonly Dictionary<string, List<string>> _options = new(StringComparer.OrdinalIgnoreCase);

    public string? Command { get; private set; }
    public List<string> Positionals { get; } = new();
    public List<string> Errors { get; } = new();

    public static CliArgs Parse(IReadOnlyList<string> args)
    {
        var result = new CliArgs();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            string? name = null;
            string? inlineValue = null;

            if (a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2)
            {
                name = a[2..];
                var eq = name.IndexOf('=');
                if (eq > 0)
                {
                    inlineValue = name[(eq + 1)..];
                    name = name[..eq];
                }
            }
            else if (ShortNames.TryGetValue(a, out var mapped))
            {
                name = mapped;
            }
            else if (a is "/?")
            {
                name = "help";
            }

            if (name is null)
            {
                if (result.Command is null) result.Command = a.ToLowerInvariant();
                else result.Positionals.Add(a);
                continue;
            }

            if (Flags.Contains(name))
            {
                result.Add(name, inlineValue ?? "true");
                continue;
            }

            var value = inlineValue;
            if (value is null)
            {
                if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    value = args[++i];
                else
                {
                    // Remember the name so unknown options are still reported as unknown.
                    result._options.TryAdd(name, new List<string>());
                    result.Errors.Add($"Option --{name} needs a value.");
                    continue;
                }
            }
            result.Add(name, value);
        }
        return result;
    }

    private void Add(string name, string value)
    {
        if (!_options.TryGetValue(name, out var list)) _options[name] = list = new List<string>();
        list.Add(value);
    }

    public bool Has(string name) => _options.ContainsKey(name);

    public bool Flag(string name) => _options.TryGetValue(name, out var v) && v.Count > 0 && !string.Equals(v[^1], "false", StringComparison.OrdinalIgnoreCase);

    public string? Get(string name) => _options.TryGetValue(name, out var v) && v.Count > 0 ? v[^1] : null;

    /// <summary>All values of a repeatable option; comma-separated values are split too.</summary>
    public IReadOnlyList<string> GetAll(string name) =>
        _options.TryGetValue(name, out var v)
            ? v.SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList()
            : Array.Empty<string>();

    public IEnumerable<string> OptionNames => _options.Keys;

    public int GetInt(string name, int fallback, int min = int.MinValue, int max = int.MaxValue)
    {
        var raw = Get(name);
        if (raw is null) return fallback;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            throw new CliUsageException($"--{name} expects a whole number, got '{raw}'.");
        return Math.Clamp(n, min, max);
    }

    public long GetSize(string name, long fallback)
    {
        var raw = Get(name);
        if (raw is null) return fallback;
        return ParseSize(raw) ?? throw new CliUsageException($"--{name} expects a size such as 500MB or 2GB, got '{raw}'.");
    }

    /// <summary>Parses "500MB", "1.5 GB", "750k", "1024" (bytes). Units are binary (1 KB = 1024 bytes).</summary>
    public static long? ParseSize(string text)
    {
        var s = text.Trim().Replace(" ", string.Empty).ToUpperInvariant();
        if (s.Length == 0) return null;
        var split = s.Length;
        while (split > 0 && char.IsLetter(s[split - 1])) split--;
        var unit = s[split..];
        if (!double.TryParse(s[..split], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0) return null;
        double factor = unit switch
        {
            "" or "B" => 1,
            "K" or "KB" or "KIB" => 1024d,
            "M" or "MB" or "MIB" => 1024d * 1024,
            "G" or "GB" or "GIB" => 1024d * 1024 * 1024,
            "T" or "TB" or "TIB" => 1024d * 1024 * 1024 * 1024,
            _ => -1,
        };
        if (factor < 0) return null;
        var bytes = value * factor;
        return bytes > long.MaxValue ? null : (long)bytes;
    }

    /// <summary>"C", "C:", "c:\" → "C:\". Anything else is returned unchanged.</summary>
    public static string NormalizeDrive(string drive)
    {
        var d = drive.Trim().Trim('"');
        if (d.Length == 1 && char.IsLetter(d[0])) return char.ToUpperInvariant(d[0]) + @":\";
        if (d.Length == 2 && char.IsLetter(d[0]) && d[1] == ':') return char.ToUpperInvariant(d[0]) + @":\";
        if (d.Length == 3 && char.IsLetter(d[0]) && d[1] == ':' && (d[2] == '\\' || d[2] == '/')) return char.ToUpperInvariant(d[0]) + @":\";
        return d;
    }
}

public sealed class CliUsageException : Exception
{
    public CliUsageException(string message) : base(message) { }
}
