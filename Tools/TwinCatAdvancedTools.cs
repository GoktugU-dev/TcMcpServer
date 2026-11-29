using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using TcMcpServer.Services;

namespace TcMcpServer.Tools;

[McpServerToolType]
public class TwinCatAdvancedTools
{
    private readonly ITwinCatAdvancedService _advancedService;

    public TwinCatAdvancedTools(ITwinCatAdvancedService advancedService)
    {
        _advancedService = advancedService;
    }

    [McpServerTool(Name = "twincat_get_ether_cat_slave_state")]
    [Description("Get the EtherCAT state (INIT, PREOP, SAFEOP, OP) and active error diagnostics of an EtherCAT slave device via ADS.")]
    public async Task<string> TwinCatGetEtherCatSlaveState(
        [Description("AMS NetId of the EtherCAT Master (e.g. '127.0.0.1.2.1')")] string netId,
        [Description("EtherCAT Slave Address (configured physical address, e.g. 1001)")] int slaveAddress,
        [Description("ADS Port (default is 0xFFFF / 65535 for EtherCAT master)")] int port = 0xFFFF,
        CancellationToken ct = default)
    {
        var result = await _advancedService.GetEtherCatSlaveStateAsync(netId, port, slaveAddress, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_get_ether_cat_slave_crc_counters")]
    [Description("Read EtherCAT slave hardware Port 0-3 CRC error counters to diagnose physical layer cable damage or packet loss.")]
    public async Task<string> TwinCatGetEtherCatSlaveCrcCounters(
        [Description("AMS NetId of the EtherCAT Master (e.g. '127.0.0.1.2.1')")] string netId,
        [Description("EtherCAT Slave Address (configured physical address, e.g. 1001)")] int slaveAddress,
        [Description("ADS Port (default is 0xFFFF / 65535 for EtherCAT master)")] int port = 0xFFFF,
        CancellationToken ct = default)
    {
        var result = await _advancedService.GetEtherCatSlaveCrcCountersAsync(netId, port, slaveAddress, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_get_system_realtime_info")]
    [Description("Read the TwinCAT System Service ADS state and device state on port 10000.")]
    public async Task<string> TwinCatGetSystemRealtimeInfo(
        [Description("Target AMS NetId (e.g. '127.0.0.1.1.1')")] string netId = "127.0.0.1.1.1",
        CancellationToken ct = default)
    {
        var result = await _advancedService.GetSystemRealtimeInfoAsync(netId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_read_safe_signature")]
    [Description("Read saved TwinSAFE project signature (CRC) and target hardware metadata from .splcproj files.")]
    public async Task<string> TwinCatReadSafeSignature(
        [Description("Full path to the TwinCAT solution file (.sln) or directory")] string solutionPath,
        [Description("Optional name of specific TwinSAFE project (.splcproj)")] string? safeProjectName = null,
        CancellationToken ct = default)
    {
        var result = await _advancedService.ReadSafeSignatureAsync(solutionPath, safeProjectName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_compare_projects")]
    [Description("Compare two TwinCAT project or source files using Beckhoff TcProjectCompare.exe.")]
    public async Task<string> TwinCatCompareProjects(
        [Description("Full path to first project or file (.tsproj, .plcproj, etc.)")] string projectPathA,
        [Description("Full path to second project or file (.tsproj, .plcproj, etc.)")] string projectPathB,
        [Description("Display title for left project")] string? titleA = null,
        [Description("Display title for right project")] string? titleB = null,
        CancellationToken ct = default)
    {
        var result = await _advancedService.CompareProjectsAsync(projectPathA, projectPathB, titleA, titleB, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }
}
