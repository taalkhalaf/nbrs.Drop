using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using nbrs.Drop.App.Services;
using nbrs.Drop.App.ViewModels;
using nbrs.Drop.Core.Models;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfSplitWindow : FluentWindow
{
    private readonly PdfSplitViewModel _viewModel;
    private readonly PdfWorkerClient _workerClient = new();
    private readonly Action<string, string?>? _onAutoZipCompleted;
    private bool _autoZipOutput;
    private CancellationTokenSource? _loadCts;

    public PdfSplitWindow(
        DroppedContext context,
        bool? autoZipOutput = null,
        Action<string, string?>? onAutoZipCompleted = null)
    {
        InitializeComponent();
        _autoZipOutput = autoZipOutput ?? SettingsService.Current.Processing.AutoZipOutput;
        _onAutoZipCompleted = onAutoZipCompleted;
        _viewModel = new PdfSplitViewModel(context);
        DataContext = _viewModel;
    }

    public void SetAutoZipOutput(bool autoZipOutput)
    {
        _autoZipOutput = autoZipOutput;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_viewModel.SourceFilePath))
        {
            await LoadPdfAsync(_viewModel.SourceFilePath);
        }
        else
        {
            _viewModel.ShowStatus("اختر ملف PDF أو اسحب ملفاً على الأيقونة العائمة لبدء المعاينة والتقسيم.");
        }
    }

    public async Task LoadPdfAsync(string pdfPath)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        // Immediately clear previous pages and keep Save disabled until OpenPdfAsync succeeds
        _viewModel.SetSourceFile(pdfPath);

        try
        {
            _viewModel.IsBusy = true;

            _workerClient.Start();
            var pageCount = await _workerClient.OpenPdfAsync(pdfPath, ct);
            _viewModel.InitializePages(pageCount);

            _viewModel.IsBusy = false;

            // Load thumbnails asynchronously without blocking the UI thread
            foreach (var pageItem in _viewModel.Pages.ToList())
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                var bmpBytes = await _workerClient.RenderThumbnailAsync(pageItem.PageIndex, maxWidth: 340, ct);
                pageItem.SetThumbnailFromBmp(bmpBytes);
            }
        }
        catch (OperationCanceledException)
        {
            // Window closed or switched file
        }
        catch (Exception ex)
        {
            _viewModel.IsBusy = false;
            _viewModel.ShowStatus($"تعذر قراءة الملف: {ex.Message}");
        }
    }

    private async void BrowsePdfButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "اختر ملف PDF",
            Filter = "ملفات PDF (*.pdf)|*.pdf"
        };

        if (dialog.ShowDialog(this) == true)
        {
            await LoadPdfAsync(dialog.FileName);
        }
    }

    private void ChangeOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "اختر مجلد حفظ الملفات المقسمة",
            InitialDirectory = Directory.Exists(_viewModel.OutputDirectory)
                ? _viewModel.OutputDirectory
                : Path.GetDirectoryName(_viewModel.SourceFilePath)
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.CompletedZipPath = null;
            _viewModel.OutputDirectory = dialog.FolderName;
        }
    }

    private void PasteNamesButton_Click(object sender, RoutedEventArgs e)
    {
        if (Clipboard.ContainsText())
        {
            var text = Clipboard.GetText();
            if (!string.IsNullOrWhiteSpace(text))
            {
                _viewModel.ApplyNameList(text);
                return;
            }
        }

        _viewModel.PasteBufferText = string.Empty;
        _viewModel.IsPasteOverlayOpen = true;
    }

    private void FillSampleNames_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.PasteBufferText =
            "فهد السبيعي\n" +
            "مها الغامدي\n" +
            "عمر الزهراني\n" +
            "لمى الشمري\n" +
            "ياسر المطيري\n" +
            "هدى البلوي";
    }

    private void ApplyPasteOverlay_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ApplyNameList(_viewModel.PasteBufferText);
        _viewModel.IsPasteOverlayOpen = false;
    }

    private void CancelPasteOverlay_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsPasteOverlayOpen = false;
    }

    private void DismissStatus_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.HasStatusMessage = false;
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy)
        {
            return;
        }

        if (!_viewModel.IsDocumentLoaded || _viewModel.IncludedCount == 0)
        {
            _viewModel.ShowStatus("يرجى الإبقاء على صفحة واحدة على الأقل قبل الحفظ.");
            return;
        }

        try
        {
            _viewModel.IsBusy = true;
            _viewModel.CompletedZipPath = null;
            var proc = SettingsService.Current.Processing;
            var instructions = _viewModel.BuildSplitInstructions();
            var beforeBytes = new FileInfo(_viewModel.SourceFilePath).Length;
            var (zipPath, createdFiles) = await _workerClient.SplitPdfAsync(
                _viewModel.SourceFilePath,
                _viewModel.OutputDirectory,
                instructions,
                _autoZipOutput,
                proc.DeleteIntermediateFilesOnAutoZip);

            var hasValidZip = !string.IsNullOrEmpty(zipPath) && File.Exists(zipPath);
            if (hasValidZip)
            {
                _viewModel.CompletedZipPath = zipPath;
                var afterBytes = new FileInfo(zipPath!).Length;
                var pct = beforeBytes > 0 ? Math.Max(0, (int)Math.Round((1.0 - ((double)afterBytes / beforeBytes)) * 100)) : 0;
                _onAutoZipCompleted?.Invoke(zipPath!, $"تم التقسيم والضغط في ZIP (توفير {pct}%)");
            }

            _viewModel.ShowStatus(
                !hasValidZip
                    ? $"تم حفظ {createdFiles.Count} ملفات PDF بنجاح في المجلد المحدد."
                    : $"تم حفظ {instructions.Count} ملفات وضغطها في ZIP بنجاح.",
                completed: true);
        }
        catch (Exception ex)
        {
            _viewModel.ShowStatus($"حدث خطأ أثناء التقسيم: {ex.Message}");
        }
        finally
        {
            _viewModel.IsBusy = false;
        }
    }

    private void OpenOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_viewModel.CompletedZipPath) && File.Exists(_viewModel.CompletedZipPath))
        {
            Process.Start("explorer.exe", $"/select,\"{_viewModel.CompletedZipPath}\"");
            return;
        }

        if (Directory.Exists(_viewModel.OutputDirectory))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _viewModel.OutputDirectory,
                UseShellExecute = true
            });
        }
    }

    private async void Window_Closed(object? sender, EventArgs e)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _viewModel.Pages.Clear();

        await _workerClient.DisposeAsync();
    }
}
