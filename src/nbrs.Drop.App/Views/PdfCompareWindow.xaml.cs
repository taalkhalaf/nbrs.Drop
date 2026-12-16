using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using nbrs.Drop.App.Services;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfCompareWindow : FluentWindow
{
    private readonly string _pdfA;
    private readonly string _pdfB;
    private int _maxPages = 1;
    private int _currentPageIndex;

    public PdfCompareWindow(string pdfA, string pdfB)
    {
        InitializeComponent();
        _pdfA = pdfA;
        _pdfB = pdfB;
        FilesLabel.Text = $"{Path.GetFileName(pdfA)}  ⇄  {Path.GetFileName(pdfB)}";
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var (countA, countB) = await WorkerHostService.ExecuteAsync(async w =>
            {
                var a = await w.OpenPdfAsync(_pdfA);
                var b = await w.OpenPdfAsync(_pdfB);
                return (a, b);
            });

            _maxPages = Math.Max(1, Math.Max(countA, countB));
            await LoadDiffAsync(0);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذرت المقارنة: {ex.Message}";
        }
    }

    private async Task LoadDiffAsync(int pageIndex)
    {
        _currentPageIndex = Math.Clamp(pageIndex, 0, _maxPages - 1);
        PageCounterText.Text = $"{_currentPageIndex + 1} / {_maxPages}";
        PrevBtn.IsEnabled = _currentPageIndex > 0;
        NextBtn.IsEnabled = _currentPageIndex < _maxPages - 1;
        StatusText.Text = $"جارٍ مقارنة الصفحة {_currentPageIndex + 1}...";

        try
        {
            var bytes = await WorkerHostService.ExecuteAsync(w => w.ComparePdfsPageAsync(_pdfA, _pdfB, _currentPageIndex));
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            DiffImage.Source = bmp;
            StatusText.Text = "المناطق الملوّنة بالأحمر تمثل الاختلافات بين الملفين.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذرت مقارنة الصفحة: {ex.Message}";
        }
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex > 0) await LoadDiffAsync(_currentPageIndex - 1);
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPageIndex < _maxPages - 1) await LoadDiffAsync(_currentPageIndex + 1);
    }
}
