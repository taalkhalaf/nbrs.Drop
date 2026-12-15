using System.IO;
using System.Windows;
using nbrs.Drop.App.Services;
using nbrs.Drop.App.Views;
using Wpf.Ui.Appearance;

namespace nbrs.Drop.App;

public partial class App : Application
{
    private FloatingIconWindow? _floatingIconWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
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
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ = WorkerHostService.ShutdownIdleAsync(force: true);
        ClipboardHelper.CleanupAllTempClipboardFiles();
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
