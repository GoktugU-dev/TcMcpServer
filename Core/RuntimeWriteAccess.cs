using System.Text.Json;
using System.Text.RegularExpressions;
using TwinCAT.Ads;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace TcMcpServer.Core;

internal sealed class RuntimeWriteAccess
{
    private const string TargetVariable = "TCMCP_RUNTIME_WRITE_TARGET";
    private const string ToolsVariable = "TCMCP_RUNTIME_WRITE_TOOLS";

    private static readonly HashSet<string> AdsWrites = new(StringComparer.Ordinal)
    {
        "ads_set_state", "ads_write_symbol", "ads_write_symbols_multi", "ads_write_coe_sdo",
        "plc_start", "plc_stop", "plc_reset", "nc_reset_axis"
    };

    private static readonly HashSet<string> XaeWrites = new(StringComparer.Ordinal)
    {
        "twincat_activate_config", "plc_online_change", "twincat_create_boot_project"
    };

    private readonly AmsNetId? _target;
    private readonly HashSet<string> _allowedTools;

    public RuntimeWriteAccess()
    {
        string? target = Environment.GetEnvironmentVariable(TargetVariable);
        string? tools = Environment.GetEnvironmentVariable(ToolsVariable);
        _allowedTools = (tools ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
        if (_allowedTools.Count == 0)
            return;

        if (_allowedTools.Any(tool => !AdsWrites.Contains(tool) && !XaeWrites.Contains(tool)))
            throw new InvalidOperationException($"Only documented runtime write tools can be enabled with {ToolsVariable}.");
        if (!TryParseExplicitTarget(target, out _target))
            throw new InvalidOperationException($"{TargetVariable} must be an explicit, nonzero AMS NetId.");
    }

    public void AddFilters(IMcpRequestFilterBuilder filters)
    {
        filters.AddListToolsFilter(next => async (request, ct) =>
        {
            var result = await next(request, ct);
            result.Tools = result.Tools.Where(tool => IsAvailable(tool.Name)).ToList();
            return result;
        });

        filters.AddCallToolFilter(next => (request, ct) =>
        {
            if (request.Params is { } call)
            {
                if (!IsAvailable(call.Name))
                    throw new McpException($"Runtime write tool '{call.Name}' is disabled for this server session.");

                if (AdsWrites.Contains(call.Name))
                {
                    string? target = call.Arguments?.TryGetValue("amsNetId", out JsonElement value) == true
                        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                    RequireTarget(target);
                }
            }

            return next(request, ct);
        });
    }

    public void RequireXaeTarget(string toolName, string? target)
    {
        if (!_allowedTools.Contains(toolName))
            throw new InvalidOperationException($"Runtime write tool '{toolName}' is disabled for this server session.");
        RequireTarget(target);
    }

    private bool IsAvailable(string toolName) =>
        (!AdsWrites.Contains(toolName) && !XaeWrites.Contains(toolName)) || _allowedTools.Contains(toolName);

    private void RequireTarget(string? value)
    {
        if (!TryParseExplicitTarget(value, out var target) || _target is null || !_target.Equals(target))
            throw new McpException("The runtime write requires the explicitly authorized AMS NetId for this server session.");
    }

    private static bool TryParseExplicitTarget(string? value, out AmsNetId? target)
    {
        target = null;
        if (value is null || !Regex.IsMatch(value, @"\A[0-9]{1,3}(?:\.[0-9]{1,3}){5}\z") ||
            !AmsNetId.TryParse(value, out var netId) || netId.Equals(AmsNetId.Local))
            return false;

        target = netId;
        return true;
    }
}
