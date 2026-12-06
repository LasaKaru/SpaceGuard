using System.Diagnostics;

namespace SpaceGuard.Core.Utilities;

/// <summary>Limits how often progress is pushed to the UI thread (keeps the dispatcher responsive).</summary>
public sealed class ProgressThrottle
{
    private readonly long _intervalTicks;
    private long _lastTicks;

    public ProgressThrottle(TimeSpan interval)
    {
        _intervalTicks = (long)(interval.TotalSeconds * Stopwatch.Frequency);
        _lastTicks = Stopwatch.GetTimestamp() - _intervalTicks;
    }

    public bool ShouldReport()
    {
        var now = Stopwatch.GetTimestamp();
        var last = Interlocked.Read(ref _lastTicks);
        if (now - last < _intervalTicks) return false;
        return Interlocked.CompareExchange(ref _lastTicks, now, last) == last;
    }
}
