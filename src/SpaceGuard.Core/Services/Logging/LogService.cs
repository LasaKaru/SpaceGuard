namespace SpaceGuard.Core.Services.Logging;

public interface ILogService
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
    string LogFolder { get; }
}

/// <summary>Minimal thread-safe daily rolling file logger (%LocalAppData%\SpaceGuard\logs).</summary>
public sealed class FileLogService : ILogService
{
    private readonly object _gate = new();

    public FileLogService(string? folder = null)
    {
        LogFolder = folder ?? Path.Combine(Utilities.KnownPaths.AppDataFolder, "logs");
    }

    public string LogFolder { get; }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private void Write(string level, string message)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(LogFolder);
                var file = Path.Combine(LogFolder, $"spaceguard-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}

public sealed class NullLogService : ILogService
{
    public static readonly NullLogService Instance = new();
    public string LogFolder => string.Empty;
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message, Exception? ex = null) { }
}
