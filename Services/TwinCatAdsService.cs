using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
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
        if (resolvedPort is < 1 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(port), "The ADS port must be between 1 and 65535.");
        return (resolvedNetId, resolvedPort);
    }

    public async Task<AdsStateResult> GetStateAsync(string? netId = null, int? port = null, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var stateResult = await client.ReadStateAsync(ct);
            EnsureAdsSucceeded(stateResult, "ReadState");
            return new AdsStateResult(
                Success: true,
                AdsState: stateResult.State.AdsState.ToString(),
                DeviceState: stateResult.State.DeviceState
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to get ADS state from {NetId}:{Port}", netId, port.GetValueOrDefault(851));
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
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            if (!Enum.TryParse<AdsState>(targetState, true, out var adsState) ||
                adsState is not (AdsState.Run or AdsState.Stop or AdsState.Reset or AdsState.Config) ||
                !string.Equals(targetState.Trim(), adsState.ToString(), StringComparison.OrdinalIgnoreCase))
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

            var writeResult = await client.WriteControlAsync(adsState, 0, ct);
            EnsureAdsSucceeded(writeResult, "WriteControl");

            // Verify new state
            var stateResult = await client.ReadStateAsync(ct);
            EnsureAdsSucceeded(stateResult, "ReadState");
            bool reachedTarget = adsState == AdsState.Reset || stateResult.State.AdsState == adsState;
            return new AdsStateResult(
                Success: reachedTarget,
                AdsState: stateResult.State.AdsState.ToString(),
                DeviceState: stateResult.State.DeviceState,
                ErrorMessage: reachedTarget ? null : $"The target reported {stateResult.State.AdsState} after requesting {adsState}."
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to set ADS state on {NetId}:{Port} to {Target}", netId, port.GetValueOrDefault(851), targetState);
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
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error reading symbol '{Symbol}' on {NetId}:{Port}", symbolName, netId, port.GetValueOrDefault(851));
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
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error writing to symbol '{Symbol}' on {NetId}:{Port}", symbolName, netId, port.GetValueOrDefault(851));
            return Task.FromResult(new AdsWriteResult(
                Success: false,
                SymbolName: symbolName,
                WrittenValue: null,
                ErrorMessage: ex.Message
            ));
        }
    }

    public Task<List<AdsSymbolInfo>> BrowseSymbolsAsync(string? filter = null, string? netId = null, int? port = null, int maxDepth = 6, int limit = 1000, CancellationToken ct = default)
    {
        var result = new List<AdsSymbolInfo>();

        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);
            TraverseSymbols(loader.Symbols, filter, result, currentDepth: 1, maxDepth: Math.Max(1, maxDepth), limit: Math.Max(1, limit), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error browsing symbols on {NetId}:{Port}", netId, port.GetValueOrDefault(851));
            throw;
        }

        return Task.FromResult(result);
    }

    private static void TraverseSymbols(
        IEnumerable<ISymbol> symbols,
        string? filter,
        List<AdsSymbolInfo> result,
        int currentDepth,
        int maxDepth,
        int limit,
        CancellationToken ct)
    {
        if (currentDepth > maxDepth || result.Count >= limit) return;

        foreach (var s in symbols)
        {
            ct.ThrowIfCancellationRequested();
            if (result.Count >= limit) break;

            bool matches = filter == null || s.InstancePath.Contains(filter, StringComparison.OrdinalIgnoreCase);

            if (matches)
            {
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

            // Recurse into sub-symbols (POUs, GVLs, Structs)
            if (s.SubSymbols != null && s.SubSymbols.Count > 0 && currentDepth < maxDepth)
            {
                TraverseSymbols(s.SubSymbols, filter, result, currentDepth + 1, maxDepth, limit, ct);
            }
        }
    }

    private static void EnsureAdsSucceeded(ResultAds result, string operation)
    {
        if (result.Failed)
            throw new InvalidOperationException($"ADS {operation} failed with {result.ErrorCode}.");
    }

    private static object ConvertValue(object raw, IDataType? targetType)
    {
        string? typeName = targetType?.Name.ToUpperInvariant();
        object value = raw;
        if (raw is JsonElement element)
        {
            value = element.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when element.TryGetInt64(out var signed) => signed,
                JsonValueKind.Number when element.TryGetUInt64(out var unsigned) => unsigned,
                JsonValueKind.Number when typeName is "REAL" or "LREAL" || typeName == null => element.GetDouble(),
                JsonValueKind.Number => element.GetDecimal(),
                JsonValueKind.String => element.GetString()!,
                _ => throw new ArgumentException("An ADS symbol value must be a JSON scalar.")
            };
        }

        return typeName switch
        {
            "BOOL" => Convert.ToBoolean(value, CultureInfo.InvariantCulture),
            "BYTE" or "USINT" => checked((byte)ToWholeNumber(value)),
            "SINT" => checked((sbyte)ToWholeNumber(value)),
            "INT" => checked((short)ToWholeNumber(value)),
            "UINT" or "WORD" => checked((ushort)ToWholeNumber(value)),
            "DINT" => checked((int)ToWholeNumber(value)),
            "UDINT" or "DWORD" => checked((uint)ToWholeNumber(value)),
            "LINT" => checked((long)ToWholeNumber(value)),
            "ULINT" or "LWORD" => checked((ulong)ToWholeNumber(value)),
            "REAL" => ToFiniteSingle(value),
            "LREAL" => ToFiniteDouble(value),
            "STRING" or "WSTRING" => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value
        };
    }

    private static decimal ToWholeNumber(object value)
    {
        decimal number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        if (number != decimal.Truncate(number))
            throw new ArgumentException("An integral PLC type requires a whole number.");
        return number;
    }

    private static float ToFiniteSingle(object value)
    {
        float number = Convert.ToSingle(value, CultureInfo.InvariantCulture);
        if (!float.IsFinite(number)) throw new ArgumentOutOfRangeException(nameof(value), "REAL values must be finite.");
        return number;
    }

    private static double ToFiniteDouble(object value)
    {
        double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (!double.IsFinite(number)) throw new ArgumentOutOfRangeException(nameof(value), "LREAL values must be finite.");
        return number;
    }

    public Task<AdsStateResult> PlcStartAsync(string? netId = null, int port = 851, CancellationToken ct = default)
        => SetStateAsync("Run", netId, port, ct);

    public Task<AdsStateResult> PlcStopAsync(string? netId = null, int port = 851, CancellationToken ct = default)
        => SetStateAsync("Stop", netId, port, ct);

    public Task<AdsStateResult> PlcResetAsync(string? netId = null, int port = 851, CancellationToken ct = default)
        => SetStateAsync("Reset", netId, port, ct);

    public Task<MultiReadResult> ReadSymbolsMultiAsync(IEnumerable<string> symbolNames, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var values = new Dictionary<string, object?>();
        var errors = new Dictionary<string, string>();

        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);

            foreach (var name in symbolNames)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var symbol = loader.Symbols[name];
                    if (symbol is IValueSymbol valSymbol)
                    {
                        values[name] = valSymbol.ReadValue();
                    }
                    else if (symbol == null)
                    {
                        errors[name] = "Symbol not found.";
                    }
                    else
                    {
                        errors[name] = $"Symbol '{name}' is not an IValueSymbol.";
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors[name] = ex.Message;
                }
            }

            return Task.FromResult(new MultiReadResult(errors.Count == 0, values, errors));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed multi-read from {NetId}:{Port}", netId, port.GetValueOrDefault(851));
            errors["_connection"] = ex.Message;
            return Task.FromResult(new MultiReadResult(false, values, errors));
        }
    }

    public Task<MultiWriteResult> WriteSymbolsMultiAsync(Dictionary<string, object> symbolValues, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var results = new Dictionary<string, bool>();
        var errors = new Dictionary<string, string>();

        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);

            foreach (var (name, rawVal) in symbolValues)
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var symbol = loader.Symbols[name];
                    if (symbol is IValueSymbol valSymbol)
                    {
                        var converted = ConvertValue(rawVal, symbol.DataType);
                        valSymbol.WriteValue(converted);
                        results[name] = true;
                    }
                    else if (symbol == null)
                    {
                        results[name] = false;
                        errors[name] = "Symbol not found.";
                    }
                    else
                    {
                        results[name] = false;
                        errors[name] = $"Symbol '{name}' is not an IValueSymbol.";
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    results[name] = false;
                    errors[name] = ex.Message;
                }
            }

            return Task.FromResult(new MultiWriteResult(errors.Count == 0, results, errors));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed multi-write to {NetId}:{Port}", netId, port.GetValueOrDefault(851));
            errors["_connection"] = ex.Message;
            return Task.FromResult(new MultiWriteResult(false, results, errors));
        }
    }

    public async Task<NcAxisStateResult> NcGetAxisStateAsync(int axisId = 1, string? netId = null, CancellationToken ct = default)
    {
        const int axisStateSize = 256;
        try
        {
            ct.ThrowIfCancellationRequested();
            ValidateAxisId(axisId);
            var addr = ResolveAddress(netId, 500);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            // Beckhoff NCAXISSTATE_ONLINESTRUCT for the standard encoder.
            var result = await client.ReadAsync(0x4100u + (uint)axisId, 0, axisStateSize, ct);
            EnsureAdsSucceeded(result, "NC axis state read");
            if (result.Data.Length != axisStateSize)
                throw new InvalidDataException($"Expected {axisStateSize} bytes of axis state, received {result.Data.Length}.");

            var state = result.Data.Span;
            return new NcAxisStateResult(
                Success: true,
                AxisId: axisId,
                ActPos: Math.Round(BinaryPrimitives.ReadDoubleLittleEndian(state[8..]), 4),
                SetPos: Math.Round(BinaryPrimitives.ReadDoubleLittleEndian(state[24..]), 4),
                ActVelo: Math.Round(BinaryPrimitives.ReadDoubleLittleEndian(state[40..]), 4),
                PosDiff: Math.Round(BinaryPrimitives.ReadDoubleLittleEndian(state[64..]), 4),
                ErrorId: BinaryPrimitives.ReadUInt32LittleEndian(state));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to read NC axis {AxisId} state on {NetId}:500", axisId, netId);
            return new NcAxisStateResult(false, axisId, 0, 0, 0, 0, 0, ex.Message);
        }
    }

    private static void ValidateAxisId(int axisId)
    {
        if (axisId is < 1 or > byte.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(axisId), "The NC axis ID must be between 1 and 255.");
    }

    public Task<AdsStateResult> NcResetAxisAsync(int axisId = 1, string? netId = null, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            ValidateAxisId(axisId);
            var addr = ResolveAddress(netId, 500);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            uint group = 0x4200 + (uint)axisId;
            client.Write(group, 0x0001, ReadOnlyMemory<byte>.Empty);

            return Task.FromResult(new AdsStateResult(true, "ResetTriggered", 0));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to reset NC axis {AxisId} on {NetId}:500", axisId, netId);
            return Task.FromResult(new AdsStateResult(false, "Error", 0, ex.Message));
        }
    }

    private static uint GetCoeSdoOffset(int index, int subIndex, string? netId, int port)
    {
        if (string.IsNullOrWhiteSpace(netId))
            throw new ArgumentException("Specify the AMS NetId of the EtherCAT master.", nameof(netId));
        if (port is < 1 or >= ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(port), "Specify the fixed EtherCAT slave address (1–65534) as the ADS port.");
        if (index is < 0 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(index), "The SDO index must be between 0 and 65535.");
        if (subIndex is < 0 or > byte.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(subIndex), "The SDO sub-index must be between 0 and 255.");

        return ((uint)index << 16) | (uint)subIndex;
    }

    public async Task<CoeSdoResult> ReadCoeSdoAsync(int index, int subIndex, int length = 4, string? netId = null, int port = 0xFFFF, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            uint offset = GetCoeSdoOffset(index, subIndex, netId, port);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);

            var addr = ResolveAddress(netId, port);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var result = await client.ReadAsync(0xF302, offset, length, ct);
            EnsureAdsSucceeded(result, "CoE SDO read");
            var data = result.Data.Span;
            long? value = data.Length switch
            {
                1 => data[0],
                2 => BinaryPrimitives.ReadInt16LittleEndian(data),
                4 => BinaryPrimitives.ReadInt32LittleEndian(data),
                8 => BinaryPrimitives.ReadInt64LittleEndian(data),
                _ => null
            };
            return new CoeSdoResult(true, index, subIndex, Convert.ToHexString(data), value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to read CoE SDO 0x{Index:X4}:0x{SubIndex:X2} on {NetId}:{Port}", index, subIndex, netId, port);
            return new CoeSdoResult(false, index, subIndex, ErrorMessage: ex.Message);
        }
    }

    public async Task<CoeSdoResult> WriteCoeSdoAsync(int index, int subIndex, string dataHex, string? netId = null, int port = 0xFFFF, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            uint offset = GetCoeSdoOffset(index, subIndex, netId, port);
            byte[] bytes = Convert.FromHexString(dataHex.Replace(" ", "").Replace("0x", "", StringComparison.OrdinalIgnoreCase));
            if (bytes.Length == 0) throw new ArgumentException("Supply at least one byte to write.", nameof(dataHex));

            var addr = ResolveAddress(netId, port);
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var result = await client.WriteAsync(0xF302, offset, bytes.AsMemory(), ct);
            EnsureAdsSucceeded(result, "CoE SDO write");
            return new CoeSdoResult(true, index, subIndex, Convert.ToHexString(bytes));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to write CoE SDO 0x{Index:X4}:0x{SubIndex:X2} on {NetId}:{Port}", index, subIndex, netId, port);
            return new CoeSdoResult(false, index, subIndex, dataHex, ErrorMessage: ex.Message);
        }
    }

    public Task<AdsStateResult> NcEnableAxisAsync(int axisId = 1, bool enable = true, double overridePercent = 100.0, string? netId = null, CancellationToken ct = default)
        => UnsupportedNcCommand("Axis enable", ct);

    public Task<AdsStateResult> NcJogAxisAsync(int axisId = 1, int direction = 1, double velocity = 10.0, string? netId = null, CancellationToken ct = default)
        => UnsupportedNcCommand("Axis jogging", ct);

    public Task<AdsStateResult> NcHaltAxisAsync(int axisId = 1, double deceleration = 1000.0, string? netId = null, CancellationToken ct = default)
        => UnsupportedNcCommand("Parameterized axis halt", ct);

    private static Task<AdsStateResult> UnsupportedNcCommand(string command, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new AdsStateResult(false, "Unsupported", 0,
            $"{command} requires a configured and validated TwinCAT motion interface."));
    }

    public Task<TwinCatSystemInfoResult> GetSystemInfoAsync(string? netId = null, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, 10000);
            using var client = new AdsClient();
            client.Connect(addr.NetId, 10000);

            var deviceInfo = client.ReadDeviceInfo();
            string tcVersion = $"{deviceInfo.Version.Version}.{deviceInfo.Version.Revision} (Build {deviceInfo.Version.Build})";

            return Task.FromResult(new TwinCatSystemInfoResult(
                Success: true,
                DeviceName: deviceInfo.Name,
                TwinCatVersion: tcVersion,
                OsVersion: null,
                ProcessorCount: 0,
                TotalMemoryMb: 0,
                TargetNetId: addr.NetId.ToString()
            ));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to read system info from {NetId}:10000", netId);
            return Task.FromResult(new TwinCatSystemInfoResult(
                Success: false,
                DeviceName: null,
                TwinCatVersion: null,
                OsVersion: null,
                ProcessorCount: 0,
                TotalMemoryMb: 0,
                TargetNetId: netId,
                ErrorMessage: ex.Message
            ));
        }
    }

    public Task<TwinCatLicensesResult> GetLicensesAsync(string? netId = null, CancellationToken ct = default)
    {
        var licenses = new List<TwinCatLicenseItem>();
        string? systemId = null;

        try
        {
            ct.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(netId) && !new AmsNetId(netId).Equals(AmsNetId.Local))
                return Task.FromResult(new TwinCatLicensesResult(false, null, licenses,
                    "Only local TwinCAT license files can be inspected by this server."));

            string[] searchDirs = [
                @"C:\Program Files (x86)\Beckhoff\TwinCAT\3.1\Target\License",
                @"C:\TwinCAT\3.1\Target\License"
            ];

            foreach (var dir in searchDirs)
            {
                if (!Directory.Exists(dir)) continue;

                foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".tclrs" && ext != ".tclsp" && ext != ".xml") continue;

                    try
                    {
                        var doc = XDocument.Load(file);
                        var licInfo = doc.Root?.Element("LicenseInfo") ?? doc.Root;
                        if (licInfo == null) continue;

                        systemId ??= licInfo.Element("SystemId")?.Value;

                        DateTime? expireTime = null;
                        if (DateTime.TryParse(licInfo.Element("ExpireTime")?.Value, out var exp))
                        {
                            expireTime = exp;
                        }

                        int? daysRemaining = expireTime.HasValue
                            ? (int)Math.Ceiling((expireTime.Value - DateTime.Now).TotalDays)
                            : null;

                        bool isExpired = daysRemaining.HasValue && daysRemaining.Value <= 0;
                        string type = file.Contains("Trial", StringComparison.OrdinalIgnoreCase) || expireTime.HasValue ? "Trial" : "Full";

                        foreach (var licElem in licInfo.Elements("License"))
                        {
                            string orderNo = licElem.Element("OrderNo")?.Value ?? "";
                            string name = licElem.Element("Name")?.Value ?? "";
                            string licId = licElem.Element("LicenseId")?.Value ?? "";

                            if (!string.IsNullOrEmpty(orderNo) && !licenses.Any(l => l.OrderNo == orderNo))
                            {
                                licenses.Add(new TwinCatLicenseItem(
                                    OrderNo: orderNo,
                                    Name: name,
                                    LicenseId: licId,
                                    Type: type,
                                    ExpireTime: expireTime,
                                    DaysRemaining: daysRemaining,
                                    IsExpired: isExpired
                                ));
                            }
                        }
                    }
                    catch (Exception fileEx)
                    {
                        _logger.LogWarning(fileEx, "Could not parse license file {File}", file);
                    }
                }
            }

            return Task.FromResult(new TwinCatLicensesResult(true, systemId, licenses));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to retrieve TwinCAT licenses");
            return Task.FromResult(new TwinCatLicensesResult(false, null, licenses, ex.Message));
        }
    }

    public Task<EventLoggerAlarmsResult> GetActiveAlarmsAsync(string? netId = null, int port = 10000, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new EventLoggerAlarmsResult(false, 0, [],
            "The TwinCAT EventLogger service is unavailable through this server. Use ADS symbol browsing for PLC alarm flags."));
    }

    public Task<AdsStateResult> ConfirmAlarmAsync(uint eventId, string? eventClass = null, string? netId = null, int port = 10000, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new AdsStateResult(false, "Unsupported", 0,
            "Confirming an alarm requires access to the TwinCAT EventLogger service."));
    }

    public async Task<AdsSnapshotResult> SnapshotSymbolsAsync(IEnumerable<string> symbolNames, string? outputPath = null, string? netId = null, int port = 851, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            var readRes = await ReadSymbolsMultiAsync(symbolNames, netId, port, ct);
            var snapshot = new AdsSnapshotResult(
                Success: readRes.Success,
                Timestamp: DateTime.UtcNow,
                TargetNetId: addr.NetId.ToString(),
                Port: addr.Port,
                Symbols: readRes.Values,
                SavedFilePath: null,
                ErrorMessage: readRes.Success ? null : string.Join("; ", readRes.Errors.Values)
            );

            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                string dir = Path.GetDirectoryName(outputPath) ?? "";
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(outputPath, json, ct);
                snapshot = snapshot with { SavedFilePath = Path.GetFullPath(outputPath) };
            }

            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to take symbols snapshot on {NetId}:{Port}", netId, port);
            return new AdsSnapshotResult(false, DateTime.UtcNow, netId ?? "Local", port, new(), null, ex.Message);
        }
    }

    public async Task<AdsWatchResult> WatchSymbolsAsync(
        IEnumerable<string> symbolNames,
        Dictionary<string, object?>? baselineValues = null,
        string? netId = null,
        int? port = null,
        CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var addr = ResolveAddress(netId, port);
            var readRes = await ReadSymbolsMultiAsync(symbolNames, netId, port, ct);
            var changes = new List<AdsSymbolChange>();

            foreach (var (name, val) in readRes.Values)
            {
                object? oldVal = null;
                bool hasBaseline = baselineValues != null && baselineValues.TryGetValue(name, out oldVal);
                bool changed = hasBaseline && !JsonElement.DeepEquals(
                    JsonSerializer.SerializeToElement(oldVal), JsonSerializer.SerializeToElement(val));

                changes.Add(new AdsSymbolChange(
                    SymbolName: name,
                    OldValue: oldVal,
                    NewValue: val,
                    TypeName: val?.GetType().Name,
                    Changed: changed
                ));
            }

            int changedCount = changes.Count(c => c.Changed);
            return new AdsWatchResult(
                Success: readRes.Success,
                Timestamp: DateTime.UtcNow,
                TotalWatched: readRes.Values.Count,
                ChangedCount: changedCount,
                Changes: changes,
                CurrentValues: readRes.Values,
                ErrorMessage: readRes.Success ? null : string.Join("; ", readRes.Errors.Values)
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to watch symbols on {NetId}:{Port}", netId, port.GetValueOrDefault(851));
            return new AdsWatchResult(false, DateTime.UtcNow, 0, 0, new(), new(), ex.Message);
        }
    }
}
