using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using TwinCAT.Ads;

namespace TcMcpServer.Services;

public class TwinCatAdvancedService : ITwinCatAdvancedService
{
    public static string? FindTcProjectCompare()
    {
        // 1. Environment variable TWINCAT3DIR
        string? tc3Dir = Environment.GetEnvironmentVariable("TWINCAT3DIR");
        if (!string.IsNullOrEmpty(tc3Dir))
        {
            string p = Path.Combine(tc3Dir, "Components", "TcProjectCompare", "TcProjectCompare.exe");
            if (File.Exists(p)) return p;
        }

        // 2. Program Files (x86)
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string pPf = Path.Combine(pf86, "Beckhoff", "TwinCAT", "3.1", "Components", "TcProjectCompare", "TcProjectCompare.exe");
        if (File.Exists(pPf)) return pPf;

        // 3. Fallback standard path
        string pC = @"C:\TwinCAT\3.1\Components\TcProjectCompare\TcProjectCompare.exe";
        if (File.Exists(pC)) return pC;

        return null;
    }

    public async Task<object> CompareProjectsAsync(
        string projectPathA,
        string projectPathB,
        string? titleA = null,
        string? titleB = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(projectPathA))
                return new { Success = false, Message = $"Left project file not found: {projectPathA}" };
            if (!File.Exists(projectPathB))
                return new { Success = false, Message = $"Right project file not found: {projectPathB}" };

            string? compareToolPath = FindTcProjectCompare();
            if (compareToolPath == null)
            {
                return new { Success = false, Message = "TcProjectCompare.exe was not found in TwinCAT installation directories." };
            }

            string dl = string.IsNullOrWhiteSpace(titleA) ? Path.GetFileName(projectPathA) : titleA;
            string dr = string.IsNullOrWhiteSpace(titleB) ? Path.GetFileName(projectPathB) : titleB;

            // Beckhoff TwinCAT 3.1.4020+ CLI syntax
            string args = $"/filel \"{projectPathA}\" /filer \"{projectPathB}\" /dl \"{dl}\" /dr \"{dr}\"";

            var startInfo = new ProcessStartInfo
            {
                FileName = compareToolPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process != null)
            {
                await process.WaitForExitAsync(ct);
                bool success = process.ExitCode == 0;
                return new
                {
                    Success = success,
                    ExitCode = process.ExitCode,
                    ToolPath = compareToolPath,
                    Arguments = args,
                    Message = success ? "Compare completed successfully." : $"Compare process exited with code {process.ExitCode}"
                };
            }

            return new { Success = false, Message = "Failed to launch TcProjectCompare.exe process." };
        }
        catch (Exception ex)
        {
            return new { Success = false, Error = ex.Message, StackTrace = ex.StackTrace };
        }
    }

    public async Task<object> GetEtherCatSlaveStateAsync(string netId, int port, int slaveAddress, CancellationToken ct = default)
    {
        try
        {
            using var client = new AdsClient();
            int actualPort = port > 0 ? port : 0xFFFF;
            client.Connect(netId, actualPort);

            // IndexGroup 0x00000009 = EtherCAT Slave AL Status
            // IndexOffset = Slave Address (e.g. 1001)
            uint indexGroup = 0x00000009;
            uint indexOffset = (uint)slaveAddress;

            var result = await client.ReadAnyAsync<ushort>(indexGroup, indexOffset, ct);

            if (result.Succeeded)
            {
                ushort alStatus = result.Value;
                byte state = (byte)(alStatus & 0x0F);
                string stateName = state switch
                {
                    1 => "INIT",
                    2 => "PREOP",
                    3 => "BOOT",
                    4 => "SAFEOP",
                    8 => "OP",
                    _ => $"UNKNOWN ({state})"
                };

                bool hasError = (alStatus & 0x0010) != 0;
                string? errorCodeText = null;
                ushort alStatusCode = 0;

                if (hasError)
                {
                    try
                    {
                        var codeRes = await client.ReadAnyAsync<ushort>(0x0000000A, indexOffset, ct);
                        if (codeRes.Succeeded)
                        {
                            alStatusCode = codeRes.Value;
                            errorCodeText = GetAlStatusCodeDescription(alStatusCode);
                        }
                    }
                    catch { }
                }

                return new
                {
                    Success = true,
                    SlaveAddress = slaveAddress,
                    RawStatus = $"0x{alStatus:X4}",
                    State = stateName,
                    HasError = hasError,
                    AlStatusCode = hasError ? $"0x{alStatusCode:X4}" : null,
                    ErrorDescription = errorCodeText
                };
            }

            return new { Success = false, Message = $"Failed to read slave state at address {slaveAddress} on port {actualPort}." };
        }
        catch (Exception ex)
        {
            return new { Success = false, Error = ex.Message };
        }
    }

    public async Task<object> GetEtherCatSlaveCrcCountersAsync(string netId, int port, int slaveAddress, CancellationToken ct = default)
    {
        try
        {
            using var client = new AdsClient();
            int actualPort = port > 0 ? port : 0xFFFF;
            client.Connect(netId, actualPort);

            // IndexGroup 0x0000000B reads slave diagnostic information / CRC counters
            uint indexGroup = 0x0000000B;
            uint indexOffset = (uint)slaveAddress;

            var readRes = await client.ReadAnyAsync<ulong>(indexGroup, indexOffset, ct);

            if (readRes.Succeeded)
            {
                ulong val = readRes.Value;
                ushort port0Crc = (ushort)(val & 0xFFFF);
                ushort port1Crc = (ushort)((val >> 16) & 0xFFFF);
                ushort port2Crc = (ushort)((val >> 32) & 0xFFFF);
                ushort port3Crc = (ushort)((val >> 48) & 0xFFFF);

                return new
                {
                    Success = true,
                    SlaveAddress = slaveAddress,
                    Port0CrcErrors = port0Crc,
                    Port1CrcErrors = port1Crc,
                    Port2CrcErrors = port2Crc,
                    Port3CrcErrors = port3Crc,
                    HasCrcErrors = (port0Crc + port1Crc + port2Crc + port3Crc) > 0
                };
            }

            return new { Success = false, Message = $"Failed to read diagnostic CRC counters for slave {slaveAddress}." };
        }
        catch (Exception ex)
        {
            return new { Success = false, Error = ex.Message };
        }
    }

    public async Task<object> GetSystemRealtimeInfoAsync(string netId, CancellationToken ct = default)
    {
        try
        {
            using var client = new AdsClient();
            // Port 10000 = TwinCAT System Service / R0_RTIME
            client.Connect(netId, 10000);

            var state = await client.ReadStateAsync(ct);

            uint cpuLatency = 0;
            try
            {
                var latRes = await client.ReadAnyAsync<uint>(0x00000100, 0x00000001, ct);
                if (latRes.Succeeded) cpuLatency = latRes.Value;
            }
            catch { }

            return new
            {
                Success = true,
                AmsNetId = netId,
                SystemState = state.State.AdsState.ToString(),
                DeviceState = state.State.DeviceState,
                CpuLatencyNs = cpuLatency * 100,
                Message = "TwinCAT Real-Time System Service queried successfully."
            };
        }
        catch (Exception ex)
        {
            return new { Success = false, Error = ex.Message };
        }
    }

    public Task<object> ReadSafeSignatureAsync(string solutionPath, string? safeProjectName = null, CancellationToken ct = default)
    {
        try
        {
            string solDir = Directory.Exists(solutionPath)
                ? solutionPath
                : Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? "";

            if (!Directory.Exists(solDir))
            {
                return Task.FromResult<object>(new { Success = false, Message = $"Solution directory not found: {solDir}" });
            }

            var splcFiles = Directory.GetFiles(solDir, "*.splcproj", SearchOption.AllDirectories);
            if (splcFiles.Length == 0)
            {
                return Task.FromResult<object>(new { Success = false, Message = "No TwinSAFE projects (.splcproj) found in the solution directory." });
            }

            var projects = new List<object>();

            foreach (var splc in splcFiles)
            {
                string prjName = Path.GetFileNameWithoutExtension(splc);
                if (!string.IsNullOrEmpty(safeProjectName) && !string.Equals(prjName, safeProjectName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var doc = XDocument.Load(splc);
                    var ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

                    string? signature = doc.Descendants(ns + "SafetyProjectCRC").FirstOrDefault()?.Value ??
                                        doc.Descendants(ns + "CRC").FirstOrDefault()?.Value ??
                                        doc.Descendants(ns + "SafetyProjectSignature").FirstOrDefault()?.Value;

                    string? targetModel = doc.Descendants(ns + "TargetHardware").FirstOrDefault()?.Value ??
                                          doc.Descendants(ns + "TargetDevice").FirstOrDefault()?.Value;

                    projects.Add(new
                    {
                        ProjectName = prjName,
                        FilePath = splc,
                        Signature = signature ?? "Uncalculated / Not compiled",
                        TargetHardware = targetModel ?? "TwinSAFE Logic",
                        IsCompiled = !string.IsNullOrEmpty(signature)
                    });
                }
                catch (Exception ex)
                {
                    projects.Add(new
                    {
                        ProjectName = prjName,
                        FilePath = splc,
                        Error = $"XML parse error: {ex.Message}"
                    });
                }
            }

            return Task.FromResult<object>(new
            {
                Success = true,
                TotalSafetyProjects = projects.Count,
                Projects = projects
            });
        }
        catch (Exception ex)
        {
            return Task.FromResult<object>(new { Success = false, Error = ex.Message });
        }
    }

    private static string GetAlStatusCodeDescription(ushort code) => code switch
    {
        0x0000 => "No error",
        0x0001 => "Unspecified error",
        0x0002 => "No memory",
        0x0011 => "Invalid requested state change",
        0x0012 => "Unknown requested state",
        0x0013 => "Bootstrap not supported",
        0x0014 => "No valid firmware",
        0x0015 => "Invalid mailbox configuration",
        0x0016 => "Invalid mailbox configuration (2)",
        0x0017 => "Invalid sync manager configuration",
        0x0018 => "No valid inputs available",
        0x0019 => "No valid outputs available",
        0x001A => "Synchronization error",
        0x001B => "Sync manager watchdog",
        0x001C => "Invalid sync manager types",
        0x001D => "Invalid output configuration",
        0x001E => "Invalid input configuration",
        0x001F => "Invalid watchdog configuration",
        0x0020 => "Slave needs cold start",
        0x0021 => "Slave needs INIT",
        0x0022 => "Slave needs PREOP",
        0x0023 => "Slave needs SAFEOP",
        0x0024 => "Invalid input mapping",
        0x0025 => "Invalid output mapping",
        0x0026 => "Inconsistent settings",
        0x0027 => "Freerun not supported",
        0x0028 => "Synchronisation not supported",
        0x0029 => "3-Buffer Mode not supported",
        0x002A => "DC supported but not enabled",
        0x002B => "Invalid DC sync0 cycle time",
        0x002C => "Invalid DC sync1 cycle time",
        0x0030 => "Invalid DC sync cycle time",
        0x0035 => "DC cycle time too small",
        0x0041 => "MBX_AOE error",
        0x0042 => "MBX_EOE error",
        0x0043 => "MBX_COE error",
        0x0044 => "MBX_FOE error",
        0x0045 => "MBX_SOE error",
        _ => $"Vendor specific error (0x{code:X4})"
    };
}
