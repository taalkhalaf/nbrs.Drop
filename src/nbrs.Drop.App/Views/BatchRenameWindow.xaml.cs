using System.Windows;
using System.Windows.Threading;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class BatchRenameWindow : FluentWindow
{
    private readonly IReadOnlyList<string> _files;
    private readonly UndoService? _undoService;
    private readonly Action<string, List<FileMoveRecord>>? _onRenamedWithUndo;
    private readonly DispatcherTimer _debounceTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private List<BatchRenamePreviewItem> _preview = new();

    public BatchRenameWindow(
        IReadOnlyList<string> files,
        UndoService? undoService = null,
        Action<string, List<FileMoveRecord>>? onRenamedWithUndo = null)
    {
        InitializeComponent();
        _files = files;
        _undoService = undoService;
        _onRenamedWithUndo = onRenamedWithUndo;
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RefreshPreview();
        };
        RefreshPreview();
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            _debounceTimer.Stop();
            _debounceTimer.Start();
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
        StatusText.Text = $"معاينة {_preview.Count} ملفات جاهزة للتسمية.";
    }

    private bool _isApplying;

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_isApplying)
        {
            return;
        }

        try
        {
            _isApplying = true;
            ApplyRenameButton.IsEnabled = false;
            var moves = await Task.Run(() => BatchRenameEngine.Apply(_preview));
            if (moves.Count == 0)
            {
                StatusText.Text = "لم يتغير أي اسم؛ أدخل بادئة أو لاحقة أو فعّل الترقيم/التاريخ.";
                ApplyRenameButton.IsEnabled = true;
                _isApplying = false;
                return;
            }

            _undoService?.Record("إعادة التسمية الجماعية", moves);
            _onRenamedWithUndo?.Invoke($"تمت إعادة تسمية {moves.Count} ملفات بنجاح.", moves);

            StatusText.Text = $"تمت إعادة تسمية {moves.Count} ملفات بنجاح.";
            await Task.Delay(700);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"حدث خطأ: {ex.Message}";
            ApplyRenameButton.IsEnabled = true;
            _isApplying = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
