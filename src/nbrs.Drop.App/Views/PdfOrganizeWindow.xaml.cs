using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfOrganizeWindow : FluentWindow
{
    public sealed partial class OrganizePageItem : ObservableObject
    {
        public int OriginalPageNumber { get; }
        public int PageIndex => OriginalPageNumber - 1;

        [ObservableProperty]
        private int _rotationDegrees;

        [ObservableProperty]
        private ImageSource? _thumbnail;

        [ObservableProperty]
        private bool _isLoading = true;

        public OrganizePageItem(int pageNumber) => OriginalPageNumber = pageNumber;

        public void SetBmp(byte[] bmpBytes)
        {
            using var ms = new MemoryStream(bmpBytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            Thumbnail = bmp;
            IsLoading = false;
        }
    }

    private readonly string _pdfPath;
    private readonly Action<string> _onCompleted;
    private readonly PdfWorkerClient _workerClient = new();
    private readonly ObservableCollection<OrganizePageItem> _pages = new();
    private CancellationTokenSource? _cts;
    private Point _dragStart;
    private OrganizePageItem? _draggedItem;

    public PdfOrganizeWindow(string pdfPath, Action<string> onCompleted)
    {
        InitializeComponent();
        _pdfPath = pdfPath;
        _onCompleted = onCompleted;
        FileHeaderText.Text = Path.GetFileName(pdfPath);
        PagesListBox.ItemsSource = _pages;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await LoadPagesAsync();

    private async Task LoadPagesAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        try
        {
            _pages.Clear();
            _workerClient.Start();
            var count = await _workerClient.OpenPdfAsync(_pdfPath, ct);
            FileHeaderText.Text = $"{Path.GetFileName(_pdfPath)} • {count} صفحات";

            for (var i = 1; i <= count; i++)
            {
                _pages.Add(new OrganizePageItem(i));
            }

            foreach (var item in _pages.ToList())
            {
                if (ct.IsCancellationRequested) break;
                var bmp = await _workerClient.RenderThumbnailAsync(item.PageIndex, 260, ct);
                item.SetBmp(bmp);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر تحميل الصفحات: {ex.Message}";
        }
    }

    private void RotateLeft_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OrganizePageItem item })
        {
            item.RotationDegrees = (item.RotationDegrees + 270) % 360;
        }
    }

    private void RotateRight_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OrganizePageItem item })
        {
            item.RotationDegrees = (item.RotationDegrees + 90) % 360;
        }
    }

    private void DeletePage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OrganizePageItem item })
        {
            _pages.Remove(item);
            StatusText.Text = $"الصفحات المتبقية: {_pages.Count}";
        }
    }

    private async void ResetAll_Click(object sender, RoutedEventArgs e) => await LoadPagesAsync();

    private void PagesListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _draggedItem = FindItem(e.OriginalSource as DependencyObject);
    }

    private void PagesListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedItem is null) return;
        var diff = _dragStart - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            DragDrop.DoDragDrop(PagesListBox, _draggedItem, DragDropEffects.Move);
            _draggedItem = null;
        }
    }

    private void PagesListBox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(OrganizePageItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void PagesListBox_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(OrganizePageItem)) is not OrganizePageItem source) return;
        var target = FindItem(e.OriginalSource as DependencyObject);
        if (target is null || ReferenceEquals(source, target)) return;

        var oldIdx = _pages.IndexOf(source);
        var newIdx = _pages.IndexOf(target);
        if (oldIdx >= 0 && newIdx >= 0)
        {
            _pages.Move(oldIdx, newIdx);
        }
    }

    private static OrganizePageItem? FindItem(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ListBoxItem lbi && lbi.DataContext is OrganizePageItem item) return item;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_pages.Count == 0)
        {
            StatusText.Text = "يجب الإبقاء على صفحة واحدة على الأقل.";
            return;
        }

        try
        {
            SaveButton.IsEnabled = false;
            StatusText.Text = "جارٍ حفظ التعديلات عبر QPDF...";
            var instructions = _pages
                .Select(p => new OrganizePageInstruction(p.OriginalPageNumber, p.RotationDegrees))
                .ToList();

            var outputPath = await _workerClient.OrganizePdfAsync(_pdfPath, instructions);
            _onCompleted(outputPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل الحفظ: {ex.Message}";
            SaveButton.IsEnabled = true;
        }
    }

    private async void Window_Closed(object? sender, EventArgs e)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _pages.Clear();
        await _workerClient.DisposeAsync();
    }
}
