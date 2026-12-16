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

public partial class PdfRedactWindow : FluentWindow
{
    private readonly string _pdfPath;
    private readonly Action<string> _onCompleted;
    private readonly PdfWorkerClient _workerClient = new();
    private readonly List<PdfPageRegion> _regions = new();
    private int _pageCount;
    private int _currentPageIndex;
    private Point _dragStart;
    private bool _isDragging;
    private Rectangle? _activeRect;

    public PdfRedactWindow(string pdfPath, Action<string> onCompleted)
    {
        InitializeComponent();
        _pdfPath = pdfPath;
        _onCompleted = onCompleted;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _workerClient.Start();
            _pageCount = await _workerClient.OpenPdfAsync(_pdfPath);
            await LoadPageAsync(0);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر فتح الملف: {ex.Message}";
        }
    }

    private async Task LoadPageAsync(int pageIndex)
    {
        _currentPageIndex = Math.Clamp(pageIndex, 0, Math.Max(0, _pageCount - 1));
        PageCounterText.Text = $"{_currentPageIndex + 1} / {_pageCount}";
        PrevBtn.IsEnabled = _currentPageIndex > 0;
        NextBtn.IsEnabled = _currentPageIndex < _pageCount - 1;

        var bytes = await _workerClient.RenderThumbnailAsync(_currentPageIndex, maxWidth: 850);
        using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        PageImage.Source = bmp;
        RedrawCurrentPageRegions();
    }

    private void PageImage_SizeChanged(object sender, SizeChangedEventArgs e) => RedrawCurrentPageRegions();

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PageImage.ActualWidth <= 0 || PageImage.ActualHeight <= 0) return;
        _dragStart = e.GetPosition(OverlayCanvas);
        _isDragging = true;
        _activeRect = new Rectangle
        {
            Stroke = Brushes.Crimson,
            StrokeThickness = 1.5,
            Fill = new SolidColorBrush(Color.FromArgb(220, 15, 15, 15))
        };
        Canvas.SetLeft(_activeRect, _dragStart.X);
        Canvas.SetTop(_activeRect, _dragStart.Y);
        OverlayCanvas.Children.Add(_activeRect);
        OverlayCanvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging || _activeRect is null) return;
        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        var cur = e.GetPosition(OverlayCanvas);
        var cx = Math.Clamp(cur.X, 0, w);
        var cy = Math.Clamp(cur.Y, 0, h);
        Canvas.SetLeft(_activeRect, Math.Min(_dragStart.X, cx));
        Canvas.SetTop(_activeRect, Math.Min(_dragStart.Y, cy));
        _activeRect.Width = Math.Abs(cx - _dragStart.X);
        _activeRect.Height = Math.Abs(cy - _dragStart.Y);
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        OverlayCanvas.ReleaseMouseCapture();

        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        if (_activeRect is not null && w > 0 && h > 0 && _activeRect.Width >= 6 && _activeRect.Height >= 6)
        {
            var nr = new NormalizedRect(
                Canvas.GetLeft(_activeRect) / w,
                Canvas.GetTop(_activeRect) / h,
                _activeRect.Width / w,
                _activeRect.Height / h);
            _regions.Add(new PdfPageRegion(_currentPageIndex + 1, nr));
            StatusText.Text = $"إجمالي مناطق التنقيح المحددة: {_regions.Count}";
        }
        else if (_activeRect is not null)
        {
            OverlayCanvas.Children.Remove(_activeRect);
        }
        _activeRect = null;
    }

    private void RedrawCurrentPageRegions()
    {
        OverlayCanvas.Children.Clear();
        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        foreach (var reg in _regions.Where(r => r.PageNumber == _currentPageIndex + 1))
        {
            var rect = new Rectangle
            {
                Width = reg.Rect.Width * w,
                Height = reg.Rect.Height * h,
                Stroke = Brushes.Crimson,
                StrokeThickness = 1.5,
                Fill = new SolidColorBrush(Color.FromArgb(220, 15, 15, 15))
            };
            Canvas.SetLeft(rect, reg.Rect.X * w);
            Canvas.SetTop(rect, reg.Rect.Y * h);
            OverlayCanvas.Children.Add(rect);
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        var idx = _regions.FindLastIndex(r => r.PageNumber == _currentPageIndex + 1);
        if (idx >= 0)
        {
            _regions.RemoveAt(idx);
            RedrawCurrentPageRegions();
            StatusText.Text = $"إجمالي مناطق التنقيح المحددة: {_regions.Count}";
        }
    }

    private async void PrevPage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex > 0) await LoadPageAsync(_currentPageIndex - 1);
    }

    private async void NextPage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex < _pageCount - 1) await LoadPageAsync(_currentPageIndex + 1);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_regions.Count == 0)
        {
            StatusText.Text = "يرجى رسم منطقة واحدة على الأقل للتنقيح قبل الحفظ.";
            return;
        }

        try
        {
            ApplyBtn.IsEnabled = false;
            StatusText.Text = "جارٍ حرق التنقيح بشكل دائم في صفحات الـ PDF...";
            var outPath = await _workerClient.RedactPdfAsync(_pdfPath, _regions);
            _onCompleted(outPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل التنقيح: {ex.Message}";
            ApplyBtn.IsEnabled = true;
        }
    }

    private async void Window_Closed(object? sender, EventArgs e) => await _workerClient.DisposeAsync();
}
