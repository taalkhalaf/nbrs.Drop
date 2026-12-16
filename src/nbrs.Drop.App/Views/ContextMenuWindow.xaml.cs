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

    private static readonly EnumerationOptions SafeTopDirectoryOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
    };

    private readonly HoldShelfService _holdShelf;
    private readonly UndoService _undoService;
    private readonly Action<DroppedContext, bool> _onOpenPdfSplit;
    private readonly Action<IReadOnlyList<string>> _onOpenPdfMerge;
    private readonly Action<IReadOnlyList<string>> _onOpenBatchRename;
    private readonly Action<string> _onOpenPdfOrganize;
    private readonly Action<string> _onOpenPdfSecurity;
    private readonly Action<string> _onOpenPdfWatermark;
    private readonly Action<IReadOnlyList<string>> _onOpenImageScan;
    private readonly Action<string> _onOpenDuplicateClean;
    private readonly Action<string> _onOpenQuickLook;
    private readonly Action _onOpenSettings;
    private readonly Action<string> _onOpenImageCrop;
    private readonly Action<string> _onOpenImageBlur;
    private readonly Action<IReadOnlyList<string>> _onOpenImageWatermark;
    private readonly Action<string> _onOpenSignPdf;
    private readonly Action<string> _onOpenPdfCrop;
    private readonly Action<string> _onOpenPdfRedact;
    private readonly Action<string, string> _onOpenPdfCompare;
    private readonly Action<IReadOnlyList<string>, bool> _onOpenOcr;
    private readonly Action<string, string?> _onReadyToDrag;
    private readonly Action _onDismissReady;

    private DroppedContext _context;
    private string? _readyOutputPath;
    private string? _lastExportFolder;
    private string? _lastShareUrl;
    private bool _isClosing;
    private bool _isBusy;
    private Rect _lastIconBounds;
    private bool _lastIsDockedRight;
    private Point _shelfDragStart;
    private ShelfDisplayItem? _shelfDraggedItem;

    public ContextMenuWindow(
        DroppedContext context,
        HoldShelfService holdShelf,
        UndoService undoService,
        string? readyOutputPath,
        string? readySavingsSummary,
        Action<DroppedContext, bool> onOpenPdfSplit,
        Action<IReadOnlyList<string>> onOpenPdfMerge,
        Action<IReadOnlyList<string>> onOpenBatchRename,
        Action<string> onOpenPdfOrganize,
        Action<string> onOpenPdfSecurity,
        Action<string> onOpenPdfWatermark,
        Action<IReadOnlyList<string>> onOpenImageScan,
        Action<string> onOpenDuplicateClean,
        Action<string> onOpenQuickLook,
        Action onOpenSettings,
        Action<string> onOpenImageCrop,
        Action<string> onOpenImageBlur,
        Action<IReadOnlyList<string>> onOpenImageWatermark,
        Action<string> onOpenSignPdf,
        Action<string> onOpenPdfCrop,
        Action<string> onOpenPdfRedact,
        Action<string, string> onOpenPdfCompare,
        Action<IReadOnlyList<string>, bool> onOpenOcr,
        Action<string, string?> onReadyToDrag,
        Action onDismissReady)
    {
        InitializeComponent();
        _holdShelf = holdShelf;
        _undoService = undoService;
        _onOpenPdfSplit = onOpenPdfSplit;
        _onOpenPdfMerge = onOpenPdfMerge;
        _onOpenBatchRename = onOpenBatchRename;
        _onOpenPdfOrganize = onOpenPdfOrganize;
        _onOpenPdfSecurity = onOpenPdfSecurity;
        _onOpenPdfWatermark = onOpenPdfWatermark;
        _onOpenImageScan = onOpenImageScan;
        _onOpenDuplicateClean = onOpenDuplicateClean;
        _onOpenQuickLook = onOpenQuickLook;
        _onOpenSettings = onOpenSettings;
        _onOpenImageCrop = onOpenImageCrop;
        _onOpenImageBlur = onOpenImageBlur;
        _onOpenImageWatermark = onOpenImageWatermark;
        _onOpenSignPdf = onOpenSignPdf;
        _onOpenPdfCrop = onOpenPdfCrop;
        _onOpenPdfRedact = onOpenPdfRedact;
        _onOpenPdfCompare = onOpenPdfCompare;
        _onOpenOcr = onOpenOcr;
        _onReadyToDrag = onReadyToDrag;
        _onDismissReady = onDismissReady;
        _context = context;

        UpdateContext(context, readyOutputPath, readySavingsSummary);
        AutoZipToggle.IsChecked = SettingsService.Current.Processing.AutoZipOutput;
        MenuVersionText.Text = $"الإصدار v{UpdateService.GetCurrentVersionDisplay()}";
    }

    public void UpdateContext(DroppedContext context, string? readyOutputPath, string? readySavingsSummary = null)
    {
        _context = context;
        _readyOutputPath = readyOutputPath;
        FileNameText.Text = string.IsNullOrWhiteSpace(context.DisplayName) ? "nbrs.Drop" : context.DisplayName;
        KindBadgeText.Text = context.BadgeLabel;

        var hasRealFiles = context.FilePaths.Count > 0 && context.FilePaths.Any(p => File.Exists(p) || Directory.Exists(p));

        // Collapse any expanded submenus and always collapse "More Options" on menu refresh
        CompressSubmenu.Visibility = Visibility.Collapsed;
        RotatePdfSubmenu.Visibility = Visibility.Collapsed;
        ImagesSubmenu.Visibility = Visibility.Collapsed;
        ConvertImageSubmenu.Visibility = Visibility.Collapsed;
        CompressImageSubmenu.Visibility = Visibility.Collapsed;
        RotateImageSubmenu.Visibility = Visibility.Collapsed;
        ResizeImageSubmenu.Visibility = Visibility.Collapsed;
        CustomResizePanel.Visibility = Visibility.Collapsed;
        FolderZipSubmenu.Visibility = Visibility.Collapsed;
        FolderZipPasswordPanel.Visibility = Visibility.Collapsed;
        FolderSortSubmenu.Visibility = Visibility.Collapsed;
        MoreOptionsPanel.Visibility = Visibility.Collapsed;
        MoreOptionsChevron.Symbol = Wpf.Ui.Controls.SymbolRegular.ChevronDown16;

        // Ready-to-drag banner
        if (!string.IsNullOrEmpty(readyOutputPath) && File.Exists(readyOutputPath))
        {
            ReadyOutputFileText.Text = Path.GetFileName(readyOutputPath);
            if (!string.IsNullOrWhiteSpace(readySavingsSummary))
            {
                ReadySavingsText.Text = readySavingsSummary;
                ReadySavingsText.Visibility = Visibility.Visible;
            }
            else
            {
                ReadySavingsText.Visibility = Visibility.Collapsed;
            }
            ReadyOutputBanner.Visibility = Visibility.Visible;
        }
        else
        {
            ReadyOutputBanner.Visibility = Visibility.Collapsed;
        }

        // Reset all primary panels
        EmptyPasteClipboardButton.Visibility = Visibility.Collapsed;
        SinglePdfPanel.Visibility = Visibility.Collapsed;
        ImagesPanel.Visibility = Visibility.Collapsed;
        FolderPanel.Visibility = Visibility.Collapsed;
        MultiFilePanel.Visibility = Visibility.Collapsed;
        ComparePdfsButton.Visibility = Visibility.Collapsed;
        PreviewNoticeBorder.Visibility = Visibility.Collapsed;

        // Show Auto-ZIP toggle ONLY when the displayed menu contains an action that supports it
        AutoZipToggle.Visibility = context.SupportsAutoZip ? Visibility.Visible : Visibility.Collapsed;

        // Switch primary menu by classified payload
        switch (context.Kind)
        {
            case DroppedItemKind.SinglePdf:
                SubtitleText.Text = "ملف PDF واحد • أدوات PDF المباشرة";
                SinglePdfPanel.Visibility = Visibility.Visible;
                break;

            case DroppedItemKind.MultiplePdfs:
                SubtitleText.Text = $"{context.FilePaths.Count} ملفات PDF • دمج وضغط وتسمية";
                MultiFilePanel.Visibility = Visibility.Visible;
                InstantMergeTitleText.Text = "دمج فوري في PDF واحد";
                InstantMergeSubtitleText.Text = "بالترتيب الحالي عبر QPDF";
                InstantMergeButton.Visibility = Visibility.Visible;
                ReorderMergeButton.Visibility = Visibility.Visible;
                ComparePdfsButton.Visibility = context.FilePaths.Count == 2 ? Visibility.Visible : Visibility.Collapsed;
                break;

            case DroppedItemKind.Images:
                SubtitleText.Text = context.FilePaths.Count > 1
                    ? $"{context.FilePaths.Count} صور محددة • أدوات الصور"
                    : "صورة واحدة • أدوات الصور";
                ImagesPanel.Visibility = Visibility.Visible;
                CropImageButton.Visibility = context.FilePaths.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
                break;

            case DroppedItemKind.Folder:
                SubtitleText.Text = "أدوات إدارة وتنظيف المجلد";
                FolderPanel.Visibility = Visibility.Visible;
                MergeFolderPdfButton.Visibility = Visibility.Collapsed;
                var folderPath = context.FilePaths.FirstOrDefault() ?? string.Empty;
                _ = CheckFolderMediaAsync(folderPath);
                break;

            case DroppedItemKind.MixedImagesAndPdf:
                SubtitleText.Text = $"{context.FilePaths.Count} ملفات (صور + PDF)";
                MultiFilePanel.Visibility = Visibility.Visible;
                InstantMergeTitleText.Text = "دمج في PDF واحد";
                InstantMergeSubtitleText.Text = "دمج الصور وملفات الـ PDF معاً";
                InstantMergeButton.Visibility = Visibility.Visible;
                ReorderMergeButton.Visibility = Visibility.Collapsed;
                break;

            case DroppedItemKind.GenericFile:
                SubtitleText.Text = "ملف عام • خيارات الضغط والتسمية";
                MultiFilePanel.Visibility = Visibility.Visible;
                InstantMergeButton.Visibility = Visibility.Collapsed;
                ReorderMergeButton.Visibility = Visibility.Collapsed;
                break;

            case DroppedItemKind.MultipleFiles when hasRealFiles:
                SubtitleText.Text = $"{context.FilePaths.Count} عناصر محددة • خيارات مشتركة";
                MultiFilePanel.Visibility = Visibility.Visible;
                var canMergeAllPdf = context.AllPdfs;
                var canMergeMixed = context.HasImagesAndPdfs;
                InstantMergeTitleText.Text = canMergeAllPdf ? "دمج فوري في PDF واحد" : "دمج في PDF واحد";
                InstantMergeSubtitleText.Text = canMergeAllPdf ? "بالترتيب الحالي عبر QPDF" : "دمج الصور وملفات الـ PDF معاً";
                InstantMergeButton.Visibility = (canMergeAllPdf || canMergeMixed) ? Visibility.Visible : Visibility.Collapsed;
                ReorderMergeButton.Visibility = canMergeAllPdf ? Visibility.Visible : Visibility.Collapsed;
                break;

            default:
                SubtitleText.Text = "اسحب ملفاً أو مجلداً للأيقونة أو الصق صورة بـ Ctrl+V";
                EmptyPasteClipboardButton.Visibility = Visibility.Visible;
                break;
        }

        // Configure "More Options" secondary actions without duplicating primary actions
        var zipInPrimary = context.Kind is DroppedItemKind.MultiplePdfs
            or DroppedItemKind.Folder
            or DroppedItemKind.MixedImagesAndPdf
            or DroppedItemKind.GenericFile
            or DroppedItemKind.MultipleFiles;

        var renameInPrimary = context.Kind is DroppedItemKind.MultiplePdfs
            or DroppedItemKind.MixedImagesAndPdf
            or DroppedItemKind.GenericFile
            or DroppedItemKind.MultipleFiles;

        MorePdfCropButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.SinglePdf ? Visibility.Visible : Visibility.Collapsed;
        MorePdfRedactButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.SinglePdf ? Visibility.Visible : Visibility.Collapsed;
        MorePdfRepairButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.SinglePdf ? Visibility.Visible : Visibility.Collapsed;
        MoreImageWatermarkButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.Images ? Visibility.Visible : Visibility.Collapsed;
        EditImagePrimaryButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.Images && context.FilePaths.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
        MoreImageOcrButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.Images ? Visibility.Visible : Visibility.Collapsed;

        MoreZipSingleFileButton.Visibility = hasRealFiles && !zipInPrimary ? Visibility.Visible : Visibility.Collapsed;
        MoreRenameSingleFileButton.Visibility = hasRealFiles && !renameInPrimary && context.Kind != DroppedItemKind.Folder
            ? Visibility.Visible
            : Visibility.Collapsed;
        MoreRenameFolderFilesButton.Visibility = hasRealFiles && context.Kind == DroppedItemKind.Folder
            ? Visibility.Visible
            : Visibility.Collapsed;
        AddToShelfButton.Visibility = hasRealFiles ? Visibility.Visible : Visibility.Collapsed;
        MorePasteClipboardButton.Visibility = hasRealFiles ? Visibility.Visible : Visibility.Collapsed;
        CloudUploadButton.Visibility = hasRealFiles && SettingsService.Current.Supabase.IsConfigured
            ? Visibility.Visible
            : Visibility.Collapsed;
        OpenContainingFolderButton.Visibility = hasRealFiles ? Visibility.Visible : Visibility.Collapsed;

        MoreOptionsButton.Visibility = hasRealFiles ? Visibility.Visible : Visibility.Collapsed;

        RefreshHoldShelfSection();
        RefreshAllSeparators();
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

        ShelfCloudUploadBtn.Visibility = _holdShelf.HasItems && SettingsService.Current.Supabase.IsConfigured
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public void PositionBesideIcon(Rect iconBounds, bool isDockedRight)
    {
        _lastIconBounds = iconBounds;
        _lastIsDockedRight = isDockedRight;
        UpdateLayout();

        var iconCenter = new Point(iconBounds.Left + (iconBounds.Width / 2), iconBounds.Top + (iconBounds.Height / 2));
        var workArea = Win32Helper.GetMonitorWorkAreaForDipPoint(iconCenter, this);
        var menuWidth = ActualWidth > 0 ? ActualWidth : 342;
        var menuHeight = ActualHeight > 0 ? ActualHeight : 460;

        var targetLeft = isDockedRight
            ? iconBounds.Left - menuWidth + 8
            : iconBounds.Right - 8;

        var targetTop = iconBounds.Top + (iconBounds.Height / 2) - (menuHeight / 2);

        Left = Math.Clamp(targetLeft, workArea.Left + 8, Math.Max(workArea.Left + 8, workArea.Right - menuWidth - 8));
        Top = Math.Clamp(targetTop, workArea.Top + 8, Math.Max(workArea.Top + 8, workArea.Bottom - menuHeight - 8));

        MenuSlideTransform.X = isDockedRight ? 14 : -14;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded && _lastIconBounds.Width > 0)
        {
            PositionBesideIcon(_lastIconBounds, _lastIsDockedRight);
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Win32Helper.HideFromAltTab(this);
        if (_lastIconBounds.Width > 0)
        {
            PositionBesideIcon(_lastIconBounds, _lastIsDockedRight);
        }
        PlayEntranceAnimation();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        MenuRootStack.IsEnabled = !busy;
    }

    private void PlayEntranceAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        MenuCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        MenuSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(MenuSlideTransform.X, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    private void ToggleMoreOptions_Click(object sender, RoutedEventArgs e)
    {
        var expanding = MoreOptionsPanel.Visibility != Visibility.Visible;
        MoreOptionsPanel.Visibility = expanding ? Visibility.Visible : Visibility.Collapsed;
        MoreOptionsChevron.Symbol = expanding
            ? Wpf.Ui.Controls.SymbolRegular.ChevronUp16
            : Wpf.Ui.Controls.SymbolRegular.ChevronDown16;
        RefreshAllSeparators();
    }

    private void OpenContainingFolder_Click(object sender, RoutedEventArgs e)
    {
        var first = _context.FilePaths.FirstOrDefault(p => File.Exists(p) || Directory.Exists(p));
        if (string.IsNullOrEmpty(first))
        {
            return;
        }

        if (File.Exists(first) || Directory.Exists(first))
        {
            Process.Start("explorer.exe", $"/select,\"{first}\"");
        }
        SafeClose();
    }

    private void RefreshAllSeparators()
    {
        UpdateSeparatorsInPanel(MenuRootStack);
        UpdateSeparatorsInPanel(SinglePdfPanel);
        UpdateSeparatorsInPanel(ImagesPanel);
        UpdateSeparatorsInPanel(FolderPanel);
        UpdateSeparatorsInPanel(MultiFilePanel);
        UpdateSeparatorsInPanel(MoreOptionsPanel);
    }

    private static void UpdateSeparatorsInPanel(Panel panel)
    {
        var children = panel.Children.Cast<UIElement>().ToList();
        var visibleItemsAfter = new bool[children.Count];
        var seenContentAfter = false;

        for (var i = children.Count - 1; i >= 0; i--)
        {
            visibleItemsAfter[i] = seenContentAfter;
            if (children[i] is not Separator && children[i].Visibility == Visibility.Visible)
            {
                seenContentAfter = true;
            }
        }

        var seenContentBefore = false;
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is Separator sep)
            {
                var show = seenContentBefore && visibleItemsAfter[i];
                sep.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show)
                {
                    seenContentBefore = false; // Prevent consecutive visible separators
                }
            }
            else if (children[i].Visibility == Visibility.Visible)
            {
                seenContentBefore = true;
            }
        }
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
        if (_isBusy || _isClosing) return;
        var autoZip = AutoZipToggle.IsChecked == true;
        _isClosing = true;
        Close();
        _onOpenPdfSplit(_context, autoZip);
    }

    private async void InstantMerge_Click(object sender, RoutedEventArgs e) =>
        await RunMergeAsync(_context.FilePaths.ToList());

    private async void ShelfMerge_Click(object sender, RoutedEventArgs e) =>
        await RunMergeAsync(_holdShelf.Items.ToList());

    private void ReorderMerge_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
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
        if (_isBusy || _isClosing) return;
        _isClosing = true;
        Close();
        _onOpenBatchRename(_context.FilePaths.ToList());
    }

    private void ShelfRename_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        _isClosing = true;
        Close();
        _onOpenBatchRename(_holdShelf.Items.ToList());
    }

    private async Task RunMergeAsync(List<string> files)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            ShowNotice("جارٍ دمج ملفات الـ PDF عبر QPDF...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await worker.MergePdfsAsync(files);

            _onReadyToDrag(outputPath, null);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"تعذر الدمج: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RunZipAsync(List<string> files)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            ShowNotice("جارٍ ضغط الملفات في أرشيف ZIP...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var zipPath = await worker.CreateZipAsync(files);

            _onReadyToDrag(zipPath, null);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"تعذر الضغط: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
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

    private void ShelfItemsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _shelfDragStart = e.GetPosition(null);
        _shelfDraggedItem = FindShelfItemFromPoint(e.OriginalSource as DependencyObject);
    }

    private void ShelfItemsList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _shelfDraggedItem is null)
        {
            return;
        }

        // Only start drag-reorder when dragging from the left handle or item text (not buttons)
        if (e.OriginalSource is DependencyObject dep && FindParentButton(dep) is not null)
        {
            return;
        }

        var diff = _shelfDragStart - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            DragDrop.DoDragDrop(ShelfItemsList, _shelfDraggedItem, DragDropEffects.Move);
            _shelfDraggedItem = null;
        }
    }

    private void ShelfItemsList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ShelfDisplayItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void ShelfItemsList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(ShelfDisplayItem)) is not ShelfDisplayItem source)
        {
            return;
        }

        var target = FindShelfItemFromPoint(e.OriginalSource as DependencyObject);
        if (target is null || ReferenceEquals(source, target))
        {
            return;
        }

        var oldIdx = _holdShelf.Items.IndexOf(source.FullPath);
        var newIdx = _holdShelf.Items.IndexOf(target.FullPath);
        if (oldIdx >= 0 && newIdx >= 0)
        {
            _holdShelf.MoveItem(oldIdx, newIdx);
            RefreshHoldShelfSection();
        }
    }

    private async Task CheckFolderMediaAsync(string folderPath)
    {
        if (!Directory.Exists(folderPath)) return;
        var hasMedia = await Task.Run(() =>
        {
            try
            {
                if ((File.GetAttributes(folderPath) & FileAttributes.ReparsePoint) != 0)
                {
                    return false;
                }

                return Directory.EnumerateFiles(folderPath, "*", SafeTopDirectoryOptions)
                    .Any(f => IsPdfOrImageFile(Path.GetExtension(f)));
            }
            catch
            {
                return false;
            }
        });

        if (IsVisible && string.Equals(_context.FilePaths.FirstOrDefault(), folderPath, StringComparison.OrdinalIgnoreCase))
        {
            MergeFolderPdfButton.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
            RefreshAllSeparators();
        }
    }

    public void EndChildPreview() { }

    private void ShelfItemsList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && ShelfItemsList.SelectedItem is ShelfDisplayItem item)
        {
            e.Handled = true;
            _onOpenQuickLook(item.FullPath);
        }
    }

    private void QuickLookShelfItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path)
        {
            _onOpenQuickLook(path);
        }
    }

    private static ShelfDisplayItem? FindShelfItemFromPoint(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ListBoxItem lbi && lbi.DataContext is ShelfDisplayItem item) return item;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static Button? FindParentButton(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is Button b) return b;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void PasteClipboardImage_Click(object sender, RoutedEventArgs e) => TryPasteClipboardImage();

    private void TryPasteClipboardImage()
    {
        var tempPath = ClipboardHelper.TrySaveClipboardImage();
        if (tempPath is null)
        {
            ShowNotice("لا توجد صورة في الحافظة حالياً.");
            return;
        }

        _holdShelf.AddItems(new[] { tempPath });
        var ctx = Core.Classification.FileContextClassifier.Classify(_holdShelf.Items.ToList());
        UpdateContext(ctx, _readyOutputPath);
        ShowNotice("تمت إضافة صورة الحافظة إلى السلة المؤقتة.");
    }

    private async void CompressLevel_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        var level = (sender as FrameworkElement)?.Tag?.ToString() ?? "Medium";
        var beforeSize = new FileInfo(pdfPath).Length;

        try
        {
            SetBusy(true);
            ShowNotice("جارٍ ضغط ملف الـ PDF عبر QPDF...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await worker.CompressPdfAsync(pdfPath, level);
            var afterSize = new FileInfo(outputPath).Length;
            var savings = FormatSavingsReport(beforeSize, afterSize);

            _onReadyToDrag(outputPath, savings);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"حدث خطأ: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ExportImages_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        var format = (sender as FrameworkElement)?.Tag?.ToString() ?? "jpg";
        var autoZip = AutoZipToggle.IsChecked == true;
        var deleteInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        var beforeBytes = new FileInfo(pdfPath).Length;

        try
        {
            SetBusy(true);
            ShowNotice($"جارٍ تصدير الصفحات كـ {format.ToUpperInvariant()}...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var (outDir, zipPath, files) = await worker.ExportPdfToImagesAsync(pdfPath, format, autoZip, deleteInt);

            if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath))
            {
                var savings = FormatSavingsReport(beforeBytes, new FileInfo(zipPath).Length);
                _onReadyToDrag(zipPath, savings);
                SafeClose();
                return;
            }

            _lastExportFolder = outDir;
            PreviewNoticeText.Text = $"تم تصدير {files.Count} صور بنجاح.";
            OpenExportFolderButton.Content = "فتح مجلد الصور";
            OpenExportFolderButton.Visibility = Visibility.Visible;
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل التصدير: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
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
        if (_isBusy || _isClosing) return;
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
        if (_isBusy || _isClosing) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfSecurity(pdfPath);
    }

    private void WatermarkPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfWatermark(pdfPath);
    }

    private void ToggleRotatePdfSubmenu_Click(object sender, RoutedEventArgs e)
    {
        RotatePdfSubmenu.Visibility = RotatePdfSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void RotatePdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        var deg = int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out var d) ? d : 90;
        await RunSinglePdfWorkerAsync($"جارٍ تدوير صفحات الـ PDF ({deg}°)...", w => w.RotatePdfAsync(pdfPath, deg));
    }

    private void SignPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenSignPdf(pdfPath);
    }

    private void OcrPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenOcr(new[] { pdfPath }, true);
    }

    private void CropPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfCrop(pdfPath);
    }

    private void RedactPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        _isClosing = true;
        Close();
        _onOpenPdfRedact(pdfPath);
    }

    private async void RepairPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!TryGetRealPdfPath(out var pdfPath)) return;
        await RunSinglePdfWorkerAsync("جارٍ إصلاح بنية ملف الـ PDF...", w => w.RepairPdfAsync(pdfPath));
    }

    private void ComparePdfs_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing || _context.FilePaths.Count < 2) return;
        _isClosing = true;
        Close();
        _onOpenPdfCompare(_context.FilePaths[0], _context.FilePaths[1]);
    }

    private void ToggleCompressImageSubmenu_Click(object sender, RoutedEventArgs e)
    {
        CompressImageSubmenu.Visibility = CompressImageSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ToggleRotateImageSubmenu_Click(object sender, RoutedEventArgs e)
    {
        RotateImageSubmenu.Visibility = RotateImageSubmenu.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void CompressImage_Click(object sender, RoutedEventArgs e)
    {
        var level = (sender as FrameworkElement)?.Tag?.ToString() ?? "Medium";
        var autoZip = AutoZipToggle.IsChecked == true;
        var delInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        await RunResizeWithSavingsAsync($"جارٍ ضغط الصور ({level})...", w => w.CompressImagesAsync(_context.FilePaths.ToList(), level, autoZip, delInt));
    }

    private async void RotateImage_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag?.ToString() ?? "90";
        var deg = int.TryParse(tag, out var d) ? d : 0;
        var flip = tag is "FlipH" or "FlipV" ? tag : null;
        var autoZip = AutoZipToggle.IsChecked == true;
        var delInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        await RunImageBatchWorkerAsync("جارٍ تدوير الصور...", w => w.RotateImagesAsync(_context.FilePaths.ToList(), deg, flip, autoZip, delInt));
    }

    private void CropImage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing || _context.FilePaths.Count == 0) return;
        _isClosing = true;
        Close();
        _onOpenImageCrop(_context.FilePaths[0]);
    }

    private void BlurImage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing || _context.FilePaths.Count == 0) return;
        _isClosing = true;
        Close();
        _onOpenImageBlur(_context.FilePaths[0]);
    }

    private void WatermarkImages_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing || _context.FilePaths.Count == 0) return;
        _isClosing = true;
        Close();
        _onOpenImageWatermark(_context.FilePaths.ToList());
    }

    private void OcrImages_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing || _context.FilePaths.Count == 0) return;
        _isClosing = true;
        Close();
        _onOpenOcr(_context.FilePaths.ToList(), false);
    }

    private async Task RunSinglePdfWorkerAsync(string status, Func<PdfWorkerClient, Task<string>> action)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            ShowNotice(status);
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var outputPath = await action(worker);
            _onReadyToDrag(outputPath, null);
            SafeClose();
        }
        catch (Exception ex)
        {
            ShowNotice($"حدث خطأ: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ScanToPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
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
        var q = SettingsService.Current.Processing.ImageQuality;
        var autoZip = AutoZipToggle.IsChecked == true;
        var delInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        await RunImageBatchWorkerAsync($"جارٍ التحويل إلى {format.ToUpperInvariant()}...", w => w.ConvertImagesAsync(_context.FilePaths.ToList(), format, q, autoZip, delInt));
    }

    private async void ResizeImagePreset_Click(object sender, RoutedEventArgs e)
    {
        var mode = (sender as FrameworkElement)?.Tag?.ToString() ?? "50%";
        var q = SettingsService.Current.Processing.ImageQuality;
        var autoZip = AutoZipToggle.IsChecked == true;
        var delInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        await RunResizeWithSavingsAsync($"جارٍ تغيير الأبعاد ({mode})...", w => w.ResizeImagesAsync(_context.FilePaths.ToList(), mode, 0, 0, q, autoZip, delInt));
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

        var q = SettingsService.Current.Processing.ImageQuality;
        var autoZip = AutoZipToggle.IsChecked == true;
        var delInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        await RunResizeWithSavingsAsync("جارٍ تغيير الأبعاد...", w => w.ResizeImagesAsync(_context.FilePaths.ToList(), "Custom", wVal, hVal, q, autoZip, delInt));
    }

    private async Task RunResizeWithSavingsAsync(string status, Func<PdfWorkerClient, Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)>> action)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            var beforeBytes = _context.FilePaths.Where(File.Exists).Sum(p => new FileInfo(p).Length);
            ShowNotice(status);
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var (zipPath, outputs) = await action(worker);

            if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath))
            {
                var zipSavings = FormatSavingsReport(beforeBytes, new FileInfo(zipPath).Length);
                _onReadyToDrag(zipPath, zipSavings);
                SafeClose();
                return;
            }

            var afterBytes = outputs.Where(File.Exists).Sum(p => new FileInfo(p).Length);
            var savings = FormatSavingsReport(beforeBytes, afterBytes);

            if (outputs.Count == 1)
            {
                _onReadyToDrag(outputs[0], savings);
                SafeClose();
            }
            else if (outputs.Count > 1)
            {
                _lastExportFolder = Path.GetDirectoryName(outputs[0]);
                PreviewNoticeText.Text = $"تمت معالجة {outputs.Count} صور.\n{savings}";
                OpenExportFolderButton.Content = "فتح المجلد";
                OpenExportFolderButton.Visibility = Visibility.Visible;
                UndoButton.Visibility = Visibility.Collapsed;
                PreviewNoticeBorder.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            ShowNotice($"حدث خطأ: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static string FormatSavingsReport(long beforeBytes, long afterBytes)
    {
        var pct = beforeBytes > 0
            ? Math.Max(0, (int)Math.Round((1.0 - ((double)afterBytes / beforeBytes)) * 100))
            : 0;
        return $"{FormatSize(beforeBytes)} ← {FormatSize(afterBytes)} — توفير {pct}%";
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / (1024.0 * 1024.0):F1} MB"
            : $"{Math.Max(1, bytes / 1024.0):F0} KB";

    private async void StripExif_Click(object sender, RoutedEventArgs e)
    {
        var autoZip = AutoZipToggle.IsChecked == true;
        var delInt = SettingsService.Current.Processing.DeleteIntermediateFilesOnAutoZip;
        await RunImageBatchWorkerAsync("جارٍ مسح البيانات الوصفية (EXIF)...", w => w.StripExifAsync(_context.FilePaths.ToList(), autoZip, delInt));
    }

    private async void ImagesToPdf_Click(object sender, RoutedEventArgs e)
    {
        await RunSinglePdfWorkerAsync("جارٍ دمج الصور في ملف PDF...", w => w.ImagesToPdfAsync(_context.FilePaths.ToList()));
    }

    private async Task RunImageBatchWorkerAsync(string status, Func<PdfWorkerClient, Task<(string? ZipPath, IReadOnlyList<string> OutputFiles)>> action)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            var beforeBytes = _context.FilePaths.Where(File.Exists).Sum(p => new FileInfo(p).Length);
            ShowNotice(status);
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var (zipPath, outputs) = await action(worker);

            if (!string.IsNullOrEmpty(zipPath) && File.Exists(zipPath))
            {
                var savings = FormatSavingsReport(beforeBytes, new FileInfo(zipPath).Length);
                _onReadyToDrag(zipPath, savings);
                SafeClose();
                return;
            }

            if (outputs.Count == 1)
            {
                _onReadyToDrag(outputs[0], null);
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
            else
            {
                ShowNotice("لم يتم إنتاج أي ملفات.");
            }
        }
        catch (Exception ex)
        {
            ShowNotice($"حدث خطأ: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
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
        if (_isBusy) return;
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        var mode = (sender as FrameworkElement)?.Tag?.ToString() ?? "Type";
        try
        {
            SetBusy(true);
            ShowNotice("جارٍ تصنيف وترتيب ملفات المجلد...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var moves = await worker.SortFolderAsync(folder, mode);
            _undoService.Record("التصنيف التلقائي", moves, folder);

            _lastExportFolder = folder;
            PreviewNoticeText.Text = $"تم فرز {moves.Count} ملفات داخل المجلد بنجاح.";
            OpenExportFolderButton.Content = "فتح المجلد";
            OpenExportFolderButton.Visibility = Visibility.Visible;
            UndoButton.Visibility = _undoService.CanUndo ? Visibility.Visible : Visibility.Collapsed;
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (WorkerOperationException wex) when (wex.MovedFiles.Count > 0)
        {
            _undoService.Record("التصنيف التلقائي", wex.MovedFiles, folder);
            _lastExportFolder = folder;
            ShowUndoNotice($"توقف التصنيف بعد نقل {wex.MovedFiles.Count} ملفات ({wex.Message}) — يمكنك التراجع.");
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل التصنيف: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void MergeFolderPdf_Click(object sender, RoutedEventArgs e)
    {
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        await RunSinglePdfWorkerAsync("جارٍ دمج محتويات المجلد في PDF...", w => w.MergeFolderToPdfAsync(folder));
    }

    private async void RenameFolderFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        if (!Directory.Exists(folder)) return;

        List<string> files;
        try
        {
            SetBusy(true);
            files = await Task.Run(() =>
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0
                    ? new List<string>()
                    : Directory.EnumerateFiles(folder, "*", SafeTopDirectoryOptions).ToList());
        }
        finally
        {
            SetBusy(false);
        }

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
        if (_isBusy) return;
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        try
        {
            SetBusy(true);
            ShowNotice("جارٍ تسطيح المجلد وحذف الفارغة...");
            await using var worker = new PdfWorkerClient();
            worker.Start();
            var moves = await worker.FlattenFolderAsync(folder);
            _undoService.Record("تسطيح المجلد", moves, folder);

            _lastExportFolder = folder;
            PreviewNoticeText.Text = $"تم إخراج {moves.Count} ملفات إلى المجلد الرئيسي وتنظيف المجلدات الفارغة.";
            OpenExportFolderButton.Content = "فتح المجلد";
            OpenExportFolderButton.Visibility = Visibility.Visible;
            UndoButton.Visibility = _undoService.CanUndo ? Visibility.Visible : Visibility.Collapsed;
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (WorkerOperationException wex) when (wex.MovedFiles.Count > 0)
        {
            _undoService.Record("تسطيح المجلد", wex.MovedFiles, folder);
            _lastExportFolder = folder;
            ShowUndoNotice($"توقف التسطيح بعد نقل {wex.MovedFiles.Count} ملفات ({wex.Message}) — يمكنك التراجع.");
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل التسطيح: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void CleanDuplicates_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        var folder = _context.FilePaths.FirstOrDefault() ?? string.Empty;
        if (!Directory.Exists(folder)) return;

        _isClosing = true;
        Close();
        _onOpenDuplicateClean(folder);
    }

    public void ShowUndoNotice(string message)
    {
        OpenExportFolderButton.Visibility = Visibility.Collapsed;
        UndoButton.Visibility = _undoService.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        PreviewNoticeText.Text = message;
        PreviewNoticeBorder.Visibility = Visibility.Visible;
    }

    private async void UndoLast_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            SetBusy(true);
            var restored = await Task.Run(() => _undoService.UndoLast());
            UndoButton.Visibility = Visibility.Collapsed;
            PreviewNoticeText.Text = restored > 0
                ? $"تم التراجع وإرجاع {restored} ملفات إلى وضعها الأصلي."
                : "لا توجد تغييرات للتراجع عنها.";
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _isClosing) return;
        _isClosing = true;
        Close();
        _onOpenSettings();
    }

    private async void CloudUploadContext_Click(object sender, RoutedEventArgs e) =>
        await UploadToCloudAsync(_context.FilePaths.ToList());

    private async void ShelfCloudUpload_Click(object sender, RoutedEventArgs e) =>
        await UploadToCloudAsync(_holdShelf.Items.ToList());

    private async Task UploadToCloudAsync(List<string> paths)
    {
        if (paths.Count == 0 || _isBusy) return;

        string? tempZip = null;
        try
        {
            SetBusy(true);
            ShowNotice("جارٍ الرفع إلى Supabase Storage...");
            string fileToUpload;

            if (paths.Count == 1 && File.Exists(paths[0]))
            {
                fileToUpload = paths[0];
            }
            else
            {
                var tempDir = Path.Combine(Path.GetTempPath(), "nbrs.Drop");
                Directory.CreateDirectory(tempDir);
                tempZip = Path.Combine(tempDir, $"share_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.zip");

                await using var worker = new PdfWorkerClient();
                worker.Start();
                fileToUpload = await worker.CreateZipAsync(paths, tempZip);
            }

            UploadHistoryItem item;
            try
            {
                item = await SupabaseStorageService.UploadFileAsync(fileToUpload);
            }
            catch (SupabaseLinkGenerationException linkEx)
            {
                _lastShareUrl = null;
                ShowNotice(linkEx.Message);
                return;
            }

            _lastShareUrl = item.ShareUrl;
            var copiedToClipboard = false;
            try
            {
                Clipboard.SetText(item.ShareUrl);
                copiedToClipboard = true;
            }
            catch
            {
                // Separate clipboard lock error from upload success
            }

            OpenExportFolderButton.Visibility = Visibility.Collapsed;
            UndoButton.Visibility = Visibility.Collapsed;
            OpenShareUrlButton.Visibility = Visibility.Visible;
            CopyShareUrlAgainButton.Visibility = Visibility.Visible;
            PreviewNoticeText.Text = copiedToClipboard
                ? $"تم الرفع ونسخ الرابط ({item.ExpiryLabel}) بنجاح."
                : $"تم رفع الملف بنجاح ({item.ExpiryLabel})، لكن تعذر نسخ الرابط للحافظة تلقائياً. اضغط «نسخ الرابط» للمحاولة مجدداً.";
            PreviewNoticeBorder.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ShowNotice($"فشل الرفع: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
            if (tempZip is not null && File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
        }
    }

    private void OpenShareUrl_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastShareUrl) &&
            Uri.TryCreate(_lastShareUrl, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
        }
        SafeClose();
    }

    private void CopyShareUrlAgain_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastShareUrl))
        {
            try
            {
                Clipboard.SetText(_lastShareUrl);
                PreviewNoticeText.Text = "تم نسخ الرابط إلى الحافظة مرة أخرى.";
            }
            catch
            {
                PreviewNoticeText.Text = "تعذر النسخ إلى الحافظة حالياً، يرجى المحاولة مرة أخرى.";
            }
        }
    }

    private void ShowNotice(string message)
    {
        OpenExportFolderButton.Visibility = Visibility.Collapsed;
        UndoButton.Visibility = Visibility.Collapsed;
        OpenShareUrlButton.Visibility = Visibility.Collapsed;
        CopyShareUrlAgainButton.Visibility = Visibility.Collapsed;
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
        else if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            TryPasteClipboardImage();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        // Keep the floating menu open when clicking outside or taking screenshots.
        // The user closes it explicitly via the X button, Esc, or clicking the floating icon again.
    }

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
