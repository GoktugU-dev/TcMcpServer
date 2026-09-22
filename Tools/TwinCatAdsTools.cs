using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using TcMcpServer.Services;

namespace TcMcpServer.Tools;

[McpServerToolType]
public class TwinCatAdsTools
{
    private readonly ITwinCatAdsService _adsService;

    public TwinCatAdsTools(ITwinCatAdsService adsService)
    {
        _adsService = adsService;
    }

    [McpServerTool]
    [Description("Get the current TwinCAT ADS and device state (e.g. Run, Stop, Config). Default port 851 is PLC Runtime 1, port 10000 is System Service.")]
    public async Task<string> AdsGetState(
        [Description("AMS NetId of target system (leave empty or null for Local '127.0.0.1.1.1')")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1, 10000 for TwinCAT System Service)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.GetStateAsync(amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Switch TwinCAT ADS State (e.g. 'Run', 'Stop', 'Config', 'Reset'). To restart TwinCAT, use targetState='Reset' or switch to Config and then Run.")]
    public async Task<string> AdsSetState(
        [Description("Target ADS State: 'Run', 'Stop', 'Config', or 'Reset'")] string targetState,
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1, 10000 for TwinCAT System Service)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.SetStateAsync(targetState, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Read value and data type of any TwinCAT PLC symbol (e.g., 'MAIN.bStart', 'GVL_HMI.stMotor.nSpeed').")]
    public async Task<string> AdsReadSymbol(
        [Description("Full symbol instance path in PLC (e.g., 'MAIN.bStart', 'GVL.nCounter')")] string symbolName,
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.ReadSymbolAsync(symbolName, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Write a value to a TwinCAT PLC symbol (e.g., set boolean, integer, float, string, or struct).")]
    public async Task<string> AdsWriteSymbol(
        [Description("Full symbol instance path in PLC (e.g., 'MAIN.bStart')")] string symbolName,
        [Description("Value to write (bool, number, string, or JSON object)")] object value,
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.WriteSymbolAsync(symbolName, value, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Browse symbols and data types available in the TwinCAT PLC runtime.")]
    public async Task<string> AdsBrowseSymbols(
        [Description("Optional substring filter to match symbol names (e.g., 'MAIN', 'GVL', 'Motor')")] string? filter = null,
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.BrowseSymbolsAsync(filter, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }
}
