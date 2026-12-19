using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Enumeration;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using TcMcpServer.Core;
using TcMcpServer.Scaffolding;

namespace TcMcpServer.Services;

public class TwinCatAiService : ITwinCatAiService
{
    private readonly ILogger<TwinCatAiService> _logger;
    private readonly object _staRunnerLock = new();
    private StaTaskRunner? _staRunner;
    private readonly object _staticRoutesLock = new();
    private readonly RuntimeWriteAccess _runtimeWrites;
    private dynamic? _activeDte;
    private bool _ownsDteInstance;

    // Values from the Visual Studio Error List automation contract.
    private const int VisualStudioBuildErrorLevel = 4;
    private const int VisualStudioBuildWarningLevel = 2;

    private bool _disposed;

    public TwinCatAiService(ILogger<TwinCatAiService> logger)
        : this(logger, new RuntimeWriteAccess())
    {
    }

    internal TwinCatAiService(ILogger<TwinCatAiService> logger, RuntimeWriteAccess runtimeWrites)
    {
        _logger = logger;
        _runtimeWrites = runtimeWrites;
    }

    public static string? FindTwinCatProjectTemplate()
    {
        // 1. Environment variable TWINCAT3DIR
        string? tc3Dir = Environment.GetEnvironmentVariable("TWINCAT3DIR");
        if (!string.IsNullOrEmpty(tc3Dir))
        {
            string p = Path.Combine(tc3Dir, "Components", "Base", "PrjTemplate", "TwinCAT Project.tsproj");
            if (File.Exists(p)) return p;
        }

        // 2. Program Files (x86)
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pPf = Path.Combine(pf86, "Beckhoff", "TwinCAT", "3.1", "Components", "Base", "PrjTemplate", "TwinCAT Project.tsproj");
        if (File.Exists(pPf)) return pPf;

        // 3. Default C:\TwinCAT\3.1
        string pC = @"C:\TwinCAT\3.1\Components\Base\PrjTemplate\TwinCAT Project.tsproj";
        if (File.Exists(pC)) return pC;

        // 4. TwinCAT 4026+ ProgramData directory
        try
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string pData = Path.Combine(programData, "Beckhoff", "TwinCAT3", "Components", "Base", "PrjTemplate", "TwinCAT Project.tsproj");
            if (File.Exists(pData)) return pData;

            string pDataAlt = Path.Combine(programData, "Beckhoff", "TwinCAT", "3.1", "Components", "Base", "PrjTemplate", "TwinCAT Project.tsproj");
            if (File.Exists(pDataAlt)) return pDataAlt;
        }
        catch { }

        // 5. 64-bit Program Files (native VS 2022 / 64-bit installations)
        try
        {
            string pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pPf64 = Path.Combine(pf64, "Beckhoff", "TwinCAT", "3.1", "Components", "Base", "PrjTemplate", "TwinCAT Project.tsproj");
            if (File.Exists(pPf64)) return pPf64;
        }
        catch { }

        // 6. Registry check (32-bit and 64-bit views)
        string[] regSubKeys = [
            @"SOFTWARE\WOW6432Node\Beckhoff\TwinCAT3",
            @"SOFTWARE\Beckhoff\TwinCAT3"
        ];

        foreach (var subKey in regSubKeys)
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(subKey);
                var val = key?.GetValue("TwinCATDir") as string;
                if (!string.IsNullOrEmpty(val))
                {
                    string pReg = Path.Combine(val, "3.1", "Components", "Base", "PrjTemplate", "TwinCAT Project.tsproj");
                    if (File.Exists(pReg)) return pReg;
                }
            }
            catch { }
        }

        return null;
    }

    public async Task<TwinCatActionResult> CreateSolutionAsync(
        string solutionFolder,
        string solutionName,
        string? projectName = null,
        bool addPlcProject = true,
        string? plcProjectName = null,
        string plcTemplate = "Standard PLC Template",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(solutionFolder))
            return new TwinCatActionResult(false, "solutionFolder cannot be empty.");
        if (string.IsNullOrWhiteSpace(solutionName))
            return new TwinCatActionResult(false, "solutionName cannot be empty.");

        string pureSolutionName = Path.GetFileNameWithoutExtension(solutionName.Trim());
        string actualProjectName = string.IsNullOrWhiteSpace(projectName) ? pureSolutionName : projectName.Trim();
        string actualPlcName = string.IsNullOrWhiteSpace(plcProjectName) ? "PLC1" : plcProjectName.Trim();
        string actualPlcTemplate = string.IsNullOrWhiteSpace(plcTemplate) ? "Standard PLC Template" : plcTemplate.Trim();

        string? templatePath = FindTwinCatProjectTemplate();
        if (templatePath == null || !File.Exists(templatePath))
        {
            return new TwinCatActionResult(false,
                "TwinCAT Project.tsproj template not found. Verify TwinCAT 3.1 installation and TWINCAT3DIR environment variable.");
        }

        string fullFolder = Path.GetFullPath(solutionFolder);

        Console.Error.WriteLine($"[TwinCatAiService] CreateSolutionAsync requested: Folder='{fullFolder}', Solution='{pureSolutionName}', Project='{actualProjectName}', AddPlc={addPlcProject} ('{actualPlcName}')");

        return await RunOnStaAsync(() =>
        {
            try
            {
                Directory.CreateDirectory(fullFolder);
                string slnPath = Path.Combine(fullFolder, pureSolutionName + ".sln");

                if (File.Exists(slnPath))
                    return new TwinCatActionResult(false, $"Solution file already exists: {slnPath}");

                CleanupActiveDte();
                var dte = CreateNewDte();
                if (dte == null)
                    return new TwinCatActionResult(false, "Could not launch Visual Studio / TcXaeShell instance. Verify VS 2022 / 2019 installation.");

                _activeDte = dte;
                _ownsDteInstance = true;
                dte.MainWindow.Visible = true;

                if (dte.Solution == null)
                {
                    return new TwinCatActionResult(false, "Visual Studio Solution object is null.");
                }

                Console.Error.WriteLine($"[TwinCatAiService] Creating solution container '{pureSolutionName}' at '{fullFolder}'...");
                dte.Solution.Create(fullFolder, pureSolutionName);
                dte.Solution.SaveAs(slnPath);

                Console.Error.WriteLine($"[TwinCatAiService] Adding TwinCAT project '{actualProjectName}' from template '{templatePath}'...");
                dynamic sol = dte.Solution;
                dynamic project = sol.AddFromTemplate(templatePath, fullFolder, actualProjectName, false);

                string tsprojPath = project?.FullName ?? Path.Combine(fullFolder, actualProjectName, actualProjectName + ".tsproj");

                string? createdPlcPath = null;
                if (addPlcProject && project is not null && project.Object is not null)
                {
                    dynamic sysMan = project.Object;
                    Console.Error.WriteLine($"[TwinCatAiService] Adding PLC project '{actualPlcName}' using template '{actualPlcTemplate}'...");
                    dynamic? plcNode = sysMan.LookupTreeItem("TIPC");
                    if (plcNode != null)
                    {
                        dynamic plcItem = plcNode.CreateChild(actualPlcName, 0, "", actualPlcTemplate);
                        try
                        {
                            createdPlcPath = plcItem?.PathName;
                        }
                        catch { }
                    }
                }

                // Save all projects and solution
                try
                {
                    dte.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { dte.Solution.SaveAs(slnPath); } catch { }
                }

                var detailsObj = new
                {
                    solutionPath = slnPath,
                    projectPath = tsprojPath,
                    plcProjectPath = createdPlcPath,
                    plcProjectName = addPlcProject ? actualPlcName : null
                };

                return new TwinCatActionResult(
                    true,
                    $"TwinCAT solution '{pureSolutionName}' and project '{actualProjectName}' created successfully.",
                    JsonSerializer.Serialize(detailsObj, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create solution {SolutionName} in {Folder}", pureSolutionName, fullFolder);
                return new TwinCatActionResult(false, $"CreateSolution failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> CreateHmiSolutionAsync(
        string destinationFolder,
        string solutionName,
        string? hmiProjectName = null,
        string? controlLibName = null,
        string? sampleControlName = null,
        string tsVersion = "5.9.2",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationFolder))
            return new TwinCatActionResult(false, "destinationFolder cannot be empty.");
        if (string.IsNullOrWhiteSpace(solutionName))
            return new TwinCatActionResult(false, "solutionName cannot be empty.");

        string pureSolutionName = solutionName.Trim();
        if (pureSolutionName.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
            pureSolutionName = pureSolutionName[..^4];
        string actualHmiName = string.IsNullOrWhiteSpace(hmiProjectName) ? pureSolutionName : hmiProjectName.Trim();
        string actualControlLibName = string.IsNullOrWhiteSpace(controlLibName) ? $"{pureSolutionName}.Controls" : controlLibName.Trim();
        string actualControlName = string.IsNullOrWhiteSpace(sampleControlName) ? $"{actualControlLibName.Replace('.', '_')}Control" : sampleControlName.Trim();

        try
        {
            var generated = await Task.Run(() => TwinCatHmiScaffolder.Create(destinationFolder, pureSolutionName,
                actualHmiName, actualControlLibName, actualControlName, tsVersion, ct), ct);
            string details = JsonSerializer.Serialize(generated, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return new TwinCatActionResult(true, $"TwinCAT HMI Solution '{pureSolutionName}' created successfully with Framework Control '{actualControlLibName}'.", details);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create HMI solution {SolutionName} in {Folder}", pureSolutionName, destinationFolder);
            return new TwinCatActionResult(false, $"CreateHmiSolution failed: {ex.Message}");
        }
    }

    public async Task<TwinCatActionResult> AddProjectAsync(
        string solutionPath,
        string projectName,
        string? destinationFolder = null,
        string? templatePath = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectName))
            return new TwinCatActionResult(false, "projectName cannot be empty.");

        string? actualTemplate = !string.IsNullOrWhiteSpace(templatePath) ? templatePath : FindTwinCatProjectTemplate();
        if (string.IsNullOrEmpty(actualTemplate) || !File.Exists(actualTemplate))
        {
            return new TwinCatActionResult(false, "TwinCAT Project.tsproj template not found.");
        }

        string solDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath))!;
        string dest = string.IsNullOrWhiteSpace(destinationFolder) ? solDir : Path.GetFullPath(destinationFolder);

        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                if (_activeDte?.Solution == null)
                    return new TwinCatActionResult(false, "No active solution in Visual Studio.");

                Console.Error.WriteLine($"[TwinCatAiService] Adding TwinCAT project '{projectName}' to solution...");
                dynamic sol = _activeDte.Solution;
                dynamic proj = sol.AddFromTemplate(actualTemplate, dest, projectName, false);

                try
                {
                    _activeDte.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte.Solution.SaveAs(Path.GetFullPath(solutionPath)); } catch { }
                }

                return new TwinCatActionResult(
                    true,
                    $"TwinCAT project '{projectName}' successfully added to solution.",
                    proj?.FullName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add project {ProjectName} to {SolutionPath}", projectName, solutionPath);
                return new TwinCatActionResult(false, $"AddProject failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> AddPlcProjectAsync(
        string solutionPath,
        string plcProjectName,
        string templateOrPlcProjPath = "Standard PLC Template",
        int copyMode = 0,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plcProjectName))
            return new TwinCatActionResult(false, "plcProjectName cannot be empty.");

        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project in solution.");

                dynamic plcNode = sysMan.LookupTreeItem("TIPC");
                if (plcNode == null) return new TwinCatActionResult(false, "Could not find TIPC (PLC) node in TwinCAT tree.");

                string vInfo = string.IsNullOrWhiteSpace(templateOrPlcProjPath)
                    ? "Standard PLC Template"
                    : templateOrPlcProjPath.Trim();

                if (vInfo.EndsWith(".plcproj", StringComparison.OrdinalIgnoreCase))
                {
                    if (!File.Exists(vInfo))
                    {
                        return new TwinCatActionResult(false, $"Specified PLC project file not found: {vInfo}");
                    }
                    vInfo = Path.GetFullPath(vInfo);
                }

                Console.Error.WriteLine($"[TwinCatAiService] Adding PLC project '{plcProjectName}' under TIPC (info='{vInfo}', copyMode={copyMode})...");
                dynamic plcItem = plcNode.CreateChild(plcProjectName, copyMode, "", vInfo);

                try
                {
                    _activeDte?.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte?.Solution?.SaveAs(Path.GetFullPath(solutionPath)); } catch { }
                }

                string details = $"PLC Project '{plcProjectName}' created under TIPC.";
                try
                {
                    if (plcItem != null) details += $" Item PathName: {plcItem.PathName}";
                }
                catch { }

                return new TwinCatActionResult(true, $"PLC project '{plcProjectName}' successfully added to TwinCAT solution.", details);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add PLC project {PlcName} to {SolutionPath}", plcProjectName, solutionPath);
                return new TwinCatActionResult(false, $"AddPlcProject failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> DeletePlcProjectAsync(
        string solutionPath,
        string plcProjectName,
        bool deleteFromDisk = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plcProjectName))
            return new TwinCatActionResult(false, "plcProjectName cannot be empty.");

        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project in solution.");

                dynamic plcNode = sysMan.LookupTreeItem("TIPC");
                if (plcNode == null) return new TwinCatActionResult(false, "Could not find TIPC (PLC) node in TwinCAT tree.");

                string plcTreePath = $"TIPC^{plcProjectName}";
                dynamic? plcItem = null;
                try
                {
                    plcItem = sysMan.LookupTreeItem(plcTreePath);
                }
                catch
                {
                    // Not found
                }

                if (plcItem == null)
                {
                    return new TwinCatActionResult(false, $"PLC project '{plcProjectName}' not found under TIPC in TwinCAT tree.");
                }

                string? dirToDelete = null;
                if (deleteFromDisk)
                {
                    string solDir = ResolveSolutionDirectory(solutionPath);
                    string[] candidates = Directory.EnumerateFiles(solDir, "*.plcproj", SolutionTreeEnumeration)
                        .Where(file => string.Equals(Path.GetFileNameWithoutExtension(file), plcProjectName, StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                    if (candidates.Length != 1)
                        return new TwinCatActionResult(false, $"Could not identify one project file for PLC project '{plcProjectName}' under the solution directory.");

                    dirToDelete = VerifyProjectDirectoryForDeletion(solDir, candidates[0]);
                }

                Console.Error.WriteLine($"[TwinCatAiService] Deleting PLC child '{plcProjectName}' from TIPC...");
                plcNode.DeleteChild(plcProjectName);

                try
                {
                    _activeDte?.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte?.Solution?.SaveAs(Path.GetFullPath(solutionPath)); } catch { }
                }

                string details = $"PLC project '{plcProjectName}' removed from TwinCAT tree.";
                if (deleteFromDisk && !string.IsNullOrEmpty(dirToDelete) && Directory.Exists(dirToDelete))
                {
                    try
                    {
                        Directory.Delete(dirToDelete, true);
                        details += $" Physical files deleted from: {dirToDelete}";
                    }
                    catch (Exception ex)
                    {
                        return new TwinCatActionResult(false, $"PLC project '{plcProjectName}' was removed from the tree, but physical cleanup failed: {ex.Message}", details);
                    }
                }

                return new TwinCatActionResult(true, $"PLC project '{plcProjectName}' deleted successfully.", details);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete PLC project {PlcName} from {SolutionPath}", plcProjectName, solutionPath);
                return new TwinCatActionResult(false, $"DeletePlcProject failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> DeleteProjectAsync(
        string solutionPath,
        string projectName,
        bool deleteFromDisk = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectName))
            return new TwinCatActionResult(false, "projectName cannot be empty.");

        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                if (_activeDte?.Solution == null)
                    return new TwinCatActionResult(false, "No active solution in Visual Studio.");

                dynamic? targetProject = null;
                foreach (dynamic p in _activeDte.Solution.Projects)
                {
                    if (string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.GetFileNameWithoutExtension(p.FullName), projectName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.FullName, projectName, StringComparison.OrdinalIgnoreCase))
                    {
                        targetProject = p;
                        break;
                    }
                }

                if (targetProject == null)
                {
                    return new TwinCatActionResult(false, $"Project '{projectName}' not found in active solution.");
                }

                string? projDir = null;
                if (deleteFromDisk)
                {
                    string projFile = targetProject.FullName;
                    if (!string.Equals(Path.GetExtension(projFile), ".tsproj", StringComparison.OrdinalIgnoreCase))
                        return new TwinCatActionResult(false, $"Project '{projectName}' does not have a .tsproj file.");

                    projDir = VerifyProjectDirectoryForDeletion(ResolveSolutionDirectory(solutionPath), projFile);
                }

                Console.Error.WriteLine($"[TwinCatAiService] Removing project '{targetProject.Name}' from solution...");
                _activeDte.Solution.Remove(targetProject);

                try
                {
                    _activeDte.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte.Solution.SaveAs(Path.GetFullPath(solutionPath)); } catch { }
                }

                string details = $"Project '{projectName}' removed from solution.";
                if (projDir != null && Directory.Exists(projDir))
                {
                    try
                    {
                        Directory.Delete(projDir, true);
                        details += $" Physical files deleted from: {projDir}";
                    }
                    catch (Exception ex)
                    {
                        return new TwinCatActionResult(false, $"Project '{projectName}' was removed from the solution, but physical cleanup failed: {ex.Message}", details);
                    }
                }

                return new TwinCatActionResult(true, $"Project '{projectName}' deleted successfully.", details);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete project {ProjectName} from {SolutionPath}", projectName, solutionPath);
                return new TwinCatActionResult(false, $"DeleteProject failed: {ex.Message}");
            }
        });
    }

    public Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, CancellationToken ct = default)
        => OpenSolutionAsync(solutionPath, visible: false, ct);

    public Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, bool visible, CancellationToken ct = default)
        => RunOnStaAsync(() => OpenSolutionOnSta(solutionPath, visible, ct));

    public Task<TwinCatActionResult> OpenSolutionForUserAsync(string solutionPath, CancellationToken ct = default)
        => RunOnStaAsync(() =>
        {
            var result = OpenSolutionOnSta(solutionPath, visible: true, ct);
            if (!result.Success)
                return result;

            try
            {
                if (!_activeDte!.UserControl)
                    _activeDte.UserControl = true;
                CleanupActiveDte();
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to transfer the IDE session for {SolutionPath} to user control", solutionPath);
                return new TwinCatActionResult(false, $"Could not leave the IDE open: {ex.Message}");
            }
        });

    private TwinCatActionResult OpenSolutionOnSta(string solutionPath, bool visible, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(solutionPath))
            return new TwinCatActionResult(false, $"Solution file not found: {solutionPath}");

        string fullPath = Path.GetFullPath(solutionPath);
        try
        {
            if (_activeDte != null)
            {
                bool matches = false;
                try
                {
                    var solution = _activeDte.Solution;
                    matches = solution.IsOpen && string.Equals(solution.FullName, fullPath, StringComparison.OrdinalIgnoreCase);
                }
                catch (COMException ex)
                {
                    _logger.LogDebug(ex, "Could not inspect the cached DTE solution");
                }

                if (matches)
                {
                    if (visible && !_activeDte.MainWindow.Visible)
                        _activeDte.MainWindow.Visible = true;

                    return new TwinCatActionResult(true, $"Solution is already open in Visual Studio: {fullPath}");
                }

                CleanupActiveDte();
            }

            var runningDte = FindRunningDte(fullPath);
            if (runningDte != null)
            {
                _activeDte = runningDte;
                if (visible && !runningDte.MainWindow.Visible)
                    runningDte.MainWindow.Visible = true;

                return new TwinCatActionResult(true, $"Attached to already running Visual Studio instance for {Path.GetFileName(fullPath)}");
            }

            var dte = CreateNewDte();
            if (dte == null)
                return new TwinCatActionResult(false, "Could not launch Visual Studio / TcXaeShell instance. Verify VS 2022 / 2019 installation.");

            _activeDte = dte;
            _ownsDteInstance = true;
            dte.MainWindow.Visible = visible;
            dte.Solution.Open(fullPath);
            return new TwinCatActionResult(true, $"Successfully opened solution {Path.GetFileName(fullPath)} in new Visual Studio instance.");
        }
        catch (Exception ex)
        {
            CleanupActiveDte();
            _logger.LogError(ex, "Failed to open solution {SolutionPath}", fullPath);
            return new TwinCatActionResult(false, $"Failed to open solution: {ex.Message}");
        }
    }

    public async Task<TwinCatBuildResult> BuildSolutionAsync(string solutionPath, bool rebuild = false, CancellationToken ct = default)
    {
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success)
            {
                return new TwinCatBuildResult(false, 1, 0, new List<BuildDiagnostic>
                {
                    new("Error", openRes.Message, solutionPath, 0, 0, null)
                }, openRes.Message);
            }

            try
            {
                var dte = _activeDte!;
                var solutionBuild = dte.Solution.SolutionBuild;

                if (rebuild)
                {
                    solutionBuild.Clean(true);
                }

                solutionBuild.Build(true); // WaitForBuildToFinish = true

                var diagnostics = ReadBuildDiagnostics((object)dte, (int)dte.MainWindow.HWnd);
                int errorCount = diagnostics.Count(item => item.Severity == "Error");
                int warningCount = diagnostics.Count(item => item.Severity == "Warning");

                int lastBuildInfo = 0;
                try
                {
                    lastBuildInfo = solutionBuild.LastBuildInfo;
                }
                catch { }

                if (Marshal.IsComObject(solutionBuild)) Marshal.ReleaseComObject(solutionBuild);

                bool success = errorCount == 0 && lastBuildInfo == 0;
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
            finally
            {
                if (_ownsDteInstance && _activeDte != null)
                {
                    Console.Error.WriteLine("[TwinCatAiService] Build finished. Cleaning up background DTE to release file locks.");
                    CleanupActiveDte();
                }
            }
        });
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    private static List<BuildDiagnostic> ReadBuildDiagnostics(object dte, int windowHandle)
    {
        if (GetWindowThreadProcessId(windowHandle, out uint processId) == 0)
            throw new InvalidOperationException("The process hosting Visual Studio automation could not be identified.");
        using var ideProcess = System.Diagnostics.Process.GetProcessById((int)processId);
        string ideDirectory = Path.GetDirectoryName(ideProcess.MainModule?.FileName)
            ?? throw new InvalidOperationException("The Visual Studio installation directory could not be identified.");

        // The Error List is on DTE2, outside DTE's default dispatch interface. Use the running
        // IDE's interop metadata for these calls and preserve the existing compiler diagnostics.
        var interop = (from folder in new[] { "PublicAssemblies", "PrivateAssemblies", "" }
                       from name in new[] { "Microsoft.VisualStudio.Interop.dll", "EnvDTE80.dll" }
                       let path = Path.Combine(ideDirectory, folder, name)
                       where File.Exists(path)
                       select path).FirstOrDefault()
            ?? throw new FileNotFoundException("Visual Studio's installed automation assemblies were not found.", ideDirectory);
        var assembly = Assembly.LoadFrom(interop);
        Type AutomationType(string name) => assembly.GetType("EnvDTE80." + name, throwOnError: true)!;
        object? toolWindows = null;
        object? errorList = null;
        object? errorItems = null;
        try
        {
            toolWindows = AutomationType("DTE2").GetProperty("ToolWindows")!.GetValue(dte);
            errorList = AutomationType("ToolWindows").GetProperty("ErrorList")!.GetValue(toolWindows);
            var itemsType = AutomationType("ErrorItems");
            errorItems = AutomationType("ErrorList").GetProperty("ErrorItems")!.GetValue(errorList);
            int count = (int)itemsType.GetProperty("Count")!.GetValue(errorItems)!;
            var getItem = itemsType.GetMethod("Item")!;
            var itemType = AutomationType("ErrorItem");
            var diagnostics = new List<BuildDiagnostic>(count);
            for (int index = 1; index <= count; index++)
            {
                object item = getItem.Invoke(errorItems, [index])!;
                try
                {
                    object? Read(string property) => itemType.GetProperty(property)!.GetValue(item);
                    string severity = Convert.ToInt32(Read("ErrorLevel")) switch
                    {
                        VisualStudioBuildErrorLevel => "Error",
                        VisualStudioBuildWarningLevel => "Warning",
                        _ => "Info"
                    };
                    diagnostics.Add(new BuildDiagnostic(severity, (string)Read("Description")!,
                        (string?)Read("FileName"), (int)Read("Line")!, (int)Read("Column")!, (string?)Read("Project")));
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
            return diagnostics;
        }
        finally
        {
            foreach (object? resource in new[] { errorItems, errorList, toolWindows })
                if (resource is not null && Marshal.IsComObject(resource))
                    Marshal.ReleaseComObject(resource);
        }
    }

    public async Task<TwinCatActionResult> ActivateConfigurationAsync(string solutionPath, bool restartInRun = false, CancellationToken ct = default)
    {
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null)
                {
                    return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                }

                _runtimeWrites.RequireXaeTarget("twincat_activate_config", (string?)sysMan.GetTargetNetId());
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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null)
                {
                    return new TwinCatActionResult(false, "Could not find a TwinCAT project (.tsproj) in the solution.");
                }

                _runtimeWrites.RequireXaeTarget("twincat_create_boot_project", (string?)sysMan.GetTargetNetId());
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
        return await RunOnStaAsync(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                bool attachedToUserIde = _activeDte is not null && (!_ownsDteInstance || _activeDte.UserControl);
                CleanupActiveDte();
                return new TwinCatActionResult(true, attachedToUserIde
                    ? "Detached from the user-controlled IDE session."
                    : "The automation IDE session was closed.");
            }
            catch (Exception ex)
            {
                return new TwinCatActionResult(false, $"Failed to close solution: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> GetTargetNetIdAsync(string solutionPath, CancellationToken ct = default)
    {
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return new List<IoTreeNode>();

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return new List<NcAxisInfo>();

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return null;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return new TreeItemInfo(false, null, null, itemPath, 0, null, null, openRes.Message);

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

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

    public async Task<TwinCatActionResult> PlcOnlineChangeAsync(string solutionPath, string? plcProjectName = null, CancellationToken ct = default)
    {
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var dte = _activeDte!;
                var projects = dte.Solution.Projects;
                if (projects.Count != 1)
                    return new TwinCatActionResult(false, "Online Change requires a solution with exactly one TwinCAT project.");

                var project = projects.Item(1);
                if (!string.Equals(Path.GetExtension(project.FullName), ".tsproj", StringComparison.OrdinalIgnoreCase))
                    return new TwinCatActionResult(false, "No unambiguous TwinCAT project was found for Online Change.");

                dynamic systemManager = project.Object;
                dynamic plcRoot = systemManager.LookupTreeItem("TIPC");
                if ((int)plcRoot.ChildCount != 1)
                    return new TwinCatActionResult(false, "Online Change requires exactly one PLC project in the TwinCAT project.");

                dynamic plcProject = plcRoot.Child(1);
                string actualName = plcProject.Name;
                if (string.IsNullOrWhiteSpace(actualName) ||
                    (plcProjectName != null && !string.Equals(plcProjectName, actualName, StringComparison.OrdinalIgnoreCase)))
                {
                    return new TwinCatActionResult(false, $"The requested PLC project '{plcProjectName}' does not match the sole PLC project '{actualName}'.");
                }

                _runtimeWrites.RequireXaeTarget("plc_online_change", (string?)systemManager.GetTargetNetId());
                dte.ExecuteCommand("TwinCAT.PLC.OnlineChange");
                return new TwinCatActionResult(true, $"TwinCAT PLC Online Change command triggered for '{actualName}'.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to perform PLC OnlineChange on {SolutionPath}", solutionPath);
                return new TwinCatActionResult(false, $"PlcOnlineChange failed: {ex.Message}");
            }
        });
    }

    private static string GetStaticRoutesPath()
    {
        string? tc3Dir = Environment.GetEnvironmentVariable("TWINCAT3DIR");
        if (!string.IsNullOrWhiteSpace(tc3Dir))
            return Path.GetFullPath(Path.Combine(tc3Dir, "Target", "StaticRoutes.xml"));

        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string installedPath = Path.Combine(pf86, "Beckhoff", "TwinCAT", "3.1", "Target", "StaticRoutes.xml");
        const string legacyPath = @"C:\TwinCAT\3.1\Target\StaticRoutes.xml";
        return File.Exists(installedPath) || !File.Exists(legacyPath) ? installedPath : legacyPath;
    }

    public Task<List<AmsRouteInfo>> ListRoutesAsync(CancellationToken ct = default)
    {
        lock (_staticRoutesLock)
        {
            ct.ThrowIfCancellationRequested();
            var list = new List<AmsRouteInfo>();
            string? file = null;

            try
            {
                file = GetStaticRoutesPath();
                if (!File.Exists(file)) return Task.FromResult(list);

                var doc = XDocument.Load(file);
                var connections = GetRouteConnections(doc);
                if (connections == null) return Task.FromResult(list);

                var ns = connections.Name.Namespace;
                foreach (var route in connections.Elements(ns + "Route"))
                {
                    list.Add(new AmsRouteInfo(
                        route.Element(ns + "Name")?.Value ?? "",
                        route.Element(ns + "Address")?.Value ?? "",
                        route.Element(ns + "NetId")?.Value ?? "",
                        route.Element(ns + "Type")?.Value ?? "TCP_IP",
                        route.Element(ns + "Flags")?.Value ?? "0"));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading StaticRoutes.xml from {File}", file);
            }

            return Task.FromResult(list);
        }
    }

    public Task<TwinCatActionResult> AddRouteAsync(string name, string address, string netId, string routeType = "TCP_IP", CancellationToken ct = default)
    {
        lock (_staticRoutesLock)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string file = GetStaticRoutesPath();
                bool exists = File.Exists(file);
                var doc = exists
                    ? XDocument.Load(file, LoadOptions.PreserveWhitespace)
                    : new XDocument(new XElement("TcConfig"));

                var connections = GetRouteConnections(doc);
                var ns = doc.Root!.Name.Namespace;
                if (connections == null)
                {
                    connections = new XElement(ns + "RemoteConnections");
                    doc.Root.Add(connections);
                }

                var matches = connections.Elements(ns + "Route")
                    .Where(route => MatchesRoute(route, "Name", name) || MatchesRoute(route, "NetId", netId))
                    .ToList();
                if (matches.Count > 1)
                    return Task.FromResult(new TwinCatActionResult(false, $"Multiple routes match '{name}' or NetId '{netId}'."));

                var existing = matches.SingleOrDefault();
                if (existing == null)
                {
                    connections.Add(new XElement(ns + "Route",
                        new XElement(ns + "Name", name),
                        new XElement(ns + "Address", address),
                        new XElement(ns + "NetId", netId),
                        new XElement(ns + "Type", routeType),
                        new XElement(ns + "Flags", "0")));
                }
                else
                {
                    existing.SetElementValue(ns + "Name", name);
                    existing.SetElementValue(ns + "Address", address);
                    existing.SetElementValue(ns + "NetId", netId);
                    existing.SetElementValue(ns + "Type", routeType);
                }

                SaveStaticRoutes(file, doc, exists);
                return Task.FromResult(new TwinCatActionResult(true, $"Route '{name}' ({netId} -> {address}) successfully saved to StaticRoutes.xml."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add route {Name} ({NetId})", name, netId);
                return Task.FromResult(new TwinCatActionResult(false, $"AddRoute failed: {ex.Message}"));
            }
        }
    }

    public Task<TwinCatActionResult> RemoveRouteAsync(string nameOrNetId, CancellationToken ct = default)
    {
        lock (_staticRoutesLock)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string file = GetStaticRoutesPath();
                if (!File.Exists(file))
                    return Task.FromResult(new TwinCatActionResult(false, "StaticRoutes.xml not found."));

                var doc = XDocument.Load(file, LoadOptions.PreserveWhitespace);
                var connections = GetRouteConnections(doc);
                var matches = connections?.Elements(connections.Name.Namespace + "Route")
                    .Where(route => MatchesRoute(route, "Name", nameOrNetId) || MatchesRoute(route, "NetId", nameOrNetId))
                    .ToList();

                if (matches == null || matches.Count == 0)
                    return Task.FromResult(new TwinCatActionResult(false, $"No route found matching '{nameOrNetId}'."));

                if (matches.Count > 1)
                    return Task.FromResult(new TwinCatActionResult(false, $"Multiple routes match '{nameOrNetId}'."));

                matches[0].Remove();
                SaveStaticRoutes(file, doc, exists: true);
                return Task.FromResult(new TwinCatActionResult(true, $"Route matching '{nameOrNetId}' removed successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to remove route {NameOrNetId}", nameOrNetId);
                return Task.FromResult(new TwinCatActionResult(false, $"RemoveRoute failed: {ex.Message}"));
            }
        }
    }

    private static XElement? GetRouteConnections(XDocument doc)
    {
        var root = doc.Root;
        if (root == null || root.Name.LocalName != "TcConfig")
            throw new InvalidDataException("StaticRoutes.xml must have a TcConfig root element.");

        return root.Element(root.Name.Namespace + "RemoteConnections");
    }

    private static bool MatchesRoute(XElement route, string propertyName, string value)
    {
        return string.Equals(route.Element(route.Name.Namespace + propertyName)?.Value, value, StringComparison.OrdinalIgnoreCase);
    }

    private void SaveStaticRoutes(string file, XDocument doc, bool exists)
    {
        string directory = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(directory);
        string tempPath = Path.Combine(directory, $".StaticRoutes.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                doc.Save(stream, SaveOptions.DisableFormatting);
                stream.Flush(flushToDisk: true);
            }

            if (exists)
                File.Replace(tempPath, file, destinationBackupFileName: null);
            else
                File.Move(tempPath, file);
        }
        finally
        {
            try { File.Delete(tempPath); }
            catch (IOException ex) { _logger.LogWarning(ex, "Could not remove temporary route file {File}", tempPath); }
            catch (UnauthorizedAccessException ex) { _logger.LogWarning(ex, "Could not remove temporary route file {File}", tempPath); }
        }
    }

    public async Task<TwinCatActionResult> AddTaskAsync(string solutionPath, string taskName, int cycleTimeMs = 10, int priority = 20, CancellationToken ct = default)
    {
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project.");

                dynamic tasksNode = sysMan.LookupTreeItem("TISR^Real-Time Configuration^Tasks");
                if (tasksNode == null) return new TwinCatActionResult(false, "Could not locate Tasks node under TISR.");

                Console.Error.WriteLine($"[TwinCatAiService] Creating Real-Time Task '{taskName}'...");
                dynamic taskItem = tasksNode.CreateChild(taskName, 1, "", "");

                int cycleTime100ns = cycleTimeMs * 10000;
                string taskXml = $@"<TreeItem>
  <ItemType>1</ItemType>
  <TaskDef>
    <CycleTime>{cycleTime100ns}</CycleTime>
    <Priority>{priority}</Priority>
  </TaskDef>
</TreeItem>";

                try
                {
                    taskItem.ConsumeXml(taskXml);
                }
                catch (Exception exXml)
                {
                    Console.Error.WriteLine($"[TwinCatAiService] Warning consuming Task XML: {exXml.Message}");
                }

                try
                {
                    _activeDte?.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte?.Solution?.SaveAs(Path.GetFullPath(solutionPath)); } catch { }
                }

                return new TwinCatActionResult(true, $"Real-Time Task '{taskName}' created successfully (CycleTime: {cycleTimeMs}ms, Priority: {priority}).");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add task {TaskName} in {SolutionPath}", taskName, solutionPath);
                return new TwinCatActionResult(false, $"AddTask failed: {ex.Message}");
            }
        });
    }

    public async Task<TwinCatActionResult> ConfigureTaskAsync(string solutionPath, string taskName, int? cycleTimeMs = null, int? priority = null, CancellationToken ct = default)
    {
        return await RunOnStaAsync(() =>
        {
            var openRes = OpenSolutionOnSta(solutionPath, visible: false, ct);
            if (!openRes.Success) return openRes;

            try
            {
                var sysMan = GetSysManager();
                if (sysMan == null) return new TwinCatActionResult(false, "Could not find a TwinCAT project.");

                string taskTreePath = $"TISR^Real-Time Configuration^Tasks^{taskName}";
                dynamic? taskItem = null;
                try
                {
                    taskItem = sysMan.LookupTreeItem(taskTreePath);
                }
                catch { }

                if (taskItem == null) return new TwinCatActionResult(false, $"Task '{taskName}' not found under TISR.");

                string currentXml = (string)taskItem.ProduceXml();
                var doc = XDocument.Parse(currentXml);

                var taskDef = doc.Descendants("TaskDef").FirstOrDefault();
                if (taskDef == null)
                {
                    taskDef = new XElement("TaskDef");
                    doc.Root?.Add(taskDef);
                }

                if (cycleTimeMs.HasValue)
                {
                    int cycleTime100ns = cycleTimeMs.Value * 10000;
                    var ctElem = taskDef.Element("CycleTime");
                    if (ctElem == null) taskDef.Add(new XElement("CycleTime", cycleTime100ns));
                    else ctElem.Value = cycleTime100ns.ToString();
                }

                if (priority.HasValue)
                {
                    var priElem = taskDef.Element("Priority");
                    if (priElem == null) taskDef.Add(new XElement("Priority", priority.Value));
                    else priElem.Value = priority.Value.ToString();
                }

                taskItem.ConsumeXml(doc.ToString());

                try
                {
                    _activeDte?.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte?.Solution?.SaveAs(Path.GetFullPath(solutionPath)); } catch { }
                }

                return new TwinCatActionResult(true, $"Real-Time Task '{taskName}' updated successfully.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to configure task {TaskName} in {SolutionPath}", taskName, solutionPath);
                return new TwinCatActionResult(false, $"ConfigureTask failed: {ex.Message}");
            }
        });
    }

    private dynamic? GetSysManager()
    {
        if (_activeDte?.Solution == null) return null;

        foreach (dynamic project in _activeDte.Solution.Projects)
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

    private static dynamic? CreateNewDte()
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
                    if (instance != null && Marshal.IsComObject(instance)) return instance;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[CreateNewDte] Failed for {progId}: {ex.Message}");
                }
            }
        }
        return null;
    }

    private static dynamic? FindRunningDte(string solutionPath)
    {
        IRunningObjectTable? rot = null;
        IBindCtx? bindCtx = null;
        IEnumMoniker? enumMoniker = null;
        IntPtr pFetched = Marshal.AllocHGlobal(sizeof(int));

        try
        {
            string targetNormalized = Path.GetFullPath(solutionPath);
            int hrRot = GetRunningObjectTable(0, out rot);
            if (hrRot != 0 || rot == null) return null;

            int hrCtx = CreateBindCtx(0, out bindCtx);
            if (hrCtx != 0 || bindCtx == null) return null;
            rot.EnumRunning(out enumMoniker);
            if (enumMoniker == null) return null;

            var monikers = new IMoniker[1];

            while (enumMoniker.Next(1, monikers, pFetched) == 0)
            {
                var moniker = monikers[0];
                try
                {
                    moniker.GetDisplayName(bindCtx, null, out var displayName);
                    if (string.IsNullOrEmpty(displayName)) continue;

                    if (displayName.Contains("VisualStudio", StringComparison.OrdinalIgnoreCase) ||
                        displayName.Contains("TcXaeShell", StringComparison.OrdinalIgnoreCase) ||
                        displayName.Contains("DTE", StringComparison.OrdinalIgnoreCase))
                    {
                        rot.GetObject(moniker, out var runningObject);
                        if (runningObject != null && Marshal.IsComObject(runningObject))
                        {
                            dynamic dte = runningObject;
                            try
                            {
                                string? solFullName = dte.Solution?.FullName;
                                if (!string.IsNullOrEmpty(solFullName))
                                {
                                    string openNormalized = Path.GetFullPath(solFullName);
                                    if (string.Equals(openNormalized, targetNormalized, StringComparison.OrdinalIgnoreCase))
                                        return dte;
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine($"[FindRunningDte] Could not inspect an IDE solution ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
                            }
                        }
                    }
                }
                finally
                {
                    if (moniker != null && Marshal.IsComObject(moniker))
                    {
                        Marshal.ReleaseComObject(moniker);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FindRunningDte] Running Object Table lookup failed ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
        }
        finally
        {
            Marshal.FreeHGlobal(pFetched);
            if (enumMoniker != null && Marshal.IsComObject(enumMoniker)) Marshal.ReleaseComObject(enumMoniker);
            if (bindCtx != null && Marshal.IsComObject(bindCtx)) Marshal.ReleaseComObject(bindCtx);
            if (rot != null && Marshal.IsComObject(rot)) Marshal.ReleaseComObject(rot);
        }

        return null;
    }

    private static readonly HashSet<string> ArchiveExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".vscode", ".idea", ".ssh", ".gnupg", "bin", "obj", "_Boot", "_CompileInfo",
        "tcmcptmp", "tcmcp_temp", "artifacts"
    };

    private static readonly HashSet<string> ArchiveExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".git-credentials", ".envrc", ".flaskenv", ".netrc", "_netrc", ".npmrc", ".pypirc",
        "id_dsa", "id_ecdsa", "id_ecdsa_sk", "id_ed25519", "id_ed25519_sk", "id_rsa",
        "credentials.json", "secrets.json", "appsettings.Local.json", "StaticRoutes.xml",
        ".DS_Store", "Desktop.ini", "Thumbs.db", "ehthumbs.db"
    };

    private static readonly HashSet<string> ArchiveExcludedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".env", ".suo", ".user", ".userosln", ".rsuser", ".docstates", ".tclrs", ".tclsp",
        ".code-workspace", ".sublime-workspace", ".tmp", ".bak", ".log", ".ilk", ".pdb",
        ".key", ".pem", ".pfx", ".p12", ".p8", ".ppk", ".pvk", ".snk", ".jks", ".keystore",
        ".zip", ".7z", ".rar", ".tar", ".tgz", ".tbz2", ".txz", ".tnzip", ".tszip", ".tpzip"
    };

    private static readonly string[] ArchiveExcludedSuffixes = [
        ".user.config", ".user.json", ".user.local", ".user.xml", ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst"
    ];

    private static bool IsDotenvName(string name) =>
        name.Equals(".env", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith(".env-", StringComparison.OrdinalIgnoreCase);

    private static bool IsArchiveExcludedFile(string name) =>
        IsDotenvName(name) || ArchiveExcludedFileNames.Contains(name) ||
        ArchiveExcludedExtensions.Contains(Path.GetExtension(name)) ||
        ArchiveExcludedSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    public Task<SolutionArchiveResult> ArchiveSolutionAsync(string solutionPath, string? outputZipPath = null, CancellationToken ct = default)
    {
        string? stagingZip = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            string solDir = ResolveSolutionDirectory(solutionPath);

            string solName = File.Exists(solutionPath)
                ? Path.GetFileNameWithoutExtension(solutionPath)
                : Path.GetFileName(solDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string targetZip = !string.IsNullOrWhiteSpace(outputZipPath)
                ? Path.GetFullPath(outputZipPath)
                : Path.Combine(solDir, $"{solName}_Archive_{timestamp}.zip");

            if (!string.Equals(Path.GetExtension(targetZip), ".zip", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(new SolutionArchiveResult(false, null, 0, 0, 0, 0, "The archive output path must end in .zip."));

            string zipDir = Path.GetDirectoryName(targetZip)!;
            Directory.CreateDirectory(zipDir);
            stagingZip = Path.Combine(zipDir, $".{Guid.NewGuid():N}.tmp");

            int fileCount = 0;
            long uncompressedSize = 0;

            using (var zipStream = new FileStream(stagingZip, FileMode.CreateNew, FileAccess.Write))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                var allFiles = new FileSystemEnumerable<string>(solDir, (ref FileSystemEntry entry) => entry.ToFullPath(), SolutionTreeEnumeration)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
                    ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                    {
                        string name = entry.FileName.ToString();
                        return !ArchiveExcludedDirectories.Contains(name) && !IsDotenvName(name);
                    }
                };

                foreach (var file in allFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    if (IsArchiveExcludedFile(Path.GetFileName(file))) continue;

                    var fi = new FileInfo(file);
                    fileCount++;
                    uncompressedSize += fi.Length;

                    string relativePath = Path.GetRelativePath(solDir, file).Replace(Path.DirectorySeparatorChar, '/');
                    archive.CreateEntryFromFile(file, relativePath, CompressionLevel.Optimal);
                }
            }

            ct.ThrowIfCancellationRequested();
            long compressedSize = new FileInfo(stagingZip).Length;
            File.Move(stagingZip, targetZip, overwrite: true);
            stagingZip = null;
            double ratio = uncompressedSize > 0 ? Math.Round((double)compressedSize / uncompressedSize, 3) : 1.0;

            _logger.LogInformation("Archived solution {Name} to {Zip}: {Files} files, {Size} -> {Comp}",
                solName, targetZip, fileCount, uncompressedSize, compressedSize);

            return Task.FromResult(new SolutionArchiveResult(
                Success: true,
                ArchivePath: targetZip,
                FileCount: fileCount,
                UncompressedSizeBytes: uncompressedSize,
                CompressedSizeBytes: compressedSize,
                CompressionRatio: ratio
            ));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<SolutionArchiveResult>(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to archive solution {Path}", solutionPath);
            return Task.FromResult(new SolutionArchiveResult(false, null, 0, 0, 0, 0, ex.Message));
        }
        finally
        {
            if (stagingZip != null)
            {
                try { File.Delete(stagingZip); }
                catch (IOException ex) { _logger.LogWarning(ex, "Could not remove partial archive {File}", stagingZip); }
                catch (UnauthorizedAccessException ex) { _logger.LogWarning(ex, "Could not remove partial archive {File}", stagingZip); }
            }
        }
    }

    public Task<CleanArtifactsResult> CleanArtifactsAsync(string solutionPath, bool dryRun = false, CancellationToken ct = default)
    {
        string solDir = solutionPath;
        var deletedItems = new List<string>();
        int deletedFiles = 0;
        int deletedDirs = 0;
        long totalBytesFreed = 0;
        var errors = new List<string>();

        try
        {
            ct.ThrowIfCancellationRequested();
            solDir = ResolveSolutionDirectory(solutionPath);
            for (var directory = new DirectoryInfo(solDir); directory != null; directory = directory.Parent)
            {
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Cleanup path contains a reparse point: {directory.FullName}");
            }

            string[] cleanupFolderNames = [
                "_CompileInfo", "_Boot", ".vs", "tcmcptmp", "tcmcp_temp"
            ];

            string[] cleanupExtensions = [
                ".tpy", ".wep", ".suo", ".userosln", ".ilk", ".tmp", ".bak"
            ];

            string[] protectedExtensions = [
                ".sln", ".tsproj", ".plcproj", ".hmiproj", ".tcpou", ".tcgvl", ".tcdut", ".tcio", 
                ".xti", ".content", ".view", ".ts", ".js", ".css", ".theme", ".json", ".xml", ".cs"
            ];

            var artifactDirectories = Directory.EnumerateDirectories(solDir, "*", SolutionTreeEnumeration)
                .Where(dir => cleanupFolderNames.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase))
                .Where(dir => !Path.GetRelativePath(solDir, dir).Split(Path.DirectorySeparatorChar)
                    .SkipLast(1).Any(name => cleanupFolderNames.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                        string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            foreach (var file in Directory.EnumerateFiles(solDir, "*", SolutionTreeEnumeration))
            {
                ct.ThrowIfCancellationRequested();
                var relativePath = Path.GetRelativePath(solDir, file);
                if (relativePath.Split(Path.DirectorySeparatorChar).SkipLast(1)
                    .Any(name => cleanupFolderNames.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                        string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string ext = Path.GetExtension(file).ToLowerInvariant();
                string fileName = Path.GetFileName(file).ToLowerInvariant();

                bool shouldDelete = false;

                if (protectedExtensions.Contains(ext))
                {
                    shouldDelete = false;
                }
                else if (cleanupExtensions.Contains(ext))
                {
                    shouldDelete = true;
                }
                else if (fileName.EndsWith(".user") || fileName.Contains(".user."))
                {
                    shouldDelete = true;
                }

                if (shouldDelete)
                {
                    try
                    {
                        long fileSize = new FileInfo(file).Length;
                        if (!dryRun)
                        {
                            File.SetAttributes(file, FileAttributes.Normal);
                            File.Delete(file);
                        }

                        totalBytesFreed += fileSize;
                        deletedFiles++;
                        deletedItems.Add(relativePath);
                    }
                    catch (Exception fEx)
                    {
                        errors.Add($"Could not delete '{relativePath}': {fEx.Message}");
                        _logger.LogWarning(fEx, "Could not delete file {File}", file);
                    }
                }
            }

            foreach (var dir in artifactDirectories)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    VerifyNoReparsePoints(dir);
                    var artifactFiles = Directory.EnumerateFiles(dir, "*", SolutionTreeEnumeration)
                        .Select(file => new FileInfo(file))
                        .ToList();

                    if (artifactFiles.Any(file => IsProjectOrSolutionFile(file.FullName) ||
                        file.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new IOException($"Directory contains a project, solution, or archive: {dir}");
                    }

                    long directoryBytes = artifactFiles.Sum(file => file.Length);
                    if (!dryRun)
                        Directory.Delete(dir, recursive: true);

                    totalBytesFreed += directoryBytes;
                    deletedFiles += artifactFiles.Count;
                    deletedDirs++;
                    deletedItems.Add(Path.GetRelativePath(solDir, dir) + Path.DirectorySeparatorChar);
                }
                catch (Exception ex)
                {
                    errors.Add($"Could not delete '{Path.GetRelativePath(solDir, dir)}': {ex.Message}");
                    _logger.LogWarning(ex, "Could not delete artifact directory {Dir}", dir);
                }
            }

            double mbFreed = Math.Round((double)totalBytesFreed / (1024 * 1024), 2);
            _logger.LogInformation("Cleaned artifacts in {Sol}: {Files} files, {Dirs} dirs, {Mb} MB (DryRun={Dry})",
                solDir, deletedFiles, deletedDirs, mbFreed, dryRun);

            return Task.FromResult(new CleanArtifactsResult(
                Success: errors.Count == 0,
                SolutionPath: solDir,
                DryRun: dryRun,
                DeletedFilesCount: deletedFiles,
                DeletedDirectoriesCount: deletedDirs,
                FreedSpaceMb: mbFreed,
                DeletedItems: deletedItems,
                ErrorMessage: errors.Count == 0 ? null : string.Join(Environment.NewLine, errors)
            ));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<CleanArtifactsResult>(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clean artifacts in {Path}", solutionPath);
            return Task.FromResult(new CleanArtifactsResult(false, solDir, dryRun, deletedFiles, deletedDirs,
                Math.Round((double)totalBytesFreed / (1024 * 1024), 2), deletedItems, ex.Message));
        }
    }

    private static readonly EnumerationOptions SolutionTreeEnumeration = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    private static string ResolveSolutionDirectory(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (Directory.Exists(fullPath))
            return fullPath;

        if (File.Exists(fullPath) && Path.GetExtension(fullPath).Equals(".sln", StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(fullPath)!;

        throw new FileNotFoundException($"Solution path not found: {fullPath}", fullPath);
    }

    private static string VerifyProjectDirectoryForDeletion(string solutionDirectory, string projectFile)
    {
        projectFile = Path.GetFullPath(projectFile);
        if (!File.Exists(projectFile))
            throw new FileNotFoundException($"Project file not found: {projectFile}", projectFile);

        string projectDirectory = Path.GetDirectoryName(projectFile)!;
        string relativePath = Path.GetRelativePath(solutionDirectory, projectDirectory);
        if (relativePath == "." || relativePath == ".." || Path.IsPathRooted(relativePath) ||
            relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new IOException($"Project directory must be a dedicated subdirectory of the solution: {projectDirectory}");
        }

        for (var directory = new DirectoryInfo(projectDirectory); directory != null; directory = directory.Parent)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Project path contains a reparse point: {directory.FullName}");
        }

        VerifyNoReparsePoints(projectDirectory);
        if (Directory.EnumerateFiles(projectDirectory).Any(file =>
            !string.Equals(file, projectFile, StringComparison.OrdinalIgnoreCase) && IsProjectOrSolutionFile(file)))
        {
            throw new IOException($"Project directory also contains another project or solution: {projectDirectory}");
        }

        return projectDirectory;
    }

    private static bool IsProjectOrSolutionFile(string file)
    {
        string extension = Path.GetExtension(file);
        return extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".sln", StringComparison.OrdinalIgnoreCase);
    }

    private static void VerifyNoReparsePoints(string directory)
    {
        var pendingDirectories = new Stack<DirectoryInfo>();
        pendingDirectories.Push(new DirectoryInfo(directory));
        while (pendingDirectories.TryPop(out var current))
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Directory contains a reparse point: {current.FullName}");

            foreach (var item in current.EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Directory contains a reparse point: {item.FullName}");

                if (item is DirectoryInfo child)
                    pendingDirectories.Push(child);
            }
        }
    }

    public Task<GitignoreResult> GenerateGitignoreAsync(string solutionFolder, bool overwrite = false, CancellationToken ct = default)
    {
        try
        {
            string solDir = Directory.Exists(solutionFolder) 
                ? solutionFolder 
                : Path.GetDirectoryName(Path.GetFullPath(solutionFolder)) ?? "";

            if (!Directory.Exists(solDir))
            {
                return Task.FromResult(new GitignoreResult(false, solutionFolder, false, 0, $"Directory does not exist: {solDir}"));
            }

            string gitignorePath = Path.Combine(solDir, ".gitignore");
            string standardTemplate = 
@"# ====================================================================
# Standard Git Ignore for Beckhoff TwinCAT 3 Solutions
# (TwinCAT XAE, TwinCAT PLC, TwinCAT HMI, and TwinCAT Scope)
# ====================================================================

# Visual Studio & TwinCAT User Preference Files
*.suo
*.user
*.user.*
*.userosln
*.sln.docstates
.vs/

# TwinCAT Compiler & Intermediate Build Artifacts
_CompileInfo/
_Boot/
_Libraries/
*.tpy
*.wep
*.tcmcptmp/
*.tcmcp_temp/

# Build Output & Binary Caches
bin/
obj/
[Bb]in/
[Oo]bj/
*.ilk
*.pdb
*.tmp
*.bak

# TwinCAT Scope & Measurement Temporary Files
*.svd
*.svdata
*.svproj.user

# TwinCAT HMI & Web Dependencies
node_modules/
npm-debug.log*
yarn-debug.log*
yarn-error.log*

# Operating System Files
Thumbs.db
ehthumbs.db
Desktop.ini
$RECYCLE.BIN/
.DS_Store

# Whitelist Critical TwinCAT Source & Config Files
!*.tsproj
!*.plcproj
!*.hmiproj
!*.content
!*.view
!*.TcPOU
!*.TcGVL
!*.TcDUT
!*.TcIO
!*.xti
";

            bool fileExists = File.Exists(gitignorePath);
            if (!fileExists || overwrite)
            {
                File.WriteAllText(gitignorePath, standardTemplate);
                int ruleCount = standardTemplate.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Count(l => !l.TrimStart().StartsWith("#"));

                _logger.LogInformation("Generated standard TwinCAT .gitignore at {Path}", gitignorePath);
                return Task.FromResult(new GitignoreResult(true, gitignorePath, true, ruleCount));
            }
            else
            {
                string existingContent = File.ReadAllText(gitignorePath);
                var existingLines = new HashSet<string>(
                    existingContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None)
                        .Select(l => l.Trim()), 
                    StringComparer.OrdinalIgnoreCase
                );

                var missingRules = standardTemplate
                    .Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None)
                    .Where(line => {
                        string trimmed = line.Trim();
                        return !string.IsNullOrEmpty(trimmed) && 
                               !trimmed.StartsWith("#") && 
                               !existingLines.Contains(trimmed);
                    })
                    .ToList();

                if (missingRules.Count > 0)
                {
                    string appended = "\r\n# --- Beckhoff TwinCAT 3 Added Rules ---\r\n" + string.Join("\r\n", missingRules) + "\r\n";
                    File.AppendAllText(gitignorePath, appended);
                    _logger.LogInformation("Appended {Count} TwinCAT rules to existing {Path}", missingRules.Count, gitignorePath);
                    return Task.FromResult(new GitignoreResult(true, gitignorePath, true, missingRules.Count));
                }

                return Task.FromResult(new GitignoreResult(true, gitignorePath, false, 0));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate .gitignore in {Folder}", solutionFolder);
            return Task.FromResult(new GitignoreResult(false, solutionFolder, false, 0, ex.Message));
        }
    }

    private void CleanupActiveDte()
    {
        var dte = _activeDte;
        bool ownsDte = _ownsDteInstance;
        _activeDte = null;
        _ownsDteInstance = false;
        if (dte == null)
            return;

        try
        {
            if (ownsDte && !dte.UserControl)
                dte.Quit();
        }
        catch (COMException ex)
        {
            _logger.LogWarning(ex, "Could not quit the automation-owned IDE");
        }
        finally
        {
            if (Marshal.IsComObject(dte))
                Marshal.ReleaseComObject(dte);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx ppbc);

    private Task<T> RunOnStaAsync<T>(Func<T> action)
    {
        lock (_staRunnerLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return (_staRunner ??= new StaTaskRunner()).RunAsync(action);
        }
    }

    public void Dispose()
    {
        StaTaskRunner? runner;
        lock (_staRunnerLock)
        {
            if (_disposed) return;
            _disposed = true;
            runner = _staRunner;
        }

        if (runner != null)
        {
            using (runner)
            {
                runner.RunAsync(CleanupActiveDte).GetAwaiter().GetResult();
            }
        }
        GC.SuppressFinalize(this);
    }
}
