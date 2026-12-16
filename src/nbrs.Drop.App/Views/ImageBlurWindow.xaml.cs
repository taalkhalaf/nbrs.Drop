using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using nbrs.Drop.App.Services;
using nbrs.Drop.Core.FileSystem;
using nbrs.Drop.Core.Ipc;
using Wpf.Ui.Controls;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using Path = System.IO.Path;

namespace nbrs.Drop.App.Views;

public partial class ImageBlurWindow : FluentWindow
{
    private enum EditorTool
    {
        Select,
        Pen,
        Highlighter,
        Text,
        Rectangle,
        Ellipse,
        Arrow,
        Blur
    }

    private enum HandleKind
    {
        None,
        Move,
        NW,
        N,
        NE,
        E,
        SE,
        S,
        SW,
        W
    }

    private sealed class EditorItem
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public EditorTool Kind { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public List<Point> Points { get; set; } = new();
        public Point StartPoint { get; set; }
        public Point EndPoint { get; set; }
        public Color Color { get; set; } = Color.FromRgb(239, 68, 68);
        public double StrokeSize { get; set; } = 5;
        public string Text { get; set; } = string.Empty;
        public bool HasTextBackdrop { get; set; } = true;
        public string BlurStyle { get; set; } = "Gaussian";

        public EditorItem Clone() => new()
        {
            Id = Id,
            Kind = Kind,
            X = X,
            Y = Y,
            Width = Width,
            Height = Height,
            Points = Points.ToList(),
            StartPoint = StartPoint,
            EndPoint = EndPoint,
            Color = Color,
            StrokeSize = StrokeSize,
            Text = Text,
            HasTextBackdrop = HasTextBackdrop,
            BlurStyle = BlurStyle
        };
    }

    private readonly string _imagePath;
    private readonly Action<string> _onCompleted;
    private readonly List<EditorItem> _items = new();
    private readonly Stack<List<EditorItem>> _undoStack = new();
    private readonly Stack<List<EditorItem>> _redoStack = new();

    private BitmapSource? _baseBitmap;
    private EditorTool _currentTool = EditorTool.Pen;
    private Color _currentColor = Color.FromRgb(239, 68, 68);
    private double _currentSize = 5;

    private EditorItem? _selectedItem;
    private EditorItem? _activeDrawingItem;
    private EditorItem? _editingTextItem;
    private Point _pendingTextNormalizedPos;
    private bool _isSuppressingTextCommit;

    private bool _isDragging;
    private HandleKind _activeHandle = HandleKind.None;
    private Point _dragStartCanvas;
    private EditorItem? _dragStartSnapshot;

    public ImageBlurWindow(string imagePath, Action<string> onCompleted)
    {
        InitializeComponent();
        _imagePath = imagePath;
        _onCompleted = onCompleted;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(_imagePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            _baseBitmap = bmp;
            SourceImage.Source = bmp;
        }
        catch
        {
            try
            {
                var bytes = await WorkerHostService.ExecuteAsync(w => w.PreviewScanAsync(
                    new ScanPageSpec(_imagePath, new List<ScanPoint>(), "Original", 0), 1600));
                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                _baseBitmap = bmp;
                SourceImage.Source = bmp;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"تعذر تحميل الصورة: {ex.Message}";
            }
        }
    }

    private void SourceImage_SizeChanged(object sender, SizeChangedEventArgs e) => RedrawAll();

    private void Tool_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!IsLoaded)
        {
            _currentTool = Enum.TryParse<EditorTool>(tag, out var initialTool) ? initialTool : EditorTool.Pen;
            return;
        }
        CommitInlineTextIfOpen();

        _currentTool = Enum.TryParse<EditorTool>(tag, out var parsed) ? parsed : EditorTool.Pen;

        if (BlurStylePanel is not null)
        {
            BlurStylePanel.Visibility = _currentTool == EditorTool.Blur ? Visibility.Visible : Visibility.Collapsed;
        }

        if (SizeSlider is not null)
        {
            if (_currentTool == EditorTool.Highlighter)
            {
                SizeSlider.Value = 18;
                _currentColor = Color.FromRgb(255, 255, 0); // Fluorescent yellow default
            }
            else if (_currentTool == EditorTool.Text)
            {
                SizeSlider.Value = 20;
            }
            else if (SizeSlider.Value > 12)
            {
                SizeSlider.Value = 4;
            }
        }

        UpdateStatusHint();
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex) return;
        if (ColorConverter.ConvertFromString(hex) is Color c)
        {
            _currentColor = c;
            foreach (var child in ColorPalettePanel.Children.OfType<Button>())
            {
                var isMatch = string.Equals(child.Tag as string, hex, StringComparison.OrdinalIgnoreCase);
                child.BorderBrush = isMatch ? Brushes.White : new SolidColorBrush(Color.FromRgb(107, 114, 128));
                child.BorderThickness = new Thickness(isMatch ? 2.2 : 1);
            }

            if (_selectedItem is not null && _selectedItem.Kind != EditorTool.Blur)
            {
                PushUndoState();
                _selectedItem.Color = c;
                RedrawAll();
            }
        }
    }

    private void SizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _currentSize = e.NewValue;
        if (SizeValueText is not null)
        {
            SizeValueText.Text = ((int)Math.Round(_currentSize)).ToString(CultureInfo.InvariantCulture);
        }

        if (_selectedItem is not null && _selectedItem.Kind != EditorTool.Blur)
        {
            _selectedItem.StrokeSize = _currentSize;
            RedrawAll();
        }
    }

    private void UpdateStatusHint()
    {
        if (StatusText is null) return;
        StatusText.Text = _currentTool switch
        {
            EditorTool.Select => "انقر على أي شكل أو نص لتحريكه أو تكبيره/تصغيره من المقابض (Delete للحذف).",
            EditorTool.Pen => "اسحب بالماوس للكتابة أو الرسم الحر بالقلم.",
            EditorTool.Highlighter => "اسحب بالماوس لتظليل وتمييز النص بلون فسفوري شفاف.",
            EditorTool.Text => "انقر في أي مكان على الصورة لكتابة نص، واضغط Enter للحفظ.",
            EditorTool.Rectangle => "اسحب لرسم مستطيل؛ يمكنك بعدها سحبه وتغيير حجمه من المقابض.",
            EditorTool.Ellipse => "اسحب لرسم دائرة أو شكل بيضاوي (Shift لدائرة متساوية)، مع إمكانية التكبير والتصغير.",
            EditorTool.Arrow => "اسحب لرسم سهم يشير إلى نقطة محددة.",
            EditorTool.Blur => "اسحب فوق الوجوه أو البيانات الحساسة لطمسها بالنمط المختار.",
            _ => string.Empty
        };
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var w = OverlayCanvas.ActualWidth;
        var h = OverlayCanvas.ActualHeight;
        if (w <= 0 || h <= 0) return;

        if (InlineTextBox.Visibility == Visibility.Visible)
        {
            CommitInlineTextIfOpen();
            return;
        }

        var pos = e.GetPosition(OverlayCanvas);
        var norm = new Point(Math.Clamp(pos.X / w, 0, 1), Math.Clamp(pos.Y / h, 0, 1));

        // 1. Check resize handles of currently selected item first
        if (_selectedItem is not null)
        {
            var handle = HitTestHandle(_selectedItem, pos, w, h);
            if (handle != HandleKind.None)
            {
                PushUndoState();
                _activeHandle = handle;
                _isDragging = true;
                _dragStartCanvas = pos;
                _dragStartSnapshot = _selectedItem.Clone();
                OverlayCanvas.CaptureMouse();
                return;
            }
        }

        // 2. If in Select mode, or clicking directly on an existing shape/text/blur item
        if (_currentTool == EditorTool.Select)
        {
            var hit = HitTestItem(norm, w, h);
            _selectedItem = hit;
            if (hit is not null)
            {
                if (e.ClickCount == 2 && hit.Kind == EditorTool.Text)
                {
                    OpenInlineTextEditor(new Point(hit.X, hit.Y), hit);
                    return;
                }

                PushUndoState();
                _activeHandle = HandleKind.Move;
                _isDragging = true;
                _dragStartCanvas = pos;
                _dragStartSnapshot = hit.Clone();
                OverlayCanvas.CaptureMouse();
            }
            RedrawAll();
            return;
        }

        // If user clicks inside the already-selected item while using a shape/blur tool, allow moving it
        if (_selectedItem is not null && IsPointInsideItem(_selectedItem, norm))
        {
            if (e.ClickCount == 2 && _selectedItem.Kind == EditorTool.Text)
            {
                OpenInlineTextEditor(new Point(_selectedItem.X, _selectedItem.Y), _selectedItem);
                return;
            }

            PushUndoState();
            _activeHandle = HandleKind.Move;
            _isDragging = true;
            _dragStartCanvas = pos;
            _dragStartSnapshot = _selectedItem.Clone();
            OverlayCanvas.CaptureMouse();
            return;
        }

        // 3. Text tool: open inline TextBox
        if (_currentTool == EditorTool.Text)
        {
            var hitText = HitTestItem(norm, w, h);
            if (hitText is { Kind: EditorTool.Text })
            {
                _selectedItem = hitText;
                OpenInlineTextEditor(new Point(hitText.X, hitText.Y), hitText);
                return;
            }

            OpenInlineTextEditor(norm, existing: null);
            return;
        }

        // 4. Start drawing a new item
        PushUndoState();
        _selectedItem = null;
        _isDragging = true;
        _activeHandle = HandleKind.None;
        _dragStartCanvas = pos;

        _activeDrawingItem = new EditorItem
        {
            Kind = _currentTool,
            X = norm.X,
            Y = norm.Y,
            Width = 0,
            Height = 0,
            StartPoint = norm,
            EndPoint = norm,
            Color = _currentColor,
            StrokeSize = _currentSize,
            BlurStyle = GetSelectedBlurStyle(),
            Points = _currentTool is EditorTool.Pen or EditorTool.Highlighter ? new List<Point> { norm } : new List<Point>()
        };
        _items.Add(_activeDrawingItem);
        OverlayCanvas.CaptureMouse();
        RedrawAll();
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        var w = OverlayCanvas.ActualWidth;
        var h = OverlayCanvas.ActualHeight;
        if (w <= 0 || h <= 0) return;

        var pos = e.GetPosition(OverlayCanvas);
        var cx = Math.Clamp(pos.X, 0, w);
        var cy = Math.Clamp(pos.Y, 0, h);
        var norm = new Point(cx / w, cy / h);

        if (_activeHandle != HandleKind.None && _selectedItem is not null && _dragStartSnapshot is not null)
        {
            ApplyHandleDrag(_selectedItem, _dragStartSnapshot, _activeHandle, (cx - _dragStartCanvas.X) / w, (cy - _dragStartCanvas.Y) / h);
            RedrawAll();
            return;
        }

        if (_activeDrawingItem is null) return;

        switch (_activeDrawingItem.Kind)
        {
            case EditorTool.Pen:
            case EditorTool.Highlighter:
                var last = _activeDrawingItem.Points.LastOrDefault();
                if (Math.Abs(norm.X - last.X) * w > 1.5 || Math.Abs(norm.Y - last.Y) * h > 1.5)
                {
                    _activeDrawingItem.Points.Add(norm);
                }
                break;

            case EditorTool.Arrow:
                _activeDrawingItem.EndPoint = norm;
                break;

            case EditorTool.Rectangle:
            case EditorTool.Ellipse:
            case EditorTool.Blur:
                var startNorm = new Point(_dragStartCanvas.X / w, _dragStartCanvas.Y / h);
                var dx = norm.X - startNorm.X;
                var dy = norm.Y - startNorm.Y;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift && w > 0 && h > 0)
                {
                    var pxSide = Math.Max(Math.Abs(dx * w), Math.Abs(dy * h));
                    dx = Math.Sign(dx == 0 ? 1 : dx) * (pxSide / w);
                    dy = Math.Sign(dy == 0 ? 1 : dy) * (pxSide / h);
                }

                var x0 = Math.Clamp(Math.Min(startNorm.X, startNorm.X + dx), 0, 1);
                var y0 = Math.Clamp(Math.Min(startNorm.Y, startNorm.Y + dy), 0, 1);
                var x1 = Math.Clamp(Math.Max(startNorm.X, startNorm.X + dx), 0, 1);
                var y1 = Math.Clamp(Math.Max(startNorm.Y, startNorm.Y + dy), 0, 1);
                _activeDrawingItem.X = x0;
                _activeDrawingItem.Y = y0;
                _activeDrawingItem.Width = x1 - x0;
                _activeDrawingItem.Height = y1 - y0;
                break;
        }

        RedrawAll();
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        OverlayCanvas.ReleaseMouseCapture();

        if (_activeDrawingItem is not null)
        {
            var w = OverlayCanvas.ActualWidth;
            var h = OverlayCanvas.ActualHeight;
            var tooSmall = _activeDrawingItem.Kind switch
            {
                EditorTool.Pen or EditorTool.Highlighter => _activeDrawingItem.Points.Count < 2,
                EditorTool.Arrow => Math.Sqrt(
                    Math.Pow((_activeDrawingItem.EndPoint.X - _activeDrawingItem.StartPoint.X) * w, 2) +
                    Math.Pow((_activeDrawingItem.EndPoint.Y - _activeDrawingItem.StartPoint.Y) * h, 2)) < 8,
                _ => _activeDrawingItem.Width * w < 8 || _activeDrawingItem.Height * h < 8
            };

            if (tooSmall)
            {
                _items.Remove(_activeDrawingItem);
                if (_undoStack.Count > 0) _undoStack.Pop();
            }
            else if (_activeDrawingItem.Kind is EditorTool.Rectangle or EditorTool.Ellipse or EditorTool.Blur or EditorTool.Arrow)
            {
                _selectedItem = _activeDrawingItem;
            }
        }

        _activeDrawingItem = null;
        _activeHandle = HandleKind.None;
        _dragStartSnapshot = null;
        RedrawAll();
    }

    private void OpenInlineTextEditor(Point normPos, EditorItem? existing)
    {
        var w = OverlayCanvas.ActualWidth;
        var h = OverlayCanvas.ActualHeight;
        if (w <= 0 || h <= 0) return;

        _editingTextItem = existing;
        _pendingTextNormalizedPos = normPos;
        _isSuppressingTextCommit = true;

        InlineTextBox.Text = existing?.Text ?? string.Empty;
        InlineTextBox.Foreground = new SolidColorBrush(existing?.Color ?? _currentColor);
        InlineTextBox.FontSize = Math.Clamp(existing?.StrokeSize ?? _currentSize, 12, 42);
        InlineTextBox.Visibility = Visibility.Visible;

        var pxLeft = Math.Clamp(normPos.X * w, 4, Math.Max(4, w - 160));
        var pxTop = Math.Clamp(normPos.Y * h, 4, Math.Max(4, h - 44));
        // TextInputLayer is FlowDirection=RightToLeft, so Canvas.Left still works from left edge if we set FlowDirection=LeftToRight on TextInputLayer or use Right:
        TextInputLayer.FlowDirection = FlowDirection.LeftToRight;
        InlineTextBox.FlowDirection = FlowDirection.RightToLeft;
        Canvas.SetLeft(InlineTextBox, pxLeft);
        Canvas.SetTop(InlineTextBox, pxTop);

        _isSuppressingTextCommit = false;
        InlineTextBox.Focus();
        InlineTextBox.SelectAll();
    }

    private void InlineTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            CommitInlineTextIfOpen();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _isSuppressingTextCommit = true;
            InlineTextBox.Visibility = Visibility.Collapsed;
            _editingTextItem = null;
            _isSuppressingTextCommit = false;
        }
    }

    private void InlineTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_isSuppressingTextCommit && InlineTextBox.Visibility == Visibility.Visible)
        {
            CommitInlineTextIfOpen();
        }
    }

    private void CommitInlineTextIfOpen()
    {
        if (_isSuppressingTextCommit || InlineTextBox is null || OverlayCanvas is null || InlineTextBox.Visibility != Visibility.Visible) return;
        _isSuppressingTextCommit = true;

        var text = InlineTextBox.Text.Trim();
        InlineTextBox.Visibility = Visibility.Collapsed;

        var w = Math.Max(1, OverlayCanvas.ActualWidth);
        var h = Math.Max(1, OverlayCanvas.ActualHeight);

        if (!string.IsNullOrWhiteSpace(text))
        {
            PushUndoState();
            var fontSize = _editingTextItem?.StrokeSize ?? Math.Clamp(_currentSize, 14, 42);
            var formatted = CreateFormattedText(text, fontSize, _editingTextItem?.Color ?? _currentColor);
            var normW = Math.Clamp((formatted.Width + 16) / w, 0.04, 0.9);
            var normH = Math.Clamp((formatted.Height + 10) / h, 0.03, 0.8);

            if (_editingTextItem is not null)
            {
                _editingTextItem.Text = text;
                _editingTextItem.Width = Math.Max(_editingTextItem.Width, normW);
                _editingTextItem.Height = Math.Max(_editingTextItem.Height, normH);
                _editingTextItem.HasTextBackdrop = TextBackdropCheck.IsChecked == true;
                _selectedItem = _editingTextItem;
            }
            else
            {
                var item = new EditorItem
                {
                    Kind = EditorTool.Text,
                    X = Math.Clamp(_pendingTextNormalizedPos.X, 0, 1 - normW),
                    Y = Math.Clamp(_pendingTextNormalizedPos.Y, 0, 1 - normH),
                    Width = normW,
                    Height = normH,
                    Text = text,
                    Color = _currentColor,
                    StrokeSize = fontSize,
                    HasTextBackdrop = TextBackdropCheck.IsChecked == true
                };
                _items.Add(item);
                _selectedItem = item;
            }
        }

        _editingTextItem = null;
        _isSuppressingTextCommit = false;
        RedrawAll();
    }

    private static void ApplyHandleDrag(EditorItem item, EditorItem snap, HandleKind handle, double dx, double dy)
    {
        if (handle == HandleKind.Move)
        {
            if (item.Kind is EditorTool.Pen or EditorTool.Highlighter)
            {
                item.Points = snap.Points.Select(p => new Point(Math.Clamp(p.X + dx, 0, 1), Math.Clamp(p.Y + dy, 0, 1))).ToList();
                return;
            }
            if (item.Kind == EditorTool.Arrow)
            {
                item.StartPoint = new Point(Math.Clamp(snap.StartPoint.X + dx, 0, 1), Math.Clamp(snap.StartPoint.Y + dy, 0, 1));
                item.EndPoint = new Point(Math.Clamp(snap.EndPoint.X + dx, 0, 1), Math.Clamp(snap.EndPoint.Y + dy, 0, 1));
                return;
            }

            item.X = Math.Clamp(snap.X + dx, 0, Math.Max(0, 1 - snap.Width));
            item.Y = Math.Clamp(snap.Y + dy, 0, Math.Max(0, 1 - snap.Height));
            return;
        }

        if (item.Kind == EditorTool.Arrow)
        {
            if (handle == HandleKind.NW)
                item.StartPoint = new Point(Math.Clamp(snap.StartPoint.X + dx, 0, 1), Math.Clamp(snap.StartPoint.Y + dy, 0, 1));
            else if (handle == HandleKind.SE)
                item.EndPoint = new Point(Math.Clamp(snap.EndPoint.X + dx, 0, 1), Math.Clamp(snap.EndPoint.Y + dy, 0, 1));
            return;
        }

        var left = snap.X;
        var top = snap.Y;
        var right = snap.X + snap.Width;
        var bottom = snap.Y + snap.Height;

        if (handle is HandleKind.NW or HandleKind.W or HandleKind.SW) left = Math.Clamp(left + dx, 0, right - 0.015);
        if (handle is HandleKind.NE or HandleKind.E or HandleKind.SE) right = Math.Clamp(right + dx, left + 0.015, 1);
        if (handle is HandleKind.NW or HandleKind.N or HandleKind.NE) top = Math.Clamp(top + dy, 0, bottom - 0.015);
        if (handle is HandleKind.SW or HandleKind.S or HandleKind.SE) bottom = Math.Clamp(bottom + dy, top + 0.015, 1);

        item.X = left;
        item.Y = top;
        item.Width = right - left;
        item.Height = bottom - top;
    }

    private static Rect GetItemBounds(EditorItem item) => item.Kind switch
    {
        EditorTool.Arrow => new Rect(
            Math.Min(item.StartPoint.X, item.EndPoint.X),
            Math.Min(item.StartPoint.Y, item.EndPoint.Y),
            Math.Max(0.02, Math.Abs(item.EndPoint.X - item.StartPoint.X)),
            Math.Max(0.02, Math.Abs(item.EndPoint.Y - item.StartPoint.Y))),
        EditorTool.Pen or EditorTool.Highlighter when item.Points.Count > 0 => new Rect(
            item.Points.Min(p => p.X),
            item.Points.Min(p => p.Y),
            Math.Max(0.02, item.Points.Max(p => p.X) - item.Points.Min(p => p.X)),
            Math.Max(0.02, item.Points.Max(p => p.Y) - item.Points.Min(p => p.Y))),
        _ => new Rect(item.X, item.Y, item.Width, item.Height)
    };

    private static bool IsPointInsideItem(EditorItem item, Point norm)
    {
        var r = GetItemBounds(item);
        r.Inflate(0.012, 0.012);
        return r.Contains(norm);
    }

    private EditorItem? HitTestItem(Point norm, double w, double h)
    {
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            if (IsPointInsideItem(_items[i], norm))
            {
                return _items[i];
            }
        }
        return null;
    }

    private static HandleKind HitTestHandle(EditorItem item, Point canvasPos, double w, double h)
    {
        const double hitR = 9;
        if (item.Kind == EditorTool.Arrow)
        {
            var s = new Point(item.StartPoint.X * w, item.StartPoint.Y * h);
            var e = new Point(item.EndPoint.X * w, item.EndPoint.Y * h);
            if ((canvasPos - s).Length <= hitR) return HandleKind.NW;
            if ((canvasPos - e).Length <= hitR) return HandleKind.SE;
            return HandleKind.None;
        }

        if (item.Kind is EditorTool.Pen or EditorTool.Highlighter) return HandleKind.None;

        var b = GetItemBounds(item);
        var x0 = b.X * w;
        var y0 = b.Y * h;
        var x1 = b.Right * w;
        var y1 = b.Bottom * h;
        var xm = (x0 + x1) / 2;
        var ym = (y0 + y1) / 2;

        var handles = new (HandleKind Kind, Point Pt)[]
        {
            (HandleKind.NW, new Point(x0, y0)),
            (HandleKind.N,  new Point(xm, y0)),
            (HandleKind.NE, new Point(x1, y0)),
            (HandleKind.E,  new Point(x1, ym)),
            (HandleKind.SE, new Point(x1, y1)),
            (HandleKind.S,  new Point(xm, y1)),
            (HandleKind.SW, new Point(x0, y1)),
            (HandleKind.W,  new Point(x0, ym))
        };

        foreach (var (kind, pt) in handles)
        {
            if (Math.Abs(canvasPos.X - pt.X) <= hitR && Math.Abs(canvasPos.Y - pt.Y) <= hitR)
            {
                return kind;
            }
        }

        return HandleKind.None;
    }

    private void RedrawAll()
    {
        OverlayCanvas.Children.Clear();
        var w = OverlayCanvas.ActualWidth;
        var h = OverlayCanvas.ActualHeight;
        if (w <= 0 || h <= 0) return;

        foreach (var item in _items)
        {
            DrawItemOnCanvas(item, w, h);
        }

        if (_selectedItem is not null && _items.Contains(_selectedItem))
        {
            DrawSelectionHandles(_selectedItem, w, h);
        }
    }

    private void DrawItemOnCanvas(EditorItem item, double w, double h)
    {
        switch (item.Kind)
        {
            case EditorTool.Pen:
            case EditorTool.Highlighter:
                if (item.Points.Count < 2) break;
                var poly = new Polyline
                {
                    Stroke = new SolidColorBrush(item.Kind == EditorTool.Highlighter
                        ? Color.FromArgb(115, item.Color.R, item.Color.G, item.Color.B)
                        : item.Color),
                    StrokeThickness = item.StrokeSize,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                foreach (var pt in item.Points)
                {
                    poly.Points.Add(new Point(pt.X * w, pt.Y * h));
                }
                OverlayCanvas.Children.Add(poly);
                break;

            case EditorTool.Rectangle:
                var rect = new Rectangle
                {
                    Width = item.Width * w,
                    Height = item.Height * h,
                    Stroke = new SolidColorBrush(item.Color),
                    StrokeThickness = item.StrokeSize,
                    RadiusX = 3,
                    RadiusY = 3
                };
                Canvas.SetLeft(rect, item.X * w);
                Canvas.SetTop(rect, item.Y * h);
                OverlayCanvas.Children.Add(rect);
                break;

            case EditorTool.Ellipse:
                var ellipse = new Ellipse
                {
                    Width = item.Width * w,
                    Height = item.Height * h,
                    Stroke = new SolidColorBrush(item.Color),
                    StrokeThickness = item.StrokeSize
                };
                Canvas.SetLeft(ellipse, item.X * w);
                Canvas.SetTop(ellipse, item.Y * h);
                OverlayCanvas.Children.Add(ellipse);
                break;

            case EditorTool.Arrow:
                var p1 = new Point(item.StartPoint.X * w, item.StartPoint.Y * h);
                var p2 = new Point(item.EndPoint.X * w, item.EndPoint.Y * h);
                var brush = new SolidColorBrush(item.Color);
                OverlayCanvas.Children.Add(new Line
                {
                    X1 = p1.X,
                    Y1 = p1.Y,
                    X2 = p2.X,
                    Y2 = p2.Y,
                    Stroke = brush,
                    StrokeThickness = item.StrokeSize,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                });
                OverlayCanvas.Children.Add(CreateArrowHeadPolygon(p1, p2, item.StrokeSize, brush));
                break;

            case EditorTool.Text:
                var container = new Border
                {
                    Width = item.Width * w,
                    Height = item.Height * h,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 3, 6, 3),
                    Background = item.HasTextBackdrop ? new SolidColorBrush(Color.FromArgb(165, 17, 24, 39)) : Brushes.Transparent,
                    Child = new Viewbox
                    {
                        Stretch = Stretch.Uniform,
                        Child = new TextBlock
                        {
                            Text = item.Text,
                            Foreground = new SolidColorBrush(item.Color),
                            FontSize = item.StrokeSize,
                            FontWeight = FontWeights.SemiBold,
                            FlowDirection = FlowDirection.RightToLeft,
                            TextWrapping = TextWrapping.Wrap
                        }
                    }
                };
                Canvas.SetLeft(container, item.X * w);
                Canvas.SetTop(container, item.Y * h);
                OverlayCanvas.Children.Add(container);
                break;

            case EditorTool.Blur:
                var blurRect = new Rectangle
                {
                    Width = item.Width * w,
                    Height = item.Height * h,
                    Stroke = Brushes.OrangeRed,
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(item.BlurStyle == "Black"
                        ? Color.FromArgb(170, 17, 24, 39)
                        : Color.FromArgb(80, 248, 113, 113))
                };
                Canvas.SetLeft(blurRect, item.X * w);
                Canvas.SetTop(blurRect, item.Y * h);
                OverlayCanvas.Children.Add(blurRect);
                break;
        }
    }

    private static Polygon CreateArrowHeadPolygon(Point p1, Point p2, double strokeSize, Brush fill)
    {
        var angle = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
        var headLen = Math.Max(12, strokeSize * 3.2);
        const double spread = 0.48;
        var a1 = new Point(p2.X - headLen * Math.Cos(angle - spread), p2.Y - headLen * Math.Sin(angle - spread));
        var a2 = new Point(p2.X - headLen * Math.Cos(angle + spread), p2.Y - headLen * Math.Sin(angle + spread));
        return new Polygon { Fill = fill, Points = new PointCollection { p2, a1, a2 } };
    }

    private void DrawSelectionHandles(EditorItem item, double w, double h)
    {
        if (item.Kind == EditorTool.Arrow)
        {
            AddHandleDot(item.StartPoint.X * w, item.StartPoint.Y * h);
            AddHandleDot(item.EndPoint.X * w, item.EndPoint.Y * h);
            return;
        }

        var b = GetItemBounds(item);
        var x0 = b.X * w;
        var y0 = b.Y * h;
        var bw = b.Width * w;
        var bh = b.Height * h;

        var frame = new Rectangle
        {
            Width = bw,
            Height = bh,
            Stroke = new SolidColorBrush(Color.FromRgb(96, 165, 250)),
            StrokeThickness = 1.4,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(frame, x0);
        Canvas.SetTop(frame, y0);
        OverlayCanvas.Children.Add(frame);

        if (item.Kind is EditorTool.Pen or EditorTool.Highlighter) return;

        var x1 = x0 + bw;
        var y1 = y0 + bh;
        var xm = (x0 + x1) / 2;
        var ym = (y0 + y1) / 2;
        foreach (var pt in new[]
        {
            new Point(x0, y0), new Point(xm, y0), new Point(x1, y0),
            new Point(x1, ym), new Point(x1, y1), new Point(xm, y1),
            new Point(x0, y1), new Point(x0, ym)
        })
        {
            AddHandleDot(pt.X, pt.Y);
        }
    }

    private void AddHandleDot(double cx, double cy)
    {
        var dot = new Rectangle
        {
            Width = 9,
            Height = 9,
            RadiusX = 2,
            RadiusY = 2,
            Fill = Brushes.White,
            Stroke = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
            StrokeThickness = 1.5,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(dot, cx - 4.5);
        Canvas.SetTop(dot, cy - 4.5);
        OverlayCanvas.Children.Add(dot);
    }

    private FormattedText CreateFormattedText(string text, double fontSize, Color color) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection.RightToLeft,
        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
        fontSize,
        new SolidColorBrush(color),
        96.0);

    private void PushUndoState()
    {
        _undoStack.Push(_items.Select(i => i.Clone()).ToList());
        _redoStack.Clear();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push(_items.Select(i => i.Clone()).ToList());
        _items.Clear();
        _items.AddRange(_undoStack.Pop());
        _selectedItem = null;
        RedrawAll();
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push(_items.Select(i => i.Clone()).ToList());
        _items.Clear();
        _items.AddRange(_redoStack.Pop());
        _selectedItem = null;
        RedrawAll();
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        PushUndoState();
        _items.Remove(_selectedItem);
        _selectedItem = null;
        RedrawAll();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (InlineTextBox.Visibility == Visibility.Visible) return;

        if (e.Key == Key.Delete && _selectedItem is not null)
        {
            DeleteSelected_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            Undo_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Y && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            Redo_Click(sender, e);
            e.Handled = true;
        }
    }

    private string GetSelectedBlurStyle() =>
        PixelateRadio.IsChecked == true ? "Pixelate"
        : BlackRadio.IsChecked == true ? "Black"
        : "Gaussian";

    private async Task<RenderTargetBitmap> BuildCompositedBitmapAsync()
    {
        CommitInlineTextIfOpen();

        BitmapSource baseBmp = _baseBitmap ?? throw new InvalidOperationException("لم يتم تحميل الصورة.");
        string? tempBlurPath = null;

        try
        {
            var blurItems = _items.Where(i => i.Kind == EditorTool.Blur).ToList();
            if (blurItems.Count > 0)
            {
                var currentSource = _imagePath;
                foreach (var grp in blurItems.GroupBy(b => b.BlurStyle))
                {
                    var rects = grp.Select(b => new NormalizedRect(b.X, b.Y, b.Width, b.Height)).ToList();
                    var nextPath = await WorkerHostService.ExecuteAsync(w => w.BlurImageAsync(currentSource, rects, grp.Key));
                    if (tempBlurPath is not null && File.Exists(tempBlurPath))
                    {
                        try { File.Delete(tempBlurPath); } catch { }
                    }
                    tempBlurPath = nextPath;
                    currentSource = nextPath;
                }

                if (tempBlurPath is not null && File.Exists(tempBlurPath))
                {
                    var loaded = new BitmapImage();
                    loaded.BeginInit();
                    loaded.CacheOption = BitmapCacheOption.OnLoad;
                    loaded.UriSource = new Uri(tempBlurPath, UriKind.Absolute);
                    loaded.EndInit();
                    loaded.Freeze();
                    baseBmp = loaded;
                }
            }
        }
        finally
        {
            if (tempBlurPath is not null && File.Exists(tempBlurPath))
            {
                try { File.Delete(tempBlurPath); } catch { }
            }
        }

        var pw = baseBmp.PixelWidth;
        var ph = baseBmp.PixelHeight;
        var canvasW = Math.Max(1.0, OverlayCanvas.ActualWidth);
        var scale = pw / canvasW;

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(baseBmp, new Rect(0, 0, pw, ph));

            foreach (var item in _items.Where(i => i.Kind != EditorTool.Blur))
            {
                var strokePx = Math.Max(1.5, item.StrokeSize * scale);
                switch (item.Kind)
                {
                    case EditorTool.Pen:
                    case EditorTool.Highlighter:
                        if (item.Points.Count < 2) break;
                        var color = item.Kind == EditorTool.Highlighter
                            ? Color.FromArgb(115, item.Color.R, item.Color.G, item.Color.B)
                            : item.Color;
                        var pen = new Pen(new SolidColorBrush(color), strokePx)
                        {
                            StartLineCap = PenLineCap.Round,
                            EndLineCap = PenLineCap.Round,
                            LineJoin = PenLineJoin.Round
                        };
                        var geo = new StreamGeometry();
                        using (var ctx = geo.Open())
                        {
                            ctx.BeginFigure(new Point(item.Points[0].X * pw, item.Points[0].Y * ph), false, false);
                            ctx.PolyLineTo(item.Points.Skip(1).Select(p => new Point(p.X * pw, p.Y * ph)).ToList(), true, true);
                        }
                        dc.DrawGeometry(null, pen, geo);
                        break;

                    case EditorTool.Rectangle:
                        dc.DrawRoundedRectangle(
                            null,
                            new Pen(new SolidColorBrush(item.Color), strokePx),
                            new Rect(item.X * pw, item.Y * ph, item.Width * pw, item.Height * ph),
                            3 * scale,
                            3 * scale);
                        break;

                    case EditorTool.Ellipse:
                        var ew = item.Width * pw;
                        var eh = item.Height * ph;
                        dc.DrawEllipse(
                            null,
                            new Pen(new SolidColorBrush(item.Color), strokePx),
                            new Point(item.X * pw + ew / 2, item.Y * ph + eh / 2),
                            ew / 2,
                            eh / 2);
                        break;

                    case EditorTool.Arrow:
                        var ap1 = new Point(item.StartPoint.X * pw, item.StartPoint.Y * ph);
                        var ap2 = new Point(item.EndPoint.X * pw, item.EndPoint.Y * ph);
                        var abrush = new SolidColorBrush(item.Color);
                        dc.DrawLine(new Pen(abrush, strokePx) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, ap1, ap2);
                        var angle = Math.Atan2(ap2.Y - ap1.Y, ap2.X - ap1.X);
                        var headLen = Math.Max(12 * scale, strokePx * 3.2);
                        const double spread = 0.48;
                        var headGeo = new StreamGeometry();
                        using (var ctx = headGeo.Open())
                        {
                            ctx.BeginFigure(ap2, true, true);
                            ctx.LineTo(new Point(ap2.X - headLen * Math.Cos(angle - spread), ap2.Y - headLen * Math.Sin(angle - spread)), true, true);
                            ctx.LineTo(new Point(ap2.X - headLen * Math.Cos(angle + spread), ap2.Y - headLen * Math.Sin(angle + spread)), true, true);
                        }
                        dc.DrawGeometry(abrush, null, headGeo);
                        break;

                    case EditorTool.Text:
                        var boxRect = new Rect(item.X * pw, item.Y * ph, item.Width * pw, item.Height * ph);
                        if (item.HasTextBackdrop)
                        {
                            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(165, 17, 24, 39)), null, boxRect, 6 * scale, 6 * scale);
                        }
                        var ft = CreateFormattedText(item.Text, Math.Max(12, item.StrokeSize * scale), item.Color);
                        ft.MaxTextWidth = Math.Max(20, boxRect.Width - 10 * scale);
                        dc.DrawText(ft, new Point(boxRect.X + 5 * scale, boxRect.Y + 3 * scale));
                        break;
                }
            }
        }

        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private async void CopyToClipboard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CopyBtn.IsEnabled = false;
            ApplyBtn.IsEnabled = false;
            StatusText.Text = "جارٍ تجهيز الصورة ونسخها للحافظة...";
            var rtb = await BuildCompositedBitmapAsync();
            Clipboard.SetImage(rtb);
            StatusText.Text = "تم نسخ الصورة المعدّلة إلى الحافظة بنجاح — يمكنك لصقها مباشرة.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر النسخ للحافظة: {ex.Message}";
        }
        finally
        {
            CopyBtn.IsEnabled = true;
            ApplyBtn.IsEnabled = true;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_items.Count == 0)
        {
            StatusText.Text = "أضف تعديلاً واحداً على الأقل (رسم، تمييز، نص، شكل، أو طمس) قبل الحفظ.";
            return;
        }

        try
        {
            CopyBtn.IsEnabled = false;
            ApplyBtn.IsEnabled = false;
            StatusText.Text = "جارٍ حفظ الصورة المعدّلة...";

            var rtb = await BuildCompositedBitmapAsync();
            var dir = Path.GetDirectoryName(_imagePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var baseName = Path.GetFileNameWithoutExtension(_imagePath);
            var origExt = Path.GetExtension(_imagePath).ToLowerInvariant();
            var useJpeg = origExt is ".jpg" or ".jpeg";
            var outExt = useJpeg ? ".jpg" : ".png";
            var outPath = FileHelper.ResolveUniquePath(dir, $"{baseName}_edited", outExt);

            BitmapEncoder encoder = useJpeg
                ? new JpegBitmapEncoder { QualityLevel = 94 }
                : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));

            using (var fs = File.Create(outPath))
            {
                encoder.Save(fs);
            }

            _onCompleted(outPath);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"تعذر الحفظ: {ex.Message}";
        }
        finally
        {
            CopyBtn.IsEnabled = true;
            ApplyBtn.IsEnabled = true;
        }
    }
}
