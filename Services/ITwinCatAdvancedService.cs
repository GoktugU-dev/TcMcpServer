using System.Threading;
using System.Threading.Tasks;

namespace TcMcpServer.Services;

public interface ITwinCatAdvancedService
{
    // 1. EtherCAT & Diagnostics
    Task<object> GetEtherCatSlaveStateAsync(string netId, int port, int slaveAddress, CancellationToken ct = default);
    Task<object> GetEtherCatSlaveCrcCountersAsync(string netId, int port, int slaveAddress, CancellationToken ct = default);

    // 2. Real-Time & System Diagnostics
    Task<object> GetSystemRealtimeInfoAsync(string netId, CancellationToken ct = default);

    // 3. TwinSAFE Diagnostics & Signature Verification
    Task<object> ReadSafeSignatureAsync(string solutionPath, string? safeProjectName = null, CancellationToken ct = default);

    // 4. Project Compare (TcProjectCompare)
    Task<object> CompareProjectsAsync(string projectPathA, string projectPathB, string? titleA = null, string? titleB = null, CancellationToken ct = default);
}
