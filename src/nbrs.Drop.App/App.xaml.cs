using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using nbrs.Drop.App.Services;
using nbrs.Drop.App.Views;
using Wpf.Ui.Appearance;

namespace nbrs.Drop.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\nbrs.Drop.SingleInstance.Mutex";
    private const string ShowInstanceEventName = @"Local\nbrs.Drop.ShowExistingInstance.Event";

    private static Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showInstanceEvent;
    private CancellationTokenSource? _instanceListenerCts;
    private FloatingIconWindow? _floatingIconWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowInstanceEventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore if the existing instance hasn't created the signal yet
            }
            Shutdown();
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogError($"UnhandledException(terminating={args.IsTerminating})", args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        DispatcherUnhandledException += (_, args) =>
        {
            LogError("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
            MessageBox.Show(
                $"حدث خطأ غير متوقع:\n{args.Exception.Message}",
                "nbrs.Drop",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        };

        base.OnStartup(e);

        ClipboardHelper.CleanupAllTempClipboardFiles();
        ApplicationThemeManager.Apply(ApplicationTheme.Dark);

        _floatingIconWindow = new FloatingIconWindow();
        _floatingIconWindow.Show();

        StartSecondInstanceSignalListener();

        if (SettingsService.Current.General.CheckForUpdatesOnStartup)
        {
            _ = CheckForUpdatesOnStartupQuietlyAsync();
        }
    }

    private void StartSecondInstanceSignalListener()
    {
        try
        {
            _showInstanceEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowInstanceEventName);
            _instanceListenerCts = new CancellationTokenSource();
            var token = _instanceListenerCts.Token;

            _ = Task.Run(() =>
            {
                var handles = new WaitHandle[] { _showInstanceEvent, token.WaitHandle };
                while (!token.IsCancellationRequested)
                {
                    var idx = WaitHandle.WaitAny(handles);
                    if (idx == 0)
                    {
                        Dispatcher.BeginInvoke(() => _floatingIconWindow?.RestoreAndEnsureVisible());
                    }
                    else
                    {
                        break;
                    }
                }
            }, token);
        }
        catch (Exception ex)
        {
            LogError("StartSecondInstanceSignalListener", ex);
        }
    }

    private async Task CheckForUpdatesOnStartupQuietlyAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            var result = await UpdateService.CheckForUpdatesAsync();
            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Release is not null)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_floatingIconWindow is { IsLoaded: true })
                    {
                        UpdateWindow.ShowSingle(result.Release, result.CurrentVersionDisplay);
                    }
                });
            }
        }
        catch
        {
            // Silently ignore offline or GitHub API rate-limit errors during background startup check
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instanceListenerCts?.Cancel();
        _instanceListenerCts?.Dispose();
        _showInstanceEvent?.Dispose();
        _ = WorkerHostService.ShutdownIdleAsync(force: true);
        ClipboardHelper.CleanupAllTempClipboardFiles();
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        base.OnExit(e);
    }

    private static void LogError(string kind, Exception? ex)
    {
        if (ex is null) return;
        try
        {
            var logsDir = Path.Combine(SettingsService.AppDataFolder, "logs");
            Directory.CreateDirectory(logsDir);
            var logPath = Path.Combine(logsDir, "crash.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] {kind}: {ex}\n\n");
        }
        catch
        {
            // Never crash inside the exception logger
        }
    }
}
