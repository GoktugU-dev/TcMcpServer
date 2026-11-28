using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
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
    private int _ownedDteProcessId;

    public TwinCatAiService(ILogger<TwinCatAiService> logger)
    {
        _logger = logger;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                CleanupActiveDte(forceQuitIfOwned: true);
            }
            catch { }
        };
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

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                Directory.CreateDirectory(fullFolder);
                string slnPath = Path.Combine(fullFolder, pureSolutionName + ".sln");

                DTE? dte = _activeDte;
                if (dte == null)
                {
                    Console.Error.WriteLine("[TwinCatAiService] Creating new DTE instance for solution creation...");
                    dte = CreateNewDte();
                    if (dte == null)
                    {
                        return new TwinCatActionResult(false, "Could not launch Visual Studio / TcXaeShell instance. Verify VS 2022 / 2019 installation.");
                    }
                    _activeDte = dte;
                    _ownsDteInstance = true;
                    try
                    {
                        GetWindowThreadProcessId((IntPtr)dte.MainWindow.HWnd, out uint procId);
                        _ownedDteProcessId = (int)procId;
                        Console.Error.WriteLine($"[TwinCatAiService] Spawned DTE Process ID: {_ownedDteProcessId}");
                    }
                    catch { }
                }

                try
                {
                    dte.MainWindow.Visible = true;
                }
                catch { }

                // If a solution is currently open in DTE, close it
                if (dte.Solution != null && dte.Solution.IsOpen)
                {
                    try
                    {
                        Console.Error.WriteLine("[TwinCatAiService] Closing previously open solution...");
                        dte.Solution.Close(true);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[TwinCatAiService] Warning closing previous solution: {ex.Message}");
                    }
                }

                if (dte.Solution == null)
                {
                    return new TwinCatActionResult(false, "Visual Studio Solution object is null.");
                }

                Console.Error.WriteLine($"[TwinCatAiService] Creating solution container '{pureSolutionName}' at '{fullFolder}'...");
                dte.Solution.Create(fullFolder, pureSolutionName);
                dte.Solution.SaveAs(slnPath);

                Console.Error.WriteLine($"[TwinCatAiService] Adding TwinCAT project '{actualProjectName}' from template '{templatePath}'...");
                dynamic sol = dte.Solution;
                Project project = sol.AddFromTemplate(templatePath, fullFolder, actualProjectName, false);

                string tsprojPath = project?.FullName ?? Path.Combine(fullFolder, actualProjectName, actualProjectName + ".tsproj");

                string? createdPlcPath = null;
                if (addPlcProject && project?.Object != null)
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

                // Clean up any temporary .bak or .~u files generated by TwinCAT during creation
                try
                {
                    foreach (var bak in Directory.GetFiles(fullFolder, "*.tsproj.bak", SearchOption.AllDirectories))
                    {
                        try { File.Delete(bak); } catch { }
                    }
                    foreach (var u in Directory.GetFiles(fullFolder, "*.~u", SearchOption.AllDirectories))
                    {
                        try { File.Delete(u); } catch { }
                    }
                }
                catch { }

                _activeDte = dte;
                _activeSolutionPath = slnPath;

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

        string pureSolutionName = Path.GetFileNameWithoutExtension(solutionName.Trim());
        string actualHmiName = string.IsNullOrWhiteSpace(hmiProjectName) ? pureSolutionName : hmiProjectName.Trim();
        string actualControlLibName = string.IsNullOrWhiteSpace(controlLibName) ? $"{pureSolutionName}.Controls" : controlLibName.Trim();
        string actualControlName = string.IsNullOrWhiteSpace(sampleControlName) ? $"{actualControlLibName.Replace('.', '_')}Control" : sampleControlName.Trim();

        try
        {
            string scriptPath = Path.Combine(AppContext.BaseDirectory, "Scaffolding", "scaffold-hmi.js");

            if (!File.Exists(scriptPath))
            {
                return new TwinCatActionResult(false, $"Scaffolding script not found at {scriptPath}");
            }

            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "node",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add(scriptPath);
            startInfo.ArgumentList.Add("--name");
            startInfo.ArgumentList.Add(pureSolutionName);
            startInfo.ArgumentList.Add("--dest");
            startInfo.ArgumentList.Add(destinationFolder);
            startInfo.ArgumentList.Add("--hmi");
            startInfo.ArgumentList.Add(actualHmiName);
            startInfo.ArgumentList.Add("--control");
            startInfo.ArgumentList.Add(actualControlLibName);
            startInfo.ArgumentList.Add("--sample-control");
            startInfo.ArgumentList.Add(actualControlName);
            startInfo.ArgumentList.Add("--ts");
            startInfo.ArgumentList.Add(tsVersion);

            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process == null)
            {
                return new TwinCatActionResult(false, "Failed to start node process for HMI scaffolding.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            string stdout = await stdoutTask;
            string stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                return new TwinCatActionResult(false, $"HMI scaffolding failed with exit code {process.ExitCode}: {stderr}");
            }

            string outputDirectory = Path.GetFullPath(destinationFolder);
            if (!string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(outputDirectory)),
                pureSolutionName, StringComparison.OrdinalIgnoreCase))
            {
                outputDirectory = Path.Combine(outputDirectory, pureSolutionName);
            }
            string slnPath = Path.Combine(outputDirectory, $"{pureSolutionName}.sln");
            _activeSolutionPath = slnPath;

            return new TwinCatActionResult(true, $"TwinCAT HMI Solution '{pureSolutionName}' created successfully with Framework Control '{actualControlLibName}'.", stdout);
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

        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        string? actualTemplate = !string.IsNullOrWhiteSpace(templatePath) ? templatePath : FindTwinCatProjectTemplate();
        if (string.IsNullOrEmpty(actualTemplate) || !File.Exists(actualTemplate))
        {
            return new TwinCatActionResult(false, "TwinCAT Project.tsproj template not found.");
        }

        string solDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath))!;
        string dest = string.IsNullOrWhiteSpace(destinationFolder) ? solDir : Path.GetFullPath(destinationFolder);

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                if (_activeDte?.Solution == null)
                    return new TwinCatActionResult(false, "No active solution in Visual Studio.");

                Console.Error.WriteLine($"[TwinCatAiService] Adding TwinCAT project '{projectName}' to solution...");
                dynamic sol = _activeDte.Solution;
                Project proj = sol.AddFromTemplate(actualTemplate, dest, projectName, false);

                try
                {
                    _activeDte.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte.Solution.SaveAs(_activeSolutionPath); } catch { }
                }

                try
                {
                    string targetDir = destinationFolder ?? Path.GetDirectoryName(solutionPath) ?? "";
                    foreach (var bak in Directory.GetFiles(targetDir, "*.tsproj.bak", SearchOption.AllDirectories))
                    {
                        try { File.Delete(bak); } catch { }
                    }
                }
                catch { }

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

        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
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
                    try { _activeDte?.Solution?.SaveAs(_activeSolutionPath); } catch { }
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

        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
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
                    try
                    {
                        string solDir = Path.GetDirectoryName(Path.GetFullPath(solutionPath))!;
                        string candidateDir = Path.Combine(solDir, plcProjectName);
                        if (Directory.Exists(candidateDir))
                        {
                            dirToDelete = candidateDir;
                        }
                        else
                        {
                            var found = Directory.GetDirectories(solDir, plcProjectName, SearchOption.AllDirectories).FirstOrDefault();
                            if (found != null) dirToDelete = found;
                        }
                    }
                    catch { }
                }

                Console.Error.WriteLine($"[TwinCatAiService] Deleting PLC child '{plcProjectName}' from TIPC...");
                plcNode.DeleteChild(plcProjectName);

                try
                {
                    _activeDte?.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte?.Solution?.SaveAs(_activeSolutionPath); } catch { }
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
                        details += $" Warning: Could not delete physical directory: {ex.Message}";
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

        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                if (_activeDte?.Solution == null)
                    return new TwinCatActionResult(false, "No active solution in Visual Studio.");

                Project? targetProject = null;
                foreach (Project p in _activeDte.Solution.Projects)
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

                string? projFile = null;
                try { projFile = targetProject.FullName; } catch { }

                Console.Error.WriteLine($"[TwinCatAiService] Removing project '{targetProject.Name}' from solution...");
                _activeDte.Solution.Remove(targetProject);

                try
                {
                    _activeDte.ExecuteCommand("File.SaveAll");
                }
                catch
                {
                    try { _activeDte.Solution.SaveAs(_activeSolutionPath); } catch { }
                }

                string details = $"Project '{projectName}' removed from solution.";
                if (deleteFromDisk && !string.IsNullOrEmpty(projFile) && File.Exists(projFile))
                {
                    string projDir = Path.GetDirectoryName(projFile)!;
                    try
                    {
                        Directory.Delete(projDir, true);
                        details += $" Physical files deleted from: {projDir}";
                    }
                    catch (Exception ex)
                    {
                        details += $" Warning: Could not delete physical directory '{projDir}': {ex.Message}";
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

    public async Task<TwinCatActionResult> OpenSolutionAsync(string solutionPath, bool visible, CancellationToken ct = default)
    {
        if (!File.Exists(solutionPath))
        {
            return new TwinCatActionResult(false, $"Solution file not found: {solutionPath}");
        }

        string fullPath = Path.GetFullPath(solutionPath);

        Console.Error.WriteLine($"[TwinCatAiService] OpenSolutionAsync requested for: {fullPath} (visible: {visible})");
        return await _staRunner.RunAsync(() =>
        {
            try
            {
                // Check if already open and still alive
                if (_activeDte != null)
                {
                    try
                    {
                        _ = _activeDte.Name;
                        if (string.Equals(_activeSolutionPath, fullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            Console.Error.WriteLine("[TwinCatAiService] Solution is already active in cached DTE.");
                            if (visible)
                            {
                                try { _activeDte.MainWindow.Visible = true; } catch { }
                            }
                            return new TwinCatActionResult(true, $"Solution is already open in Visual Studio: {fullPath}");
                        }
                    }
                    catch
                    {
                        Console.Error.WriteLine("[TwinCatAiService] Cached DTE COM reference is disconnected or stale. Resetting.");
                        _activeDte = null;
                        _activeSolutionPath = null;
                        _ownsDteInstance = false;
                        _ownedDteProcessId = 0;
                    }
                }

                Console.Error.WriteLine("[TwinCatAiService] Checking running DTE...");
                var runningDte = FindRunningDte(fullPath);
                if (runningDte != null)
                {
                    if (_activeDte != null && _ownsDteInstance && _activeDte != runningDte)
                    {
                        Console.Error.WriteLine("[TwinCatAiService] Cleaning up previously owned background DTE before attaching to running DTE...");
                        CleanupActiveDte(forceQuitIfOwned: true);
                    }

                    Console.Error.WriteLine("[TwinCatAiService] Attached to running DTE instance.");
                    _activeDte = runningDte;
                    _activeSolutionPath = fullPath;
                    _ownsDteInstance = false;
                    if (visible)
                    {
                        try { runningDte.MainWindow.Visible = true; } catch { }
                    }
                    return new TwinCatActionResult(true, $"Attached to already running Visual Studio instance for {Path.GetFileName(fullPath)}");
                }

                if (_activeDte != null && _ownsDteInstance)
                {
                    Console.Error.WriteLine("[TwinCatAiService] Cleaning up previously owned background DTE before creating new instance for different solution...");
                    CleanupActiveDte(forceQuitIfOwned: true);
                }

                Console.Error.WriteLine("[TwinCatAiService] Creating new DTE instance via Activator...");
                var dte = CreateNewDte();
                if (dte == null)
                {
                    Console.Error.WriteLine("[TwinCatAiService] Failed to create DTE instance.");
                    return new TwinCatActionResult(false, "Could not launch Visual Studio / TcXaeShell instance. Verify VS 2022 / 2019 installation.");
                }

                int pid = 0;
                try
                {
                    GetWindowThreadProcessId((IntPtr)dte.MainWindow.HWnd, out uint procId);
                    pid = (int)procId;
                    Console.Error.WriteLine($"[TwinCatAiService] Spawned DTE Process ID: {pid}");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[TwinCatAiService] Could not determine DTE PID: {ex.Message}");
                }

                Console.Error.WriteLine($"[TwinCatAiService] DTE created. Setting MainWindow.Visible = {visible}.");
                try
                {
                    dte.MainWindow.Visible = visible;
                }
                catch { }

                Console.Error.WriteLine("[TwinCatAiService] Opening solution in DTE...");
                dte.Solution.Open(fullPath);
                Console.Error.WriteLine("[TwinCatAiService] Solution opened successfully.");

                _activeDte = dte;
                _activeSolutionPath = fullPath;
                _ownsDteInstance = true;
                _ownedDteProcessId = pid;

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

                    if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
                }

                int lastBuildInfo = 0;
                try
                {
                    lastBuildInfo = solutionBuild.LastBuildInfo;
                }
                catch { }

                if (Marshal.IsComObject(errorItems)) Marshal.ReleaseComObject(errorItems);
                if (Marshal.IsComObject(errorList)) Marshal.ReleaseComObject(errorList);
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
                    CleanupActiveDte(forceQuitIfOwned: true);
                }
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
                CleanupActiveDte(forceQuitIfOwned: true);
                return new TwinCatActionResult(true, "Solution closed successfully.");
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

    public async Task<TwinCatActionResult> PlcOnlineChangeAsync(string solutionPath, string? plcProjectName = null, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
            try
            {
                if (_activeDte == null) return new TwinCatActionResult(false, "No active DTE instance.");

                Console.Error.WriteLine("[TwinCatAiService] Executing TwinCAT.PLC.OnlineChange command in Visual Studio...");
                try
                {
                    _activeDte.ExecuteCommand("TwinCAT.PLC.OnlineChange");
                    return new TwinCatActionResult(true, "TwinCAT PLC OnlineChange command triggered successfully.");
                }
                catch (Exception exCmd)
                {
                    Console.Error.WriteLine($"[TwinCatAiService] OnlineChange direct command failed, trying Login: {exCmd.Message}");
                    _activeDte.ExecuteCommand("TwinCAT.PLC.Login");
                    return new TwinCatActionResult(true, "TwinCAT PLC Login command triggered successfully.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to perform PLC OnlineChange on {SolutionPath}", solutionPath);
                return new TwinCatActionResult(false, $"PlcOnlineChange failed: {ex.Message}");
            }
        });
    }

    private static string? FindStaticRoutesFile()
    {
        string? tc3Dir = Environment.GetEnvironmentVariable("TWINCAT3DIR");
        if (!string.IsNullOrEmpty(tc3Dir))
        {
            string p = Path.Combine(tc3Dir, "Target", "StaticRoutes.xml");
            if (File.Exists(p)) return p;
        }

        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pPf = Path.Combine(pf86, "Beckhoff", "TwinCAT", "3.1", "Target", "StaticRoutes.xml");
        if (File.Exists(pPf)) return pPf;

        string pC = @"C:\TwinCAT\3.1\Target\StaticRoutes.xml";
        if (File.Exists(pC)) return pC;

        return null;
    }

    public Task<List<AmsRouteInfo>> ListRoutesAsync(CancellationToken ct = default)
    {
        var list = new List<AmsRouteInfo>();
        string? file = FindStaticRoutesFile();
        if (file == null || !File.Exists(file)) return Task.FromResult(list);

        try
        {
            var doc = XDocument.Load(file);
            var routes = doc.Descendants("Route");
            foreach (var r in routes)
            {
                string name = r.Element("Name")?.Value ?? "";
                string addr = r.Element("Address")?.Value ?? "";
                string netId = r.Element("NetId")?.Value ?? "";
                string type = r.Element("Type")?.Value ?? "TCP_IP";
                string flags = r.Element("Flags")?.Value ?? "0";

                list.Add(new AmsRouteInfo(name, addr, netId, type, flags));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading StaticRoutes.xml from {File}", file);
        }

        return Task.FromResult(list);
    }

    public Task<TwinCatActionResult> AddRouteAsync(string name, string address, string netId, string routeType = "TCP_IP", CancellationToken ct = default)
    {
        string? file = FindStaticRoutesFile();
        if (file == null)
        {
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            file = Path.Combine(pf86, "Beckhoff", "TwinCAT", "3.1", "Target", "StaticRoutes.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        }

        try
        {
            XDocument doc;
            if (File.Exists(file))
            {
                doc = XDocument.Load(file);
            }
            else
            {
                doc = new XDocument(new XElement("TcConfig", new XElement("RemoteConnections")));
            }

            var remoteConnections = doc.Descendants("RemoteConnections").FirstOrDefault();
            if (remoteConnections == null)
            {
                remoteConnections = new XElement("RemoteConnections");
                doc.Root?.Add(remoteConnections);
            }

            var existing = remoteConnections.Elements("Route")
                .Where(r => string.Equals(r.Element("Name")?.Value, name, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(r.Element("NetId")?.Value, netId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var e in existing) e.Remove();

            var newRoute = new XElement("Route",
                new XElement("Name", name),
                new XElement("Address", address),
                new XElement("NetId", netId),
                new XElement("Type", routeType),
                new XElement("Flags", "0")
            );

            remoteConnections.Add(newRoute);
            doc.Save(file);

            return Task.FromResult(new TwinCatActionResult(true, $"Route '{name}' ({netId} -> {address}) successfully added to StaticRoutes.xml."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add route {Name} ({NetId})", name, netId);
            return Task.FromResult(new TwinCatActionResult(false, $"AddRoute failed: {ex.Message}"));
        }
    }

    public Task<TwinCatActionResult> RemoveRouteAsync(string nameOrNetId, CancellationToken ct = default)
    {
        string? file = FindStaticRoutesFile();
        if (file == null || !File.Exists(file))
        {
            return Task.FromResult(new TwinCatActionResult(false, "StaticRoutes.xml not found."));
        }

        try
        {
            var doc = XDocument.Load(file);
            var toRemove = doc.Descendants("Route")
                .Where(r => string.Equals(r.Element("Name")?.Value, nameOrNetId, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(r.Element("NetId")?.Value, nameOrNetId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (toRemove.Count == 0)
            {
                return Task.FromResult(new TwinCatActionResult(false, $"No route found matching '{nameOrNetId}'."));
            }

            foreach (var r in toRemove) r.Remove();
            doc.Save(file);

            return Task.FromResult(new TwinCatActionResult(true, $"Route matching '{nameOrNetId}' removed successfully."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove route {NameOrNetId}", nameOrNetId);
            return Task.FromResult(new TwinCatActionResult(false, $"RemoveRoute failed: {ex.Message}"));
        }
    }

    public async Task<TwinCatActionResult> AddTaskAsync(string solutionPath, string taskName, int cycleTimeMs = 10, int priority = 20, CancellationToken ct = default)
    {
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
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
                    try { _activeDte?.Solution?.SaveAs(_activeSolutionPath); } catch { }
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
        var openRes = await OpenSolutionAsync(solutionPath, ct);
        if (!openRes.Success) return openRes;

        return await _staRunner.RunAsync(() =>
        {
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
                    try { _activeDte?.Solution?.SaveAs(_activeSolutionPath); } catch { }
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
        IRunningObjectTable? rot = null;
        IBindCtx? bindCtx = null;
        IEnumMoniker? enumMoniker = null;
        IntPtr pFetched = Marshal.AllocHGlobal(sizeof(int));

        try
        {
            string targetNormalized = Path.GetFullPath(solutionPath);
            int hrRot = GetRunningObjectTable(0, out rot);
            Console.Error.WriteLine($"[FindRunningDte] GetRunningObjectTable hr={hrRot}, rot={rot != null}");
            if (hrRot != 0 || rot == null) return null;

            int hrCtx = CreateBindCtx(0, out bindCtx);
            rot.EnumRunning(out enumMoniker);
            Console.Error.WriteLine($"[FindRunningDte] EnumRunning enumMoniker={enumMoniker != null}");
            if (enumMoniker == null) return null;

            var monikers = new IMoniker[1];

            while (enumMoniker.Next(1, monikers, pFetched) == 0)
            {
                var moniker = monikers[0];
                try
                {
                    moniker.GetDisplayName(bindCtx, null, out var displayName);
                    if (!string.IsNullOrEmpty(displayName))
                    {
                        Console.Error.WriteLine($"[FindRunningDte] ROT Moniker: {displayName}");
                    }

                    if (displayName.Contains("VisualStudio", StringComparison.OrdinalIgnoreCase) ||
                        displayName.Contains("TcXaeShell", StringComparison.OrdinalIgnoreCase) ||
                        displayName.Contains("DTE", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.Error.WriteLine($"[FindRunningDte] Found Matching VS Moniker: {displayName}");
                        rot.GetObject(moniker, out var runningObject);
                        if (runningObject is DTE dte)
                        {
                            try
                            {
                                string? solFullName = dte.Solution?.FullName;
                                if (!string.IsNullOrEmpty(solFullName))
                                {
                                    string openNormalized = Path.GetFullPath(solFullName);
                                    Console.Error.WriteLine($"[FindRunningDte] DTE Solution: '{openNormalized}' vs target '{targetNormalized}'");
                                    if (string.Equals(openNormalized, targetNormalized, StringComparison.OrdinalIgnoreCase))
                                    {
                                        Console.Error.WriteLine("[FindRunningDte] Matched open solution in Visual Studio!");
                                        return dte;
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine($"[FindRunningDte] Error checking DTE solution: {ex.Message}");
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
            Console.Error.WriteLine($"[FindRunningDte] Exception during ROT lookup: {ex}");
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

    public Task<SolutionArchiveResult> ArchiveSolutionAsync(string solutionPath, string? outputZipPath = null, CancellationToken ct = default)
    {
        try
        {
            string solDir = Directory.Exists(solutionPath) 
                ? solutionPath 
                : Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? "";

            if (!Directory.Exists(solDir))
            {
                return Task.FromResult(new SolutionArchiveResult(false, null, 0, 0, 0, 0, $"Solution directory does not exist: {solDir}"));
            }

            string solName = File.Exists(solutionPath)
                ? Path.GetFileNameWithoutExtension(solutionPath)
                : Path.GetFileName(solDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string targetZip = !string.IsNullOrWhiteSpace(outputZipPath)
                ? Path.GetFullPath(outputZipPath)
                : Path.Combine(solDir, $"{solName}_Archive_{timestamp}.zip");

            string? zipDir = Path.GetDirectoryName(targetZip);
            if (!string.IsNullOrEmpty(zipDir) && !Directory.Exists(zipDir))
            {
                Directory.CreateDirectory(zipDir);
            }

            if (File.Exists(targetZip))
            {
                File.Delete(targetZip);
            }

            string[] excludedFolderNames = [
                ".vs", "bin", "obj", "_Boot", "_CompileInfo", "tcmcptmp", "artifacts"
            ];
            string[] excludedExtensions = [
                ".suo", ".user", ".tmp", ".bak", ".log", ".ilk", ".pdb"
            ];

            int fileCount = 0;
            long uncompressedSize = 0;

            using (var zipStream = new FileStream(targetZip, FileMode.Create, FileAccess.Write))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                var allFiles = Directory.EnumerateFiles(solDir, "*.*", SearchOption.AllDirectories);

                foreach (var file in allFiles)
                {
                    if (file.Equals(targetZip, StringComparison.OrdinalIgnoreCase)) continue;

                    string relPath = Path.GetRelativePath(solDir, file);
                    string[] parts = relPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                    bool isExcluded = parts.Any(p => excludedFolderNames.Contains(p, StringComparer.OrdinalIgnoreCase));
                    if (isExcluded) continue;

                    string ext = Path.GetExtension(file);
                    if (excludedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;

                    var fi = new FileInfo(file);
                    fileCount++;
                    uncompressedSize += fi.Length;

                    archive.CreateEntryFromFile(file, relPath, CompressionLevel.Optimal);
                }
            }

            long compressedSize = new FileInfo(targetZip).Length;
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to archive solution {Path}", solutionPath);
            return Task.FromResult(new SolutionArchiveResult(false, null, 0, 0, 0, 0, ex.Message));
        }
    }

    public Task<CleanArtifactsResult> CleanArtifactsAsync(string solutionPath, bool dryRun = false, CancellationToken ct = default)
    {
        try
        {
            string solDir = Directory.Exists(solutionPath) 
                ? solutionPath 
                : Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? "";

            if (!Directory.Exists(solDir))
            {
                return Task.FromResult(new CleanArtifactsResult(false, solutionPath, dryRun, 0, 0, 0, new(), $"Directory does not exist: {solDir}"));
            }

            var deletedItems = new List<string>();
            int deletedFiles = 0;
            int deletedDirs = 0;
            long totalBytesFreed = 0;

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

            foreach (var file in Directory.EnumerateFiles(solDir, "*.*", SearchOption.AllDirectories))
            {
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
                        var fi = new FileInfo(file);
                        totalBytesFreed += fi.Length;
                        deletedFiles++;
                        deletedItems.Add(Path.GetRelativePath(solDir, file));

                        if (!dryRun)
                        {
                            File.SetAttributes(file, FileAttributes.Normal);
                            File.Delete(file);
                        }
                    }
                    catch (Exception fEx)
                    {
                        _logger.LogWarning(fEx, "Could not delete file {File}", file);
                    }
                }
            }

            foreach (var dir in Directory.EnumerateDirectories(solDir, "*", SearchOption.AllDirectories))
            {
                string dirName = Path.GetFileName(dir);
                if (cleanupFolderNames.Contains(dirName, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (Directory.Exists(dir))
                        {
                            foreach (var f in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                            {
                                try { totalBytesFreed += new FileInfo(f).Length; deletedFiles++; } catch { }
                            }

                            deletedDirs++;
                            deletedItems.Add(Path.GetRelativePath(solDir, dir) + "\\");

                            if (!dryRun)
                            {
                                Directory.Delete(dir, true);
                            }
                        }
                    }
                    catch (Exception dEx)
                    {
                        _logger.LogWarning(dEx, "Could not delete directory {Dir}", dir);
                    }
                }
            }

            double mbFreed = Math.Round((double)totalBytesFreed / (1024 * 1024), 2);
            _logger.LogInformation("Cleaned artifacts in {Sol}: {Files} files, {Dirs} dirs, {Mb} MB (DryRun={Dry})",
                solDir, deletedFiles, deletedDirs, mbFreed, dryRun);

            return Task.FromResult(new CleanArtifactsResult(
                Success: true,
                SolutionPath: solDir,
                DryRun: dryRun,
                DeletedFilesCount: deletedFiles,
                DeletedDirectoriesCount: deletedDirs,
                FreedSpaceMb: mbFreed,
                DeletedItems: deletedItems
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clean artifacts in {Path}", solutionPath);
            return Task.FromResult(new CleanArtifactsResult(false, solutionPath, dryRun, 0, 0, 0, new(), ex.Message));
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

    private void CleanupActiveDte(bool forceQuitIfOwned = true)
    {
        if (_activeDte != null)
        {
            try
            {
                _activeDte.Solution?.Close(false);
                if (_ownsDteInstance && forceQuitIfOwned)
                {
                    _activeDte.Quit();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[TwinCatAiService] DTE close/quit warning: {ex.Message}");
            }
            finally
            {
                if (Marshal.IsComObject(_activeDte))
                {
                    Marshal.FinalReleaseComObject(_activeDte);
                }
                _activeDte = null;
                _activeSolutionPath = null;

                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            if (_ownsDteInstance && _ownedDteProcessId > 0 && forceQuitIfOwned)
            {
                try
                {
                    var proc = System.Diagnostics.Process.GetProcessById(_ownedDteProcessId);
                    if (!proc.HasExited)
                    {
                        if (!proc.WaitForExit(3000))
                        {
                            Console.Error.WriteLine($"[TwinCatAiService] Terminating lingering DTE process {_ownedDteProcessId}...");
                            proc.Kill();
                        }
                    }
                }
                catch { }
                _ownedDteProcessId = 0;
            }
            _ownsDteInstance = false;
        }
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx ppbc);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public void Dispose()
    {
        CleanupActiveDte(forceQuitIfOwned: true);
        _staRunner.Dispose();
        GC.SuppressFinalize(this);
    }
}
