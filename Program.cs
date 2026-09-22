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

// Register MCP Server with TwinCAT Tools over Stdio Transport
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<TwinCatAdsTools>()
    .WithTools<TwinCatAiTools>()
    .WithTools<TwinCatPlcCodeTools>();

var app = builder.Build();

await app.RunAsync();
