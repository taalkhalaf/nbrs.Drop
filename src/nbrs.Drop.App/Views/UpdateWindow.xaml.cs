using System.Diagnostics;
using System.Windows;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.FileSystem;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class UpdateWindow : FluentWindow
{
    private static UpdateWindow? _activeInstance;

    private readonly ReleaseUpdateInfo _release;
    private CancellationTokenSource? _downloadCts;
    private bool _isDownloading;

    public UpdateWindow(ReleaseUpdateInfo release, string currentVersionDisplay)
    {
        InitializeComponent();
        _release = release;

        VersionHeadlineText.Text = $"يتوفر إصدار جديد: v{release.VersionDisplay}";
        CurrentVersionSubText.Text = $"إصدارك الحالي: v{currentVersionDisplay} • سيتم حفظ جميع إعداداتك تلقائياً";
        BadgeTagText.Text = release.TagName;
        ReleaseNotesText.Text = release.ReleaseNotes;

        if (string.IsNullOrWhiteSpace(release.PortableZipDownloadUrl))
        {
            InstallUpdateBtn.IsEnabled = false;
            ProgressPanel.Visibility = Visibility.Visible;
            DownloadProgressBar.Visibility = Visibility.Collapsed;
            ProgressStatusText.Text = "لم يُرفق ملف ZIP محمول في هذا الإصدار؛ يمكنك التحميل من صفحة GitHub.";
        }
    }

    public static void ShowSingle(ReleaseUpdateInfo release, string currentVersionDisplay)
    {
        if (_activeInstance is { IsVisible: true })
        {
            _activeInstance.Activate();
            return;
        }

        _activeInstance = new UpdateWindow(release, currentVersionDisplay);
        _activeInstance.Show();
        _activeInstance.Activate();
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading)
        {
            return;
        }

        _isDownloading = true;
        InstallUpdateBtn.IsEnabled = false;
        OpenGitHubBtn.IsEnabled = false;
        LaterBtn.Content = "إلغاء التحميل";
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = true;
        ProgressStatusText.Text = "جارٍ الاتصال وتحميل حزمة التحديث إلى المجلد المؤقت...";

        _downloadCts = new CancellationTokenSource();

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            if (p.TotalBytes is > 0)
            {
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = p.Percentage;
                ProgressStatusText.Text =
                    $"جارٍ تحميل التحديث... {p.Percentage:F0}% ({FileHelper.FormatSize(p.BytesReceived)} / {FileHelper.FormatSize(p.TotalBytes.Value)})";
            }
            else
            {
                DownloadProgressBar.IsIndeterminate = true;
                ProgressStatusText.Text = $"جارٍ تحميل التحديث... ({FileHelper.FormatSize(p.BytesReceived)})";
            }
        });

        try
        {
            await UpdateService.DownloadAndLaunchUpdaterAsync(_release, progress, _downloadCts.Token);
            ProgressStatusText.Text = "اكتمل التحميل! جارٍ إغلاق البرنامج وتثبيت الإصدار الجديد...";
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            ProgressStatusText.Text = "تم إلغاء تحميل التحديث.";
            ResetButtonsAfterFailure();
        }
        catch (Exception ex)
        {
            ProgressStatusText.Text = $"تعذر التحديث التلقائي: {ex.Message}";
            ResetButtonsAfterFailure();
        }
    }

    private void ResetButtonsAfterFailure()
    {
        _isDownloading = false;
        InstallUpdateBtn.IsEnabled = !string.IsNullOrWhiteSpace(_release.PortableZipDownloadUrl);
        OpenGitHubBtn.IsEnabled = true;
        LaterBtn.Content = "لاحقاً";
        DownloadProgressBar.IsIndeterminate = false;
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        var targetUrl = UpdateService.IsTrustedGitHubUrl(_release.HtmlUrl)
            ? _release.HtmlUrl
            : UpdateService.ReleasesLatestHtmlUrl;

        Process.Start(new ProcessStartInfo
        {
            FileName = targetUrl,
            UseShellExecute = true
        });
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading)
        {
            _downloadCts?.Cancel();
            return;
        }

        Close();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = null;

        if (ReferenceEquals(_activeInstance, this))
        {
            _activeInstance = null;
        }
    }
}
