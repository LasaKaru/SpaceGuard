using SpaceGuard.Core.Utilities;

namespace SpaceGuard.ViewModels.Infrastructure;

public static class Format
{
    public static string Size(long bytes) => ByteSize.Format(bytes);

    public static string Relative(DateTime? when)
    {
        if (when is null) return "Never";
        var span = DateTime.Now - when.Value;
        if (span.TotalSeconds < 60) return "Just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} h ago";
        if (span.TotalDays < 2) return "Yesterday";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} days ago";
        return when.Value.ToString("d");
    }

    public static string Duration(TimeSpan span) =>
        span.TotalSeconds < 1 ? "under a second"
        : span.TotalSeconds < 60 ? $"{span.TotalSeconds:0.#} s"
        : $"{(int)span.TotalMinutes} min {span.Seconds} s";

    public static string Plural(int count, string singular, string? plural = null) =>
        $"{count:N0} {(count == 1 ? singular : plural ?? singular + "s")}";
}
