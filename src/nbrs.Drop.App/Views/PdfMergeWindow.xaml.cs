using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using nbrs.Drop.App.Services;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class PdfMergeWindow : FluentWindow
{
    public sealed record MergeFileItem(string FullPath, string FileName);

    private readonly ObservableCollection<MergeFileItem> _items = new();
    private readonly Action<string> _onMerged;
    private Point _dragStart;
    private MergeFileItem? _draggedItem;

    public PdfMergeWindow(IReadOnlyList<string> pdfFiles, Action<string> onMerged)
    {
        InitializeComponent();
        _onMerged = onMerged;

        foreach (var file in pdfFiles)
        {
            _items.Add(new MergeFileItem(file, Path.GetFileName(file)));
        }

        FilesListBox.ItemsSource = _items;
    }

    private void FilesListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _draggedItem = FindItemFromPoint(e.OriginalSource as DependencyObject);
    }

    private void FilesListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedItem is null)
        {
            return;
        }

        var diff = _dragStart - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            DragDrop.DoDragDrop(FilesListBox, _draggedItem, DragDropEffects.Move);
            _draggedItem = null;
        }
    }

    private void FilesListBox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(MergeFileItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void FilesListBox_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(MergeFileItem)) is not MergeFileItem source)
        {
            return;
        }

        var target = FindItemFromPoint(e.OriginalSource as DependencyObject);
        if (target is null || ReferenceEquals(source, target))
        {
            return;
        }

        var oldIndex = _items.IndexOf(source);
        var newIndex = _items.IndexOf(target);
        if (oldIndex >= 0 && newIndex >= 0)
        {
            _items.Move(oldIndex, newIndex);
        }
    }

    private static MergeFileItem? FindItemFromPoint(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ListBoxItem lbi && lbi.DataContext is MergeFileItem item)
            {
                return item;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MergeFileItem item })
        {
            var idx = _items.IndexOf(item);
            if (idx > 0)
            {
                _items.Move(idx, idx - 1);
            }
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MergeFileItem item })
        {
            var idx = _items.IndexOf(item);
            if (idx >= 0 && idx < _items.Count - 1)
            {
                _items.Move(idx, idx + 1);
            }
        }
    }

    private async void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count < 2)
        {
            StatusText.Text = "يلزم ملفي PDF على الأقل.";
            return;
        }

        try
        {
            MergeButton.IsEnabled = false;
            StatusText.Text = "جارٍ دمج الملفات عبر QPDF...";

            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await worker.MergePdfsAsync(_items.Select(i => i.FullPath).ToList());

            _onMerged(outputPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"فشل الدمج: {ex.Message}";
            MergeButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
