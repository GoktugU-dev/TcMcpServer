using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TcMcpServer.Services;

public record BuildDiagnostic(
    string Severity, // "Error", "Warning", "Info"
    string Description,
    string? File,
    int Line,
    int Column,
    string? Project
);

public record TwinCatBuildResult(
    bool Success,
    int ErrorCount,
    int WarningCount,
    List<BuildDiagnostic> Diagnostics,
    string? Summary = null
);

public record TwinCatActionResult(
    bool Success,
    string Message,
    string? Details = null
);

public record IoTreeNode(
    string Name,
    string ItemType,
    string PathName,
    int ChildCount,
    List<IoTreeNode>? Children = null
);

public record NcAxisInfo(
    int Id,
    string Name,
    string ItemType,
    string PathName
);

public record VariantsInfo(
    string ActiveVariant,
    List<string> Variants
);

public record TreeItemInfo(
    bool Success,
    string? Name,
    string? ItemType,
    string? PathName,
    int ChildCount,
    List<string>? Children = null,
    string? Xml = null,
    string? Error = null
);

public interface ITwinCatAiService : IDisposable
{
    // Solution & Lifecycle
    Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatBuildResult> BuildSolutionAsync(string solutionPath, bool rebuild = false, CancellationToken ct = default);
    Task<TwinCatActionResult> ActivateConfigurationAsync(string solutionPath, bool restartInRun = true, CancellationToken ct = default);
    Task<TwinCatActionResult> CreateBootProjectAsync(string solutionPath, string? plcProjectName = null, CancellationToken ct = default);
    Task<TwinCatActionResult> CloseSolutionAsync(CancellationToken ct = default);

    // Target NetId
    Task<TwinCatActionResult> GetTargetNetIdAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatActionResult> SetTargetNetIdAsync(string solutionPath, string targetNetId, CancellationToken ct = default);

    // I/O Scanning & Browsing
    Task<TwinCatActionResult> ScanDevicesAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatActionResult> ScanBoxesAsync(string solutionPath, string devicePath, CancellationToken ct = default);
    Task<List<IoTreeNode>> GetIoTreeAsync(string solutionPath, int maxDepth = 3, CancellationToken ct = default);

    // Variable Linking
    Task<TwinCatActionResult> LinkVariablesAsync(string solutionPath, string var1, string var2, CancellationToken ct = default);
    Task<TwinCatActionResult> UnlinkVariablesAsync(string solutionPath, string var1, string var2, CancellationToken ct = default);

    // NC Motion
    Task<List<NcAxisInfo>> ListNcAxesAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatActionResult> AddNcAxisAsync(string solutionPath, string axisName, int axisType = 1, CancellationToken ct = default);

    // Project Variants
    Task<VariantsInfo?> ListVariantsAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatActionResult> SetActiveVariantAsync(string solutionPath, string variantName, CancellationToken ct = default);
    Task<TwinCatActionResult> AddVariantAsync(string solutionPath, string variantName, CancellationToken ct = default);
    Task<TwinCatActionResult> DeleteVariantAsync(string solutionPath, string variantName, CancellationToken ct = default);

    // Universal Tree Item & XML
    Task<TreeItemInfo> GetTreeItemAsync(string solutionPath, string itemPath, bool includeXml = false, CancellationToken ct = default);
    Task<TwinCatActionResult> ExportTreeItemAsync(string solutionPath, string itemPath, string exportFilePath, CancellationToken ct = default);
    Task<TwinCatActionResult> ImportTreeItemAsync(string solutionPath, string parentPath, string importFilePath, CancellationToken ct = default);
    Task<TwinCatActionResult> DeleteTreeItemAsync(string solutionPath, string itemPath, CancellationToken ct = default);
}
