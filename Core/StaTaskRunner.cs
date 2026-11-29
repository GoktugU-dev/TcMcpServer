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
    private readonly object _gate = new();
    private bool _disposed;

    public StaTaskRunner()
    {
        var staThread = new Thread(RunStaLoop)
        {
            IsBackground = true,
            Name = "TwinCAT_STA_Worker"
        };
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
    }

    private void RunStaLoop()
    {
        // Register OLE message filter on this STA thread
        using var filter = OleMessageFilter.Register();

        // The worker owns queue disposal so every accepted action can finish.
        using (_queue)
        {
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                action();
            }
        }
    }

    public Task<T> RunAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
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
        }
        return tcs.Task;
    }

    public Task RunAsync(Action action)
    {
        return RunAsync<object?>(() =>
        {
            action();
            return null;
        });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                _queue.CompleteAdding();
            }
        }
    }
}
