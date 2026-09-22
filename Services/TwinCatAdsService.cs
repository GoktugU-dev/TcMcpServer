using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TwinCAT;
using TwinCAT.Ads;
using TwinCAT.Ads.TypeSystem;
using TwinCAT.TypeSystem;

namespace TcMcpServer.Services;

public class TwinCatAdsService : ITwinCatAdsService
{
    private readonly ILogger<TwinCatAdsService> _logger;

    public TwinCatAdsService(ILogger<TwinCatAdsService> logger)
    {
        _logger = logger;
    }

    private (AmsNetId NetId, int Port) ResolveAddress(string? netId, int? port)
    {
        AmsNetId resolvedNetId = string.IsNullOrWhiteSpace(netId) ? AmsNetId.Local : new AmsNetId(netId);
        int resolvedPort = port.GetValueOrDefault(851);
        return (resolvedNetId, resolvedPort);
    }

    public async Task<AdsStateResult> GetStateAsync(string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var stateResult = await client.ReadStateAsync(ct);
            return new AdsStateResult(
                Success: true,
                AdsState: stateResult.State.AdsState.ToString(),
                DeviceState: stateResult.State.DeviceState
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get ADS state from {NetId}:{Port}", addr.NetId, addr.Port);
            return new AdsStateResult(
                Success: false,
                AdsState: "Unknown",
                DeviceState: 0,
                ErrorMessage: ex.Message
            );
        }
    }

    public async Task<AdsStateResult> SetStateAsync(string targetState, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            if (!Enum.TryParse<AdsState>(targetState, true, out var adsState))
            {
                return new AdsStateResult(
                    Success: false,
                    AdsState: "Invalid",
                    DeviceState: 0,
                    ErrorMessage: $"Unknown AdsState: '{targetState}'. Valid values: Run, Stop, Reset, Config."
                );
            }

            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            await client.WriteControlAsync(adsState, 0, ct);

            // Verify new state
            var stateResult = await client.ReadStateAsync(ct);
            return new AdsStateResult(
                Success: true,
                AdsState: stateResult.State.AdsState.ToString(),
                DeviceState: stateResult.State.DeviceState
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set ADS state on {NetId}:{Port} to {Target}", addr.NetId, addr.Port, targetState);
            return new AdsStateResult(
                Success: false,
                AdsState: "Error",
                DeviceState: 0,
                ErrorMessage: ex.Message
            );
        }
    }

    public Task<AdsReadResult> ReadSymbolAsync(string symbolName, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);
            var symbol = loader.Symbols[symbolName];

            if (symbol == null)
            {
                return Task.FromResult(new AdsReadResult(
                    Success: false,
                    SymbolName: symbolName,
                    TypeName: null,
                    Value: null,
                    ErrorMessage: $"Symbol '{symbolName}' not found in runtime {addr.NetId}:{addr.Port}."
                ));
            }

            if (symbol is not IValueSymbol valSymbol)
            {
                return Task.FromResult(new AdsReadResult(
                    Success: false,
                    SymbolName: symbolName,
                    TypeName: symbol.TypeName,
                    Value: null,
                    ErrorMessage: $"Symbol '{symbolName}' is not an IValueSymbol and cannot be directly read."
                ));
            }

            object? val = valSymbol.ReadValue();
            return Task.FromResult(new AdsReadResult(
                Success: true,
                SymbolName: symbolName,
                TypeName: symbol.TypeName,
                Value: val
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading symbol '{Symbol}' on {NetId}:{Port}", symbolName, addr.NetId, addr.Port);
            return Task.FromResult(new AdsReadResult(
                Success: false,
                SymbolName: symbolName,
                TypeName: null,
                Value: null,
                ErrorMessage: ex.Message
            ));
        }
    }

    public Task<AdsWriteResult> WriteSymbolAsync(string symbolName, object value, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);
            var symbol = loader.Symbols[symbolName];

            if (symbol == null)
            {
                return Task.FromResult(new AdsWriteResult(
                    Success: false,
                    SymbolName: symbolName,
                    WrittenValue: null,
                    ErrorMessage: $"Symbol '{symbolName}' not found."
                ));
            }

            if (symbol is not IValueSymbol valSymbol)
            {
                return Task.FromResult(new AdsWriteResult(
                    Success: false,
                    SymbolName: symbolName,
                    WrittenValue: null,
                    ErrorMessage: $"Symbol '{symbolName}' is not an IValueSymbol and cannot be written."
                ));
            }

            object convertedValue = ConvertValue(value, symbol.DataType);
            valSymbol.WriteValue(convertedValue);

            return Task.FromResult(new AdsWriteResult(
                Success: true,
                SymbolName: symbolName,
                WrittenValue: convertedValue
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error writing to symbol '{Symbol}' on {NetId}:{Port}", symbolName, addr.NetId, addr.Port);
            return Task.FromResult(new AdsWriteResult(
                Success: false,
                SymbolName: symbolName,
                WrittenValue: null,
                ErrorMessage: ex.Message
            ));
        }
    }

    public Task<List<AdsSymbolInfo>> BrowseSymbolsAsync(string? filter = null, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        var result = new List<AdsSymbolInfo>();

        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);
            var symbols = loader.Symbols;

            foreach (var s in symbols)
            {
                if (filter != null && !s.InstancePath.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                object? curVal = null;
                try
                {
                    // Only read primitive values to avoid reading huge structures during browse
                    if (s is IValueSymbol valSym && s.Category == DataTypeCategory.Primitive)
                    {
                        curVal = valSym.ReadValue();
                    }
                }
                catch
                {
                    // Ignore read errors during browse
                }

                result.Add(new AdsSymbolInfo(
                    Name: s.InstancePath,
                    TypeName: s.TypeName,
                    Size: s.Size,
                    Comment: s.Comment,
                    CurrentValue: curVal
                ));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error browsing symbols on {NetId}:{Port}", addr.NetId, addr.Port);
        }

        return Task.FromResult(result);
    }

    private static object ConvertValue(object raw, IDataType? targetType)
    {
        if (raw is JsonElement elem)
        {
            return elem.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when elem.TryGetInt64(out var l) => l,
                JsonValueKind.Number => elem.GetDouble(),
                JsonValueKind.String => elem.GetString() ?? string.Empty,
                _ => elem.GetRawText()
            };
        }

        return raw;
    }
}
