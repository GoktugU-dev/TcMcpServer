using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TcMcpServer.Services;

public record AdsStateResult(
    bool Success,
    string AdsState,
    short DeviceState,
    string? ErrorMessage = null
);

public record AdsSymbolInfo(
    string Name,
    string TypeName,
    int Size,
    string? Comment,
    object? CurrentValue = null
);

public record AdsReadResult(
    bool Success,
    string SymbolName,
    string? TypeName,
    object? Value,
    string? ErrorMessage = null
);

public record AdsWriteResult(
    bool Success,
    string SymbolName,
    object? WrittenValue,
    string? ErrorMessage = null
);

public record MultiReadResult(
    bool Success,
    Dictionary<string, object?> Values,
    Dictionary<string, string> Errors
);

public record MultiWriteResult(
    bool Success,
    Dictionary<string, bool> Results,
    Dictionary<string, string> Errors
);

public record NcAxisStateResult(
    bool Success,
    int AxisId,
    double ActPos,
    double SetPos,
    double ActVelo,
    double PosDiff,
    uint ErrorId,
    string? ErrorMessage = null
);

public record CoeSdoResult(
    bool Success,
    int Index,
    int SubIndex,
    string? DataHex = null,
    long? ValueInt = null,
    string? ErrorMessage = null
);

public record TwinCatSystemInfoResult(
    bool Success,
    string? DeviceName,
    string? TwinCatVersion,
    string? OsVersion,
    int ProcessorCount,
    long TotalMemoryMb,
    string? TargetNetId,
    string? ErrorMessage = null
);

public record TwinCatLicenseItem(
    string OrderNo,
    string Name,
    string LicenseId,
    string Type,
    DateTime? ExpireTime,
    int? DaysRemaining,
    bool IsExpired
);

public record TwinCatLicensesResult(
    bool Success,
    string? SystemId,
    List<TwinCatLicenseItem> Licenses,
    string? ErrorMessage = null
);

public record ActiveAlarmItem(
    string EventClass,
    uint EventId,
    string Message,
    string Severity,
    DateTime Timestamp,
    bool ConfirmationRequired,
    bool Confirmed,
    string SourceName
);

public record EventLoggerAlarmsResult(
    bool Success,
    int TotalCount,
    List<ActiveAlarmItem> Alarms,
    string? ErrorMessage = null
);

public record AdsSnapshotResult(
    bool Success,
    DateTime Timestamp,
    string TargetNetId,
    int Port,
    Dictionary<string, object?> Symbols,
    string? SavedFilePath = null,
    string? ErrorMessage = null
);

public record AdsSymbolChange(
    string SymbolName,
    object? OldValue,
    object? NewValue,
    string? TypeName,
    bool Changed
);

public record AdsWatchResult(
    bool Success,
    DateTime Timestamp,
    int TotalWatched,
    int ChangedCount,
    List<AdsSymbolChange> Changes,
    Dictionary<string, object?> CurrentValues,
    string? ErrorMessage = null
);

public interface ITwinCatAdsService
{
    Task<AdsStateResult> GetStateAsync(string? netId = null, int? port = null, CancellationToken ct = default);
    Task<AdsStateResult> SetStateAsync(string targetState, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<AdsReadResult> ReadSymbolAsync(string symbolName, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<AdsWriteResult> WriteSymbolAsync(string symbolName, object value, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<List<AdsSymbolInfo>> BrowseSymbolsAsync(string? filter = null, string? netId = null, int? port = null, int maxDepth = 6, int limit = 1000, CancellationToken ct = default);

    // PLC Runtime Control
    Task<AdsStateResult> PlcStartAsync(string? netId = null, int port = 851, CancellationToken ct = default);
    Task<AdsStateResult> PlcStopAsync(string? netId = null, int port = 851, CancellationToken ct = default);
    Task<AdsStateResult> PlcResetAsync(string? netId = null, int port = 851, CancellationToken ct = default);

    // Multi-Symbol High Speed
    Task<MultiReadResult> ReadSymbolsMultiAsync(IEnumerable<string> symbolNames, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<MultiWriteResult> WriteSymbolsMultiAsync(Dictionary<string, object> symbolValues, string? netId = null, int? port = null, CancellationToken ct = default);

    // NC Motion Live Diagnostics & Control (Port 500)
    Task<NcAxisStateResult> NcGetAxisStateAsync(int axisId = 1, string? netId = null, CancellationToken ct = default);
    Task<AdsStateResult> NcResetAxisAsync(int axisId = 1, string? netId = null, CancellationToken ct = default);
    Task<AdsStateResult> NcEnableAxisAsync(int axisId = 1, bool enable = true, double overridePercent = 100.0, string? netId = null, CancellationToken ct = default);
    Task<AdsStateResult> NcJogAxisAsync(int axisId = 1, int direction = 1, double velocity = 10.0, string? netId = null, CancellationToken ct = default);
    Task<AdsStateResult> NcHaltAxisAsync(int axisId = 1, double deceleration = 1000.0, string? netId = null, CancellationToken ct = default);

    // EtherCAT CoE (CANopen over EtherCAT SDO)
    Task<CoeSdoResult> ReadCoeSdoAsync(int index, int subIndex, int length = 4, string? netId = null, int port = 0xFFFF, CancellationToken ct = default);
    Task<CoeSdoResult> WriteCoeSdoAsync(int index, int subIndex, string dataHex, string? netId = null, int port = 0xFFFF, CancellationToken ct = default);

    // System Diagnostics & Licensing (Port 10000)
    Task<TwinCatSystemInfoResult> GetSystemInfoAsync(string? netId = null, CancellationToken ct = default);
    Task<TwinCatLicensesResult> GetLicensesAsync(string? netId = null, CancellationToken ct = default);

    // EventLogger & Alarms
    Task<EventLoggerAlarmsResult> GetActiveAlarmsAsync(string? netId = null, int port = 10000, CancellationToken ct = default);
    Task<AdsStateResult> ConfirmAlarmAsync(uint eventId, string? eventClass = null, string? netId = null, int port = 10000, CancellationToken ct = default);

    // Diagnostic Snapshot & Live Watch
    Task<AdsSnapshotResult> SnapshotSymbolsAsync(IEnumerable<string> symbolNames, string? outputPath = null, string? netId = null, int port = 851, CancellationToken ct = default);
    Task<AdsWatchResult> WatchSymbolsAsync(IEnumerable<string> symbolNames, Dictionary<string, object?>? baselineValues = null, string? netId = null, int? port = null, CancellationToken ct = default);
}
