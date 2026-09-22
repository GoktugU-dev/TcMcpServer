using System;
using System.Runtime.InteropServices;

namespace TcMcpServer.Core;

/// <summary>
/// Implements IOleMessageFilter to handle retry-later and rejected COM calls from Visual Studio DTE.
/// </summary>
public class OleMessageFilter : IOleMessageFilter, IDisposable
{
    private IOleMessageFilter? _oldFilter;
    private bool _disposed;

    public static OleMessageFilter Register()
    {
        var filter = new OleMessageFilter();
        CoRegisterMessageFilter(filter, out filter._oldFilter);
        return filter;
    }

    public void Revoke()
    {
        if (!_disposed)
        {
            CoRegisterMessageFilter(_oldFilter, out _);
            _oldFilter = null;
            _disposed = true;
        }
    }

    public void Dispose()
    {
        Revoke();
        GC.SuppressFinalize(this);
    }

    int IOleMessageFilter.HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo)
    {
        return 0; // SERVERCALL_ISHANDLED
    }

    int IOleMessageFilter.RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType)
    {
        if (dwRejectType == 2) // SERVERCALL_RETRYLATER
        {
            // Retry call after 150ms if elapsed time is less than 30 seconds
            if (dwTickCount < 30000)
            {
                return 150;
            }
        }
        return -1; // Cancel call
    }

    int IOleMessageFilter.MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType)
    {
        return 2; // PENDINGMSG_WAITDEFPROCESS
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterMessageFilter(IOleMessageFilter? newFilter, out IOleMessageFilter? oldFilter);
}

[ComImport]
[Guid("00000016-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOleMessageFilter
{
    [PreserveSig]
    int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);

    [PreserveSig]
    int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);

    [PreserveSig]
    int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
}
