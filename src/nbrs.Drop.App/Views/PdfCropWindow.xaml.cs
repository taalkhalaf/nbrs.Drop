using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfCropWindow : FluentWindow
{
    private readonly string _pdfPath;
    private readonly Action<string> _onCompleted;
    private NormalizedRect _cropRect = new(0.06, 0.06, 0.88, 0.88);
    private Point _dragStart;
    private bool _isDragging;

    public PdfCropWindow(string pdfPath, Action<string> onCompleted)
    {
        InitializeComponent();
        _pdfPath = pdfPath;
        _onCompleted = onCompleted;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var bytes = await WorkerHostService.ExecuteAsync(async w =>
            {
                await w.OpenPdfAsync(_pdfPath);
                return await w.RenderThumbnailAsync(0, maxWidth: 850);
            });

            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            PageImage.Source = bmp;
            UpdateVisual();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر تحميل معاينة الصفحة: {ex.Message}";
        }
    }

    private void PageImage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateVisual();

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PageImage.ActualWidth <= 0 || PageImage.ActualHeight <= 0) return;
        _dragStart = e.GetPosition(CropCanvas);
        _isDragging = true;
        CropCanvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        var cur = e.GetPosition(CropCanvas);
        var cx = Math.Clamp(cur.X, 0, w);
        var cy = Math.Clamp(cur.Y, 0, h);
        var sx = Math.Clamp(_dragStart.X, 0, w);
        var sy = Math.Clamp(_dragStart.Y, 0, h);

        var rx = Math.Min(sx, cx);
        var ry = Math.Min(sy, cy);
        var rw = Math.Max(16, Math.Abs(cx - sx));
        var rh = Math.Max(16, Math.Abs(cy - sy));
        _cropRect = new NormalizedRect(rx / w, ry / h, Math.Min(1.0 - rx / w, rw / w), Math.Min(1.0 - ry / h, rh / h));
        UpdateVisual();
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        CropCanvas.ReleaseMouseCapture();
    }

    private void UpdateVisual()
    {
        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        Canvas.SetLeft(SelectionRect, _cropRect.X * w);
        Canvas.SetTop(SelectionRect, _cropRect.Y * h);
        SelectionRect.Width = Math.Max(10, _cropRect.Width * w);
        SelectionRect.Height = Math.Max(10, _cropRect.Height * h);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplyBtn.IsEnabled = false;
            StatusText.Text = "جارٍ قص هوامش صفحات الـ PDF...";
            var outPath = await WorkerHostService.ExecuteAsync(w => w.CropPdfAsync(_pdfPath, _cropRect));
            _onCompleted(outPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل قص الهوامش: {ex.Message}";
            ApplyBtn.IsEnabled = true;
        }
    }
}
