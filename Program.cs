using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using TcMcpServer.Core;
using TcMcpServer.Services;
using TcMcpServer.Tools;

bool build = args.Length > 0 && args[0].Equals("--build", StringComparison.OrdinalIgnoreCase);
bool open = args.Length > 0 && args[0].Equals("--open", StringComparison.OrdinalIgnoreCase);
bool oneShot = build || open;
string optionalFlag = build ? "--rebuild" : "--visible";

if (oneShot && (args.Length < 2 || args.Length > 3 || string.IsNullOrWhiteSpace(args[1]) ||
    args[1].StartsWith("--", StringComparison.Ordinal) ||
    (args.Length == 3 && !args[2].Equals(optionalFlag, StringComparison.OrdinalIgnoreCase))))
{
    Console.Error.WriteLine($"Usage: {(build ? "--build" : "--open")} <solution.sln> [{optionalFlag}]");
    return 2;
}

// The one-shot command and its arguments belong to this executable, not host configuration.
var builder = Host.CreateApplicationBuilder(oneShot ? [] : args);

// Ensure stdout is NEVER polluted with logs (critical for MCP JSON-RPC stdio protocol)
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

// Register Core TwinCAT & Automation Services
RuntimeWriteAccess runtimeWrites;
try
{
    runtimeWrites = oneShot ? new RuntimeWriteAccess() : RuntimeWriteAccess.CreateForMcpSession();
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

builder.Services.AddSingleton(runtimeWrites);
builder.Services.AddSingleton<ITwinCatAiService>(services => new TwinCatAiService(
    services.GetRequiredService<ILogger<TwinCatAiService>>(), runtimeWrites));
builder.Services.AddSingleton<ITwinCatAdsService, TwinCatAdsService>();
builder.Services.AddSingleton<ITwinCatPlcCodeService, TwinCatPlcCodeService>();
builder.Services.AddSingleton<ITwinCatAdvancedService, TwinCatAdvancedService>();

if (oneShot)
{
    using var commandHost = builder.Build();
    var aiService = commandHost.Services.GetRequiredService<ITwinCatAiService>();
    var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
    bool flagEnabled = args.Length == 3;

    if (build)
    {
        var result = await aiService.BuildSolutionAsync(args[1], rebuild: flagEnabled);
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        return result.Success ? 0 : 1;
    }

    var openResult = flagEnabled
        ? await aiService.OpenSolutionForUserAsync(args[1])
        : await aiService.OpenSolutionAsync(args[1]);
    Console.WriteLine(JsonSerializer.Serialize(openResult, jsonOptions));
    return openResult.Success ? 0 : 1;
}

// Register MCP Server with TwinCAT Tools over Stdio Transport
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<TwinCatAdsTools>()
    .WithTools<TwinCatAiTools>()
    .WithTools<TwinCatPlcCodeTools>()
    .WithTools<TwinCatAdvancedTools>()
    .WithRequestFilters(runtimeWrites.AddFilters);

using var parentExit = new CancellationTokenSource();
using var stopWatching = new CancellationTokenSource();
var app = builder.Build();
var parentWatcher = ParentProcessWatcher.WatchParentAsync(parentExit.Cancel, stopWatching.Token);
try
{
    await app.RunAsync(parentExit.Token);
}
catch (OperationCanceledException) when (parentExit.IsCancellationRequested)
{
    // The parent can exit before the host starts.
}
finally
{
    stopWatching.Cancel();
    await parentWatcher;
}
return 0;
