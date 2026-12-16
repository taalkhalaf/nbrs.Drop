using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using nbrs.Drop.App.Native;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.Classification;
using nbrs.Drop.Core.Models;
using Wpf.Ui.Controls;

namespace nbrs.Drop.App.Views;

public partial class FloatingIconWindow : Window
{
    private const double EdgeInset = 10;
    private readonly HoldShelfService _holdShelf = new();
    private readonly UndoService _undoService = new();
    private readonly DispatcherTimer _readyTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _visibilityWatchdog = new() { Interval = TimeSpan.FromSeconds(15) };

    private bool _allowExit;

    private bool _isDockedRight = true;
    private bool _isDraggingWindow;
    private bool _hasMovedDuringDrag;
    private Point _dragStartScreen;
    private Point _windowStartPosition;

    private string? _readyOutputPath;
    private string? _readySavingsSummary;
    private ContextMenuWindow? _activeMenu;
    private PdfSplitWindow? _activeSplitWindow;
    private PdfMergeWindow? _activeMergeWindow;
    private BatchRenameWindow? _activeRenameWindow;
    private PdfOrganizeWindow? _activeOrganizeWindow;
    private PdfSecurityWindow? _activeSecurityWindow;
    private PdfWatermarkWindow? _activeWatermarkWindow;
    private ImageScanWindow? _activeImageScanWindow;
    private DuplicateCleanWindow? _activeDuplicateCleanWindow;
    private QuickLookWindow? _activeQuickLookWindow;
    private SettingsWindow? _activeSettingsWindow;
    private ImageCropWindow? _activeImageCropWindow;
    private ImageBlurWindow? _activeImageBlurWindow;
    private ImageWatermarkWindow? _activeImageWatermarkWindow;
    private SignPdfWindow? _activeSignPdfWindow;
    private PdfCropWindow? _activePdfCropWindow;
    private PdfRedactWindow? _activePdfRedactWindow;
    private PdfCompareWindow? _activePdfCompareWindow;
    private OcrResultWindow? _activeOcrWindow;

    public FloatingIconWindow()
    {
        InitializeComponent();
        _readyTimer.Tick += (_, _) => ClearReadyToDragState();
        _visibilityWatchdog.Tick += (_, _) => EnsureOnScreenAndTopmost();
        _holdShelf.Items.CollectionChanged += (_, _) => UpdateShelfBadge();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Win32Helper.HideFromAltTab(this);
        SnapToEdgeImmediate(_isDockedRight);
        ApplyGeneralSettings();
        TrayIcon.Icon = CreateTrayIconImage();
        TrayIcon.TooltipText = $"nbrs.Drop v{UpdateService.GetCurrentVersionDisplay()} — أداة الخلفية";

        SystemEvents.DisplaySettingsChanged += SystemEvents_Changed;
        SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
        _visibilityWatchdog.Start();
    }

    private void SystemEvents_Changed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(EnsureOnScreenAndTopmost);

    private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Dispatcher.BeginInvoke(EnsureOnScreenAndTopmost);
        }
    }

    public void EnsureOnScreenAndTopmost()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (!Topmost)
        {
            Topmost = true;
        }

        if (_isDraggingWindow)
        {
            return;
        }

        var center = new Point(Left + (Width / 2), Top + (Height / 2));
        var workArea = Win32Helper.GetMonitorWorkAreaForDipPoint(center, this);
        var expectedLeft = _isDockedRight
            ? workArea.Right - Width + EdgeInset
            : workArea.Left - EdgeInset;
        var clampedTop = Math.Clamp(Top, workArea.Top + 8, workArea.Bottom - Height - 8);

        if (Math.Abs(Left - expectedLeft) > 4 || Math.Abs(Top - clampedTop) > 4)
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            Left = expectedLeft;
            Top = clampedTop;
        }
    }

    public void RestoreAndEnsureVisible()
    {
        EnsureOnScreenAndTopmost();
        var context = _holdShelf.HasItems
            ? FileContextClassifier.Classify(_holdShelf.Items.ToList())
            : new DroppedContext(DroppedItemKind.Unknown, Array.Empty<string>(), "nbrs.Drop");
        ShowContextMenu(context, activate: true);
    }

    private void ApplyGeneralSettings()
    {
        var general = SettingsService.Current.General;
        _readyTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(general.DragOutDurationSeconds, 5, 60));
        if (_readyOutputPath is null)
        {
            PillBorder.Opacity = Math.Clamp(general.IdleOpacity, 0.5, 1.0);
        }
    }

    private static ImageSource CreateTrayIconImage()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(59, 130, 246)),
            null,
            new RectangleGeometry(new Rect(0, 0, 16, 16), 4, 4)));
        group.Children.Add(new GeometryDrawing(
            Brushes.White,
            null,
            Geometry.Parse("M8,3 L8,11 M5,8 L8,11 L11,8")));

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    private void UpdateShelfBadge()
    {
        if (_holdShelf.Count > 0)
        {
            ShelfCountText.Text = _holdShelf.Count.ToString();
            ShelfBadge.Visibility = Visibility.Visible;
        }
        else
        {
            ShelfBadge.Visibility = Visibility.Collapsed;
        }
    }

    public void EnterReadyToDragState(string outputFilePath) =>
        EnterReadyToDragStateWithSummary(outputFilePath, null);

    public void EnterReadyToDragStateWithSummary(string outputFilePath, string? savingsSummary)
    {
        if (!File.Exists(outputFilePath))
        {
            return;
        }

        _readyOutputPath = outputFilePath;
        _readySavingsSummary = savingsSummary;
        _readyTimer.Stop();
        _readyTimer.Start();

        DropSymbol.Symbol = SymbolRegular.ArrowUpload24;
        DropSymbol.Foreground = new SolidColorBrush(Color.FromRgb(110, 231, 183));
        StatusLabel.Text = "اسحب";
        StatusLabel.Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208));
        ToolTip = string.IsNullOrEmpty(savingsSummary)
            ? $"جاهز للسحب: {Path.GetFileName(outputFilePath)}\nاسحب من الأيقونة لإفلاته في أي مكان، أو انقر باليمين لفتح موقعه."
            : $"جاهز للسحب: {Path.GetFileName(outputFilePath)}\n{savingsSummary}";

        var duration = TimeSpan.FromMilliseconds(200);
        ReadyRing.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, duration));
        PillGlow.Color = Color.FromRgb(52, 211, 153);
        PillGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(24, duration));
        PillGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, new DoubleAnimation(0.75, duration));
    }

    public void ClearReadyToDragState()
    {
        _readyTimer.Stop();
        _readyOutputPath = null;
        _readySavingsSummary = null;

        DropSymbol.Symbol = SymbolRegular.ArrowDownload24;
        DropSymbol.Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253));
        StatusLabel.Text = "Drop";
        StatusLabel.Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175));
        ToolTip = null;

        var duration = TimeSpan.FromMilliseconds(200);
        ReadyRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, duration));
        SetActiveVisualState(false);
    }

    private void SnapToEdgeImmediate(bool dockRight)
    {
        _isDockedRight = dockRight;
        var workArea = Win32Helper.GetMonitorWorkAreaForDipPoint(new Point(Left + (Width / 2), Top + (Height / 2)), this);
        Left = dockRight
            ? workArea.Right - Width + EdgeInset
            : workArea.Left - EdgeInset;
        Top = workArea.Top + (workArea.Height * 0.36);
    }

    private void AnimateSnapToNearestEdge()
    {
        var center = new Point(Left + (Width / 2), Top + (Height / 2));
        var workArea = Win32Helper.GetMonitorWorkAreaForDipPoint(center, this);
        _isDockedRight = center.X >= workArea.Left + (workArea.Width / 2);

        var targetLeft = _isDockedRight
            ? workArea.Right - Width + EdgeInset
            : workArea.Left - EdgeInset;

        var clampedTop = Math.Clamp(Top, workArea.Top + 8, workArea.Bottom - Height - 8);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        BeginAnimation(LeftProperty, new DoubleAnimation(Left, targetLeft, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        BeginAnimation(TopProperty, new DoubleAnimation(Top, clampedTop, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    private void SetActiveVisualState(bool active, bool isDragOver = false)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(180);

        var targetScale = active ? (isDragOver ? 1.15 : 1.08) : 1.0;
        var idleOpacity = Math.Clamp(SettingsService.Current.General.IdleOpacity, 0.5, 1.0);
        var targetOpacity = active ? 1.0 : idleOpacity;
        var targetRingOpacity = isDragOver ? 1.0 : 0.0;

        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = ease });
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = ease });
        PillBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, duration) { EasingFunction = ease });
        ActiveRing.BeginAnimation(OpacityProperty, new DoubleAnimation(targetRingOpacity, duration) { EasingFunction = ease });

        if (_readyOutputPath is not null && !isDragOver)
        {
            return;
        }

        if (isDragOver)
        {
            PillGlow.Color = Color.FromRgb(91, 155, 255);
            PillGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(28, duration));
            PillGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, new DoubleAnimation(0.85, duration));
        }
        else
        {
            PillGlow.Color = Colors.Black;
            PillGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(active ? 20 : 16, duration));
            PillGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, new DoubleAnimation(active ? 0.65 : 0.45, duration));
        }
    }

    private void Icon_MouseEnter(object sender, MouseEventArgs e) => SetActiveVisualState(true);

    private void Icon_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isDraggingWindow)
        {
            SetActiveVisualState(false);
        }
    }

    private void Icon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingWindow = true;
        _hasMovedDuringDrag = false;
        _dragStartScreen = Win32Helper.GetCursorDipPosition(this);
        _windowStartPosition = new Point(Left, Top);
        Mouse.Capture((IInputElement)sender);
    }

    private void Icon_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingWindow)
        {
            return;
        }

        var currentDip = Win32Helper.GetCursorDipPosition(this);
        var deltaX = currentDip.X - _dragStartScreen.X;
        var deltaY = currentDip.Y - _dragStartScreen.Y;

        if (Math.Abs(deltaX) <= 5 && Math.Abs(deltaY) <= 5)
        {
            return;
        }

        // If Ready-to-Drag-Out is active, dragging initiates Windows OLE file Drag-Out!
        if (!string.IsNullOrEmpty(_readyOutputPath) && File.Exists(_readyOutputPath))
        {
            _isDraggingWindow = false;
            Mouse.Capture(null);
            _activeMenu?.SafeClose();

            var dataObject = new DataObject(DataFormats.FileDrop, new[] { _readyOutputPath });
            DragDrop.DoDragDrop(PillBorder, dataObject, DragDropEffects.Copy);
            return;
        }

        _hasMovedDuringDrag = true;
        _activeMenu?.SafeClose();

        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        Left = _windowStartPosition.X + deltaX;
        Top = _windowStartPosition.Y + deltaY;
    }

    private void Icon_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingWindow)
        {
            return;
        }

        _isDraggingWindow = false;
        Mouse.Capture(null);

        if (_hasMovedDuringDrag)
        {
            AnimateSnapToNearestEdge();
        }
        else
        {
            var context = _holdShelf.HasItems
                ? FileContextClassifier.Classify(_holdShelf.Items.ToList())
                : new DroppedContext(DroppedItemKind.Unknown, Array.Empty<string>(), "nbrs.Drop");
            ToggleContextMenu(context, activate: true);
        }
    }

    private void Icon_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isDraggingWindow)
        {
            _isDraggingWindow = false;
            if (_hasMovedDuringDrag)
            {
                AnimateSnapToNearestEdge();
            }
        }
    }

    private void TrayIcon_LeftClick(Wpf.Ui.Tray.Controls.NotifyIcon sender, RoutedEventArgs e)
    {
        RestoreAndEnsureVisible();
    }

    private void ShowFloatingIcon_Click(object sender, RoutedEventArgs e) => EnsureOnScreenAndTopmost();

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;

        SetActiveVisualState(true, isDragOver: true);
        var context = ExtractContext(e.Data);
        ShowContextMenu(context, activate: false);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => SetActiveVisualState(false);

    private void Window_Drop(object sender, DragEventArgs e)
    {
        SetActiveVisualState(false);
        var context = ExtractContext(e.Data);
        ShowContextMenu(context, activate: true);
    }

    private static DroppedContext ExtractContext(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.FileDrop) &&
            data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            return FileContextClassifier.Classify(files);
        }

        return new DroppedContext(DroppedItemKind.Unknown, Array.Empty<string>(), "nbrs.Drop");
    }

    private void ToggleContextMenu(DroppedContext context, bool activate)
    {
        if (_activeMenu is { IsVisible: true })
        {
            _activeMenu.SafeClose();
            _activeMenu = null;
            return;
        }

        ShowContextMenu(context, activate);
    }

    private void ShowContextMenu(DroppedContext context, bool activate)
    {
        if (_activeMenu is { IsVisible: true })
        {
            _activeMenu.UpdateContext(context, _readyOutputPath, _readySavingsSummary);
            _activeMenu.PositionBesideIcon(new Rect(Left, Top, Width, Height), _isDockedRight);
            if (activate)
            {
                _activeMenu.Activate();
            }
            return;
        }

        _activeMenu = new ContextMenuWindow(
            context,
            _holdShelf,
            _undoService,
            _readyOutputPath,
            _readySavingsSummary,
            OpenPdfSplitWindow,
            OpenPdfMergeWindow,
            OpenBatchRenameWindow,
            OpenPdfOrganizeWindow,
            OpenPdfSecurityWindow,
            OpenPdfWatermarkWindow,
            OpenImageScanWindow,
            OpenDuplicateCleanWindow,
            OpenQuickLookWindow,
            OpenSettingsWindow,
            OpenImageCropWindow,
            OpenImageBlurWindow,
            OpenImageWatermarkWindow,
            OpenSignPdfWindow,
            OpenPdfCropWindow,
            OpenPdfRedactWindow,
            OpenPdfCompareWindow,
            OpenOcrWindow,
            EnterReadyToDragStateWithSummary,
            ClearReadyToDragState)
        {
            ShowActivated = activate
        };
        _activeMenu.Closed += (_, _) => _activeMenu = null;
        _activeMenu.PositionBesideIcon(new Rect(Left, Top, Width, Height), _isDockedRight);
        _activeMenu.Show();

        if (activate)
        {
            _activeMenu.Activate();
        }
    }

    private void OpenPdfSplitWindow(DroppedContext context, bool autoZipOutput)
    {
        if (_activeSplitWindow is { IsVisible: true })
        {
            _activeSplitWindow.SetAutoZipOutput(autoZipOutput);
            if (context.FilePaths.Count > 0 && File.Exists(context.FilePaths[0]))
            {
                _ = _activeSplitWindow.LoadPdfAsync(context.FilePaths[0]);
            }
            _activeSplitWindow.Activate();
            return;
        }

        _activeSplitWindow = new PdfSplitWindow(context, autoZipOutput, EnterReadyToDragStateWithSummary);
        _activeSplitWindow.Closed += (_, _) => _activeSplitWindow = null;
        _activeSplitWindow.Show();
        _activeSplitWindow.Activate();
    }

    private void OpenPdfMergeWindow(IReadOnlyList<string> pdfFiles)
    {
        _activeMergeWindow?.Close();
        _activeMergeWindow = new PdfMergeWindow(pdfFiles, EnterReadyToDragState);
        _activeMergeWindow.Closed += (_, _) => _activeMergeWindow = null;
        _activeMergeWindow.Show();
        _activeMergeWindow.Activate();
    }

    private void OpenBatchRenameWindow(IReadOnlyList<string> files)
    {
        _activeRenameWindow?.Close();
        _activeRenameWindow = new BatchRenameWindow(files, _undoService, (msg, moves) =>
        {
            _holdShelf.UpdatePaths(moves);
            var context = _holdShelf.HasItems
                ? FileContextClassifier.Classify(_holdShelf.Items.ToList())
                : new DroppedContext(DroppedItemKind.Unknown, Array.Empty<string>(), "nbrs.Drop");
            ShowContextMenu(context, activate: true);
            _activeMenu?.ShowUndoNotice(msg);
        });
        _activeRenameWindow.Closed += (_, _) => _activeRenameWindow = null;
        _activeRenameWindow.Show();
        _activeRenameWindow.Activate();
    }

    private void OpenPdfOrganizeWindow(string pdfPath)
    {
        _activeOrganizeWindow?.Close();
        _activeOrganizeWindow = new PdfOrganizeWindow(pdfPath, EnterReadyToDragState);
        _activeOrganizeWindow.Closed += (_, _) => _activeOrganizeWindow = null;
        _activeOrganizeWindow.Show();
        _activeOrganizeWindow.Activate();
    }

    private void OpenPdfSecurityWindow(string pdfPath)
    {
        _activeSecurityWindow?.Close();
        _activeSecurityWindow = new PdfSecurityWindow(pdfPath, EnterReadyToDragState);
        _activeSecurityWindow.Closed += (_, _) => _activeSecurityWindow = null;
        _activeSecurityWindow.Show();
        _activeSecurityWindow.Activate();
    }

    private void OpenPdfWatermarkWindow(string pdfPath)
    {
        _activeWatermarkWindow?.Close();
        _activeWatermarkWindow = new PdfWatermarkWindow(pdfPath, EnterReadyToDragState);
        _activeWatermarkWindow.Closed += (_, _) => _activeWatermarkWindow = null;
        _activeWatermarkWindow.Show();
        _activeWatermarkWindow.Activate();
    }

    private void OpenImageScanWindow(IReadOnlyList<string> imagePaths)
    {
        _activeImageScanWindow?.Close();
        _activeImageScanWindow = new ImageScanWindow(imagePaths, EnterReadyToDragState);
        _activeImageScanWindow.Closed += (_, _) => _activeImageScanWindow = null;
        _activeImageScanWindow.Show();
        _activeImageScanWindow.Activate();
    }

    private void OpenDuplicateCleanWindow(string folderPath)
    {
        _activeDuplicateCleanWindow?.Close();
        _activeDuplicateCleanWindow = new DuplicateCleanWindow(folderPath);
        _activeDuplicateCleanWindow.Closed += (_, _) => _activeDuplicateCleanWindow = null;
        _activeDuplicateCleanWindow.Show();
        _activeDuplicateCleanWindow.Activate();
    }

    private void OpenImageCropWindow(string imagePath)
    {
        _activeImageCropWindow?.Close();
        _activeImageCropWindow = new ImageCropWindow(imagePath, EnterReadyToDragState);
        _activeImageCropWindow.Closed += (_, _) => _activeImageCropWindow = null;
        _activeImageCropWindow.Show();
        _activeImageCropWindow.Activate();
    }

    private void OpenImageBlurWindow(string imagePath)
    {
        _activeImageBlurWindow?.Close();
        _activeImageBlurWindow = new ImageBlurWindow(imagePath, EnterReadyToDragState);
        _activeImageBlurWindow.Closed += (_, _) => _activeImageBlurWindow = null;
        _activeImageBlurWindow.Show();
        _activeImageBlurWindow.Activate();
    }

    private void OpenImageWatermarkWindow(IReadOnlyList<string> imagePaths)
    {
        _activeImageWatermarkWindow?.Close();
        _activeImageWatermarkWindow = new ImageWatermarkWindow(imagePaths, EnterReadyToDragStateWithSummary);
        _activeImageWatermarkWindow.Closed += (_, _) => _activeImageWatermarkWindow = null;
        _activeImageWatermarkWindow.Show();
        _activeImageWatermarkWindow.Activate();
    }

    private void OpenSignPdfWindow(string pdfPath)
    {
        _activeSignPdfWindow?.Close();
        _activeSignPdfWindow = new SignPdfWindow(pdfPath, EnterReadyToDragState);
        _activeSignPdfWindow.Closed += (_, _) => _activeSignPdfWindow = null;
        _activeSignPdfWindow.Show();
        _activeSignPdfWindow.Activate();
    }

    private void OpenPdfCropWindow(string pdfPath)
    {
        _activePdfCropWindow?.Close();
        _activePdfCropWindow = new PdfCropWindow(pdfPath, EnterReadyToDragState);
        _activePdfCropWindow.Closed += (_, _) => _activePdfCropWindow = null;
        _activePdfCropWindow.Show();
        _activePdfCropWindow.Activate();
    }

    private void OpenPdfRedactWindow(string pdfPath)
    {
        _activePdfRedactWindow?.Close();
        _activePdfRedactWindow = new PdfRedactWindow(pdfPath, EnterReadyToDragState);
        _activePdfRedactWindow.Closed += (_, _) => _activePdfRedactWindow = null;
        _activePdfRedactWindow.Show();
        _activePdfRedactWindow.Activate();
    }

    private void OpenPdfCompareWindow(string pdfA, string pdfB)
    {
        _activePdfCompareWindow?.Close();
        _activePdfCompareWindow = new PdfCompareWindow(pdfA, pdfB);
        _activePdfCompareWindow.Closed += (_, _) => _activePdfCompareWindow = null;
        _activePdfCompareWindow.Show();
        _activePdfCompareWindow.Activate();
    }

    private void OpenOcrWindow(IReadOnlyList<string> paths, bool isPdf)
    {
        _activeOcrWindow?.Close();
        _activeOcrWindow = new OcrResultWindow(paths, isPdf, EnterReadyToDragState);
        _activeOcrWindow.Closed += (_, _) => _activeOcrWindow = null;
        _activeOcrWindow.Show();
        _activeOcrWindow.Activate();
    }

    private void OpenQuickLookWindow(string filePath)
    {
        _activeQuickLookWindow?.Close();
        _activeQuickLookWindow = new QuickLookWindow(filePath);
        _activeQuickLookWindow.Closed += (_, _) =>
        {
            _activeQuickLookWindow = null;
            _activeMenu?.EndChildPreview();
        };
        _activeQuickLookWindow.Show();
        _activeQuickLookWindow.Activate();
    }

    private void OpenSettingsWindow()
    {
        if (_activeSettingsWindow is { IsVisible: true })
        {
            _activeSettingsWindow.Activate();
            return;
        }

        _activeSettingsWindow = new SettingsWindow(ApplyGeneralSettings);
        _activeSettingsWindow.Closed += (_, _) => _activeSettingsWindow = null;
        _activeSettingsWindow.Show();
        _activeSettingsWindow.Activate();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            var tempPath = ClipboardHelper.TrySaveClipboardImage();
            if (tempPath is not null)
            {
                _holdShelf.AddItems(new[] { tempPath });
                var ctx = FileContextClassifier.Classify(_holdShelf.Items.ToList());
                ShowContextMenu(ctx, activate: true);
            }
        }
    }

    private void ContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var hasReady = !string.IsNullOrEmpty(_readyOutputPath) && File.Exists(_readyOutputPath);
        var vis = hasReady ? Visibility.Visible : Visibility.Collapsed;
        OpenOutputLocationMenuItem.Visibility = vis;
        DismissReadyMenuItem.Visibility = vis;
        ReadyMenuSeparator.Visibility = vis;
    }

    private void OpenReadyOutputLocation_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_readyOutputPath) && File.Exists(_readyOutputPath))
        {
            Process.Start("explorer.exe", $"/select,\"{_readyOutputPath}\"");
        }
    }

    private void DismissReadyOutput_Click(object sender, RoutedEventArgs e) => ClearReadyToDragState();

    private void OpenMenu_Click(object sender, RoutedEventArgs e)
    {
        var context = _holdShelf.HasItems
            ? FileContextClassifier.Classify(_holdShelf.Items.ToList())
            : new DroppedContext(DroppedItemKind.Unknown, Array.Empty<string>(), "nbrs.Drop");
        ShowContextMenu(context, activate: true);
    }

    private void OpenSplitPreview_Click(object sender, RoutedEventArgs e) =>
        OpenPdfSplitWindow(
            new DroppedContext(DroppedItemKind.Unknown, Array.Empty<string>(), "اختر ملف PDF"),
            SettingsService.Current.Processing.AutoZipOutput);

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowExit)
        {
            e.Cancel = true;
            EnsureOnScreenAndTopmost();
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _readyTimer.Stop();
        _visibilityWatchdog.Stop();
        SystemEvents.DisplaySettingsChanged -= SystemEvents_Changed;
        SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
        TrayIcon.Dispose();
    }

    private void ToggleEdge_Click(object sender, RoutedEventArgs e)
    {
        _activeMenu?.SafeClose();
        SnapToEdgeImmediate(!_isDockedRight);
    }

    private void ExitApp_Click(object sender, RoutedEventArgs e)
    {
        _allowExit = true;
        Application.Current.Shutdown();
    }
}
