using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.Extensions.Logging;
using TcMcpServer.Core;

namespace TcMcpServer.Services;

public class TwinCatAiService : ITwinCatAiService
{
    private readonly ILogger<TwinCatAiService> _logger;
    private readonly StaTaskRunner _staRunner = new();
    private DTE? _activeDte;
    private string? _activeSolutionPath;
    private bool _ownsDteInstance;

    public TwinCatAiService(ILogger<TwinCatAiService> logger)
    {
        _logger = logger;
    }

    public async Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, CancellationToken ct = default)
    {
        if (!File.Exists(solutionPath))
        {
            return new TwinCatActionResult(false, $"Solution file not found: {solutionPath}");
        }

        string fullPath = Path.GetFullPath(solutionPath);

        Console.Error.WriteLine($"[TwinCatAiService] OpenSolutionAsync requested for: {fullPath}");
        return await _staRunner.RunAsync(() =>
        {
            try
            {
                // Check if already open
                if (_activeDte != null && string.Equals(_activeSolutionPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("[TwinCatAiService] Solution is already active in cached DTE.");
                    return new TwinCatActionResult(true, $"Solution is already open in Visual Studio: {fullPath}");
                }

                Console.Error.WriteLine("[TwinCatAiService] Checking running DTE...");
                var runningDte = FindRunningDte(fullPath);
                if (runningDte != null)
                {
                    Console.Error.WriteLine("[TwinCatAiService] Attached to running DTE instance.");
                    _activeDte = runningDte;
                    _activeSolutionPath = fullPath;
                    _ownsDteInstance = false;
                    return new TwinCatActionResult(true, $"Attached to already running Visual Studio instance for {Path.GetFileName(fullPath)}");
                }

                Console.Error.WriteLine("[TwinCatAiService] Creating new DTE instance via Activator...");
                var dte = CreateNewDte();
                if (dte == null)
                {
                    Console.Error.WriteLine("[TwinCatAiService] Failed to create DTE instance.");
                    return new TwinCatActionResult(false, "Could not launch Visual Studio / TcXaeShell instance. Verify VS 2022 / 2019 installation.");
                }

                Console.Error.WriteLine("[TwinCatAiService] DTE created. Setting MainWindow.Visible...");
                dte.MainWindow.Visible = true;
                Console.Error.WriteLine("[TwinCatAiService] Opening solution in DTE...");
                dte.Solution.Open(fullPath);
                Console.Error.WriteLine("[TwinCatAiService] Solution opened successfully.");

                _activeDte = dte;
                _activeSolutionPath = fullPath;
                _ownsDteInstance = true;

                return new TwinCatActionResult(true, $"Successfully opened solution {Path.GetFileName(fullPath)} in new Visual Studio instance.");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[TwinCatAiService] Error in OpenSolutionAsync: {ex}");
                _logger.LogError(ex, "Failed to open solution {SolutionPath}", fullPath);
                return new TwinCatActionResult(false, $"Failed to open solution: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatBuildResult> BuildSolutionAsync(string solutionPath, bool rebuild = false, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success)
        {
            return new TwinCatBuildResult(false, 1, 0, new List<BuildDiagnostic>
            {
                new("Error", openRes.Message, solutionPath, 0, 0, null)
            }, openRes.Message);
        }

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var dte = _activeDte!;
                var solutionBuild = dte.Solution.SolutionBuild;

                if (rebuild)
                {
                    solutionBuild.Clean(true);
                }

                solutionBuild.Build(true); // WaitForBuildToFinish = true

                // Collect diagnostics from ErrorList
                var diagnostics = new List<BuildDiagnostic>();
                var dte2 = (DTE2)dte;
                var errorList = dte2.ToolWindows.ErrorList;
                var errorItems = errorList.ErrorItems;

                int errorCount = 0;
                int warningCount = 0;

                for (int i = 1; i <= errorItems.Count; i++)
                {
                    var item = errorItems.Item(i);
                    string severity = item.ErrorLevel switch
                    {
                        vsBuildErrorLevel.vsBuildErrorLevelHigh => "Error",
                        vsBuildErrorLevel.vsBuildErrorLevelMedium => "Warning",
                        _ => "Info"
                    };

                    if (severity == "Error") errorCount++;
                    else if (severity == "Warning") warningCount++;

                    diagnostics.Add(new BuildDiagnostic(
                        Severity: severity,
                        Description: item.Description,
                        File: item.FileName,
                        Line: item.Line,
                        Column: item.Column,
                        Project: item.Project
                    ));
                }

                bool success = errorCount == 0 && solutionBuild.LastBuildInfo == 0;
                string summary = success
                    ? $"Build succeeded with {warningCount} warning(s)."
                    : $"Build failed with {errorCount} error(s) and {warningCount} warning(s).";

                return new TwinCatBuildResult(success, errorCount, warningCount, diagnostics, summary);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Build failed with exception");
                return new TwinCatBuildResult(false, 1, 0, new List<BuildDiagnostic>
                {
                    new("Error", ex.Message, null, 0, 0, null)
                }, ex.Message);
            }
        });
    }

    public async Task<TwinCatActionResult> ActivateConfigurationAsync(string solutionPath, bool restartInRun = true, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null)
                {
                    return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                }

                sysMan.ActivateConfiguration();

                if (restartInRun)
                {
                    sysMan.StartRestartTwinCAT();
                }

                return new TwinCatActionResult(
                    true,
                    restartInRun
                        ? "Configuration activated and TwinCAT restarted in Run mode successfully."
                        : "Configuration activated successfully."
                );
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to activate configuration");
                return new TwinCatActionResult(false, $"ActivateConfiguration failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> CreateBootProjectAsync(string solutionPath, string? plcProjectName = null, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null)
                {
                    return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                }

                dynamic tipcTree = sysMan.LookupTreeItem("TIPC");
                if (tipcTree == null)
                {
                    return new TwinCatActionResult(false, "Could not locate TIPC node in TwinCAT system tree.");
                }

                if (!string.IsNullOrWhiteSpace(plcProjectName))
                {
                    dynamic plcItem = sysMan.LookupTreeItem($"TIPC^{plcProjectName}");
                    if (plcItem == null)
                    {
                        return new TwinCatActionResult(false, $"PLC project '{plcProjectName}' not found under TIPC.");
                    }
                    plcItem.CreateBootProject(true);
                    return new TwinCatActionResult(true, $"Boot project created for PLC project '{plcProjectName}'.");
                }

                // Otherwise iterate all child items in TIPC and create boot projects
                int count = 0;
                for (int i = 1; i <= tipcTree.ChildCount; i++)
                {
                    dynamic child = tipcTree.Child(i);
                    try
                    {
                        child.CreateBootProject(true);
                        count++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Error creating boot project for child {ChildName}", (string)child.Name);
                    }
                }

                return new TwinCatActionResult(true, $"Boot project created for {count} PLC project(s).");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create boot project");
                return new TwinCatActionResult(false, $"CreateBootProject failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> CloseSolutionAsync(CancellationToken ct = default)
    {
        return await _staRunner.RunAsync(() =>
        {
            try
            {
                if (_activeDte != null)
                {
                    _activeDte.Solution.Close(false);
                    if (_ownsDteInstance)
                    {
                        _activeDte.Quit();
                    }
                    _activeDte = null;
                    _activeSolutionPath = null;
                }
                return new TwinCatActionResult(true, "Solution closed.");
            }
            catch (Exception ex)
            {
                return new TwinCatActionResult(false, $"Failed to close solution: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> GetTargetNetIdAsync(string solutionPath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                string netId = (string)sysMan.GetTargetNetId();
                return new TwinCatActionResult(true, $"Target NetId: {netId}", netId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get target NetId");
                return new TwinCatActionResult(false, $"GetTargetNetId failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> SetTargetNetIdAsync(string solutionPath, string targetNetId, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                sysMan.SetTargetNetId(targetNetId);
                return new TwinCatActionResult(true, $"Successfully set Target NetId to: {targetNetId}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to set target NetId");
                return new TwinCatActionResult(false, $"SetTargetNetId failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> ScanDevicesAsync(string solutionPath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                dynamic ioTree = sysMan.LookupTreeItem("TIOM");
                if (ioTree == null) return new TwinCatActionResult(false, "Could not locate TIOM (I/O) tree item.");

                ioTree.ScanDevices();
                return new TwinCatActionResult(true, "I/O ScanDevices completed successfully.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to scan I/O devices");
                return new TwinCatActionResult(false, $"ScanDevices failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> ScanBoxesAsync(string solutionPath, string devicePath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                dynamic deviceItem = sysMan.LookupTreeItem(devicePath);
                if (deviceItem == null) return new TwinCatActionResult(false, $"Could not locate device at path: {devicePath}");

                deviceItem.ScanBoxes();
                return new TwinCatActionResult(true, $"ScanBoxes completed successfully on {devicePath}.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to scan boxes on {DevicePath}", devicePath);
                return new TwinCatActionResult(false, $"ScanBoxes failed: {ex.Message}");
            }
        });
    }

    public async Task<List<IoTreeNode>> GetIoTreeAsync(string solutionPath, int maxDepth = 3, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return new List<IoTreeNode>();

        return await _staRunner.RunAsync(() =>
        {
            var result = new List<IoTreeNode>();
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return result;
                dynamic ioTree = sysMan.LookupTreeItem("TIOM");
                if (ioTree == null) return result;

                int childCount = (int)ioTree.ChildCount;
                for (int i = 1; i <= childCount; i++)
                {
                    try
                    {
                        dynamic child = ioTree.Child(i);
                        result.Add(BuildTreeNode(child, 1, maxDepth));
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get I/O tree");
            }
            return result;
        });
    }

    private static IoTreeNode BuildTreeNode(dynamic item, int currentDepth, int maxDepth)
    {
        string name = (string)item.Name;
        string itemType = "";
        try { itemType = (string)item.ItemSubTypeName ?? item.ItemType.ToString(); } catch { }
        string path = (string)item.PathName;
        int childCount = (int)item.ChildCount;

        List<IoTreeNode>? children = null;
        if (currentDepth < maxDepth && childCount > 0)
        {
            children = new List<IoTreeNode>();
            for (int i = 1; i <= childCount; i++)
            {
                try
                {
                    dynamic child = item.Child(i);
                    children.Add(BuildTreeNode(child, currentDepth + 1, maxDepth));
                }
                catch { }
            }
        }
        return new IoTreeNode(name, itemType, path, childCount, children);
    }

    public async Task<TwinCatActionResult> LinkVariablesAsync(string solutionPath, string var1, string var2, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                sysMan.LinkVariables(var1, var2);
                return new TwinCatActionResult(true, $"Successfully linked '{var1}' <-> '{var2}'");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to link variables {Var1} <-> {Var2}", var1, var2);
                return new TwinCatActionResult(false, $"LinkVariables failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> UnlinkVariablesAsync(string solutionPath, string var1, string var2, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                sysMan.UnlinkVariables(var1, var2);
                return new TwinCatActionResult(true, $"Successfully unlinked '{var1}' <-> '{var2}'");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to unlink variables {Var1} <-> {Var2}", var1, var2);
                return new TwinCatActionResult(false, $"UnlinkVariables failed: {ex.Message}");
            }
        });
    }

    public async Task<List<NcAxisInfo>> ListNcAxesAsync(string solutionPath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return new List<NcAxisInfo>();

        return await _staRunner.RunAsync(() =>
        {
            var result = new List<NcAxisInfo>();
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return result;

                dynamic axesNode = sysMan.LookupTreeItem("TINC^Axes");
                if (axesNode == null) return result;

                int count = (int)axesNode.ChildCount;
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        dynamic child = axesNode.Child(i);
                        string name = (string)child.Name;
                        string itemType = "";
                        try { itemType = (string)child.ItemSubTypeName ?? child.ItemType.ToString(); } catch { }
                        string path = (string)child.PathName;
                        result.Add(new NcAxisInfo(i, name, itemType, path));
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to list NC axes");
            }
            return result;
        });
    }

    public async Task<TwinCatActionResult> AddNcAxisAsync(string solutionPath, string axisName, int axisType = 1, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                dynamic axesNode = sysMan.LookupTreeItem("TINC^Axes");
                if (axesNode == null) return new TwinCatActionResult(false, "Could not locate TINC^Axes node in TwinCAT project.");

                axesNode.CreateChild(axisName, axisType);
                return new TwinCatActionResult(true, $"Successfully added NC axis '{axisName}' (Type {axisType}).");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add NC axis {Name}", axisName);
                return new TwinCatActionResult(false, $"AddNcAxis failed: {ex.Message}");
            }
        });
    }

    public async Task<VariantsInfo?> ListVariantsAsync(string solutionPath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return null;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return null;

                dynamic variantsObj = sysMan.ProjectVariants;
                if (variantsObj == null) return null;

                string active = (string)variantsObj.ActiveVariant;
                int count = (int)variantsObj.VariantCount;
                var list = new List<string>();
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        list.Add((string)variantsObj.Variant(i));
                    }
                    catch { }
                }
                return new VariantsInfo(active, list);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to list project variants");
                return null;
            }
        });
    }

    public async Task<TwinCatActionResult> SetActiveVariantAsync(string solutionPath, string variantName, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                dynamic variantsObj = sysMan.ProjectVariants;
                if (variantsObj == null) return new TwinCatActionResult(false, "ProjectVariants not available on this TwinCAT project.");

                variantsObj.ActiveVariant = variantName;
                return new TwinCatActionResult(true, $"Active variant set to '{variantName}'.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to set active variant {Variant}", variantName);
                return new TwinCatActionResult(false, $"SetActiveVariant failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> AddVariantAsync(string solutionPath, string variantName, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                dynamic variantsObj = sysMan.ProjectVariants;
                if (variantsObj == null) return new TwinCatActionResult(false, "ProjectVariants not available on this TwinCAT project.");

                variantsObj.AddVariant(variantName);
                return new TwinCatActionResult(true, $"Variant '{variantName}' added successfully.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add variant {Variant}", variantName);
                return new TwinCatActionResult(false, $"AddVariant failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> DeleteVariantAsync(string solutionPath, string variantName, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project.");

                dynamic variantsObj = sysMan.ProjectVariants;
                if (variantsObj == null) return new TwinCatActionResult(false, "ProjectVariants not available on this TwinCAT project.");

                variantsObj.DeleteVariant(variantName);
                return new TwinCatActionResult(true, $"Variant '{variantName}' deleted successfully.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete variant {Variant}", variantName);
                return new TwinCatActionResult(false, $"DeleteVariant failed: {ex.Message}");
            }
        });
    }

    public async Task<TreeItemInfo> GetTreeItemAsync(string solutionPath, string itemPath, bool includeXml = false, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return new TreeItemInfo(false, null, null, itemPath, 0, null, null, openRes.Message);

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TreeItemInfo(false, null, null, itemPath, 0, null, null, "Could not find a TwinCAT project.");

                dynamic item = sysMan.LookupTreeItem(itemPath);
                if (item == null) return new TreeItemInfo(false, null, null, itemPath, 0, null, null, $"Tree item not found at '{itemPath}'");

                string name = (string)item.Name;
                string itemType = "";
                try { itemType = (string)item.ItemSubTypeName ?? item.ItemType.ToString(); } catch { }
                string pathName = (string)item.PathName;
                int childCount = (int)item.ChildCount;

                var children = new List<string>();
                for (int i = 1; i <= childCount; i++)
                {
                    try
                    {
                        dynamic child = item.Child(i);
                        children.Add((string)child.Name);
                    }
                    catch { }
                }

                string? xml = null;
                if (includeXml)
                {
                    try
                    {
                        xml = (string)item.ProduceXml(false);
                    }
                    catch { }
                }

                return new TreeItemInfo(true, name, itemType, pathName, childCount, children, xml);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to inspect tree item {Path}", itemPath);
                return new TreeItemInfo(false, null, null, itemPath, 0, null, null, ex.Message);
            }
        });
    }

    public async Task<TwinCatActionResult> ExportTreeItemAsync(string solutionPath, string itemPath, string exportFilePath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                dynamic item = sysMan.LookupTreeItem(itemPath);
                if (item == null) return new TwinCatActionResult(false, $"Tree item not found at '{itemPath}'");

                string fullExportPath = Path.GetFullPath(exportFilePath);
                string? dir = Path.GetDirectoryName(fullExportPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                item.ExportChild(fullExportPath);
                return new TwinCatActionResult(true, $"Exported '{itemPath}' to {fullExportPath}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to export tree item {Path}", itemPath);
                return new TwinCatActionResult(false, $"ExportTreeItem failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> ImportTreeItemAsync(string solutionPath, string parentPath, string importFilePath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");

                dynamic parent = sysMan.LookupTreeItem(parentPath);
                if (parent == null) return new TwinCatActionResult(false, $"Parent tree item not found at '{parentPath}'");

                string fullImportPath = Path.GetFullPath(importFilePath);
                if (!File.Exists(fullImportPath)) return new TwinCatActionResult(false, $"Import file does not exist: {fullImportPath}");

                parent.ImportChild(fullImportPath);
                return new TwinCatActionResult(true, $"Imported {fullImportPath} into '{parentPath}'");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to import tree item into {Parent}", parentPath);
                return new TwinCatActionResult(false, $"ImportTreeItem failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> DeleteTreeItemAsync(string solutionPath, string itemPath, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project.");

                int lastCaret = itemPath.LastIndexOf('^');
                if (lastCaret <= 0)
                {
                    return new TwinCatActionResult(false, "itemPath must contain a parent and child separated by '^' (e.g. 'TIID^Device 1^Term 2')");
                }

                string parentPath = itemPath.Substring(0, lastCaret);
                string childName = itemPath.Substring(lastCaret + 1);

                dynamic parent = sysMan.LookupTreeItem(parentPath);
                if (parent == null) return new TwinCatActionResult(false, $"Parent tree item not found at '{parentPath}'");

                parent.DeleteChild(childName);
                return new TwinCatActionResult(true, $"Tree item '{childName}' deleted successfully under '{parentPath}'.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete tree item {Path}", itemPath);
                return new TwinCatActionResult(false, $"DeleteTreeItem failed: {ex.Message}");
            }
        });
    }

    private dynamic? GetSysManager()
    {
        if (_activeDte?.Solution == null) return null;

        foreach (Project project in _activeDte.Solution.Projects)
        {
            if (project.FullName.EndsWith(".tsproj", StringComparison.OrdinalIgnoreCase) ||
                project.Name.EndsWith("TwinCAT Project", StringComparison.OrdinalIgnoreCase))
            {
                return project.Object;
            }

            // In some solution configurations it's nested
            if (project.Object != null)
            {
                try
                {
                    dynamic obj = project.Object;
                    if (obj.GetType().GetMethod("ActivateConfiguration") != null ||
                        obj.GetType().ToString().Contains("TcSysManager", StringComparison.OrdinalIgnoreCase))
                    {
                        return obj;
                    }
                }
                catch
                {
                    // continue
                }
            }
        }

        // Fallback: return the first project's Object if available
        if (_activeDte.Solution.Projects.Count > 0)
        {
            var p1 = _activeDte.Solution.Projects.Item(1);
            if (p1?.Object != null)
            {
                return p1.Object;
            }
        }

        return null;
    }

    private static DTE? CreateNewDte()
    {
        string[] progIds =
        {
            "VisualStudio.DTE.17.0", // VS 2022
            "TcXaeShell.DTE.15.0",   // TwinCAT Shell
            "VisualStudio.DTE.16.0"  // VS 2019
        };

        foreach (var progId in progIds)
        {
            Console.Error.WriteLine($"[CreateNewDte] Attempting ProgID: {progId}...");
            var type = Type.GetTypeFromProgID(progId);
            if (type != null)
            {
                try
                {
                    var instance = Activator.CreateInstance(type);
                    Console.Error.WriteLine($"[CreateNewDte] Created instance for {progId}");
                    if (instance is DTE dte) return dte;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[CreateNewDte] Failed for {progId}: {ex.Message}");
                }
            }
        }
        return null;
    }

    private static DTE? FindRunningDte(string solutionPath)
    {
        GetRunningObjectTable(0, out var rot);
        CreateBindCtx(0, out var bindCtx);
        rot.EnumRunning(out var enumMoniker);

        var monikers = new IMoniker[1];
        while (enumMoniker.Next(1, monikers, IntPtr.Zero) == 0)
        {
            monikers[0].GetDisplayName(bindCtx, null, out var displayName);
            if (displayName.Contains("VisualStudio.DTE", StringComparison.OrdinalIgnoreCase) ||
                displayName.Contains("TcXaeShell.DTE", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[FindRunningDte] Found VS Moniker: {displayName}");
                rot.GetObject(monikers[0], out var runningObject);
                if (runningObject is DTE dte)
                {
                    try
                    {
                        string? solFullName = dte.Solution?.FullName;
                        Console.Error.WriteLine($"[FindRunningDte] DTE Solution: '{solFullName}' vs target '{solutionPath}'");
                        if (string.Equals(solFullName, solutionPath, StringComparison.OrdinalIgnoreCase))
                        {
                            return dte;
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[FindRunningDte] Error checking DTE solution: {ex.Message}");
                    }
                }
            }
        }
        return null;
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx ppbc);

    public void Dispose()
    {
        _staRunner.Dispose();
        GC.SuppressFinalize(this);
    }
}
