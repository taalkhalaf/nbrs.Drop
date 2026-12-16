using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class ImageCropWindow : FluentWindow
{
    private readonly string _imagePath;
    private readonly Action<string> _onCompleted;
    private Point _dragStart;
    private bool _isDragging;
    private double? _aspectRatio;
    private NormalizedRect _normRect = new(0.1, 0.1, 0.8, 0.8);

    public ImageCropWindow(string imagePath, Action<string> onCompleted)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _onCompleted = onCompleted;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(_imagePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            SourceImage.Source = bmp;
        }
        catch
        {
            try
            {
                var bytes = await WorkerHostService.ExecuteAsync(w => w.PreviewScanAsync(
                    new ScanPageSpec(_imagePath, new List<ScanPoint>(), "Original", 0), 1400));
                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                SourceImage.Source = bmp;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"تعذر تحميل الصورة: {ex.Message}";
            }
        }
    }

    private void SourceImage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSelectionVisual();

    private void RatioChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not FrameworkElement { Tag: string tag }) return;
        _aspectRatio = tag switch
        {
            "1:1" => 1.0,
            "16:9" => 16.0 / 9.0,
            "4:3" => 4.0 / 3.0,
            "A4" => 595.0 / 842.0,
            _ => null
        };

        if (_aspectRatio.HasValue && SourceImage.ActualWidth > 0 && SourceImage.ActualHeight > 0)
        {
            var imgW = SourceImage.ActualWidth;
            var imgH = SourceImage.ActualHeight;
            var wPx = imgW * 0.7;
            var hPx = wPx / _aspectRatio.Value;
            if (hPx > imgH * 0.85)
            {
                hPx = imgH * 0.85;
                wPx = hPx * _aspectRatio.Value;
            }
            var xNorm = Math.Clamp((imgW - wPx) / 2.0 / imgW, 0, 1);
            var yNorm = Math.Clamp((imgH - hPx) / 2.0 / imgH, 0, 1);
            _normRect = new NormalizedRect(xNorm, yNorm, wPx / imgW, hPx / imgH);
            UpdateSelectionVisual();
        }
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SourceImage.ActualWidth <= 0 || SourceImage.ActualHeight <= 0) return;
        _dragStart = e.GetPosition(CropCanvas);
        _isDragging = true;
        CropCanvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        var cur = e.GetPosition(CropCanvas);
        var cx = Math.Clamp(cur.X, 0, w);
        var cy = Math.Clamp(cur.Y, 0, h);
        var sx = Math.Clamp(_dragStart.X, 0, w);
        var sy = Math.Clamp(_dragStart.Y, 0, h);

        var dx = cx - sx;
        var dy = cy - sy;

        if (_aspectRatio.HasValue)
        {
            var absW = Math.Max(12, Math.Abs(dx));
            var absH = absW / _aspectRatio.Value;
            var rx = dx >= 0 ? sx : Math.Max(0, sx - absW);
            var ry = dy >= 0 ? sy : Math.Max(0, sy - absH);
            if (rx + absW > w) absW = w - rx;
            if (ry + absH > h) { absH = h - ry; absW = absH * _aspectRatio.Value; }
            _normRect = new NormalizedRect(rx / w, ry / h, Math.Max(0.02, absW / w), Math.Max(0.02, absH / h));
        }
        else
        {
            var rx = Math.Min(sx, cx);
            var ry = Math.Min(sy, cy);
            var rw = Math.Max(12, Math.Abs(dx));
            var rh = Math.Max(12, Math.Abs(dy));
            _normRect = new NormalizedRect(rx / w, ry / h, Math.Min(1.0 - rx / w, rw / w), Math.Min(1.0 - ry / h, rh / h));
        }

        UpdateSelectionVisual();
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        CropCanvas.ReleaseMouseCapture();
    }

    private void UpdateSelectionVisual()
    {
        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        Canvas.SetLeft(SelectionRect, _normRect.X * w);
        Canvas.SetTop(SelectionRect, _normRect.Y * h);
        SelectionRect.Width = Math.Max(8, _normRect.Width * w);
        SelectionRect.Height = Math.Max(8, _normRect.Height * h);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveBtn.IsEnabled = false;
            StatusText.Text = "جارٍ قص وحفظ الصورة...";
            var outPath = await WorkerHostService.ExecuteAsync(w => w.CropImageAsync(_imagePath, _normRect));
            _onCompleted(outPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل القص: {ex.Message}";
            SaveBtn.IsEnabled = true;
        }
    }
}
