using System.IO;
using System.Threading;
using System.Windows;
using nbrs.Drop.App.Services;
using nbrs.Drop.App.Views;
using Wpf.Ui.Appearance;

namespace nbrs.Drop.App;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    private FloatingIconWindow? _floatingIconWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, @"Local\nbrs.Drop.SingleInstance.Mutex", out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogError("UnhandledException", args.ExceptionObject as Exception);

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

        if (SettingsService.Current.General.CheckForUpdatesOnStartup)
        {
            _ = CheckForUpdatesOnStartupQuietlyAsync();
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
