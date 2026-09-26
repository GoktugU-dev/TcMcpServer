using System.Threading;
using System.Threading.Tasks;

namespace TcMcpServer.Services;

public record PlcItemResult(
    bool Success,
    string Name,
    string ItemType,
    string? FilePath = null,
    string? ErrorMessage = null
);

public record PlcSourceContent(
    bool Success,
    string Name,
    string ItemType,
    string? Declaration = null,
    string? Implementation = null,
    string? ErrorMessage = null
);

public record PlcLibraryInfo(
    string Name,
    string? DefaultResolution,
    string? Namespace,
    bool IsSystemLibrary
);

public record PlcLintViolation(
    string RuleId,
    string Severity,
    string FilePath,
    string ItemName,
    int LineNumber,
    string Message,
    string Suggestion
);

public record PlcLintResult(
    bool Success,
    string PlcProjectPath,
    int ScannedFileCount,
    int ErrorCount,
    int WarningCount,
    System.Collections.Generic.List<PlcLintViolation> Violations,
    string? ErrorMessage = null
);

public interface ITwinCatPlcCodeService
{
    Task<PlcItemResult> AddPouAsync(string plcProjPath, string name, string declaration, string implementation, string? innerXml = null, string folder = "POUs", CancellationToken ct = default);
    Task<PlcItemResult> AddInterfaceAsync(string plcProjPath, string name, string declaration, string? innerXml = null, string folder = "ITFs", CancellationToken ct = default);
    Task<PlcItemResult> AddGvlAsync(string plcProjPath, string name, string declaration, string folder = "GVLs", CancellationToken ct = default);
    Task<PlcItemResult> AddDutAsync(string plcProjPath, string name, string declaration, string folder = "DUTs", CancellationToken ct = default);
    Task<PlcSourceContent> ReadSourceAsync(string plcProjPath, string name, CancellationToken ct = default);
    Task<PlcItemResult> UpdatePouAsync(string plcProjPath, string name, string declaration, string implementation, CancellationToken ct = default);
    Task<PlcItemResult> UpdateDutAsync(string plcProjPath, string name, string declaration, CancellationToken ct = default);
    Task<PlcItemResult> UpdateGvlAsync(string plcProjPath, string name, string declaration, CancellationToken ct = default);
    Task<PlcItemResult> UpdateInterfaceAsync(string plcProjPath, string name, string declaration, string? innerXml = null, CancellationToken ct = default);
    Task<PlcItemResult> SetMethodAsync(string plcProjPath, string pouName, string methodName, string declaration, string implementation, string? accessModifier = null, CancellationToken ct = default);
    Task<PlcItemResult> SetPropertyAsync(string plcProjPath, string ownerName, string propertyName, string propertyType, string? getImplementation = null, string? setImplementation = null, string? accessModifier = null, CancellationToken ct = default);

    // Code Quality & Linting
    Task<PlcLintResult> LintProjectAsync(string plcProjPath, CancellationToken ct = default);

    // Library Management
    Task<System.Collections.Generic.List<PlcLibraryInfo>> ListLibrariesAsync(string plcProjPath, CancellationToken ct = default);
    Task<PlcItemResult> AddLibraryAsync(string plcProjPath, string libraryName, string? defaultResolution = null, string? @namespace = null, CancellationToken ct = default);
    Task<PlcItemResult> RemoveLibraryAsync(string plcProjPath, string libraryName, CancellationToken ct = default);

    // Deletions
    Task<PlcItemResult> DeleteItemAsync(string plcProjPath, string itemName, CancellationToken ct = default);
    Task<PlcItemResult> DeleteMethodAsync(string plcProjPath, string pouName, string methodName, CancellationToken ct = default);
    Task<PlcItemResult> DeletePropertyAsync(string plcProjPath, string ownerName, string propertyName, CancellationToken ct = default);
}

