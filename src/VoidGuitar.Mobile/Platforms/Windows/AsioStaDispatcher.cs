using System.Collections.Concurrent;

namespace VoidGuitar.Mobile.Platforms.Windows;

/// <summary>
/// Dedicated single-threaded COM STA dispatcher for <c>NAudio.Asio.AsioOut</c>,
/// ensuring all ASIO driver creation, control panel calls, start/stop, and disposal
/// occur on the same STA thread.
/// </summary>
public sealed class AsioStaDispatcher : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _staThread;
    private volatile bool _disposed;

    public AsioStaDispatcher()
    {
        _staThread = new Thread(RunLoop)
        {
            Name = "VoidGuitar.ASIO.STA",
            IsBackground = true
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
    }

    public T Invoke<T>(Func<T> func)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Thread.CurrentThread == _staThread)
        {
            return func();
        }

        using var done = new ManualResetEventSlim(false);
        T? result = default;
        Exception? error = null;

        _queue.Add(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });

        done.Wait();

        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return result!;
    }

    public void Invoke(Action action)
    {
        Invoke(() =>
        {
            action();
            return true;
        });
    }

    public Task<T> InvokeAsync<T>(Func<T> func, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (Thread.CurrentThread == _staThread)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        return tcs.Task;
    }

    private void RunLoop()
    {
        foreach (Action work in _queue.GetConsumingEnumerable())
        {
            work();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.CompleteAdding();
        if (Thread.CurrentThread != _staThread && _staThread.IsAlive)
        {
            _staThread.Join(millisecondsTimeout: 2000);
        }
        _queue.Dispose();
    }
}
