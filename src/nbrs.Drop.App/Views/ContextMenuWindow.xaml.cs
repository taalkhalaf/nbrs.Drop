using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using nbrs.Drop.App.Native;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Models;

namespace nbrs.Drop.App.Views;

public partial class ContextMenuWindow : Window
{
    public sealed record ShelfDisplayItem(string FullPath, string FileName);

    private readonly HoldShelfService _holdShelf;
    private readonly Action<DroppedContext> _onOpenPdfSplit;
    private readonly Action<IReadOnlyList<string>> _onOpenPdfMerge;
    private readonly Action<IReadOnlyList<string>> _onOpenBatchRename;
    private readonly Action<string> _onOpenPdfOrganize;
    private readonly Action<string> _onOpenPdfSecurity;
    private readonly Action<string> _onOpenPdfWatermark;
    private readonly Action<IReadOnlyList<string>> _onOpenImageScan;
    private readonly Action<string> _onOpenDuplicateClean;
    private readonly Action<string> _onReadyToDrag;
    private readonly Action _onDismissReady;

    private DroppedContext _context;
    private string? _readyOutputPath;
    private string? _lastExportFolder;
    private bool _isClosing;

    public ContextMenuWindow(
        DroppedContext context,
        HoldShelfService holdShelf,
        string? readyOutputPath,
        Action<DroppedContext> onOpenPdfSplit,
        Action<IReadOnlyList<string>> onOpenPdfMerge,
        Action<IReadOnlyList<string>> onOpenBatchRename,
        Action<string> onOpenPdfOrganize,
        Action<string> onOpenPdfSecurity,
        Action<string> onOpenPdfWatermark,
        Action<IReadOnlyList<string>> onOpenImageScan,
        Action<string> onOpenDuplicateClean,
        Action<string> onReadyToDrag,
        Action onDismissReady)
    {
        InitializeComponent();
        _holdShelf = holdShelf;
        _onOpenPdfSplit = onOpenPdfSplit;
        _onOpenPdfMerge = onOpenPdfMerge;
        _onOpenBatchRename = onOpenBatchRename;
        _onOpenPdfOrganize = onOpenPdfOrganize;
        _onOpenPdfSecurity = onOpenPdfSecurity;
        _onOpenPdfWatermark = onOpenPdfWatermark;
        _onOpenImageScan = onOpenImageScan;
        _onOpenDuplicateClean = onOpenDuplicateClean;
        _onReadyToDrag = onReadyToDrag;
        _onDismissReady = onDismissReady;
        _context = context;

        UpdateContext(context, readyOutputPath);
    }

    public void UpdateContext(DroppedContext context, string? readyOutputPath)
    {
        _context = context;
        _readyOutputPath = readyOutputPath;
        FileNameText.Text = context.DisplayName;

        var hasRealFiles = context.FilePaths.Count > 0 && context.FilePaths.Any(p => File.Exists(p) || Directory.Exists(p));
        AddToShelfButton.Visibility = hasRealFiles ? Visibility.Visible : Visibility.Collapsed;

        // Collapse any expanded submenus on context refresh
        CompressSubmenu.Visibility = Visibility.Collapsed;
        ImagesSubmenu.Visibility = Visibility.Collapsed;
        ConvertImageSubmenu.Visibility = Visibility.Collapsed;
        ResizeImageSubmenu.Visibility = Visibility.Collapsed;
        CustomResizePanel.Visibility = Visibility.Collapsed;
        FolderZipSubmenu.Visibility = Visibility.Collapsed;
        FolderZipPasswordPanel.Visibility = Visibility.Collapsed;
        FolderSortSubmenu.Visibility = Visibility.Collapsed;

        // Ready-to-drag banner
        if (!string.IsNullOrEmpty(readyOutputPath) && File.Exists(readyOutputPath))
        {
            ReadyOutputFileText.Text = Path.GetFileName(readyOutputPath);
            ReadyOutputBanner.Visibility = Visibility.Visible;
        }
        else
        {
            ReadyOutputBanner.Visibility = Visibility.Collapsed;
        }

        // Switch between Single PDF, Folder, Images, and Multi-File menus
        if (context.Kind == DroppedItemKind.Folder)
        {
            KindBadgeText.Text = "مجلد";
            SubtitleText.Text = "أدوات إدارة وتنظيف المجلد";
            SinglePdfPanel.Visibility = Visibility.Collapsed;
            ImagesPanel.Visibility = Visibility.Collapsed;
            MultiFilePanel.Visibility = Visibility.Collapsed;
            FolderPanel.Visibility = Visibility.Visible;
            PreviewNoticeBorder.Visibility = Visibility.Collapsed;

            var folderPath = context.FilePaths.FirstOrDefault() ?? string.Empty;
            var hasPdfOrImages = Directory.Exists(folderPath) &&
                Directory.EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly)
                    .Any(f => IsPdfOrImageFile(Path.GetExtension(f)));
            MergeFolderPdfButton.Visibility = hasPdfOrImages ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (context.Kind == DroppedItemKind.Images)
        {
            KindBadgeText.Text = context.FilePaths.Count > 1 ? "صور" : "صورة";
            SubtitleText.Text = context.FilePaths.Count > 1
                ? $"{context.FilePaths.Count} صور محددة"
                : "صورة واحدة • اختر إجراءً";
            SinglePdfPanel.Visibility = Visibility.Collapsed;
            MultiFilePanel.Visibility = Visibility.Collapsed;
            FolderPanel.Visibility = Visibility.Collapsed;
            ImagesPanel.Visibility = Visibility.Visible;
            PreviewNoticeBorder.Visibility = Visibility.Collapsed;
        }
        else if (context.FilePaths.Count > 1)
        {
            KindBadgeText.Text = context.AllPdfs ? "PDF×" : "ملفات";
            SubtitleText.Text = $"{context.FilePaths.Count} عناصر محددة";
            SinglePdfPanel.Visibility = Visibility.Collapsed;
            ImagesPanel.Visibility = Visibility.Collapsed;
            FolderPanel.Visibility = Visibility.Collapsed;
            MultiFilePanel.Visibility = Visibility.Visible;

            var canMerge = context.AllPdfs;
            InstantMergeButton.Visibility = canMerge ? Visibility.Visible : Visibility.Collapsed;
            ReorderMergeButton.Visibility = canMerge ? Visibility.Visible : Visibility.Collapsed;
            PreviewNoticeBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            KindBadgeText.Text = context.Kind == DroppedItemKind.SinglePdf ? "PDF" : "ملف";
            SubtitleText.Text = context.Kind == DroppedItemKind.SinglePdf
                ? "ملف PDF واحد • اختر إجراءً"
                : "اختر إجراءً أو أضفه للسلة المؤقتة";

            SinglePdfPanel.Visibility = context.Kind == DroppedItemKind.SinglePdf ? Visibility.Visible : Visibility.Collapsed;
            ImagesPanel.Visibility = Visibility.Collapsed;
            FolderPanel.Visibility = Visibility.Collapsed;
            MultiFilePanel.Visibility = context.Kind == DroppedItemKind.SinglePdf ? Visibility.Collapsed : Visibility.Visible;
            InstantMergeButton.Visibility = Visibility.Collapsed;
            ReorderMergeButton.Visibility = Visibility.Collapsed;
            PreviewNoticeBorder.Visibility = Visibility.Collapsed;
        }

        RefreshHoldShelfSection();
    }

    private void RefreshHoldShelfSection()
    {
        if (!_holdShelf.HasItems)
        {
            HoldShelfSection.Visibility = Visibility.Collapsed;
            return;
        }

        HoldShelfSection.Visibility = Visibility.Visible;
        HoldShelfHeaderText.Text = $"السلة المؤقتة ({_holdShelf.Count})";
        ShelfItemsList.ItemsSource = _holdShelf.Items
            .Select(p => new ShelfDisplayItem(p, Path.GetFileName(p)))
            .ToList();

        ShelfMergeBtn.Visibility = _holdShelf.Count >= 2 && _holdShelf.AllPdfs
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public void PositionBesideIcon(Rect iconBounds, bool isDockedRight)
    {
        UpdateLayout();
        var workArea = SystemParameters.WorkArea;
        var menuWidth = ActualWidth > 0 ? ActualWidth : 340;
        var menuHeight = ActualHeight > 0 ? ActualHeight : 460;

        var targetLeft = isDockedRight
            ? iconBounds.Left - menuWidth + 8
            : iconBounds.Right - 8;

        var targetTop = iconBounds.Top + (iconBounds.Height / 2) - (menuHeight / 2);

        Left = Math.Clamp(targetLeft, workArea.Left + 8, workArea.Right - menuWidth - 8);
        Top = Math.Clamp(targetTop, workArea.Top + 8, workArea.Bottom - menuHeight - 8);

        MenuSlideTransform.X = isDockedRight ? 14 : -14;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Win32Helper.HideFromAltTab(this);
        PlayEntranceAnimation();
    }

    private void PlayEntranceAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        MenuCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        MenuSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(MenuSlideTransform.X, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    private void AddToShelf_Click(object sender, RoutedEventArgs e)
    {
        _holdShelf.AddItems(_context.FilePaths);
        RefreshHoldShelfSection();
        ShowNotice($"تمت إضافة {_context.FilePaths.Count} عنصر إلى السلة المؤقتة.");
    }

    private void RemoveShelfItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path)
        {
            _holdShelf.RemoveItem(path);
            RefreshHoldShelfSection();
        }
    }

    private void ClearShelf_Click(object sender, RoutedEventArgs e)
    {
        _holdShelf.Clear();
        RefreshHoldShelfSection();
    }

    private void SplitPdfButton_Click(object sender, RoutedEventArgs e)
    {
        _isClosing = true;
        Close();
        _onOpenPdfSplit(_context);
    }

    private async void InstantMerge_Click(object sender, RoutedEventArgs e) =>
        await RunMergeAsync(_context.FilePaths.ToList());

    private async void ShelfMerge_Click(object sender, RoutedEventArgs e) =>
        await RunMergeAsync(_holdShelf.Items.ToList());

    private void ReorderMerge_Click(object sender, RoutedEventArgs e)
    {
        _isClosing = true;
        Close();
        _onOpenPdfMerge(_context.FilePaths.ToList());
    }

    private async void CreateZip_Click(object sender, RoutedEventArgs e) =>
        await RunZipAsync(_context.FilePaths.ToList());

    private async void ShelfZip_Click(object sender, RoutedEventArgs e) =>
        await RunZipAsync(_holdShelf.Items.ToList());

    private void BatchRename_Click(object sender, RoutedEventArgs e)
    {
        _isClosing = true;
        Close();
        _onOpenBatchRename(_context.FilePaths.ToList());
    }

    private void ShelfRename_Click(object sender, RoutedEventArgs e)
    {
        _isClosing = true;
        Close();
        _onOpenBatchRename(_holdShelf.Items.ToList());
    }

    private async Task RunMergeAsync(List<string> files)
    {
        try
        {
            ShowNotice("جارٍ دمج ملفات الـ PDF عبر QPDF...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await worker.MergePdfsAsync(files);

            _onReadyToDrag(outputPath);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"تعذر الدمج: {ex.Message}");
        }
    }

    private async Task RunZipAsync(List<string> files)
    {
        try
        {
            ShowNotice("جارٍ ضغط الملفات في أرشيف ZIP...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var zipPath = await worker.CreateZipAsync(files);

            _onReadyToDrag(zipPath);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"تعذر الضغط: {ex.Message}");
        }
    }

    private void OpenReadyLocation_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_readyOutputPath) && File.Exists(_readyOutputPath))
        {
            Process.Start("explorer.exe", $"/select,\"{_readyOutputPath}\"");
        }
        SafeClose();
    }

    private void DismissReady_Click(object sender, RoutedEventArgs e)
    {
        _onDismissReady();
        ReadyOutputBanner.Visibility = Visibility.Collapsed;
    }

    private void ToggleCompressSubmenu_Click(object sender, RoutedEventArgs e)
    {
        CompressSubmenu.Visibility = CompressSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ToggleImagesSubmenu_Click(object sender, RoutedEventArgs e)
    {
        ImagesSubmenu.Visibility = ImagesSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private bool TryGetRealPdfPath(out string pdfPath)
    {
        pdfPath = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        if (!File.Exists(pdfPath))
        {
            ShowNotice("يرجى سحب ملف PDF حقيقي على الأيقونة العائمة أولاً.");
            return false;
        }
        return true;
    }

    private async void CompressLevel_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        var level = (sender as FrameworkElement)?.Tag?.ToString() ?? "Medium";
        await RunSinglePdfWorkerAsync("جارٍ ضغط ملف الـ PDF عبر QPDF...", w => w.CompressPdfAsync(pdfPath, level));
    }

    private async void ExportImages_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        var format = (sender as FrameworkElement)?.Tag?.ToString() ?? "jpg";

        try
        {
            ShowNotice($"جارٍ تصدير الصفحات كـ {format.ToUpperInvariant()}...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var (outDir, files) = await worker.ExportPdfToImagesAsync(pdfPath, format);

            _lastExportFolder = outDir;
            PreviewNoticeText.Text = $"تم تصدير {files.Count} صور بنجاح.";
            OpenExportFolderButton.Visibility = Visibility.Visible;
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل التصدير: {ex.Message}");
        }
    }

    private void OpenExportFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastExportFolder) && Directory.Exists(_lastExportFolder))
        {
            Process.Start(new ProcessStartInfo { FileName = _lastExportFolder, UseShellExecute = true });
        }
        SafeClose();
    }

    private void OrganizePages_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfOrganize(pdfPath);
    }

    private async void FlattenPdf_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        await RunSinglePdfWorkerAsync("جارٍ تسطيح الملف (Flatten)...", w => w.FlattenPdfAsync(pdfPath));
    }

    private async void GrayscalePdf_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        await RunSinglePdfWorkerAsync("جارٍ التحويل للأبيض والأسود...", w => w.GrayscalePdfAsync(pdfPath));
    }

    private void SecurityPdf_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfSecurity(pdfPath);
    }

    private void WatermarkPdf_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfWatermark(pdfPath);
    }

    private async Task RunSinglePdfWorkerAsync(string status, Func<PdfWorkerClient, Task<string>> action)
    {
        try
        {
            ShowNotice(status);
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await action(worker);
            _onReadyToDrag(outputPath);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"حدث خطأ: {ex.Message}");
        }
    }

    private void ScanToPdf_Click(object sender, RoutedEventArgs e)
    {
        _isClosing = true;
        Close();
        _onOpenImageScan(_context.FilePaths.ToList());
    }

    private void ToggleConvertImageSubmenu_Click(object sender, RoutedEventArgs e)
    {
        ConvertImageSubmenu.Visibility = ConvertImageSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ToggleResizeImageSubmenu_Click(object sender, RoutedEventArgs e)
    {
        ResizeImageSubmenu.Visibility = ResizeImageSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ToggleCustomResize_Click(object sender, RoutedEventArgs e)
    {
        CustomResizePanel.Visibility = CustomResizePanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void ConvertImageFormat_Click(object sender, RoutedEventArgs e)
    {
        var format = (sender as FrameworkElement)?.Tag?.ToString() ?? "jpg";
        await RunImageBatchWorkerAsync($"جارٍ التحويل إلى {format.ToUpperInvariant()}...", w => w.ConvertImagesAsync(_context.FilePaths.ToList(), format));
    }

    private async void ResizeImagePreset_Click(object sender, RoutedEventArgs e)
    {
        var mode = (sender as FrameworkElement)?.Tag?.ToString() ?? "50%";
        await RunImageBatchWorkerAsync($"جارٍ تغيير الأبعاد ({mode})...", w => w.ResizeImagesAsync(_context.FilePaths.ToList(), mode));
    }

    private async void ApplyCustomResize_Click(object sender, RoutedEventArgs e)
    {
        int.TryParse(CustomWidthBox.Text, out var wVal);
        int.TryParse(CustomHeightBox.Text, out var hVal);
        if (wVal <= 0 && hVal <= 0)
        {
            ShowNotice("يرجى إدخال العرض أو الارتفاع بالأرقام.");
            return;
        }

        await RunImageBatchWorkerAsync("جارٍ تغيير الأبعاد...", w => w.ResizeImagesAsync(_context.FilePaths.ToList(), "Custom", wVal, hVal));
    }

    private async void StripExif_Click(object sender, RoutedEventArgs e)
    {
        await RunImageBatchWorkerAsync("جارٍ مسح البيانات الوصفية (EXIF)...", w => w.StripExifAsync(_context.FilePaths.ToList()));
    }

    private async void ImagesToPdf_Click(object sender, RoutedEventArgs e)
    {
        await RunSinglePdfWorkerAsync("جارٍ دمج الصور في ملف PDF...", w => w.ImagesToPdfAsync(_context.FilePaths.ToList()));
    }

    private async Task RunImageBatchWorkerAsync(string status, Func<PdfWorkerClient, Task<IReadOnlyList<string>>> action)
    {
        try
        {
            ShowNotice(status);
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputs = await action(worker);

            if (outputs.Count == 1)
            {
                _onReadyToDrag(outputs[0]);
                SafeClose();
            }
            else if (outputs.Count > 1)
            {
                _lastExportFolder = Path.GetDirectoryName(outputs[0]);
                PreviewNoticeText.Text = $"تمت معالجة {outputs.Count} صور بنجاح.";
                OpenExportFolderButton.Content = "فتح المجلد";
                OpenExportFolderButton.Visibility = Visibility.Visible;
                PreviewNoticeBorder.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            ShowNotice($"حدث خطأ: {ex.Message}");
        }
    }

    private static bool IsPdfOrImageFile(string ext) =>
        ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);

    private void ToggleFolderZipSubmenu_Click(object sender, RoutedEventArgs e)
    {
        FolderZipSubmenu.Visibility = FolderZipSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ToggleFolderZipPassword_Click(object sender, RoutedEventArgs e)
    {
        FolderZipPasswordPanel.Visibility = FolderZipPasswordPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ToggleFolderSortSubmenu_Click(object sender, RoutedEventArgs e)
    {
        FolderSortSubmenu.Visibility = FolderSortSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void FolderZipQuick_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        await RunSinglePdfWorkerAsync("جارٍ ضغط المجلد...", w => w.ZipFolderAsync(folder));
    }

    private async void FolderZipWithPassword_Click(object sender, RoutedEventArgs e)
    {
        var pwd = FolderZipPasswordBox.Password;
        if (string.IsNullOrEmpty(pwd))
        {
            ShowNotice("يرجى إدخال كلمة مرور للضغط.");
            return;
        }

        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        await RunSinglePdfWorkerAsync("جارٍ ضغط المجلد بكلمة مرور...", w => w.ZipFolderAsync(folder, pwd));
    }

    private async void SortFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        var mode = (sender as FrameworkElement)?.Tag?.ToString() ?? "Type";
        try
        {
            ShowNotice("جارٍ تصنيف وترتيب ملفات المجلد...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var moved = await worker.SortFolderAsync(folder, mode);

            _lastExportFolder = folder;
            PreviewNoticeText.Text = $"تم فرز {moved} ملفات داخل المجلد بنجاح.";
            OpenExportFolderButton.Content = "فتح المجلد";
            OpenExportFolderButton.Visibility = Visibility.Visible;
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل التصنيف: {ex.Message}");
        }
    }

    private async void MergeFolderPdf_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        await RunSinglePdfWorkerAsync("جارٍ دمج محتويات المجلد في PDF...", w => w.MergeFolderToPdfAsync(folder));
    }

    private void RenameFolderFiles_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        if (!Directory.Exists(folder)) return;

        var files = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly).ToList();
        if (files.Count == 0)
        {
            ShowNotice("المجلد لا يحتوي على ملفات مباشرة.");
            return;
        }

        _isClosing = true;
        Close();
        _onOpenBatchRename(files);
    }

    private async void FlattenFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        try
        {
            ShowNotice("جارٍ تسطيح المجلد وحذف الفارغة...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var moved = await worker.FlattenFolderAsync(folder);

            _lastExportFolder = folder;
            PreviewNoticeText.Text = $"تم إخراج {moved} ملفات إلى المجلد الرئيسي وتنظيف المجلدات الفارغة.";
            OpenExportFolderButton.Content = "فتح المجلد";
            OpenExportFolderButton.Visibility = Visibility.Visible;
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل التسطيح: {ex.Message}");
        }
    }

    private void CleanDuplicates_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        if (!Directory.Exists(folder)) return;

        _isClosing = true;
        Close();
        _onOpenDuplicateClean(folder);
    }

    private void ShowNotice(string message)
    {
        OpenExportFolderButton.Visibility = Visibility.Collapsed;
        PreviewNoticeText.Text = message;
        PreviewNoticeBorder.Visibility = Visibility.Visible;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => SafeClose();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SafeClose();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e) => SafeClose();

    public void SafeClose()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        Close();
    }
}
