using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using nbrs.Drop.App.Native;
using nbrs.Drop.App.Services;

namespace nbrs.Drop.App.Views;

public partial class QuickLookWindow : Window
{
    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" };

    private readonly string _filePath;
    private PdfWorkerClient? _workerClient;
    private int _pageCount;
    private int _currentPageIndex;
    private bool _isClosing;

    public QuickLookWindow(string filePath)
    {
        InitializeComponent();
        _filePath = filePath;
        FileNameText.Text = Path.GetFileName(filePath);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Win32Helper.HideFromAltTab(this);

        if (!File.Exists(_filePath))
        {
            FileMetaText.Text = "الملف غير موجود";
            return;
        }

        var info = new FileInfo(_filePath);
        var sizeStr = FormatSize(info.Length);
        var ext = info.Extension.ToLowerInvariant();

        if (ImageExtensions.Contains(ext))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(_filePath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                PreviewImage.Source = bmp;
                FileMetaText.Text = $"صورة ({ext.TrimStart('.').ToUpperInvariant()}) • {bmp.PixelWidth} × {bmp.PixelHeight} px • {sizeStr}";
            }
            catch
            {
                // Fallback to Worker (OpenCV) for WebP or formats without a WIC codec
                try
                {
                    LoadingPanel.Visibility = Visibility.Visible;
                    _workerClient ??= new PdfWorkerClient();
                    _workerClient.Start();
                    var bmpBytes = await _workerClient.PreviewScanAsync(
                        new Core.Ipc.ScanPageSpec(_filePath, new List<Core.Ipc.ScanPoint>(), "Original", 0),
                        maxWidth: 1200);

                    using var ms = new MemoryStream(bmpBytes);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();

                    PreviewImage.Source = bmp;
                    FileMetaText.Text = $"صورة ({ext.TrimStart('.').ToUpperInvariant()}) • {bmp.PixelWidth} × {bmp.PixelHeight} px • {sizeStr}";
                }
                catch (Exception ex)
                {
                    FileMetaText.Text = $"تعذر عرض الصورة: {ex.Message}";
                }
                finally
                {
                    LoadingPanel.Visibility = Visibility.Collapsed;
                }
            }
        }
        else if (ext == ".pdf")
        {
            FileMetaText.Text = $"مستند PDF • {sizeStr}";
            await LoadPdfPageAsync(0, openDocument: true);
        }
        else
        {
            FileMetaText.Text = $"{ext.TrimStart('.').ToUpperInvariant()} • {sizeStr}";
            FallbackInfoPanel.Visibility = Visibility.Visible;
            FallbackDetailsText.Text = $"الاسم: {info.Name}\nالحجم: {sizeStr}\nآخر تعديل: {info.LastWriteTime:yyyy-MM-dd HH:mm}";
        }
    }

    private async Task LoadPdfPageAsync(int pageIndex, bool openDocument = false)
    {
        try
        {
            LoadingPanel.Visibility = Visibility.Visible;
            _workerClient ??= new PdfWorkerClient();

            if (openDocument)
            {
                _workerClient.Start();
                _pageCount = await _workerClient.OpenPdfAsync(_filePath);
                PdfNavBar.Visibility = _pageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
            }

            _currentPageIndex = Math.Clamp(pageIndex, 0, Math.Max(0, _pageCount - 1));
            var bmpBytes = await _workerClient.RenderThumbnailAsync(_currentPageIndex, maxWidth: 900);

            using var ms = new MemoryStream(bmpBytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            PreviewImage.Source = bmp;
            PageIndicatorText.Text = $"صفحة {_currentPageIndex + 1} من {_pageCount}";
            PrevPageBtn.IsEnabled = _currentPageIndex > 0;
            NextPageBtn.IsEnabled = _currentPageIndex < _pageCount - 1;
        }
        catch (Exception ex)
        {
            FileMetaText.Text = $"تعذرت المعاينة: {ex.Message}";
        }
        finally
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
        }
    }

    private async void PrevPage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex > 0)
        {
            await LoadPdfPageAsync(_currentPageIndex - 1);
        }
    }

    private async void NextPage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex < _pageCount - 1)
        {
            await LoadPdfPageAsync(_currentPageIndex + 1);
        }
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / (1024.0 * 1024.0):F2} MB"
            : $"{Math.Max(1, bytes / 1024.0):F0} KB";

    private void Close_Click(object sender, RoutedEventArgs e) => SafeClose();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.Space)
        {
            SafeClose();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e) => SafeClose();

    private void SafeClose()
    {
        if (_isClosing) return;
        _isClosing = true;
        Close();
    }

    private async void Window_Closed(object? sender, EventArgs e)
    {
        if (_workerClient is not null)
        {
            await _workerClient.DisposeAsync();
            _workerClient = null;
        }
    }
}
