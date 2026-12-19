using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TcMcpServer.Core;

/// <summary>
/// Monitors the parent process (IDE, client, or shell) that launched this MCP server.
/// Signals the host to shut down if the parent process exits or becomes unreachable.
/// </summary>
public static class ParentProcessWatcher
{
    private const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PROCESSENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Gets the Parent Process ID (PPID) of the specified process using Win32 Toolhelp32Snapshot.
    /// </summary>
    public static int? GetParentProcessId(int processId)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        IntPtr hSnapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (hSnapshot == IntPtr.Zero || hSnapshot == (IntPtr)(-1))
        {
            return null;
        }

        try
        {
            var entry = new PROCESSENTRY32();
            entry.dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>();

            if (Process32First(hSnapshot, ref entry))
            {
                do
                {
                    if (entry.th32ProcessID == (uint)processId)
                    {
                        return (int)entry.th32ParentProcessID;
                    }
                } while (Process32Next(hSnapshot, ref entry));
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ParentProcessWatcher] Error inspecting process table: {ex.Message}");
        }
        finally
        {
            CloseHandle(hSnapshot);
        }

        return null;
    }

    /// <summary>
    /// Signals the host when the launching process exits. Cancellation stops the watcher.
    /// </summary>
    public static async Task WatchParentAsync(Action onParentExit, CancellationToken cancellationToken)
    {
        // The stdio transport shuts down on EOF when the Win32 process watcher is unavailable.
        if (!OperatingSystem.IsWindows())
            return;

        int? parentPid = GetParentProcessId(Environment.ProcessId);
        if (parentPid is not > 0)
        {
            Console.Error.WriteLine("[ParentProcessWatcher] Unable to determine parent PID.");
            return;
        }

        try
        {
            using var parentProcess = Process.GetProcessById(parentPid.Value);
            Console.Error.WriteLine($"[ParentProcessWatcher] Watching parent process {parentPid.Value}.");
            await parentProcess.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"[ParentProcessWatcher] Parent process {parentPid.Value} is unavailable: {ex.Message}");
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            Console.Error.WriteLine($"[ParentProcessWatcher] Parent process {parentPid.Value} is no longer available. Stopping TcMcpServer.");
            onParentExit();
        }
    }
}
