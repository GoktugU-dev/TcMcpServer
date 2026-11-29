using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using TcMcpServer.Services;

namespace TcMcpServer.Tools;

[McpServerToolType]
public class TwinCatPlcCodeTools
{
    private readonly ITwinCatPlcCodeService _codeService;

    public TwinCatPlcCodeTools(ITwinCatPlcCodeService codeService)
    {
        _codeService = codeService;
    }

    [McpServerTool]
    [Description("Add a new POU (Program or Function Block) to the TwinCAT PLC project and include it in the .plcproj file.")]
    public async Task<string> PlcAddPou(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU (e.g., 'FB_MotorControl', 'PRG_Sequencer')")] string pouName,
        [Description("Declaration part in Structured Text (e.g. FUNCTION_BLOCK FB_MotorControl VAR ... END_VAR)")] string declaration,
        [Description("Implementation part in Structured Text (e.g. nSpeed := nSpeed + 1;)")] string implementation,
        [Description("Optional XML for methods and properties")] string? innerXml = null,
        [Description("Folder inside PLC project to place the POU file (default 'POUs')")] string folder = "POUs",
        CancellationToken ct = default)
    {
        var result = await _codeService.AddPouAsync(plcProjectPath, pouName, declaration, implementation, innerXml, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add a new Interface (.TcIO) to the TwinCAT PLC project and include it in the .plcproj file.")]
    public async Task<string> PlcAddInterface(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the Interface (e.g., 'I_Motor', 'I_Device')")] string interfaceName,
        [Description("Declaration part in Structured Text (e.g. INTERFACE I_Motor)")] string declaration,
        [Description("Optional XML for interface methods and properties")] string? innerXml = null,
        [Description("Folder inside PLC project to place the Interface file (default 'ITFs')")] string folder = "ITFs",
        CancellationToken ct = default)
    {
        var result = await _codeService.AddInterfaceAsync(plcProjectPath, interfaceName, declaration, innerXml, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add a new GVL (Global Variable List) to the TwinCAT PLC project and include it in the .plcproj file.")]
    public async Task<string> PlcAddGvl(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the GVL (e.g., 'GVL_HMI', 'GVL_Alarms')")] string gvlName,
        [Description("Declaration part in Structured Text (e.g. VAR_GLOBAL ... END_VAR)")] string declaration,
        [Description("Folder inside PLC project to place the GVL file (default 'GVLs')")] string folder = "GVLs",
        CancellationToken ct = default)
    {
        var result = await _codeService.AddGvlAsync(plcProjectPath, gvlName, declaration, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add a new DUT (Data Unit Type - Struct, Enum, or Alias) to the TwinCAT PLC project and include it in the .plcproj file.")]
    public async Task<string> PlcAddDut(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the DUT (e.g., 'ST_MotorData', 'E_MachineState')")] string dutName,
        [Description("Declaration part in Structured Text (e.g. TYPE ST_MotorData : STRUCT ... END_STRUCT END_TYPE)")] string declaration,
        [Description("Folder inside PLC project to place the DUT file (default 'DUTs')")] string folder = "DUTs",
        CancellationToken ct = default)
    {
        var result = await _codeService.AddDutAsync(plcProjectPath, dutName, declaration, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("List the PLC source files included in a project with their name, item type, and project-relative path.")]
    public async Task<string> PlcListItems(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        CancellationToken ct = default)
    {
        var result = await _codeService.ListItemsAsync(plcProjectPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Read the Structured Text declaration and implementation source code of an included POU, GVL, DUT, or interface.")]
    public async Task<string> PlcReadSource(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU, GVL, DUT, or interface to inspect")] string itemName,
        CancellationToken ct = default)
    {
        var result = await _codeService.ReadSourceAsync(plcProjectPath, itemName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Update the Structured Text declaration and implementation of an existing POU.")]
    public async Task<string> PlcUpdatePou(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU to update (e.g., 'MAIN')")] string pouName,
        [Description("New declaration part in Structured Text")] string declaration,
        [Description("New implementation part in Structured Text")] string implementation,
        CancellationToken ct = default)
    {
        var result = await _codeService.UpdatePouAsync(plcProjectPath, pouName, declaration, implementation, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("List all library placeholder references and dependencies in a TwinCAT PLC project (.plcproj).")]
    public async Task<string> PlcListLibraries(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        CancellationToken ct = default)
    {
        var result = await _codeService.ListLibrariesAsync(plcProjectPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add a library placeholder reference (e.g. 'Tc2_Standard', 'Tc2_Math', 'Tc3_JsonXml') to a TwinCAT PLC project.")]
    public async Task<string> PlcAddLibrary(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the library (e.g. 'Tc2_Math', 'Tc3_JsonXml')")] string libraryName,
        [Description("Optional default resolution (defaults to '<libraryName>, * (Beckhoff Automation GmbH)')")] string? defaultResolution = null,
        [Description("Optional library namespace (defaults to library name)")] string? @namespace = null,
        CancellationToken ct = default)
    {
        var result = await _codeService.AddLibraryAsync(plcProjectPath, libraryName, defaultResolution, @namespace, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Remove a library placeholder reference from a TwinCAT PLC project (.plcproj).")]
    public async Task<string> PlcRemoveLibrary(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the library to remove")] string libraryName,
        CancellationToken ct = default)
    {
        var result = await _codeService.RemoveLibraryAsync(plcProjectPath, libraryName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Update the Structured Text definition of an existing DUT (Data Unit Type - Struct, Enum, or Alias).")]
    public async Task<string> PlcUpdateDut(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the DUT to update (e.g. 'ST_MotorStatus')")] string dutName,
        [Description("New Structured Text declaration (e.g. TYPE ST_MotorStatus : STRUCT ... END_STRUCT END_TYPE)")] string declaration,
        CancellationToken ct = default)
    {
        var result = await _codeService.UpdateDutAsync(plcProjectPath, dutName, declaration, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Update the Structured Text variable list of an existing GVL (Global Variable List).")]
    public async Task<string> PlcUpdateGvl(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the GVL to update (e.g. 'GVL_App')")] string gvlName,
        [Description("New Structured Text declaration (e.g. VAR_GLOBAL ... END_VAR)")] string declaration,
        CancellationToken ct = default)
    {
        var result = await _codeService.UpdateGvlAsync(plcProjectPath, gvlName, declaration, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Update an existing Interface (.TcIO) declaration and optional methods/properties.")]
    public async Task<string> PlcUpdateInterface(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the Interface to update (e.g. 'I_Motor')")] string interfaceName,
        [Description("New Structured Text declaration (e.g. INTERFACE I_Motor)")] string declaration,
        [Description("Optional new methods and properties XML snippet")] string? innerXml = null,
        CancellationToken ct = default)
    {
        var result = await _codeService.UpdateInterfaceAsync(plcProjectPath, interfaceName, declaration, innerXml, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add or update a Method on an existing POU with optional access modifier ('PUBLIC', 'PRIVATE', 'PROTECTED', 'INTERNAL') and optional folder inside POU.")]
    public async Task<string> PlcSetMethod(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU (e.g. 'FB_Motor')")] string pouName,
        [Description("Name of the Method (e.g. 'CalculateChecksum', 'ResetFault')")] string methodName,
        [Description("Method declaration in Structured Text (e.g. METHOD CalculateChecksum : BOOL VAR_INPUT ... END_VAR)")] string declaration,
        [Description("Method implementation in Structured Text")] string implementation,
        [Description("Optional access modifier: 'PUBLIC', 'PRIVATE', 'PROTECTED', or 'INTERNAL' (default PUBLIC)")] string? accessModifier = null,
        [Description("Optional folder path inside the POU (e.g. 'Methods', 'Internal', 'Methods\\Sub'). Pass empty string to move to root.")] string? folder = null,
        CancellationToken ct = default)
    {
        var result = await _codeService.SetMethodAsync(plcProjectPath, pouName, methodName, declaration, implementation, accessModifier, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add or update a Property on an existing POU or Interface with optional Getter, Setter, access modifier, and folder inside POU.")]
    public async Task<string> PlcSetProperty(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the owner POU or Interface (e.g. 'FB_Motor', 'I_Motor')")] string ownerName,
        [Description("Name of the Property (e.g. 'Speed', 'Status')")] string propertyName,
        [Description("Data type of the Property (e.g. 'LREAL', 'BOOL', 'ST_MotorStatus')")] string propertyType,
        [Description("Implementation of the Getter (leave null for set-only or interface)")] string? getImplementation = null,
        [Description("Implementation of the Setter (leave null for read-only or interface)")] string? setImplementation = null,
        [Description("Optional access modifier: 'PUBLIC', 'PRIVATE', 'PROTECTED', or 'INTERNAL'")] string? accessModifier = null,
        [Description("Optional folder path inside the POU or Interface (e.g. 'Properties', 'Config'). Pass empty string to move to root.")] string? folder = null,
        CancellationToken ct = default)
    {
        var result = await _codeService.SetPropertyAsync(plcProjectPath, ownerName, propertyName, propertyType, getImplementation, setImplementation, accessModifier, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Add a folder inside an existing POU or Interface (.TcPOU, .TcIO) to organize Methods, Properties, and Actions.")]
    public async Task<string> PlcAddPouFolder(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU or Interface (e.g. 'FB_EventBase', 'I_Motor')")] string pouName,
        [Description("Name of the folder to create inside the POU (e.g. 'Methods', 'Properties', or 'Internal\\Math')")] string folderName,
        CancellationToken ct = default)
    {
        var result = await _codeService.AddPouFolderAsync(plcProjectPath, pouName, folderName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Move an existing Method, Property, Action, or Transition into or out of a folder inside a POU.")]
    public async Task<string> PlcSetItemFolder(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU (e.g. 'FB_EventBase')")] string pouName,
        [Description("Name of the item to move (e.g. 'ClearAlarm', 'bAnyAlarmActive')")] string itemName,
        [Description("Folder path to move into (e.g. 'Methods', 'Properties', 'Internal'). Leave null or empty to move to root.")] string? folder = null,
        CancellationToken ct = default)
    {
        var result = await _codeService.SetPouItemFolderAsync(plcProjectPath, pouName, itemName, folder, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Delete a folder inside an existing POU or Interface (.TcPOU, .TcIO). If recursive is false, contents are moved to the root.")]
    public async Task<string> PlcDeletePouFolder(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU or Interface (e.g. 'FB_EventBase', 'I_Motor')")] string pouName,
        [Description("Name of the folder to delete (e.g. 'Methods', 'Properties')")] string folderName,
        [Description("If true, all methods and properties inside the folder are also deleted; if false, items are moved to root (default false)")] bool recursive = false,
        CancellationToken ct = default)
    {
        var result = await _codeService.DeletePouFolderAsync(plcProjectPath, pouName, folderName, recursive, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Remove a POU, GVL, DUT, or interface from the .plcproj. Project-local source files are deleted. Linked files and files outside the project directory are retained.")]
    public async Task<string> PlcDeleteItem(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the item to delete (e.g. 'FB_Motor', 'ST_MotorStatus', 'GVL_App', 'I_Motor')")] string itemName,
        CancellationToken ct = default)
    {
        var result = await _codeService.DeleteItemAsync(plcProjectPath, itemName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Delete a Method from an existing POU (.TcPOU).")]
    public async Task<string> PlcDeleteMethod(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the POU (e.g. 'FB_Motor')")] string pouName,
        [Description("Name of the Method to delete (e.g. 'mInternalCheck')")] string methodName,
        CancellationToken ct = default)
    {
        var result = await _codeService.DeleteMethodAsync(plcProjectPath, pouName, methodName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Delete a Property from an existing POU (.TcPOU) or Interface (.TcIO).")]
    public async Task<string> PlcDeleteProperty(
        [Description("Full path to the .plcproj file or project directory")] string plcProjectPath,
        [Description("Name of the owner POU or Interface (e.g. 'FB_Motor', 'I_Motor')")] string ownerName,
        [Description("Name of the Property to delete (e.g. 'IsReady')")] string propertyName,
        CancellationToken ct = default)
    {
        var result = await _codeService.DeletePropertyAsync(plcProjectPath, ownerName, propertyName, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Run a comprehensive static analysis and architecture lint check on a PLC project (detects FB in GVL, missing qualified_only, naming violations, empty POUs).")]
    public async Task<string> PlcLintProject(
        [Description("Full path to the .plcproj file or PLC project directory")] string plcProjectPath,
        CancellationToken ct = default)
    {
        var result = await _codeService.LintProjectAsync(plcProjectPath, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Find all references and usages of an identifier (variable, POU, DUT, method) across all PLC source files (.TcPOU, .TcGVL, .TcDUT, .TcIO).")]
    public async Task<string> PlcFindReferences(
        [Description("Full path to the .plcproj file or PLC project directory")] string plcProjectPath,
        [Description("Identifier or symbol name to search for (e.g. 'stStepProgress', 'fbMotor', 'bStart')")] string identifier,
        [Description("Whether to match exact whole words only (default true)")] bool matchWholeWord = true,
        CancellationToken ct = default)
    {
        var result = await _codeService.FindReferencesAsync(plcProjectPath, identifier, matchWholeWord, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }

    [McpServerTool]
    [Description("Generate a clean Structured Text diff between two PLC items (POUs, GVLs, DUTs) without XML noise.")]
    public async Task<string> PlcDiffSource(
        [Description("Full path to the .plcproj file or PLC project directory")] string plcProjectPath,
        [Description("Name of the first PLC item (e.g. 'MAIN' or 'FB_Motor_V1')")] string itemA,
        [Description("Name of the second PLC item (e.g. 'MAIN_Backup' or 'FB_Motor_V2')")] string itemB,
        CancellationToken ct = default)
    {
        var result = await _codeService.DiffSourceAsync(plcProjectPath, itemA, itemB, ct);
        return JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
    }
}
