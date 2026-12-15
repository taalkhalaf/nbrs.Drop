using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class ImageScanWindow : FluentWindow
{
    private sealed class ScanPageState
    {
        public string ImagePath { get; init; } = string.Empty;
        public int RotationDegrees { get; set; }
        public string Filter { get; set; } = "EnhancedColor";
        public Point[] Corners { get; } =
        {
            new(0.08, 0.08),
            new(0.92, 0.08),
            new(0.92, 0.92),
            new(0.08, 0.92)
        };
    }

    private readonly List<ScanPageState> _pages;
    private readonly Action<string> _onCompleted;
    private readonly PdfWorkerClient _workerClient = new();

    private int _currentIndex;
    private int _activeHandleIndex = -1;
    private bool _isShowingProcessedPreview;
    private bool _isBusy;
    private BitmapSource? _currentDisplayBitmap;

    public ImageScanWindow(IReadOnlyList<string> imagePaths, Action<string> onCompleted)
    {
        InitializeComponent();
        _onCompleted = onCompleted;
        _pages = imagePaths.Select(p => new ScanPageState { ImagePath = p }).ToList();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _workerClient.Start();
        await LoadCurrentPageAsync();
    }

    private ScanPageState CurrentPage => _pages[_currentIndex];

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        RotateBtn.IsEnabled = !busy;
        TogglePreviewBtn.IsEnabled = !busy;
        ExportPdfBtn.IsEnabled = !busy;
        PrevBtn.IsEnabled = !busy && _currentIndex > 0;
        NextBtn.IsEnabled = !busy && _currentIndex < _pages.Count - 1;
    }

    private async Task LoadCurrentPageAsync()
    {
        _isShowingProcessedPreview = false;
        ProcessedPreviewImage.Visibility = Visibility.Collapsed;
        CropContainer.Visibility = Visibility.Visible;
        TogglePreviewBtn.Content = "معاينة الفلتر والقص";

        PageCounterText.Text = $"{_currentIndex + 1} / {_pages.Count}";
        PrevBtn.IsEnabled = !_isBusy && _currentIndex > 0;
        NextBtn.IsEnabled = !_isBusy && _currentIndex < _pages.Count - 1;

        var state = CurrentPage;
        FilterOriginal.IsChecked = state.Filter == "Original";
        FilterEnhanced.IsChecked = state.Filter == "EnhancedColor";
        FilterBW.IsChecked = state.Filter == "SharpBW";

        try
        {
            _currentDisplayBitmap = LoadRotatedBitmap(state.ImagePath, state.RotationDegrees);
            SourceImage.Source = _currentDisplayBitmap;
            UpdateOverlayGeometry();
            _ = Dispatcher.InvokeAsync(UpdateOverlayGeometry, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch
        {
            // Fallback to Worker (OpenCV) for WebP or formats without WIC codec
            try
            {
                SetBusy(true);
                StatusText.Text = "جارٍ فك ترميز الصورة...";
                var bmpBytes = await _workerClient.PreviewScanAsync(
                    new ScanPageSpec(state.ImagePath, new List<ScanPoint>(), "Original", state.RotationDegrees),
                    maxWidth: 1400);
                using var ms = new MemoryStream(bmpBytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                _currentDisplayBitmap = bmp;
                SourceImage.Source = _currentDisplayBitmap;
                UpdateOverlayGeometry();
                _ = Dispatcher.InvokeAsync(UpdateOverlayGeometry, System.Windows.Threading.DispatcherPriority.Loaded);
                StatusText.Text = "اسحب زوايا المستند الأربع لضبط القص، ثم اختر الفلتر واضغط حفظ كـ A4 PDF.";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"تعذر تحميل الصورة: {ex.Message}";
            }
            finally
            {
                SetBusy(false);
            }
        }
    }

    private static BitmapSource LoadRotatedBitmap(string path, int rotationDegrees)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        var norm = ((rotationDegrees % 360) + 360) % 360;
        bmp.Rotation = norm switch
        {
            90 => System.Windows.Media.Imaging.Rotation.Rotate90,
            180 => System.Windows.Media.Imaging.Rotation.Rotate180,
            270 => System.Windows.Media.Imaging.Rotation.Rotate270,
            _ => System.Windows.Media.Imaging.Rotation.Rotate0
        };
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void SourceImage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateOverlayGeometry();

    private void UpdateOverlayGeometry()
    {
        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var corners = CurrentPage.Corners;
        var points = new PointCollection(4);
        var handles = new[] { Handle0, Handle1, Handle2, Handle3 };

        for (var i = 0; i < 4; i++)
        {
            var px = corners[i].X * w;
            var py = corners[i].Y * h;
            points.Add(new Point(px, py));

            Canvas.SetLeft(handles[i], px - (handles[i].Width / 2));
            Canvas.SetTop(handles[i], py - (handles[i].Height / 2));
        }

        CropPolygon.Points = points;
    }

    private void Handle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement el && int.TryParse(el.Tag?.ToString(), out var idx))
        {
            _activeHandleIndex = idx;
            el.CaptureMouse();
            LoupeBorder.Visibility = Visibility.Visible;
            UpdateLoupe(CurrentPage.Corners[idx]);
        }
    }

    private void Handle_MouseMove(object sender, MouseEventArgs e)
    {
        if (_activeHandleIndex < 0)
        {
            return;
        }

        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var pos = e.GetPosition(CropCanvas);
        var nx = Math.Clamp(pos.X / w, 0.0, 1.0);
        var ny = Math.Clamp(pos.Y / h, 0.0, 1.0);

        CurrentPage.Corners[_activeHandleIndex] = new Point(nx, ny);
        UpdateOverlayGeometry();
        UpdateLoupe(new Point(nx, ny));
    }

    private void Handle_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_activeHandleIndex < 0)
        {
            return;
        }

        if (sender is FrameworkElement el)
        {
            el.ReleaseMouseCapture();
        }

        _activeHandleIndex = -1;
        LoupeBorder.Visibility = Visibility.Collapsed;
    }

    private void UpdateLoupe(Point normalizedPt)
    {
        if (_currentDisplayBitmap is null)
        {
            return;
        }

        var imgW = _currentDisplayBitmap.PixelWidth;
        var imgH = _currentDisplayBitmap.PixelHeight;
        const int cropSize = 68; // 2x zoom inside 136x136 loupe

        var cx = (int)Math.Round(normalizedPt.X * imgW);
        var cy = (int)Math.Round(normalizedPt.Y * imgH);

        var x = Math.Clamp(cx - (cropSize / 2), 0, Math.Max(0, imgW - cropSize));
        var y = Math.Clamp(cy - (cropSize / 2), 0, Math.Max(0, imgH - cropSize));
        var cw = Math.Min(cropSize, imgW - x);
        var ch = Math.Min(cropSize, imgH - y);

        if (cw <= 0 || ch <= 0)
        {
            return;
        }

        var cropped = new CroppedBitmap(_currentDisplayBitmap, new Int32Rect(x, y, cw, ch));
        var scaled = new TransformedBitmap(cropped, new ScaleTransform(2.0, 2.0));
        LoupeImage.Source = scaled;

        var localX = Math.Clamp((cx - x) * 2.0, 4, 132);
        var localY = Math.Clamp((cy - y) * 2.0, 4, 132);
        LoupeCrosshairV.X1 = localX;
        LoupeCrosshairV.X2 = localX;
        LoupeCrosshairV.Y1 = localY - 16;
        LoupeCrosshairV.Y2 = localY + 16;

        LoupeCrosshairH.X1 = localX - 16;
        LoupeCrosshairH.X2 = localX + 16;
        LoupeCrosshairH.Y1 = localY;
        LoupeCrosshairH.Y2 = localY;
    }

    private async void PrevImage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_currentIndex > 0)
        {
            _currentIndex--;
            await LoadCurrentPageAsync();
        }
    }

    private async void NextImage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_currentIndex < _pages.Count - 1)
        {
            _currentIndex++;
            await LoadCurrentPageAsync();
        }
    }

    private async void Rotate_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        CurrentPage.RotationDegrees = (CurrentPage.RotationDegrees + 90) % 360;
        RotateCornersInPlace90Clockwise(CurrentPage.Corners);
        await LoadCurrentPageAsync();
    }

    private static void RotateCornersInPlace90Clockwise(Point[] corners)
    {
        var scanPts = corners.Select(c => new ScanPoint(c.X, c.Y)).ToList();
        ScanGeometryHelper.RotateCorners90Clockwise(scanPts);
        for (var i = 0; i < scanPts.Count; i++)
        {
            corners[i] = new Point(scanPts[i].X, scanPts[i].Y);
        }
    }

    private async void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isBusy || sender is not FrameworkElement { Tag: string filter })
        {
            return;
        }

        CurrentPage.Filter = filter;
        if (_isShowingProcessedPreview)
        {
            await ShowProcessedPreviewAsync();
        }
    }

    private async void TogglePreview_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_isShowingProcessedPreview)
        {
            _isShowingProcessedPreview = false;
            ProcessedPreviewImage.Visibility = Visibility.Collapsed;
            CropContainer.Visibility = Visibility.Visible;
            TogglePreviewBtn.Content = "معاينة الفلتر والقص";
            return;
        }

        await ShowProcessedPreviewAsync();
    }

    private async Task ShowProcessedPreviewAsync()
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            StatusText.Text = "جارٍ معالجة المعاينة عبر OpenCV...";
            var spec = BuildSpec(CurrentPage);
            var bmpBytes = await _workerClient.PreviewScanAsync(spec, maxWidth: 850);

            using var ms = new MemoryStream(bmpBytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            ProcessedPreviewImage.Source = bmp;
            CropContainer.Visibility = Visibility.Collapsed;
            ProcessedPreviewImage.Visibility = Visibility.Visible;
            _isShowingProcessedPreview = true;
            TogglePreviewBtn.Content = "العودة لضبط الزوايا";
            StatusText.Text = "معاينة النتيجة النهائية بعد القص والفلتر.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذرت المعاينة: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            StatusText.Text = "جارٍ معالجة الصفحات وتصدير ملف PDF بحجم A4...";

            var specs = _pages.Select(BuildSpec).ToList();
            var outputPath = await _workerClient.ExportScanToPdfAsync(specs);

            _onCompleted(outputPath);
            Close();
        }
        catch (Exception ex)
        {
            SetBusy(false);
            StatusText.Text = $"فشل التصدير: {ex.Message}";
        }
    }

    private static ScanPageSpec BuildSpec(ScanPageState state) =>
        new(
            state.ImagePath,
            state.Corners.Select(c => new ScanPoint(c.X, c.Y)).ToList(),
            state.Filter,
            state.RotationDegrees);

    private async void Window_Closed(object? sender, EventArgs e)
    {
        await _workerClient.DisposeAsync();
    }
}
