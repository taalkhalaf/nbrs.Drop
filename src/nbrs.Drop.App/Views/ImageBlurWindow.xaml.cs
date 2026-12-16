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

public partial class ImageBlurWindow : FluentWindow
{
    private readonly string _imagePath;
    private readonly Action<string> _onCompleted;
    private readonly List<NormalizedRect> _regions = new();
    private Point _dragStart;
    private bool _isDragging;
    private Rectangle? _activeRect;

    public ImageBlurWindow(string imagePath, Action<string> onCompleted)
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

    private void SourceImage_SizeChanged(object sender, SizeChangedEventArgs e) => RedrawRegions();

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SourceImage.ActualWidth <= 0 || SourceImage.ActualHeight <= 0) return;
        _dragStart = e.GetPosition(OverlayCanvas);
        _isDragging = true;
        _activeRect = new Rectangle
        {
            Stroke = Brushes.OrangeRed,
            StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(65, 248, 113, 113))
        };
        Canvas.SetLeft(_activeRect, _dragStart.X);
        Canvas.SetTop(_activeRect, _dragStart.Y);
        OverlayCanvas.Children.Add(_activeRect);
        OverlayCanvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging || _activeRect is null) return;
        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        var cur = e.GetPosition(OverlayCanvas);
        var cx = Math.Clamp(cur.X, 0, w);
        var cy = Math.Clamp(cur.Y, 0, h);
        var rx = Math.Min(_dragStart.X, cx);
        var ry = Math.Min(_dragStart.Y, cy);
        Canvas.SetLeft(_activeRect, rx);
        Canvas.SetTop(_activeRect, ry);
        _activeRect.Width = Math.Abs(cx - _dragStart.X);
        _activeRect.Height = Math.Abs(cy - _dragStart.Y);
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        OverlayCanvas.ReleaseMouseCapture();

        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        if (_activeRect is not null && w > 0 && h > 0 && _activeRect.Width >= 8 && _activeRect.Height >= 8)
        {
            var rx = Canvas.GetLeft(_activeRect) / w;
            var ry = Canvas.GetTop(_activeRect) / h;
            var rw = _activeRect.Width / w;
            var rh = _activeRect.Height / h;
            _regions.Add(new NormalizedRect(rx, ry, rw, rh));
            StatusText.Text = $"تم تحديد {_regions.Count} مناطق للطمس.";
        }
        else if (_activeRect is not null)
        {
            OverlayCanvas.Children.Remove(_activeRect);
        }
        _activeRect = null;
    }

    private void UndoBox_Click(object sender, RoutedEventArgs e)
    {
        if (_regions.Count > 0)
        {
            _regions.RemoveAt(_regions.Count - 1);
            RedrawRegions();
            StatusText.Text = $"المناطق المحددة: {_regions.Count}";
        }
    }

    private void RedrawRegions()
    {
        OverlayCanvas.Children.Clear();
        var w = SourceImage.ActualWidth;
        var h = SourceImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        foreach (var r in _regions)
        {
            var rect = new Rectangle
            {
                Width = r.Width * w,
                Height = r.Height * h,
                Stroke = Brushes.OrangeRed,
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(65, 248, 113, 113))
            };
            Canvas.SetLeft(rect, r.X * w);
            Canvas.SetTop(rect, r.Y * h);
            OverlayCanvas.Children.Add(rect);
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_regions.Count == 0)
        {
            StatusText.Text = "يرجى رسم منطقة واحدة على الأقل فوق الصورة للطمس.";
            return;
        }

        var style = PixelateRadio.IsChecked == true ? "Pixelate"
            : BlackRadio.IsChecked == true ? "SolidBlack"
            : "Gaussian";

        try
        {
            ApplyBtn.IsEnabled = false;
            StatusText.Text = "جارٍ طمس المناطق المحددة...";
            var outPath = await WorkerHostService.ExecuteAsync(w => w.BlurImageAsync(_imagePath, _regions, style));
            _onCompleted(outPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل الطمس: {ex.Message}";
            ApplyBtn.IsEnabled = true;
        }
    }
}
