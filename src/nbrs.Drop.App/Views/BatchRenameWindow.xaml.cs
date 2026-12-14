using System.Windows;
using nbrs.Drop.Core.FileSystem;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class BatchRenameWindow : FluentWindow
{
    private readonly IReadOnlyList<string> _files;
    private List<BatchRenamePreviewItem> _preview = new();

    public BatchRenameWindow(IReadOnlyList<string> files)
    {
        InitializeComponent();
        _files = files;
        RefreshPreview();
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            RefreshPreview();
        }
    }

    private void RefreshPreview()
    {
        _preview = BatchRenameEngine.BuildPreview(
            _files,
            PrefixBox.Text,
            SuffixBox.Text,
            DateCheckBox.IsChecked == true,
            NumberCheckBox.IsChecked == true);

        PreviewListView.ItemsSource = _preview;
        StatusText.Text = $"معاينة { _preview.Count } ملفات جاهزة للتسمية.";
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var count = BatchRenameEngine.Apply(_preview);
            StatusText.Text = $"تمت إعادة تسمية {count} ملفات بنجاح.";
            await Task.Delay(700);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"حدث خطأ: {ex.Message}";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
