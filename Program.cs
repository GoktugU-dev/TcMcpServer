using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using TcMcpServer.Services;
using TcMcpServer.Tools;

var builder = Host.CreateApplicationBuilder(args);

// Ensure stdout is NEVER polluted with logs (critical for MCP JSON-RPC stdio protocol)
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

// Register Core TwinCAT & Automation Services
builder.Services.AddSingleton<ITwinCatAdsService, TwinCatAdsService>();
builder.Services.AddSingleton<ITwinCatAiService, TwinCatAiService>();
builder.Services.AddSingleton<ITwinCatPlcCodeService, TwinCatPlcCodeService>();
builder.Services.AddSingleton<ITwinCatAdvancedService, TwinCatAdvancedService>();

// Register MCP Server with TwinCAT Tools over Stdio Transport
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<TwinCatAdsTools>()
    .WithTools<TwinCatAiTools>()
    .WithTools<TwinCatPlcCodeTools>()
    .WithTools<TwinCatAdvancedTools>();

var app = builder.Build();

if (args.Length > 0 && args[0].Equals("--build", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
{
    var aiService = app.Services.GetRequiredService<ITwinCatAiService>();
    bool rebuild = args.Any(a => a.Equals("--rebuild", StringComparison.OrdinalIgnoreCase));
    var result = await aiService.BuildSolutionAsync(args[1], rebuild: rebuild);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    return;
}

if (args.Length > 0 && args[0].Equals("--open", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
{
    var aiService = app.Services.GetRequiredService<ITwinCatAiService>();
    bool visible = args.Any(a => a.Equals("--visible", StringComparison.OrdinalIgnoreCase));
    var result = await aiService.OpenSolutionAsync(args[1], visible: visible);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    return;
}

await app.RunAsync();
