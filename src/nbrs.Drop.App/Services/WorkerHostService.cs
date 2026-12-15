namespace nbrs.Drop.App.Services;

/// <summary>
/// Provides a shared, warm Worker client for one-shot operations and automatically
/// shuts it down after 45 seconds of inactivity once all in-flight requests complete.
/// </summary>
public static class WorkerHostService
{
    private static readonly object SyncLock = new();
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);
    private static PdfWorkerClient? _sharedClient;
    private static Timer? _idleTimer;
    private static int _inFlightCount;

    public static int InFlightCount
    {
        get
        {
            lock (SyncLock)
            {
                return _inFlightCount;
            }
        }
    }

    public static async Task<T> ExecuteAsync<T>(Func<PdfWorkerClient, Task<T>> action)
    {
        PdfWorkerClient client;
        lock (SyncLock)
        {
            _inFlightCount++;
            _idleTimer?.Dispose();
            _idleTimer = null;
            _sharedClient ??= new PdfWorkerClient();
            client = _sharedClient;
        }

        try
        {
            lock (SyncLock)
            {
                if (ReferenceEquals(client, _sharedClient))
                {
                    client.Start();
                }
            }

            return await action(client);
        }
        finally
        {
            lock (SyncLock)
            {
                _inFlightCount = Math.Max(0, _inFlightCount - 1);
                if (_inFlightCount == 0 && _sharedClient is not null)
                {
                    _idleTimer?.Dispose();
                    _idleTimer = new Timer(
                        _ => _ = ShutdownIdleAsync(),
                        null,
                        IdleTimeout,
                        Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    public static async Task ShutdownIdleAsync(bool force = false)
    {
        PdfWorkerClient? toDispose;
        lock (SyncLock)
        {
            if (!force && _inFlightCount > 0)
            {
                return;
            }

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
