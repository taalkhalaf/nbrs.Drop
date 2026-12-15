namespace nbrs.Drop.App.Services;

/// <summary>
/// Provides a shared, warm Worker client for one-shot operations and automatically
/// shuts it down after 45 seconds of inactivity to keep idle RAM minimal.
/// </summary>
public static class WorkerHostService
{
    private static readonly object SyncLock = new();
    private static PdfWorkerClient? _sharedClient;
    private static Timer? _idleTimer;

    public static async Task<T> ExecuteAsync<T>(Func<PdfWorkerClient, Task<T>> action)
    {
        PdfWorkerClient client;
        lock (SyncLock)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
            _sharedClient ??= new PdfWorkerClient();
            _sharedClient.Start();
            client = _sharedClient;
        }

        try
        {
            return await action(client);
        }
        finally
        {
            lock (SyncLock)
            {
                _idleTimer?.Dispose();
                _idleTimer = new Timer(_ => _ = ShutdownIdleAsync(), null, TimeSpan.FromSeconds(45), Timeout.InfiniteTimeSpan);
            }
        }
    }

    public static async Task ShutdownIdleAsync()
    {
        PdfWorkerClient? toDispose;
        lock (SyncLock)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
            toDispose = _sharedClient;
            _sharedClient = null;
        }

        if (toDispose is not null)
        {
            await toDispose.DisposeAsync();
        }
    }
}
