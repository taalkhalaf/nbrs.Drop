using System.Windows;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class BatchRenameWindow : FluentWindow
{
    private readonly IReadOnlyList<string> _files;
    private readonly UndoService? _undoService;
    private readonly Action<string>? _onRenamedWithUndo;
    private List<BatchRenamePreviewItem> _preview = new();

    public BatchRenameWindow(
        IReadOnlyList<string> files,
        UndoService? undoService = null,
        Action<string>? onRenamedWithUndo = null)
    {
        InitializeComponent();
        _files = files;
        _undoService = undoService;
        _onRenamedWithUndo = onRenamedWithUndo;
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
            var moves = _preview
                .Where(p => !string.Equals(p.SourcePath, p.TargetPath, StringComparison.OrdinalIgnoreCase))
                .Select(p => new FileMoveRecord(p.SourcePath, p.TargetPath))
                .ToList();

            if (moves.Count > 0)
            {
                _undoService?.Record("إعادة التسمية الجماعية", moves);
                _onRenamedWithUndo?.Invoke($"تمت إعادة تسمية {count} ملفات بنجاح.");
            }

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
