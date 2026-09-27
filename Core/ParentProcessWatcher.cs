using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace TcMcpServer.Core;

/// <summary>
/// Monitors the parent process (IDE, client, or shell) that launched this MCP server.
/// If the parent process exits or becomes unreachable, terminates this process to prevent orphan/zombie instances.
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
    /// Starts watching the parent process. If the parent process exits or cannot be found,
    /// <paramref name="cleanupCallback"/> is executed and this process terminates immediately.
    /// </summary>
    public static void StartWatchingParent(Action? cleanupCallback = null)
    {
        int currentPid = Environment.ProcessId;
        int? parentPid = GetParentProcessId(currentPid);

        if (!parentPid.HasValue || parentPid.Value <= 0)
        {
            Console.Error.WriteLine("[ParentProcessWatcher] Note: Unable to determine parent PID or running standalone.");
            return;
        }

        Process parentProcess;
        try
        {
            parentProcess = Process.GetProcessById(parentPid.Value);
            if (parentProcess.HasExited)
            {
                Console.Error.WriteLine($"[ParentProcessWatcher] Parent process {parentPid.Value} has already exited. Terminating immediately.");
                TriggerShutdown(cleanupCallback);
                return;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ParentProcessWatcher] Parent process {parentPid.Value} is not accessible or not running: {ex.Message}. Terminating immediately.");
            TriggerShutdown(cleanupCallback);
            return;
        }

        Console.Error.WriteLine($"[ParentProcessWatcher] Successfully attached watchdog to parent process PID {parentPid.Value} ({parentProcess.ProcessName}).");

        int pidToWatch = parentPid.Value;
        bool triggered = false;
        object lockObj = new();

        void SafeTriggerShutdown()
        {
            lock (lockObj)
            {
                if (triggered) return;
                triggered = true;
            }

            Console.Error.WriteLine($"[ParentProcessWatcher] Parent process {pidToWatch} exited or disconnected. Shutting down TcMcpServer...");
            TriggerShutdown(cleanupCallback);
        }

        // 1. Asynchronous event handler (fastest notification)
        try
        {
            parentProcess.EnableRaisingEvents = true;
            parentProcess.Exited += (_, _) => SafeTriggerShutdown();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ParentProcessWatcher] Could not enable Exited event on parent: {ex.Message}. Using polling fallback.");
        }

        // 2. Active background polling thread (foolproof fallback for cross-privilege or Windows handle quirks)
        var watchdogThread = new Thread(() =>
        {
            while (!triggered)
            {
                Thread.Sleep(1000);
                try
                {
                    if (parentProcess.HasExited)
                    {
                        SafeTriggerShutdown();
                        break;
                    }
                }
                catch
                {
                    // Parent process handle became invalid or process no longer exists
                    SafeTriggerShutdown();
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "ParentProcessWatcherLoop"
        };

        watchdogThread.Start();
    }

    private static void TriggerShutdown(Action? cleanupCallback)
    {
        try
        {
            cleanupCallback?.Invoke();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ParentProcessWatcher] Error during cleanup: {ex.Message}");
        }
        finally
        {
            Environment.Exit(0);
        }
    }
}
