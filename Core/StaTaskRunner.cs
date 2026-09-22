using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace TcMcpServer.Core;

/// <summary>
/// Provides a dedicated Single-Threaded Apartment (STA) thread for COM Interop with Visual Studio DTE.
/// </summary>
public sealed class StaTaskRunner : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _staThread;
    private bool _disposed;

    public StaTaskRunner()
    {
        _staThread = new Thread(RunStaLoop)
        {
            IsBackground = true,
            Name = "TwinCAT_STA_Worker"
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
    }

    private void RunStaLoop()
    {
        // Register OLE message filter on this STA thread
        using var filter = OleMessageFilter.Register();

        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // Unhandled exceptions inside action are forwarded through TaskCompletionSource
                Console.Error.WriteLine($"[STA Loop Error] {ex}");
            }
        }
    }

    public Task<T> RunAsync<T>(Func<T> func)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    public Task RunAsync(Action action)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try
            {
                action();
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _queue.CompleteAdding();
            _queue.Dispose();
        }
    }
}
