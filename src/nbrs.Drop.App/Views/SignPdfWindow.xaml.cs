using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class SignPdfWindow : FluentWindow
{
    private readonly string _pdfPath;
    private readonly Action<string> _onCompleted;
    private readonly PdfWorkerClient _workerClient = new();
    private int _pageCount;
    private int _currentPageIndex;
    private string? _signaturePngPath;
    private NormalizedRect _sigRect = new(0.62, 0.78, 0.28, 0.12);
    private bool _isDraggingSig;
    private Point _dragOffset;

    public SignPdfWindow(string pdfPath, Action<string> onCompleted)
    {
        InitializeComponent();
        _pdfPath = pdfPath;
        _onCompleted = onCompleted;
        SignaturePad.DefaultDrawingAttributes.Color = Colors.DarkBlue;
        SignaturePad.DefaultDrawingAttributes.Width = 2.8;
        SignaturePad.DefaultDrawingAttributes.Height = 2.8;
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
        PrevPageBtn.IsEnabled = _currentPageIndex > 0;
        NextPageBtn.IsEnabled = _currentPageIndex < _pageCount - 1;

        var bytes = await _workerClient.RenderThumbnailAsync(_currentPageIndex, maxWidth: 850);
        using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        PageImage.Source = bmp;
        UpdateSigBoxVisual();
    }

    private void ClearPad_Click(object sender, RoutedEventArgs e) => SignaturePad.Strokes.Clear();

    private void UseInkSignature_Click(object sender, RoutedEventArgs e)
    {
        if (SignaturePad.Strokes.Count == 0)
        {
            StatusText.Text = "يرجى رسم التوقيع أولاً.";
            return;
        }

        var w = Math.Max(1, (int)Math.Ceiling(SignaturePad.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(SignaturePad.ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(SignaturePad);

        var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
        Directory.CreateDirectory(tempDir);
        var tempPng = Path.Combine(tempDir, $"sig_{Guid.NewGuid():N}.png");

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(tempPng))
        {
            encoder.Save(fs);
        }

        LoadSignatureFile(tempPng);
        StatusText.Text = "تم تجهيز التوقيع! اسحبه إلى الموضع المطلوب على الصفحة.";
    }

    private void LoadSignatureImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "اختر صورة التوقيع",
            Filter = "صور التوقيع (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp"
        };
        if (dialog.ShowDialog(this) == true)
        {
            LoadSignatureFile(dialog.FileName);
            StatusText.Text = "تم تحميل صورة التوقيع! اسحبها للموضع المطلوب.";
        }
    }

    private void LoadSignatureFile(string path)
    {
        _signaturePngPath = path;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        SignaturePreviewImg.Source = bmp;
    }

    private void PageImage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSigBoxVisual();

    private void UpdateSigBoxVisual()
    {
        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        SignatureBox.Width = _sigRect.Width * w;
        SignatureBox.Height = _sigRect.Height * h;
        Canvas.SetLeft(SignatureBox, _sigRect.X * w);
        Canvas.SetTop(SignatureBox, _sigRect.Y * h);
    }

    private void SigBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSig = true;
        _dragOffset = e.GetPosition(SignatureBox);
        SignatureBox.CaptureMouse();
    }

    private void SigBox_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSig) return;
        var w = PageImage.ActualWidth;
        var h = PageImage.ActualHeight;
        if (w <= 0 || h <= 0) return;

        var pos = e.GetPosition(PlacementCanvas);
        var nx = Math.Clamp((pos.X - _dragOffset.X) / w, 0.0, 1.0 - _sigRect.Width);
        var ny = Math.Clamp((pos.Y - _dragOffset.Y) / h, 0.0, 1.0 - _sigRect.Height);
        _sigRect = _sigRect with { X = nx, Y = ny };
        UpdateSigBoxVisual();
    }

    private void SigBox_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSig) return;
        _isDraggingSig = false;
        SignatureBox.ReleaseMouseCapture();
    }

    private async void PrevPage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex > 0) await LoadPageAsync(_currentPageIndex - 1);
    }

    private async void NextPage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex < _pageCount - 1) await LoadPageAsync(_currentPageIndex + 1);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_signaturePngPath) || !File.Exists(_signaturePngPath))
        {
            if (SignaturePad.Strokes.Count > 0)
            {
                UseInkSignature_Click(sender, e);
            }
            else
            {
                StatusText.Text = "يرجى رسم التوقيع أو اختيار صورة توقيع أولاً.";
                return;
            }
        }

        try
        {
            SaveSignBtn.IsEnabled = false;
            StatusText.Text = "جارٍ تثبيت التوقيع على ملف الـ PDF...";
            var placement = new PdfSignaturePlacement(_currentPageIndex + 1, _signaturePngPath!, _sigRect);
            var outPath = await _workerClient.SignPdfAsync(_pdfPath, placement);
            _onCompleted(outPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل التوقيع: {ex.Message}";
            SaveSignBtn.IsEnabled = true;
        }
    }

    private async void Window_Closed(object? sender, EventArgs e) => await _workerClient.DisposeAsync();
}
