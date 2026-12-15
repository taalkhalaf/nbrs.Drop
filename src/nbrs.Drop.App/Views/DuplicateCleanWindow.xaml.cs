using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class DuplicateCleanWindow : FluentWindow
{
    public sealed partial class DuplicateDisplayItem : ObservableObject
    {
        private static readonly Brush KeptBadgeBg = CreateFrozenBrush("#2034D399");
        private static readonly Brush KeptBadgeFg = CreateFrozenBrush("#6EE7B7");
        private static readonly Brush TrashBadgeBg = CreateFrozenBrush("#24F87171");
        private static readonly Brush TrashBadgeFg = CreateFrozenBrush("#FCA5A5");

        private readonly string _sizeLabel;
        private readonly Action _onSelectionChanged;

        public int GroupIndex { get; }
        public string GroupSha256 { get; }
        public string FullPath { get; }
        public string FileName { get; }
        public string RelativePath { get; }

        [ObservableProperty]
        private bool _isSelectedForTrash;

        public string RoleLabel => IsSelectedForTrash
            ? $"نسخة مكررة ({_sizeLabel})"
            : $"الأصل المختار للبقاء ({_sizeLabel})";

        public Brush BadgeBackground => IsSelectedForTrash ? TrashBadgeBg : KeptBadgeBg;
        public Brush BadgeForeground => IsSelectedForTrash ? TrashBadgeFg : KeptBadgeFg;

        public DuplicateDisplayItem(
            int groupIndex,
            string groupSha256,
            string fullPath,
            string rootFolder,
            bool isOriginal,
            long sizeBytes,
            Action onSelectionChanged)
        {
            GroupIndex = groupIndex;
            GroupSha256 = groupSha256;
            FullPath = fullPath;
            FileName = Path.GetFileName(fullPath);
            RelativePath = Path.GetRelativePath(rootFolder, fullPath);
            _onSelectionChanged = onSelectionChanged;
            _sizeLabel = sizeBytes >= 1024 * 1024
                ? $"{sizeBytes / (1024.0 * 1024.0):F1} MB"
                : $"{Math.Max(1, sizeBytes / 1024)} KB";
            _isSelectedForTrash = !isOriginal;
        }

        partial void OnIsSelectedForTrashChanged(bool value)
        {
            OnPropertyChanged(nameof(RoleLabel));
            OnPropertyChanged(nameof(BadgeBackground));
            OnPropertyChanged(nameof(BadgeForeground));
            _onSelectionChanged();
        }

        private static Brush CreateFrozenBrush(string hex)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(hex)!;
            if (brush.CanFreeze)
            {
                brush.Freeze();
            }
            return brush;
        }
    }

    private readonly string _folderPath;
    private readonly ObservableCollection<DuplicateDisplayItem> _items = new();
    private List<string> _emptyDirs = new();
    private int _groupCount;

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
            var (groups, emptyDirs) = await WorkerHostService.ExecuteAsync(
                worker => worker.ScanDuplicatesAsync(_folderPath));
            _emptyDirs = emptyDirs;
            _groupCount = groups.Count;

            for (var groupIdx = 0; groupIdx < groups.Count; groupIdx++)
            {
                var group = groups[groupIdx];
                for (var i = 0; i < group.FilePaths.Count; i++)
                {
                    _items.Add(new DuplicateDisplayItem(
                        groupIdx,
                        group.Sha256Hash,
                        group.FilePaths[i],
                        _folderPath,
                        isOriginal: i == 0,
                        group.SizeBytes,
                        RefreshSelectionState));
                }
            }

            RefreshSelectionState();
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"فشل الفحص: {ex.Message}";
        }
    }

    private void RefreshSelectionState()
    {
        SummaryText.Text = $"تم العثور على {_groupCount} مجموعات مكررة ({_items.Count(i => i.IsSelectedForTrash)} محددة للحذف) و {_emptyDirs.Count} مجلدات فارغة مرشحة.";
        CleanButton.IsEnabled = _items.Any(i => i.IsSelectedForTrash) || _emptyDirs.Count > 0;
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var cleanGroups = new List<DuplicateCleanGroup>();
        foreach (var grp in _items.GroupBy(i => i.GroupIndex))
        {
            var filesToTrash = grp.Where(i => i.IsSelectedForTrash).Select(i => i.FullPath).ToList();
            if (filesToTrash.Count == 0)
            {
                continue;
            }

            var keeper = grp.FirstOrDefault(i => !i.IsSelectedForTrash);
            if (keeper is null)
            {
                StatusText.Text = "يجب الإبقاء على نسخة أصلية واحدة على الأقل في كل مجموعة قبل الحذف.";
                return;
            }

            cleanGroups.Add(new DuplicateCleanGroup(keeper.FullPath, keeper.GroupSha256, filesToTrash));
        }

        if (cleanGroups.Count == 0 && _emptyDirs.Count == 0)
        {
            return;
        }

        try
        {
            CleanButton.IsEnabled = false;
            StatusText.Text = "جارٍ التحقق من النسخ الأصلية ونقل المكرر إلى سلة المحذوفات...";

            var (recycledFiles, deletedDirs) = await WorkerHostService.ExecuteAsync(
                worker => worker.CleanDuplicatesAsync(cleanGroups, _emptyDirs));

            StatusText.Text = $"تم نقل {recycledFiles} ملفات لسلة المحذوفات وحذف {deletedDirs} مجلدات فارغة فعلياً.";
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
