using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using TcMcpServer.Services;

namespace TcMcpServer.Tools;

[McpServerToolType]
public class TwinCatAiTools
{
    private readonly ITwinCatAiService _aiService;

    public TwinCatAiTools(ITwinCatAiService aiService)
    {
        _aiService = aiService;
    }

    [McpServerTool]
    [Description("Open a TwinCAT 3 solution (.sln) in Visual Studio / TcXaeShell or attach to an existing running instance.")]
    public async Task<string> TwinCatOpenSolution(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.OpenSolutionAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Build / compile a TwinCAT solution and retrieve all compiler errors, warnings, line numbers, and file paths.")]
    public async Task<string> TwinCatBuild(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Whether to perform a clean rebuild (default false)")] bool rebuild = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.BuildSolutionAsync(solutionPath, rebuild, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Activate the TwinCAT configuration onto the target system and optionally restart TwinCAT in Run Mode.")]
    public async Task<string> TwinCatActivateConfig(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Whether to automatically restart TwinCAT in Run Mode after activation (default true)")] bool restartInRun = true,
        CancellationToken ct = default)
    {
        var result = await _aiService.ActivateConfigurationAsync(solutionPath, restartInRun, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Create a PLC boot project to ensure the compiled code runs automatically when TwinCAT starts.")]
    public async Task<string> TwinCatCreateBootProject(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Optional specific PLC project name (leave empty to generate boot projects for all PLC projects)")] string? plcProjectName = null,
        CancellationToken ct = default)
    {
        var result = await _aiService.CreateBootProjectAsync(solutionPath, plcProjectName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Close the active Visual Studio solution and release COM resources.")]
    public async Task<string> TwinCatCloseSolution(CancellationToken ct = default)
    {
        var result = await _aiService.CloseSolutionAsync(ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Get the target system AMS NetId configured for the TwinCAT solution.")]
    public async Task<string> TwinCatGetTargetNetId(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.GetTargetNetIdAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Set the target system AMS NetId for the TwinCAT solution (e.g., '192.168.1.50.1.1' or 'Local').")]
    public async Task<string> TwinCatSetTargetNetId(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Target AMS NetId string (e.g. '192.168.1.50.1.1' or 'Local')")] string targetNetId,
        CancellationToken ct = default)
    {
        var result = await _aiService.SetTargetNetIdAsync(solutionPath, targetNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Scan for I/O fieldbus devices (e.g. EtherCAT Master) on the target system via Automation Interface.")]
    public async Task<string> TwinCatScanDevices(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ScanDevicesAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Scan for connected EtherCAT slave terminals/boxes under an EtherCAT Master device.")]
    public async Task<string> TwinCatScanBoxes(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Tree item path to the master device (e.g. 'TIOM^Device 1 (EtherCAT)')")] string devicePath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ScanBoxesAsync(solutionPath, devicePath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Inspect and browse the configured I/O hierarchy (devices, boxes, terminals, channels) in the solution.")]
    public async Task<string> TwinCatGetIoTree(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Maximum recursion depth (default 3)")] int maxDepth = 3,
        CancellationToken ct = default)
    {
        var result = await _aiService.GetIoTreeAsync(solutionPath, maxDepth, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Link two variables in the TwinCAT configuration (e.g. PLC %I* / %Q* variable to an I/O terminal channel or NC axis variable).")]
    public async Task<string> TwinCatLinkVariables(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Full path to first variable (e.g. 'TIPC^OmniPLC^OmniPLC Instance^PlcTask Inputs^MAIN.bInput')")] string var1,
        [Description("Full path to second variable (e.g. 'TIOM^Device 1 (EtherCAT)^Term 2 (EL1008)^Channel 1^Input')")] string var2,
        CancellationToken ct = default)
    {
        var result = await _aiService.LinkVariablesAsync(solutionPath, var1, var2, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Unlink two variables in the TwinCAT configuration.")]
    public async Task<string> TwinCatUnlinkVariables(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Full path to first variable")] string var1,
        [Description("Full path to second variable")] string var2,
        CancellationToken ct = default)
    {
        var result = await _aiService.UnlinkVariablesAsync(solutionPath, var1, var2, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("List all configured NC motion axes under TINC^Axes with their IDs, names, and subtypes.")]
    public async Task<string> TwinCatListNcAxes(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ListNcAxesAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add a new NC motion axis to the TwinCAT project under TINC^Axes.")]
    public async Task<string> TwinCatAddNcAxis(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the new axis (e.g. 'Axis 1')")] string axisName,
        [Description("Axis type (1 = Continuous Axis, default 1)")] int axisType = 1,
        CancellationToken ct = default)
    {
        var result = await _aiService.AddNcAxisAsync(solutionPath, axisName, axisType, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("List all project variants in the TwinCAT project and identify the active variant.")]
    public async Task<string> TwinCatListVariants(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ListVariantsAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Switch the active project variant in the TwinCAT project.")]
    public async Task<string> TwinCatSetActiveVariant(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the variant to activate")] string variantName,
        CancellationToken ct = default)
    {
        var result = await _aiService.SetActiveVariantAsync(solutionPath, variantName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Create a new project variant in the TwinCAT project.")]
    public async Task<string> TwinCatAddVariant(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the new variant")] string variantName,
        CancellationToken ct = default)
    {
        var result = await _aiService.AddVariantAsync(solutionPath, variantName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Inspect any node in the TwinCAT system manager hierarchy (TIOM, TIPC, TINC, TISR, etc.) with child count, item types, and optional XML configuration.")]
    public async Task<string> TwinCatGetTreeItem(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Tree item path (e.g. 'TIOM', 'TIPC', 'TINC^Axes', or 'TISR^Real-Time')")] string itemPath,
        [Description("Whether to include the full raw XML definition of the item (default false)")] bool includeXml = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.GetTreeItemAsync(solutionPath, itemPath, includeXml, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Export a TwinCAT tree item configuration to an XML file.")]
    public async Task<string> TwinCatExportItem(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Tree item path to export (e.g. 'TIPC^OmniPLC' or 'TIOM^Device 1 (EtherCAT)')")] string itemPath,
        [Description("Target file path to export XML to")] string exportFilePath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ExportTreeItemAsync(solutionPath, itemPath, exportFilePath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Import an XML configuration file into a TwinCAT tree item node.")]
    public async Task<string> TwinCatImportItem(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Parent tree item path into which the item will be imported (e.g. 'TIOM' or 'TIPC')")] string parentPath,
        [Description("File path of the XML configuration to import")] string importFilePath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ImportTreeItemAsync(solutionPath, parentPath, importFilePath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Delete a project variant from the TwinCAT project.")]
    public async Task<string> TwinCatDeleteVariant(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the variant to delete")] string variantName,
        CancellationToken ct = default)
    {
        var result = await _aiService.DeleteVariantAsync(solutionPath, variantName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Delete any child item from the TwinCAT system manager tree (e.g. NC axis, EtherCAT device, box, or task) given its full path separated by '^'.")]
    public async Task<string> TwinCatDeleteTreeItem(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Full tree item path of the child to delete (e.g. 'TINC^NC-Task 1 SAF^Axes^Axis 2' or 'TIID^Device 1 (EtherCAT)^Term 2')")] string itemPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.DeleteTreeItemAsync(solutionPath, itemPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }
}
