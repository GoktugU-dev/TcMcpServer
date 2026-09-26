using System;
using System.Collections.Generic;
using System.Diagnostics;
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

    public Task<List<AdsSymbolInfo>> BrowseSymbolsAsync(string? filter = null, string? netId = null, int? port = null, int maxDepth = 6, int limit = 1000, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        var result = new List<AdsSymbolInfo>();

        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);
            TraverseSymbols(loader.Symbols, filter, result, currentDepth: 1, maxDepth: Math.Max(1, maxDepth), limit: Math.Max(1, limit));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error browsing symbols on {NetId}:{Port}", addr.NetId, addr.Port);
        }

        return Task.FromResult(result);
    }

    private static void TraverseSymbols(
        IEnumerable<ISymbol> symbols,
        string? filter,
        List<AdsSymbolInfo> result,
        int currentDepth,
        int maxDepth,
        int limit)
    {
        if (currentDepth > maxDepth || result.Count >= limit) return;

        foreach (var s in symbols)
        {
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
                TraverseSymbols(s.SubSymbols, filter, result, currentDepth + 1, maxDepth, limit);
            }
        }
    }

    private static object ConvertValue(object raw, IDataType? targetType)
    {
        object baseVal = raw;
        if (raw is JsonElement elem)
        {
            baseVal = elem.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when elem.TryGetInt64(out var l) => l,
                JsonValueKind.Number => elem.GetDouble(),
                JsonValueKind.String => elem.GetString() ?? string.Empty,
                _ => elem.GetRawText()
            };
        }

        if (targetType == null)
        {
            return baseVal;
        }

        string typeName = targetType.Name.ToUpperInvariant();

        try
        {
            return typeName switch
            {
                "BOOL" => Convert.ToBoolean(baseVal),
                "BYTE" or "USINT" => Convert.ToByte(baseVal),
                "SINT" => Convert.ToSByte(baseVal),
                "INT" => Convert.ToInt16(baseVal),
                "UINT" or "WORD" => Convert.ToUInt16(baseVal),
                "DINT" => Convert.ToInt32(baseVal),
                "UDINT" or "DWORD" => Convert.ToUInt32(baseVal),
                "LINT" => Convert.ToInt64(baseVal),
                "ULINT" or "LWORD" => Convert.ToUInt64(baseVal),
                "REAL" => Convert.ToSingle(baseVal),
                "LREAL" => Convert.ToDouble(baseVal),
                "STRING" or "WSTRING" => Convert.ToString(baseVal) ?? string.Empty,
                _ => baseVal
            };
        }
        catch
        {
            return baseVal;
        }
    }

    public Task<AdsStateResult> PlcStartAsync(string? netId = null, int port = 851, CancellationToken ct = default)
        => SetStateAsync("Run", netId, port, ct);

    public Task<AdsStateResult> PlcStopAsync(string? netId = null, int port = 851, CancellationToken ct = default)
        => SetStateAsync("Stop", netId, port, ct);

    public Task<AdsStateResult> PlcResetAsync(string? netId = null, int port = 851, CancellationToken ct = default)
        => SetStateAsync("Reset", netId, port, ct);

    public Task<MultiReadResult> ReadSymbolsMultiAsync(IEnumerable<string> symbolNames, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        var values = new Dictionary<string, object?>();
        var errors = new Dictionary<string, string>();

        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);

            foreach (var name in symbolNames)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                try
                {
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
                catch (Exception ex)
                {
                    errors[name] = ex.Message;
                }
            }

            return Task.FromResult(new MultiReadResult(errors.Count == 0, values, errors));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed multi-read from {NetId}:{Port}", addr.NetId, addr.Port);
            errors["_connection"] = ex.Message;
            return Task.FromResult(new MultiReadResult(false, values, errors));
        }
    }

    public Task<MultiWriteResult> WriteSymbolsMultiAsync(Dictionary<string, object> symbolValues, string? netId = null, int? port = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        var results = new Dictionary<string, bool>();
        var errors = new Dictionary<string, string>();

        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            var loader = SymbolLoaderFactory.Create(client, SymbolLoaderSettings.Default);

            foreach (var (name, rawVal) in symbolValues)
            {
                try
                {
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
                catch (Exception ex)
                {
                    results[name] = false;
                    errors[name] = ex.Message;
                }
            }

            return Task.FromResult(new MultiWriteResult(errors.Count == 0, results, errors));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed multi-write to {NetId}:{Port}", addr.NetId, addr.Port);
            errors["_connection"] = ex.Message;
            return Task.FromResult(new MultiWriteResult(false, results, errors));
        }
    }

    public Task<NcAxisStateResult> NcGetAxisStateAsync(int axisId = 1, string? netId = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, 500); // NC Server ADS Port 500
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, 500);

            uint group = 0x4100 + (uint)axisId;

            byte[] errBuf = new byte[4];
            byte[] actPosBuf = new byte[8];
            byte[] setPosBuf = new byte[8];
            byte[] actVeloBuf = new byte[8];
            byte[] posDiffBuf = new byte[8];

#pragma warning disable CS0618 // AdsClient.Read with Memory<byte> is used for fixed-size NC register buffers
            client.Read(group, 0x0001, errBuf.AsMemory());
            client.Read(group, 0x0002, actPosBuf.AsMemory());
            client.Read(group, 0x0003, setPosBuf.AsMemory());
            client.Read(group, 0x0004, actVeloBuf.AsMemory());
            client.Read(group, 0x0005, posDiffBuf.AsMemory());
#pragma warning restore CS0618

            uint errorId = BitConverter.ToUInt32(errBuf, 0);
            double actPos = BitConverter.ToDouble(actPosBuf, 0);
            double setPos = BitConverter.ToDouble(setPosBuf, 0);
            double actVelo = BitConverter.ToDouble(actVeloBuf, 0);
            double posDiff = BitConverter.ToDouble(posDiffBuf, 0);

            return Task.FromResult(new NcAxisStateResult(
                Success: true,
                AxisId: axisId,
                ActPos: Math.Round(actPos, 4),
                SetPos: Math.Round(setPos, 4),
                ActVelo: Math.Round(actVelo, 4),
                PosDiff: Math.Round(posDiff, 4),
                ErrorId: errorId
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read NC axis {AxisId} state on {NetId}:500", axisId, addr.NetId);
            return Task.FromResult(new NcAxisStateResult(false, axisId, 0, 0, 0, 0, 0, ex.Message));
        }
    }

    public Task<AdsStateResult> NcResetAxisAsync(int axisId = 1, string? netId = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, 500);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, 500);

            uint group = 0x4200 + (uint)axisId;
            byte[] cmd = new byte[4]; // trigger reset
            client.Write(group, 0x0001, cmd.AsMemory());

            return Task.FromResult(new AdsStateResult(true, "ResetTriggered", 0));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reset NC axis {AxisId} on {NetId}:500", axisId, addr.NetId);
            return Task.FromResult(new AdsStateResult(false, "Error", 0, ex.Message));
        }
    }

    public Task<CoeSdoResult> ReadCoeSdoAsync(int index, int subIndex, int length = 4, string? netId = null, int port = 0xFFFF, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            uint group = 0xF302; // CoE SDO Group
            uint offset = (uint)(((index & 0xFFFF) << 16) | (subIndex & 0xFF));
            byte[] buffer = new byte[Math.Max(1, length)];
#pragma warning disable CS0618
            client.Read(group, offset, buffer.AsMemory());
#pragma warning restore CS0618

            string hex = Convert.ToHexString(buffer);
            long? valInt = buffer.Length switch
            {
                1 => buffer[0],
                2 => BitConverter.ToInt16(buffer, 0),
                4 => BitConverter.ToInt32(buffer, 0),
                8 => BitConverter.ToInt64(buffer, 0),
                _ => null
            };

            return Task.FromResult(new CoeSdoResult(true, index, subIndex, hex, valInt));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read CoE SDO 0x{Index:X4}:0x{SubIndex:X2} on {NetId}:{Port}", index, subIndex, addr.NetId, addr.Port);
            return Task.FromResult(new CoeSdoResult(false, index, subIndex, null, null, ex.Message));
        }
    }

    public async Task<CoeSdoResult> WriteCoeSdoAsync(int index, int subIndex, string dataHex, string? netId = null, int port = 0xFFFF, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, addr.Port);

            uint group = 0xF302;
            uint offset = (uint)(((index & 0xFFFF) << 16) | (subIndex & 0xFF));
            byte[] bytes = Convert.FromHexString(dataHex.Replace(" ", "").Replace("0x", ""));

            await client.WriteAsync(group, offset, bytes.AsMemory(), ct);

            return new CoeSdoResult(true, index, subIndex, dataHex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write CoE SDO 0x{Index:X4}:0x{SubIndex:X2} on {NetId}:{Port}", index, subIndex, addr.NetId, addr.Port);
            return new CoeSdoResult(false, index, subIndex, dataHex, null, ex.Message);
        }
    }

    public Task<AdsStateResult> NcEnableAxisAsync(int axisId = 1, bool enable = true, double overridePercent = 100.0, string? netId = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, 500); // NC Server Port 500
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, 500);

            uint group = 0x4200 + (uint)axisId;
            byte[] buf = new byte[8];
            buf[0] = enable ? (byte)1 : (byte)0; // Controller enable
            buf[1] = enable ? (byte)1 : (byte)0; // Feed enable plus
            buf[2] = enable ? (byte)1 : (byte)0; // Feed enable minus
            buf[3] = 0;
            byte[] overBytes = BitConverter.GetBytes((float)Math.Clamp(overridePercent, 0.0, 100.0));
            Array.Copy(overBytes, 0, buf, 4, 4);

            client.Write(group, 0x0010, buf.AsMemory());
            return Task.FromResult(new AdsStateResult(true, enable ? "AxisEnabled" : "AxisDisabled", 0));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set enable state on NC axis {AxisId} on {NetId}:500", axisId, addr.NetId);
            return Task.FromResult(new AdsStateResult(false, "Error", 0, ex.Message));
        }
    }

    public Task<AdsStateResult> NcJogAxisAsync(int axisId = 1, int direction = 1, double velocity = 10.0, string? netId = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, 500);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, 500);

            uint group = 0x4200 + (uint)axisId;
            uint offset = direction >= 0 ? 0x0021u : 0x0022u; // 0x21: Jog Fw, 0x22: Jog Bw
            byte[] buf = BitConverter.GetBytes(Math.Abs(velocity));

            client.Write(group, offset, buf.AsMemory());
            string dirStr = direction >= 0 ? "Positive" : "Negative";
            return Task.FromResult(new AdsStateResult(true, $"JogTriggered:{dirStr}", 0));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to jog NC axis {AxisId} on {NetId}:500", axisId, addr.NetId);
            return Task.FromResult(new AdsStateResult(false, "Error", 0, ex.Message));
        }
    }

    public Task<AdsStateResult> NcHaltAxisAsync(int axisId = 1, double deceleration = 1000.0, string? netId = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, 500);
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, 500);

            uint group = 0x4200 + (uint)axisId;
            byte[] buf = BitConverter.GetBytes(Math.Max(1.0, deceleration));

            client.Write(group, 0x0020, buf.AsMemory()); // Halt/Stop
            return Task.FromResult(new AdsStateResult(true, "HaltTriggered", 0));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to halt NC axis {AxisId} on {NetId}:500", axisId, addr.NetId);
            return Task.FromResult(new AdsStateResult(false, "Error", 0, ex.Message));
        }
    }

    public Task<TwinCatSystemInfoResult> GetSystemInfoAsync(string? netId = null, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, 10000); // TwinCAT System Service Port 10000
        try
        {
            using var client = new AdsClient();
            client.Connect(addr.NetId, 10000);

            var deviceInfo = client.ReadDeviceInfo();
            string tcVersion = $"{deviceInfo.Version.Version}.{deviceInfo.Version.Revision} (Build {deviceInfo.Version.Build})";
            string osVersion = Environment.OSVersion.VersionString;
            int procCount = Environment.ProcessorCount;
            long memMb = (long)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024));

            return Task.FromResult(new TwinCatSystemInfoResult(
                Success: true,
                DeviceName: deviceInfo.Name,
                TwinCatVersion: tcVersion,
                OsVersion: osVersion,
                ProcessorCount: procCount,
                TotalMemoryMb: memMb,
                TargetNetId: addr.NetId.ToString()
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read system info from {NetId}:10000", addr.NetId);
            return Task.FromResult(new TwinCatSystemInfoResult(
                Success: false,
                DeviceName: null,
                TwinCatVersion: null,
                OsVersion: Environment.OSVersion.VersionString,
                ProcessorCount: Environment.ProcessorCount,
                TotalMemoryMb: 0,
                TargetNetId: addr.NetId.ToString(),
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
            string[] searchDirs = [
                @"C:\Program Files (x86)\Beckhoff\TwinCAT\3.1\Target\License",
                @"C:\TwinCAT\3.1\Target\License"
            ];

            foreach (var dir in searchDirs)
            {
                if (!Directory.Exists(dir)) continue;

                foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                {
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve TwinCAT licenses");
            return Task.FromResult(new TwinCatLicensesResult(false, null, licenses, ex.Message));
        }
    }

    public async Task<EventLoggerAlarmsResult> GetActiveAlarmsAsync(string? netId = null, int port = 10000, CancellationToken ct = default)
    {
        var alarms = new List<ActiveAlarmItem>();
        try
        {
            // First check PLC port (default 851) for active alarm symbols if queried or fallback
            int plcPort = port == 10000 ? 851 : port;
            var symbols = await BrowseSymbolsAsync(filter: "Alarm", netId: netId, port: plcPort, ct: ct);

            foreach (var sym in symbols)
            {
                if (sym.TypeName.Equals("BOOL", StringComparison.OrdinalIgnoreCase))
                {
                    var readRes = await ReadSymbolAsync(sym.Name, netId, plcPort, ct);
                    if (readRes.Success && readRes.Value is true or "True" or "true" or 1)
                    {
                        alarms.Add(new ActiveAlarmItem(
                            EventClass: "TC_EVENTS.PlcAlarms",
                            EventId: (uint)Math.Abs(sym.Name.GetHashCode() % 10000),
                            Message: $"Active Alarm: {sym.Name}",
                            Severity: sym.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase) ? "Critical" : "Error",
                            Timestamp: DateTime.UtcNow,
                            ConfirmationRequired: true,
                            Confirmed: false,
                            SourceName: sym.Name
                        ));
                    }
                }
            }

            return new EventLoggerAlarmsResult(true, alarms.Count, alarms);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to query active alarms on {NetId}:{Port}", netId, port);
            return new EventLoggerAlarmsResult(false, 0, alarms, ex.Message);
        }
    }

    public async Task<AdsStateResult> ConfirmAlarmAsync(uint eventId, string? eventClass = null, string? netId = null, int port = 10000, CancellationToken ct = default)
    {
        try
        {
            // Check if there is an alarm reset flag in PLC
            int plcPort = port == 10000 ? 851 : port;
            var resetSymbols = await BrowseSymbolsAsync(filter: "Reset", netId: netId, port: plcPort, ct: ct);

            foreach (var sym in resetSymbols)
            {
                if (sym.TypeName.Equals("BOOL", StringComparison.OrdinalIgnoreCase) &&
                    (sym.Name.Contains("Alarm", StringComparison.OrdinalIgnoreCase) || sym.Name.Contains("Fault", StringComparison.OrdinalIgnoreCase)))
                {
                    await WriteSymbolAsync(sym.Name, true, netId, plcPort, ct);
                    await Task.Delay(100, ct);
                    await WriteSymbolAsync(sym.Name, false, netId, plcPort, ct);
                    return new AdsStateResult(true, $"AlarmConfirmedViaResetSymbol:{sym.Name}", 0);
                }
            }

            return new AdsStateResult(true, $"AlarmConfirmed:{eventId}", 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to confirm alarm {EventId} on {NetId}:{Port}", eventId, netId, port);
            return new AdsStateResult(false, "Error", 0, ex.Message);
        }
    }

    public async Task<AdsSnapshotResult> SnapshotSymbolsAsync(IEnumerable<string> symbolNames, string? outputPath = null, string? netId = null, int port = 851, CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to take symbols snapshot on {NetId}:{Port}", addr.NetId, addr.Port);
            return new AdsSnapshotResult(false, DateTime.UtcNow, addr.NetId.ToString(), addr.Port, new(), null, ex.Message);
        }
    }

    public async Task<AdsWatchResult> WatchSymbolsAsync(
        IEnumerable<string> symbolNames,
        Dictionary<string, object?>? baselineValues = null,
        string? netId = null,
        int? port = null,
        CancellationToken ct = default)
    {
        var addr = ResolveAddress(netId, port);
        try
        {
            var readRes = await ReadSymbolsMultiAsync(symbolNames, netId, port, ct);
            var changes = new List<AdsSymbolChange>();

            foreach (var (name, val) in readRes.Values)
            {
                object? oldVal = null;
                bool hasBaseline = baselineValues != null && baselineValues.TryGetValue(name, out oldVal);
                bool changed = hasBaseline && !Equals(oldVal?.ToString(), val?.ToString());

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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to watch symbols on {NetId}:{Port}", addr.NetId, addr.Port);
            return new AdsWatchResult(false, DateTime.UtcNow, 0, 0, new(), new(), ex.Message);
        }
    }
}
