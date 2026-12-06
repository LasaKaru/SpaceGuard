namespace SpaceGuard.Cli;

/// <summary>Console abstraction so commands can be tested without a real terminal.</summary>
public sealed class CliConsole
{
    public required TextWriter Out { get; init; }
    public required TextWriter Error { get; init; }
    public Func<string?> ReadLine { get; init; } = () => null;
    public Func<string?> ReadSecret { get; init; } = () => null;
    /// <summary>False when input is redirected (scripts, CI): prompts are impossible, so confirmation needs --yes.</summary>
    public bool IsInteractive { get; init; }

    public static CliConsole System() => new()
    {
        Out = Console.Out,
        Error = Console.Error,
        ReadLine = Console.ReadLine,
        ReadSecret = ReadHidden,
        IsInteractive = !Console.IsInputRedirected,
    };

    private static string? ReadHidden()
    {
        if (Console.IsInputRedirected) return Console.ReadLine();
        var buffer = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Escape) return null;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0) buffer.Length--;
                continue;
            }
            if (!char.IsControl(key.KeyChar)) buffer.Append(key.KeyChar);
        }
        Console.WriteLine();
        return buffer.ToString();
    }
}
