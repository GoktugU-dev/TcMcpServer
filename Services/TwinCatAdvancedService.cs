using System.Buffers.Binary;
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
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (string argument in new[] { "/filel", Path.GetFullPath(projectPathA), "/filer", Path.GetFullPath(projectPathB), "/dl", dl, "/dr", dr })
                startInfo.ArgumentList.Add(argument);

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
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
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
            if (slaveAddress < 1 || slaveAddress > ushort.MaxValue)
                return new { Success = false, Message = "The EtherCAT slave address must be between 1 and 65535." };

            using var client = new AdsClient();
            int actualPort = port > 0 ? port : 0xFFFF;
            client.Connect(netId, actualPort);

            // The master returns one status byte followed by one link-status byte.
            var result = await client.ReadAnyAsync<ushort>(0x00000009, (uint)slaveAddress, ct);
            if (result.Succeeded)
            {
                ushort rawStatus = result.Value;
                byte state = (byte)(rawStatus & 0x0F);
                string stateName = state switch
                {
                    1 => "INIT",
                    2 => "PREOP",
                    3 => "BOOT",
                    4 => "SAFEOP",
                    8 => "OP",
                    _ => $"UNKNOWN ({state})"
                };

                bool hasError = (rawStatus & 0x0010) != 0;
                bool identityMismatch = (rawStatus & 0x0020) != 0;
                bool initializationError = (rawStatus & 0x0040) != 0;
                byte linkStatus = (byte)(rawStatus >> 8);

                return new
                {
                    Success = true,
                    SlaveAddress = slaveAddress,
                    RawStatus = $"0x{rawStatus:X4}",
                    State = stateName,
                    HasError = hasError || identityMismatch || initializationError || (linkStatus & 0x0F) != 0,
                    IdentityMismatch = identityMismatch,
                    InitializationError = initializationError,
                    LinkStatus = $"0x{linkStatus:X2}",
                    AlStatusCode = (string?)null,
                    ErrorDescription = hasError ? "EtherCAT slave reports an error state." : null
                };
            }

            return new { Success = false, Message = $"Failed to read slave state at address {slaveAddress} on port {actualPort}.", AdsErrorCode = result.ErrorCode.ToString() };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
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
            if (slaveAddress < 1 || slaveAddress > ushort.MaxValue)
                return new { Success = false, Message = "The EtherCAT slave address must be between 1 and 65535." };

            using var client = new AdsClient();
            int actualPort = port > 0 ? port : 0xFFFF;
            client.Connect(netId, actualPort);

            // The master returns four consecutive 32-bit little-endian counters.
            const int payloadLength = 4 * sizeof(uint);
            var result = await client.ReadAsync(0x00000012, (uint)slaveAddress, payloadLength, ct);
            if (!result.Succeeded)
                return new { Success = false, Message = $"Failed to read CRC counters for slave {slaveAddress}.", AdsErrorCode = result.ErrorCode.ToString() };

            if (result.Data.Length != payloadLength)
                return new { Success = false, Message = $"Expected {payloadLength} CRC counter bytes. Received {result.Data.Length}." };

            return DecodeCrcCounters(slaveAddress, result.Data.Span);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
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

            if (!state.Succeeded)
                return new { Success = false, Message = "Failed to read the TwinCAT System Service state.", AdsErrorCode = state.ErrorCode.ToString() };

            return new
            {
                Success = true,
                AmsNetId = netId,
                SystemState = state.State.AdsState.ToString(),
                DeviceState = state.State.DeviceState,
                CpuLatencyNs = (ulong?)null,
                Message = "TwinCAT System Service state read successfully. CPU latency is unavailable from this state query."
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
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
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(solutionPath) && !File.Exists(solutionPath))
                return Task.FromResult<object>(new { Success = false, Message = $"Solution path not found: {solutionPath}" });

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
            bool parseFailed = false;

            foreach (var splc in splcFiles)
            {
                ct.ThrowIfCancellationRequested();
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
                                        doc.Descendants(ns + "SafetyProjectSignature").FirstOrDefault()?.Value;

                    string? targetModel = doc.Descendants(ns + "TargetHardware").FirstOrDefault()?.Value ??
                                          doc.Descendants(ns + "TargetDevice").FirstOrDefault()?.Value;

                    projects.Add(new
                    {
                        ProjectName = prjName,
                        FilePath = splc,
                        Signature = string.IsNullOrWhiteSpace(signature) ? null : signature.Trim(),
                        TargetHardware = targetModel,
                        IsCompiled = (bool?)null
                    });
                }
                catch (Exception ex)
                {
                    parseFailed = true;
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
                Success = projects.Count != 0 && !parseFailed,
                Message = projects.Count == 0 ? $"No TwinSAFE project named '{safeProjectName}' was found." : null,
                TotalSafetyProjects = projects.Count,
                Projects = projects
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<object>(ct);
        }
        catch (Exception ex)
        {
            return Task.FromResult<object>(new { Success = false, Error = ex.Message });
        }
    }

    private static object DecodeCrcCounters(int slaveAddress, ReadOnlySpan<byte> payload)
    {
        uint port0 = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        uint port1 = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        uint port2 = BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]);
        uint port3 = BinaryPrimitives.ReadUInt32LittleEndian(payload[12..]);

        return new
        {
            Success = true,
            SlaveAddress = slaveAddress,
            Port0CrcErrors = port0,
            Port1CrcErrors = port1,
            Port2CrcErrors = port2,
            Port3CrcErrors = port3,
            HasCrcErrors = (port0 | port1 | port2 | port3) != 0
        };
    }
}
