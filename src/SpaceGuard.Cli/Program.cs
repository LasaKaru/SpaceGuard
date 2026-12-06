using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.Cli;
using SpaceGuard.Core;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // First Ctrl+C cancels the running operation gracefully; a second one terminates.
    if (cts.IsCancellationRequested) return;
    e.Cancel = true;
    cts.Cancel();
    Console.Error.WriteLine("Cancelling…");
};

var services = new ServiceCollection().AddSpaceGuardCore().BuildServiceProvider();
var app = new CliApp(services, CliConsole.System());
return await app.RunAsync(args, cts.Token);
