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

public interface ITwinCatAdsService
{
    Task<AdsStateResult> GetStateAsync(string? netId = null, int? port = null, CancellationToken ct = default);
    Task<AdsStateResult> SetStateAsync(string targetState, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<AdsReadResult> ReadSymbolAsync(string symbolName, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<AdsWriteResult> WriteSymbolAsync(string symbolName, object value, string? netId = null, int? port = null, CancellationToken ct = default);
    Task<List<AdsSymbolInfo>> BrowseSymbolsAsync(string? filter = null, string? netId = null, int? port = null, CancellationToken ct = default);
}
