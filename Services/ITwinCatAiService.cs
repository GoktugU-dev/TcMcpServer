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

public record AmsRouteInfo(
    string Name,
    string Address,
    string NetId,
    string Type,
    string Flags
);

public record SolutionArchiveResult(
    bool Success,
    string? ArchivePath,
    int FileCount,
    long UncompressedSizeBytes,
    long CompressedSizeBytes,
    double CompressionRatio,
    string? ErrorMessage = null
);

public record CleanArtifactsResult(
    bool Success,
    string SolutionPath,
    bool DryRun,
    int DeletedFilesCount,
    int DeletedDirectoriesCount,
    double FreedSpaceMb,
    List<string> DeletedItems,
    string? ErrorMessage = null
);

public record GitignoreResult(
    bool Success,
    string FilePath,
    bool CreatedOrUpdated,
    int RulesCount,
    string? ErrorMessage = null
);

public interface ITwinCatAiService : IDisposable
{
    // Solution & Lifecycle
    Task<TwinCatActionResult> CreateSolutionAsync(string solutionFolder, string solutionName, string? projectName = null, bool addPlcProject = true, string? plcProjectName = null, string plcTemplate = "Standard PLC Template", CancellationToken ct = default);
    Task<TwinCatActionResult> CreateHmiSolutionAsync(string destinationFolder, string solutionName, string? hmiProjectName = null, string? controlLibName = null, string? sampleControlName = null, string tsVersion = "5.9.2", CancellationToken ct = default);
    Task<TwinCatActionResult> AddProjectAsync(string solutionPath, string projectName, string? destinationFolder = null, string? templatePath = null, CancellationToken ct = default);
    Task<TwinCatActionResult> AddPlcProjectAsync(string solutionPath, string plcProjectName, string templateOrPlcProjPath = "Standard PLC Template", int copyMode = 0, CancellationToken ct = default);
    Task<TwinCatActionResult> DeletePlcProjectAsync(string solutionPath, string plcProjectName, bool deleteFromDisk = false, CancellationToken ct = default);
    Task<TwinCatActionResult> DeleteProjectAsync(string solutionPath, string projectName, bool deleteFromDisk = false, CancellationToken ct = default);
    Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatActionResult> OpenSolutionForUserAsync(string solutionPath, CancellationToken ct = default);
    Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, bool visible, CancellationToken ct = default);
    Task<TwinCatBuildResult> BuildSolutionAsync(string solutionPath, bool rebuild = false, CancellationToken ct = default);
    Task<TwinCatActionResult> ActivateConfigurationAsync(string solutionPath, bool restartInRun = false, CancellationToken ct = default);
    Task<TwinCatActionResult> CreateBootProjectAsync(string solutionPath, string? plcProjectName = null, CancellationToken ct = default);
    Task<TwinCatActionResult> CloseSolutionAsync(CancellationToken ct = default);

    // Solution Archiving & Maintenance
    Task<SolutionArchiveResult> ArchiveSolutionAsync(string solutionPath, string? outputZipPath = null, CancellationToken ct = default);
    Task<CleanArtifactsResult> CleanArtifactsAsync(string solutionPath, bool dryRun = false, CancellationToken ct = default);
    Task<GitignoreResult> GenerateGitignoreAsync(string solutionFolder, bool overwrite = false, CancellationToken ct = default);

    // PLC Online Operations
    Task<TwinCatActionResult> PlcOnlineChangeAsync(string solutionPath, string? plcProjectName = null, CancellationToken ct = default);

    // AMS Routes
    Task<List<AmsRouteInfo>> ListRoutesAsync(CancellationToken ct = default);
    Task<TwinCatActionResult> AddRouteAsync(string name, string address, string netId, string routeType = "TCP_IP", CancellationToken ct = default);
    Task<TwinCatActionResult> RemoveRouteAsync(string nameOrNetId, CancellationToken ct = default);

    // Real-Time Tasks (TISR)
    Task<TwinCatActionResult> AddTaskAsync(string solutionPath, string taskName, int cycleTimeMs = 10, int priority = 20, CancellationToken ct = default);
    Task<TwinCatActionResult> ConfigureTaskAsync(string solutionPath, string taskName, int? cycleTimeMs = null, int? priority = null, CancellationToken ct = default);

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
