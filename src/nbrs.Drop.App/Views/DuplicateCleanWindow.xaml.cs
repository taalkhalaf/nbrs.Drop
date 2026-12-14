using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using nbrs.Drop.App.Services;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class DuplicateCleanWindow : FluentWindow
{
    public sealed partial class DuplicateDisplayItem : ObservableObject
    {
        public string FullPath { get; }
        public string FileName { get; }
        public string RelativePath { get; }
        public string RoleLabel { get; }
        public Brush BadgeBackground { get; }
        public Brush BadgeForeground { get; }

        [ObservableProperty]
        private bool _isSelectedForTrash;

        public DuplicateDisplayItem(string fullPath, string rootFolder, bool isOriginal, long sizeBytes)
        {
            FullPath = fullPath;
            FileName = Path.GetFileName(fullPath);
            RelativePath = Path.GetRelativePath(rootFolder, fullPath);
            IsSelectedForTrash = !isOriginal;

            var sizeLabel = sizeBytes >= 1024 * 1024
                ? $"{sizeBytes / (1024.0 * 1024.0):F1} MB"
                : $"{Math.Max(1, sizeBytes / 1024)} KB";

            RoleLabel = isOriginal ? $"الأصل ({sizeLabel})" : $"نسخة مكررة ({sizeLabel})";
            BadgeBackground = (Brush)new BrushConverter().ConvertFromString(isOriginal ? "#2034D399" : "#24F87171")!;
            BadgeForeground = (Brush)new BrushConverter().ConvertFromString(isOriginal ? "#6EE7B7" : "#FCA5A5")!;
        }
    }

    private readonly string _folderPath;
    private readonly ObservableCollection<DuplicateDisplayItem> _items = new();
    private List<string> _emptyDirs = new();

    public DuplicateCleanWindow(string folderPath)
    {
        InitializeComponent();
        _folderPath = folderPath;
        FolderTitleText.Text = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
        DuplicatesListView.ItemsSource = _items;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var (groups, emptyDirs) = await worker.ScanDuplicatesAsync(_folderPath);
            _emptyDirs = emptyDirs;

            foreach (var group in groups)
            {
                for (var i = 0; i < group.FilePaths.Count; i++)
                {
                    _items.Add(new DuplicateDisplayItem(group.FilePaths[i], _folderPath, i == 0, group.SizeBytes));
                }
            }

            SummaryText.Text = $"تم العثور على {groups.Count} مجموعات مكررة ({_items.Count(i => i.IsSelectedForTrash)} نسخ زائدة) و {emptyDirs.Count} مجلدات فارغة.";
            CleanButton.IsEnabled = _items.Any(i => i.IsSelectedForTrash) || emptyDirs.Count > 0;
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"فشل الفحص: {ex.Message}";
        }
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var filesToTrash = _items.Where(i => i.IsSelectedForTrash).Select(i => i.FullPath).ToList();
        if (filesToTrash.Count == 0 && _emptyDirs.Count == 0)
        {
            return;
        }

        try
        {
            CleanButton.IsEnabled = false;
            StatusText.Text = "جارٍ نقل المكرر إلى سلة المحذوفات وحذف الفارغ...";

            await using var worker = new PdfWorkerClient();
            worker.Start();
            var recycled = await worker.CleanDuplicatesAsync(filesToTrash, _emptyDirs);

            StatusText.Text = $"تم نقل {recycled} ملفات لسلة المحذوفات وحذف {_emptyDirs.Count} مجلدات فارغة.";
            await Task.Delay(900);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"حدث خطأ: {ex.Message}";
            CleanButton.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
