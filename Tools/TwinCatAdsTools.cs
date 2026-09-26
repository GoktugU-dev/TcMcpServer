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
    [Description("Browse symbols and data types available in the TwinCAT PLC runtime, recursively traversing nested structures and POUs.")]
    public async Task<string> AdsBrowseSymbols(
        [Description("Optional substring filter to match symbol names (e.g., 'MAIN', 'GVL', 'Motor')")] string? filter = null,
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        [Description("Maximum depth to traverse nested symbols/structures (default 6)")] int maxDepth = 6,
        [Description("Maximum number of symbols to return (default 1000)")] int limit = 1000,
        CancellationToken ct = default)
    {
        var result = await _adsService.BrowseSymbolsAsync(filter, amsNetId, port, maxDepth, limit, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Start the TwinCAT PLC runtime (switch PLC to Run state without restarting system services).")]
    public async Task<string> PlcStart(
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port of PLC runtime (default 851)")] int port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.PlcStartAsync(amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Stop the TwinCAT PLC runtime (switch PLC to Stop state).")]
    public async Task<string> PlcStop(
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port of PLC runtime (default 851)")] int port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.PlcStopAsync(amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Reset the TwinCAT PLC runtime.")]
    public async Task<string> PlcReset(
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port of PLC runtime (default 851)")] int port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.PlcResetAsync(amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Read values of multiple TwinCAT PLC symbols in a single batch call.")]
    public async Task<string> AdsReadSymbolsMulti(
        [Description("List of full PLC symbol names to read (e.g. ['MAIN.bStart', 'GVL.nCounter'])")] List<string> symbolNames,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.ReadSymbolsMultiAsync(symbolNames, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Write multiple values to TwinCAT PLC symbols in a single batch call.")]
    public async Task<string> AdsWriteSymbolsMulti(
        [Description("Dictionary mapping PLC symbol names to their values (e.g. {'MAIN.bStart': true, 'MAIN.nSpeed': 100})")] Dictionary<string, object> symbolValues,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.WriteSymbolsMultiAsync(symbolValues, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Read real-time status of an NC motion axis (ActPos, SetPos, ActVelo, PosDiff, ErrorID) via ADS Port 500.")]
    public async Task<string> NcGetAxisState(
        [Description("Numeric NC axis ID (1, 2, ...)")] int axisId = 1,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.NcGetAxisStateAsync(axisId, amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Trigger a software reset on an NC motion axis via ADS Port 500 to clear errors.")]
    public async Task<string> NcResetAxis(
        [Description("Numeric NC axis ID (1, 2, ...)")] int axisId = 1,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.NcResetAxisAsync(axisId, amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Read a CANopen-over-EtherCAT (CoE) SDO object parameter from an EtherCAT slave device via ADS.")]
    public async Task<string> AdsReadCoeSdo(
        [Description("SDO 16-bit object index (e.g. 0x1018 or 4120)")] int index,
        [Description("SDO 8-bit sub-index (e.g. 1)")] int subIndex,
        [Description("Data length in bytes (default 4)")] int length = 4,
        [Description("AMS NetId of EtherCAT Master or target (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 65535 / 0xFFFF for EtherCAT Master)")] int port = 0xFFFF,
        CancellationToken ct = default)
    {
        var result = await _adsService.ReadCoeSdoAsync(index, subIndex, length, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Write a CANopen-over-EtherCAT (CoE) SDO object parameter to an EtherCAT slave device via ADS.")]
    public async Task<string> AdsWriteCoeSdo(
        [Description("SDO 16-bit object index (e.g. 0x6060)")] int index,
        [Description("SDO 8-bit sub-index (e.g. 0)")] int subIndex,
        [Description("Hex data string to write (e.g. '03' or '01 02')")] string dataHex,
        [Description("AMS NetId of EtherCAT Master or target (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 65535 / 0xFFFF for EtherCAT Master)")] int port = 0xFFFF,
        CancellationToken ct = default)
    {
        var result = await _adsService.WriteCoeSdoAsync(index, subIndex, dataHex, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Read TwinCAT runtime system info (Version, Build, DeviceName, OS, CPU cores, Memory) via ADS Port 10000.")]
    public async Task<string> TwinCatGetSystemInfo(
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.GetSystemInfoAsync(amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Inspect TwinCAT 3 licenses (TC1200, TF5000, etc.), expiration dates, and remaining trial days to prevent sudden runtime halt.")]
    public async Task<string> TwinCatGetLicenses(
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.GetLicensesAsync(amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Query active alarms and events from TwinCAT EventLogger (Severity, Message, Timestamp, Source).")]
    public async Task<string> EventLoggerGetActiveAlarms(
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 10000 for System Service / 851 for PLC runtime)")] int port = 10000,
        CancellationToken ct = default)
    {
        var result = await _adsService.GetActiveAlarmsAsync(amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Acknowledge / confirm an active alarm in TwinCAT EventLogger or trigger alarm reset in PLC.")]
    public async Task<string> EventLoggerConfirmAlarm(
        [Description("Unique Event ID / Alarm ID to confirm")] uint eventId,
        [Description("Optional Event Class name")] string? eventClass = null,
        [Description("AMS NetId of target system (leave empty or null for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 10000)")] int port = 10000,
        CancellationToken ct = default)
    {
        var result = await _adsService.ConfirmAlarmAsync(eventId, eventClass, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Enable or disable an NC motion axis (Controller Enable & Feed Enables) via ADS Port 500.")]
    public async Task<string> NcEnableAxis(
        [Description("Numeric NC axis ID (1, 2, ...)")] int axisId = 1,
        [Description("Whether to enable (true) or disable (false) the axis")] bool enable = true,
        [Description("Axis velocity override percentage (0.0 to 100.0, default 100.0)")] double overridePercent = 100.0,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.NcEnableAxisAsync(axisId, enable, overridePercent, amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Trigger manual Jog motion on an NC axis in positive (+1) or negative (-1) direction via ADS Port 500.")]
    public async Task<string> NcJogAxis(
        [Description("Numeric NC axis ID (1, 2, ...)")] int axisId = 1,
        [Description("Direction: +1 for positive, -1 for negative")] int direction = 1,
        [Description("Jog velocity in mm/s or deg/s (default 10.0)")] double velocity = 10.0,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.NcJogAxisAsync(axisId, direction, velocity, amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Halt / stop an NC motion axis with specified deceleration via ADS Port 500.")]
    public async Task<string> NcHaltAxis(
        [Description("Numeric NC axis ID (1, 2, ...)")] int axisId = 1,
        [Description("Deceleration in mm/s² or deg/s² (default 1000.0)")] double deceleration = 1000.0,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        CancellationToken ct = default)
    {
        var result = await _adsService.NcHaltAxisAsync(axisId, deceleration, amsNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Capture an instant diagnostic snapshot of specified PLC symbols and optionally save as a JSON black-box report.")]
    public async Task<string> AdsSnapshotSymbols(
        [Description("List of PLC symbol names to capture (e.g. ['MAIN.bError', 'MAIN.nState', 'GVL.fPressure'])")] List<string> symbolNames,
        [Description("Optional file path to save snapshot JSON (e.g. 'diagnostics/snapshot_01.json')")] string? outputPath = null,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.SnapshotSymbolsAsync(symbolNames, outputPath, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Monitor a list of PLC symbols, compare them against an optional baseline dictionary, and report any changed values and deltas.")]
    public async Task<string> AdsWatchSymbols(
        [Description("List of PLC symbol names to watch (e.g. ['MAIN.bState', 'GVL_App.stStepProgress.nActiveStepIndex'])")] List<string> symbolNames,
        [Description("Optional dictionary of previous/baseline symbol values to compute deltas against")] Dictionary<string, object?>? baselineValues = null,
        [Description("AMS NetId of target system (leave empty for Local)")] string? amsNetId = null,
        [Description("ADS Port (default 851 for PLC runtime 1)")] int? port = 851,
        CancellationToken ct = default)
    {
        var result = await _adsService.WatchSymbolsAsync(symbolNames, baselineValues, amsNetId, port, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }
}
