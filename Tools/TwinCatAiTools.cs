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

    [McpServerTool(Name = "twincat_create_solution")]
    [Description("Create a brand-new TwinCAT 3 Solution (.sln), XAE Project (.tsproj), and optionally a standard PLC Project (.plcproj) from scratch using Beckhoff automation templates.")]
    public async Task<string> TwinCatCreateSolution(
        [Description("Directory folder where the new solution folder will be created")] string solutionFolder,
        [Description("Name of the solution (e.g. 'PackagingMachine')")] string solutionName,
        [Description("Name of the TwinCAT XAE project (default: same as solution name)")] string? projectName = null,
        [Description("Whether to automatically generate and attach a standard PLC project (default true)")] bool addPlcProject = true,
        [Description("Name of the PLC project (default 'PLC1')")] string? plcProjectName = null,
        [Description("PLC template name or existing .plcproj path (default 'Standard PLC Template')")] string plcTemplate = "Standard PLC Template",
        CancellationToken ct = default)
    {
        var result = await _aiService.CreateSolutionAsync(solutionFolder, solutionName, projectName, addPlcProject, plcProjectName, plcTemplate, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_create_hmi_solution")]
    [Description("Create a brand-new TwinCAT HMI Solution (.sln), HMI Project (.hmiproj), and Framework Control Project (.hmiextproj) from the installed TwinCAT HMI Engineering templates with automated ProjectReference, server virtual directories, and tchmiconfig.json integration.")]
    public async Task<string> TwinCatCreateHmiSolution(
        [Description("Directory folder where the new solution folder will be created")] string destinationFolder,
        [Description("Name of the solution (e.g. 'PackagingHmi')")] string solutionName,
        [Description("Name of the HMI project (default: same as solution name)")] string? hmiProjectName = null,
        [Description("Name of the framework control library project (default: '{SolutionName}.Controls')")] string? controlLibName = null,
        [Description("Name of the initial framework control (default: '{ControlLibName}Control')")] string? sampleControlName = null,
        [Description("TypeScript MSBuild package version (default: '5.9.2')")] string tsVersion = "5.9.2",
        CancellationToken ct = default)
    {
        var result = await _aiService.CreateHmiSolutionAsync(destinationFolder, solutionName, hmiProjectName, controlLibName, sampleControlName, tsVersion, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_add_project")]
    [Description("Add a new TwinCAT XAE project (.tsproj) to an existing open solution using Beckhoff project template.")]
    public async Task<string> TwinCatAddProject(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the new TwinCAT project to create and add")] string projectName,
        [Description("Optional destination folder (defaults to subfolder in solution directory)")] string? destinationFolder = null,
        [Description("Optional custom path to TwinCAT Project.tsproj template (defaults to auto-detected installation template)")] string? templatePath = null,
        CancellationToken ct = default)
    {
        var result = await _aiService.AddProjectAsync(solutionPath, projectName, destinationFolder, templatePath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_add_plc_project")]
    [Description("Add a new PLC project to an existing TwinCAT solution under TIPC (from standard template, empty template, or existing .plcproj file).")]
    public async Task<string> TwinCatAddPlcProject(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the PLC project (e.g. 'PLC1' or 'SafetyPlc')")] string plcProjectName,
        [Description("Template name ('Standard PLC Template', 'Empty PLC Template') or full path to an existing .plcproj file (default 'Standard PLC Template')")] string templateOrPlcProjPath = "Standard PLC Template",
        [Description("Copy mode when importing existing .plcproj: 0 = Copy to solution, 1 = Move to solution, 2 = Reference original (default 0)")] int copyMode = 0,
        CancellationToken ct = default)
    {
        var result = await _aiService.AddPlcProjectAsync(solutionPath, plcProjectName, templateOrPlcProjPath, copyMode, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_delete_plc_project")]
    [Description("Remove and delete a PLC project from a TwinCAT solution tree (under TIPC), with optional cleanup of physical files on disk.")]
    public async Task<string> TwinCatDeletePlcProject(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the PLC project to remove (e.g. 'PLC1')")] string plcProjectName,
        [Description("Whether to also permanently delete the PLC project folder and files from disk (default false)")] bool deleteFromDisk = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.DeletePlcProjectAsync(solutionPath, plcProjectName, deleteFromDisk, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_delete_project")]
    [Description("Remove and delete a TwinCAT project (.tsproj) from the Visual Studio solution, with optional cleanup of physical files on disk.")]
    public async Task<string> TwinCatDeleteProject(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the project to remove from solution")] string projectName,
        [Description("Whether to also permanently delete the project folder and files from disk (default false)")] bool deleteFromDisk = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.DeleteProjectAsync(solutionPath, projectName, deleteFromDisk, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_open_solution")]
    [Description("Open a TwinCAT 3 solution (.sln) in Visual Studio / TcXaeShell or attach to an existing running instance.")]
    public async Task<string> TwinCatOpenSolution(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Whether to show the Visual Studio IDE window on screen (default false for background mode)")] bool visible = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.OpenSolutionAsync(solutionPath, visible, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_build")]
    [Description("Build / compile a TwinCAT solution and retrieve all compiler errors, warnings, line numbers, and file paths.")]
    public async Task<string> TwinCatBuild(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Whether to perform a clean rebuild (default false)")] bool rebuild = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.BuildSolutionAsync(solutionPath, rebuild, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_activate_config")]
    [Description("Activate the TwinCAT configuration onto the target system and optionally restart TwinCAT in Run Mode.")]
    public async Task<string> TwinCatActivateConfig(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Whether to restart TwinCAT in Run Mode after activation (default false)")] bool restartInRun = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.ActivateConfigurationAsync(solutionPath, restartInRun, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_create_boot_project")]
    [Description("Create a PLC boot project to ensure the compiled code runs automatically when TwinCAT starts.")]
    public async Task<string> TwinCatCreateBootProject(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Optional expected name of the sole PLC project (leave empty to generate boot projects for all PLC projects)")] string? plcProjectName = null,
        CancellationToken ct = default)
    {
        var result = await _aiService.CreateBootProjectAsync(solutionPath, plcProjectName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_close_solution")]
    [Description("Close the automation-owned IDE or detach from a user-controlled IDE session.")]
    public async Task<string> TwinCatCloseSolution(CancellationToken ct = default)
    {
        var result = await _aiService.CloseSolutionAsync(ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_archive_solution")]
    [Description("Create a ZIP archive of a TwinCAT solution while excluding build artifacts, local settings, common credential files, and nested archives by name. File contents are not scanned for secrets.")]
    public async Task<string> TwinCatArchiveSolution(
        [Description("Full path to the TwinCAT solution file (.sln) or solution folder")] string solutionPath,
        [Description("Optional target zip file path (defaults to SolutionName_Archive_Timestamp.zip in solution directory)")] string? outputZipPath = null,
        CancellationToken ct = default)
    {
        var result = await _aiService.ArchiveSolutionAsync(solutionPath, outputZipPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_clean_artifacts")]
    [Description("Clean build artifacts, intermediate compiler files, and user caches (_CompileInfo, _Boot, .vs, *.tpy, *.wep, *.suo, *.user) from a TwinCAT solution.")]
    public async Task<string> TwinCatCleanArtifacts(
        [Description("Full path to the TwinCAT solution file (.sln) or solution folder")] string solutionPath,
        [Description("If true, only previews the files and bytes that would be deleted without actually deleting (default false)")] bool dryRun = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.CleanArtifactsAsync(solutionPath, dryRun, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_generate_gitignore")]
    [Description("Generate or update an official, battle-tested .gitignore file optimized for Beckhoff TwinCAT 3 (XAE, PLC, HMI, and Scope).")]
    public async Task<string> TwinCatGenerateGitignore(
        [Description("Directory folder of the TwinCAT solution or project")] string solutionFolder,
        [Description("Whether to overwrite an existing .gitignore file entirely (default false appends missing rules)")] bool overwrite = false,
        CancellationToken ct = default)
    {
        var result = await _aiService.GenerateGitignoreAsync(solutionFolder, overwrite, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Trigger the TwinCAT PLC Online Change command for a solution containing one TwinCAT project and one PLC project.")]
    public async Task<string> PlcOnlineChange(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Optional expected name of the sole PLC project")] string? plcProjectName = null,
        CancellationToken ct = default)
    {
        var result = await _aiService.PlcOnlineChangeAsync(solutionPath, plcProjectName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_list_routes")]
    [Description("List all configured static AMS routes from StaticRoutes.xml (Name, Address, NetId, Type, Flags).")]
    public async Task<string> TwinCatListRoutes(CancellationToken ct = default)
    {
        var result = await _aiService.ListRoutesAsync(ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_add_route")]
    [Description("Add or update a persistent static AMS route to connect to a remote TwinCAT IPC/PLC.")]
    public async Task<string> TwinCatAddRoute(
        [Description("Descriptive name of the remote route (e.g. 'CX-PackagingLine')")] string name,
        [Description("IP address or hostname of the remote controller (e.g. '192.0.2.50')")] string address,
        [Description("AMS NetId of the remote controller (e.g. '192.0.2.50.1.1')")] string netId,
        [Description("Connection type (default 'TCP_IP')")] string routeType = "TCP_IP",
        CancellationToken ct = default)
    {
        var result = await _aiService.AddRouteAsync(name, address, netId, routeType, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_remove_route")]
    [Description("Remove a persistent static AMS route from StaticRoutes.xml by name or NetId.")]
    public async Task<string> TwinCatRemoveRoute(
        [Description("Name or AMS NetId of the route to remove")] string nameOrNetId,
        CancellationToken ct = default)
    {
        var result = await _aiService.RemoveRouteAsync(nameOrNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_add_task")]
    [Description("Create a new Real-Time Task under TISR^Real-Time Configuration^Tasks with specified cycle time and priority.")]
    public async Task<string> TwinCatAddTask(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the task to create (e.g. 'PlcTask_Fast' or 'Task_Motion')")] string taskName,
        [Description("Cycle time in milliseconds (default 10)")] int cycleTimeMs = 10,
        [Description("Task priority (lower number = higher priority, default 20)")] int priority = 20,
        CancellationToken ct = default)
    {
        var result = await _aiService.AddTaskAsync(solutionPath, taskName, cycleTimeMs, priority, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_configure_task")]
    [Description("Configure the cycle time (in ms) and priority of an existing Real-Time Task in the TwinCAT solution.")]
    public async Task<string> TwinCatConfigureTask(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the task to configure")] string taskName,
        [Description("Optional new cycle time in milliseconds")] int? cycleTimeMs = null,
        [Description("Optional new priority")] int? priority = null,
        CancellationToken ct = default)
    {
        var result = await _aiService.ConfigureTaskAsync(solutionPath, taskName, cycleTimeMs, priority, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_get_target_net_id")]
    [Description("Get the target system AMS NetId configured for the TwinCAT solution.")]
    public async Task<string> TwinCatGetTargetNetId(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.GetTargetNetIdAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_set_target_net_id")]
    [Description("Set the target system AMS NetId for the TwinCAT solution (e.g., '192.0.2.50.1.1' or 'Local').")]
    public async Task<string> TwinCatSetTargetNetId(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Target AMS NetId string (e.g. '192.0.2.50.1.1' or 'Local')")] string targetNetId,
        CancellationToken ct = default)
    {
        var result = await _aiService.SetTargetNetIdAsync(solutionPath, targetNetId, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_scan_devices")]
    [Description("Scan for I/O fieldbus devices (e.g. EtherCAT Master) on the target system via Automation Interface.")]
    public async Task<string> TwinCatScanDevices(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ScanDevicesAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_scan_boxes")]
    [Description("Scan for connected EtherCAT slave terminals/boxes under an EtherCAT Master device.")]
    public async Task<string> TwinCatScanBoxes(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Tree item path to the master device (e.g. 'TIOM^Device 1 (EtherCAT)')")] string devicePath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ScanBoxesAsync(solutionPath, devicePath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_get_io_tree")]
    [Description("Inspect and browse the configured I/O hierarchy (devices, boxes, terminals, channels) in the solution.")]
    public async Task<string> TwinCatGetIoTree(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Maximum recursion depth (default 3)")] int maxDepth = 3,
        CancellationToken ct = default)
    {
        var result = await _aiService.GetIoTreeAsync(solutionPath, maxDepth, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_link_variables")]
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

    [McpServerTool(Name = "twincat_unlink_variables")]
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

    [McpServerTool(Name = "twincat_list_nc_axes")]
    [Description("List all configured NC motion axes under TINC^Axes with their IDs, names, and subtypes.")]
    public async Task<string> TwinCatListNcAxes(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ListNcAxesAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_add_nc_axis")]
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

    [McpServerTool(Name = "twincat_list_variants")]
    [Description("List all project variants in the TwinCAT project and identify the active variant.")]
    public async Task<string> TwinCatListVariants(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        CancellationToken ct = default)
    {
        var result = await _aiService.ListVariantsAsync(solutionPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_set_active_variant")]
    [Description("Switch the active project variant in the TwinCAT project.")]
    public async Task<string> TwinCatSetActiveVariant(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the variant to activate")] string variantName,
        CancellationToken ct = default)
    {
        var result = await _aiService.SetActiveVariantAsync(solutionPath, variantName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_add_variant")]
    [Description("Create a new project variant in the TwinCAT project.")]
    public async Task<string> TwinCatAddVariant(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the new variant")] string variantName,
        CancellationToken ct = default)
    {
        var result = await _aiService.AddVariantAsync(solutionPath, variantName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_get_tree_item")]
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

    [McpServerTool(Name = "twincat_export_item")]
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

    [McpServerTool(Name = "twincat_import_item")]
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

    [McpServerTool(Name = "twincat_delete_variant")]
    [Description("Delete a project variant from the TwinCAT project.")]
    public async Task<string> TwinCatDeleteVariant(
        [Description("Full path to the TwinCAT solution file (.sln)")] string solutionPath,
        [Description("Name of the variant to delete")] string variantName,
        CancellationToken ct = default)
    {
        var result = await _aiService.DeleteVariantAsync(solutionPath, variantName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool(Name = "twincat_delete_tree_item")]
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
