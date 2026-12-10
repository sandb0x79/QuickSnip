using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using QuickSnip.Core;
using QuickSnip.Interop;
using DrawingPoint = System.Drawing.Point;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace QuickSnip.Capture;

/// <summary>Per-capture inputs every overlay shares.</summary>
public sealed record OverlayOptions(IReadOnlyList<DrawingRectangle> WindowRectsVirtualPx, bool AutoRedactSecrets);

/// <summary>
/// Full-screen overlay for one monitor: dimmed frozen screenshot; pick a region (drag), a window
/// (click) or the whole monitor (F); then an edit phase with redact, arrow, highlight and text tools and
/// automatic secret redaction before commit. All geometry is tracked in physical pixels of the
/// frozen bitmap; DIPs are only used to place WPF visuals.
/// </summary>
public partial class OverlayWindow : Window
{
    private enum Phase { Idle, Selecting, Editing, Drawing }

    /// <summary>A mark in frozen-bitmap pixels with its on-screen preview.</summary>
    private sealed record Mark(Annotation Annotation, FrameworkElement Visual, bool Auto);

    private const int ScanWaitMs = 3000;
    private static readonly Brush ArrowBrush = Freeze(new SolidColorBrush(Color.FromRgb(
        ImageComposer.ArrowColor.R, ImageComposer.ArrowColor.G, ImageComposer.ArrowColor.B)));
    private static readonly Brush HighlightBrush = Freeze(new SolidColorBrush(Color.FromArgb(
        ImageComposer.HighlightColor.A, ImageComposer.HighlightColor.R, ImageComposer.HighlightColor.G, ImageComposer.HighlightColor.B)));
    private static readonly Brush HighlightBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(
        ImageComposer.HighlightBorderColor.R, ImageComposer.HighlightBorderColor.G, ImageComposer.HighlightBorderColor.B)));
    private static readonly Brush AutoOutlineBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57)));
    private static readonly Brush ActiveToolBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2D, 0x7D, 0xFF)));
    private static readonly Brush IdleToolBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x22, 0x22, 0x22)));

    private readonly FrozenScreen _frozen;
    private readonly CaptureSession _session;
    private readonly OverlayOptions _options;
    private readonly List<DrawingRectangle> _windowRectsPx; // monitor-local pixels, z-order

    private Phase _phase = Phase.Idle;
    private AnnotationKind _tool = AnnotationKind.Redact;
    private DrawingPoint _dragStartPx;
    private DrawingRectangle _selectionPx;
    private DrawingRectangle _hoverPx;
    private readonly List<Mark> _marks = new();
    private DrawingPoint _drawStartPx;
    private FrameworkElement? _activeVisual;
    // The label being typed: its editor on the canvas, its text box and its top-left in pixels.
    private Border? _labelEditor;
    private TextBox? _labelBox;
    private DrawingPoint _labelAtPx;

    private Task<List<DrawingRectangle>?>? _scanTask;
    private bool _scanApplied;
    private bool _scanWaitExpired;
    private string? _scanWarning;
    private bool _committing;
    private readonly RectangleGeometry _dimFull = new(), _dimHole = new();

    public DrawingRectangle ScreenBoundsPx => _frozen.Screen.Bounds;

    private DrawingRectangle MonitorPx => new(0, 0, _frozen.Image.Width, _frozen.Image.Height);

    public OverlayWindow(FrozenScreen frozen, CaptureSession session, OverlayOptions options)
    {
        _frozen = frozen;
        _session = session;
        _options = options;
        var origin = frozen.Screen.Bounds.Location;
        _windowRectsPx = options.WindowRectsVirtualPx
            .Select(r => new DrawingRectangle(r.X - origin.X, r.Y - origin.Y, r.Width, r.Height))
            .ToList();
        InitializeComponent();
        ScreenImage.Source = ImageInterop.ToBitmapSource(frozen.Image);
        DimPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, _dimFull, _dimHole);
        session.Attach(this);

        RootGrid.MouseLeftButtonDown += OnMouseDown;
        RootGrid.MouseMove += OnMouseMove;
        RootGrid.MouseLeftButtonUp += OnMouseUp;
        RootGrid.LostMouseCapture += OnLostMouseCapture;
        // The idle hint follows the cursor's monitor rather than repeating on every screen.
        RootGrid.MouseEnter += (_, _) => { if (_phase == Phase.Idle) IdleHint.Visibility = Visibility.Visible; };
        RootGrid.MouseLeave += (_, _) => IdleHint.Visibility = Visibility.Collapsed;
        PreviewKeyDown += OnKeyDown;
        Loaded += (_, _) =>
        {
            UpdateDim();
            PlaceIdleHint();
            IdleHint.Visibility = ScreenBoundsPx.Contains(System.Windows.Forms.Cursor.Position)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Position in physical pixels via Win32, bypassing WPF's DIP layout, so the
        // window covers exactly this monitor regardless of its DPI scale.
        var hwnd = new WindowInteropHelper(this).Handle;
        var b = _frozen.Screen.Bounds;
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HwndTopmost,
            b.X, b.Y, b.Width, b.Height, NativeMethods.SwpShowWindow);
    }

    private bool _closingFromSession;
    private bool _closed;

    /// <summary>Close initiated by the session itself (claim or finish); must not re-cancel,
    /// or claiming the active monitor would tear down the whole capture.</summary>
    internal void CloseFromSession()
    {
        _closingFromSession = true;
        Close();
    }

    /// <summary>A close NOT initiated by the session (Alt+F4, WM_CLOSE) cancels the capture,
    /// so the controller's await always completes and the app never wedges.</summary>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _closed = true;
        if (!_closingFromSession)
            _session.Cancel();
    }

    // ---- coordinate mapping ------------------------------------------------

    // The frozen bitmap is stretched to fill the client area, so the true mapping is
    // bitmap pixels over layout size. This stays correct even if the OS resizes the
    // window on a DPI change, where a cached DPI matrix would silently go stale.
    private (double X, double Y) PxPerDip() =>
        (_frozen.Image.Width / RootGrid.ActualWidth, _frozen.Image.Height / RootGrid.ActualHeight);

    private DrawingPoint PxFromDip(Point dip)
    {
        var (sx, sy) = PxPerDip();
        // Clamp to the inclusive edge (Width, not Width-1): FromDrag treats the endpoint
        // as an exclusive edge, so the last pixel row/column must remain selectable.
        int x = Math.Clamp((int)Math.Round(dip.X * sx), 0, _frozen.Image.Width);
        int y = Math.Clamp((int)Math.Round(dip.Y * sy), 0, _frozen.Image.Height);
        return new DrawingPoint(x, y);
    }

    private Rect DipFromPx(DrawingRectangle px)
    {
        var (sx, sy) = PxPerDip();
        return new Rect(px.X / sx, px.Y / sy, px.Width / sx, px.Height / sy);
    }

    private Point DipFromPx(DrawingPointF px)
    {
        var (sx, sy) = PxPerDip();
        return new Point(px.X / sx, px.Y / sy);
    }

    // ---- mouse -------------------------------------------------------------

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_committing)
            return;
        var px = PxFromDip(e.GetPosition(RootGrid));
        switch (_phase)
        {
            case Phase.Idle:
                _phase = Phase.Selecting;
                _dragStartPx = px;
                _session.ClaimActive(this);
                SetHover(DrawingRectangle.Empty);
                IdleHint.Visibility = Visibility.Collapsed;
                RootGrid.CaptureMouse();
                break;
            case Phase.Editing:
                // Clicking anywhere first finishes the label being typed.
                CommitLabel();
                if (!_selectionPx.Contains(px))
                    break;
                if (_tool == AnnotationKind.Text)
                {
                    StartLabel(px);
                    break;
                }
                _phase = Phase.Drawing;
                _drawStartPx = px;
                _activeVisual = MakeVisual(_tool, auto: false);
                RootGrid.CaptureMouse();
                break;
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var px = PxFromDip(e.GetPosition(RootGrid));
        switch (_phase)
        {
            case Phase.Idle:
                SetHover(WindowPicker.HitTest(_windowRectsPx, px, MonitorPx));
                break;
            case Phase.Selecting:
                _selectionPx = SelectionMath.FromDrag(_dragStartPx, px);
                RenderSelection();
                UpdateSizeBadge(px);
                break;
            case Phase.Drawing when _activeVisual is not null:
                PlaceVisual(_activeVisual, PendingAnnotation(px));
                break;
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        var px = PxFromDip(e.GetPosition(RootGrid));
        switch (_phase)
        {
            case Phase.Selecting:
                ReleaseCapture();
                var dragged = SelectionMath.FromDrag(_dragStartPx, px);
                if (SelectionMath.IsViableSelection(dragged))
                {
                    EnterEditing(dragged);
                    return;
                }
                // A click without a drag picks the window under it; on bare desktop it cancels.
                var window = WindowPicker.HitTest(_windowRectsPx, _dragStartPx, MonitorPx);
                if (window.IsEmpty)
                    _session.Cancel();
                else
                    EnterEditing(window);
                break;
            case Phase.Drawing:
                ReleaseCapture();
                FinishDrawing(px);
                _phase = Phase.Editing;
                break;
        }
    }

    private bool _releasingCapture;

    /// <summary>Our own release also raises LostMouseCapture; the flag tells the two apart.</summary>
    private void ReleaseCapture()
    {
        _releasingCapture = true;
        try { RootGrid.ReleaseMouseCapture(); }
        finally { _releasingCapture = false; }
    }

    /// <summary>
    /// Capture taken away mid-drag (Alt+Tab, a system dialog) means no mouse-up will come; without
    /// this the overlay would sit in a drag phase where only Esc works.
    /// </summary>
    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_releasingCapture)
            return;
        switch (_phase)
        {
            case Phase.Selecting:
                _phase = Phase.Idle;
                _selectionPx = DrawingRectangle.Empty;
                SelectionBorder.Visibility = Visibility.Collapsed;
                SizeBadge.Visibility = Visibility.Collapsed;
                UpdateDim();
                break;
            case Phase.Drawing:
                if (_activeVisual is not null)
                    OverlayCanvas.Children.Remove(_activeVisual);
                _activeVisual = null;
                _phase = Phase.Editing;
                break;
        }
    }

    private Annotation PendingAnnotation(DrawingPoint px)
    {
        var start = ClampPoint(_drawStartPx);
        var end = ClampPoint(px);
        return new Annotation(_tool, start, end);
    }

    private void FinishDrawing(DrawingPoint px)
    {
        var visual = _activeVisual;
        _activeVisual = null;
        if (visual is null)
            return;
        var annotation = PendingAnnotation(px);
        bool viable = annotation.Kind == AnnotationKind.Arrow
            ? Math.Abs(annotation.End.X - annotation.Start.X) + Math.Abs(annotation.End.Y - annotation.Start.Y) >= SelectionMath.MinimumSelectionSize
            : SelectionMath.IsViableSelection(annotation.Box);
        if (viable)
        {
            _marks.Add(new Mark(annotation, visual, Auto: false));
            PlaceVisual(visual, annotation);
            return;
        }
        OverlayCanvas.Children.Remove(visual);
        // A click with a box tool removes the topmost box under it (how auto-redactions are undone).
        if (annotation.Kind != AnnotationKind.Arrow)
        {
            var hit = _marks.LastOrDefault(m => m.Annotation.IsBox && m.Annotation.Box.Contains(_drawStartPx));
            if (hit is not null)
                RemoveMark(hit);
        }
    }

    // ---- keyboard ----------------------------------------------------------

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        // While a label is being typed, every other key belongs to its text box.
        if (_labelBox is not null)
        {
            if (e.Key == Key.Enter)
                CommitLabel();
            else if (e.Key == Key.Escape)
                DropLabel();
            else
                return;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _session.Cancel();
            return;
        }
        if (_committing)
        {
            e.Handled = true;
            return;
        }
        bool noMods = Keyboard.Modifiers == ModifierKeys.None;
        if (_phase == Phase.Idle && e.Key == Key.F && noMods)
        {
            e.Handled = true;
            _session.SelectFullScreenUnderCursor(this);
        }
        else if (_phase == Phase.Editing && e.Key == Key.Enter)
        {
            e.Handled = true;
            Commit();
        }
        else if (_phase == Phase.Editing && noMods && e.Key is Key.R or Key.A or Key.H or Key.T)
        {
            e.Handled = true;
            SetTool(e.Key switch
            {
                Key.A => AnnotationKind.Arrow,
                Key.H => AnnotationKind.Highlight,
                Key.T => AnnotationKind.Text,
                _ => AnnotationKind.Redact,
            });
        }
        else if (e.Key == Key.Z
                 && Keyboard.Modifiers == ModifierKeys.Control
                 && _phase == Phase.Editing
                 && _marks.Count > 0)
        {
            e.Handled = true;
            RemoveMark(_marks[^1]);
        }
    }

    private void RedactToolButton_Click(object sender, RoutedEventArgs e) => SetTool(AnnotationKind.Redact);
    private void ArrowToolButton_Click(object sender, RoutedEventArgs e) => SetTool(AnnotationKind.Arrow);
    private void HighlightToolButton_Click(object sender, RoutedEventArgs e) => SetTool(AnnotationKind.Highlight);
    private void TextToolButton_Click(object sender, RoutedEventArgs e) => SetTool(AnnotationKind.Text);
    private void CommitButton_Click(object sender, RoutedEventArgs e) => Commit();

    private void SetTool(AnnotationKind tool)
    {
        _tool = tool;
        RedactToolButton.Background = tool == AnnotationKind.Redact ? ActiveToolBrush : IdleToolBrush;
        ArrowToolButton.Background = tool == AnnotationKind.Arrow ? ActiveToolBrush : IdleToolBrush;
        HighlightToolButton.Background = tool == AnnotationKind.Highlight ? ActiveToolBrush : IdleToolBrush;
        TextToolButton.Background = tool == AnnotationKind.Text ? ActiveToolBrush : IdleToolBrush;
    }

    // ---- text labels -------------------------------------------------------

    /// <summary>Opens a text box at the click point, styled like the tag it will become.</summary>
    private void StartLabel(DrawingPoint px)
    {
        _labelAtPx = px;
        _labelBox = new TextBox
        {
            MaxLength = 200,
            FontFamily = new FontFamily("Segoe UI"),
            FontWeight = FontWeights.Bold,
            FontSize = LabelRenderer.FontPx, // DIPs: the tag is drawn at the monitor's DPI scale
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinWidth = 8,
        };
        // The text box adds about 2 DIPs of its own inset on each side.
        _labelEditor = new Border
        {
            Background = ArrowBrush,
            CornerRadius = new CornerRadius(LabelRenderer.RadiusPx),
            Padding = new Thickness(LabelRenderer.PadX - 2, LabelRenderer.PadY, LabelRenderer.PadX - 2, LabelRenderer.PadY),
            Child = _labelBox,
        };
        Panel.SetZIndex(_labelEditor, 9);
        var at = DipFromPx((DrawingPointF)px);
        Canvas.SetLeft(_labelEditor, at.X);
        Canvas.SetTop(_labelEditor, at.Y);
        OverlayCanvas.Children.Add(_labelEditor);
        // A click inside the editor (its padding too) must not reach the canvas handler.
        _labelEditor.MouseDown += (_, e) => e.Handled = true;
        var box = _labelBox;
        box.Loaded += (_, _) => box.Focus();
        // Focus leaving (toolbar click, Tab) finishes the label; stale handlers see a different box.
        box.LostKeyboardFocus += (_, _) =>
        {
            if (ReferenceEquals(_labelBox, box))
                CommitLabel();
        };
    }

    /// <summary>Swaps the text box for the rendered tag; empty text adds nothing.</summary>
    private void CommitLabel()
    {
        if (_labelBox is null)
            return;
        var annotation = Annotation.Label(_labelAtPx, _labelBox.Text, (float)PxPerDip().X);
        DropLabel();
        using var bitmap = LabelRenderer.Render(annotation.Text, annotation.TextScale);
        if (bitmap is null)
            return;
        // The same placement rule as the composer: shifted to stay inside the selection.
        var fit = LabelRenderer.Fit(
            new DrawingPoint(annotation.Start.X - _selectionPx.X, annotation.Start.Y - _selectionPx.Y),
            bitmap.Size, _selectionPx.Size);
        var image = new Image
        {
            Source = ImageInterop.ToBitmapSourceWithAlpha(bitmap),
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        Panel.SetZIndex(image, 3);
        OverlayCanvas.Children.Add(image);
        PlaceOnCanvas(image, DipFromPx(new DrawingRectangle(
            new DrawingPoint(fit.X + _selectionPx.X, fit.Y + _selectionPx.Y), bitmap.Size)));
        _marks.Add(new Mark(annotation, image, Auto: false));
    }

    /// <summary>Removes the label being typed; the capture itself carries on.</summary>
    private void DropLabel()
    {
        _labelBox = null; // first, so the focus-loss handler sees it as already finished
        if (_labelEditor is not null)
            OverlayCanvas.Children.Remove(_labelEditor);
        _labelEditor = null;
        Focus(); // keys come back to the overlay
    }

    // ---- phase changes -----------------------------------------------------

    /// <summary>Called by the session for F: this overlay's whole monitor becomes the selection.</summary>
    internal void SelectWholeMonitor()
    {
        if (_phase != Phase.Idle)
            return;
        EnterEditing(MonitorPx);
    }

    private void EnterEditing(DrawingRectangle selection)
    {
        _session.ClaimActive(this);
        _selectionPx = selection;
        _phase = Phase.Editing;
        SetHover(DrawingRectangle.Empty);
        IdleHint.Visibility = Visibility.Collapsed;
        SizeBadge.Visibility = Visibility.Collapsed;
        RenderSelection();
        SetTool(AnnotationKind.Redact);
        ShowEditChrome();
        if (_options.AutoRedactSecrets)
            StartScan();
    }

    private async void StartScan()
    {
        SetStatus("Scanning for secrets...");
        Task<List<DrawingRectangle>?> task;
        try
        {
            task = SecretDetector.DetectAsync(_frozen.Image, _selectionPx);
        }
        catch (Exception ex)
        {
            Logger.Log("Secret scan could not start", ex);
            SetStatus("Secret scan failed; check the capture yourself.");
            // Kept as a faulted task so Commit still raises the tray warning; the status line
            // closes with the overlay.
            _scanTask = Task.FromException<List<DrawingRectangle>?>(ex);
            return;
        }
        _scanTask = task;
        try
        {
            ApplyScan(await task);
        }
        catch (Exception ex)
        {
            Logger.Log("Secret scan failed", ex);
            if (!_closed)
                SetStatus("Secret scan failed; check the capture yourself.");
        }
    }

    /// <summary>Adds detected boxes as removable redactions. Idempotent: Commit may apply first.</summary>
    private void ApplyScan(List<DrawingRectangle>? boxes)
    {
        if (_scanApplied || _closed)
            return;
        _scanApplied = true;
        if (boxes is null)
        {
            _scanWarning = "Automatic redaction unavailable: no Windows OCR language installed";
            SetStatus(_scanWarning);
            return;
        }
        int added = 0;
        foreach (var raw in boxes)
        {
            var box = SelectionMath.Clamp(raw, _selectionPx);
            if (box.IsEmpty)
                continue;
            var annotation = Annotation.Redaction(box);
            var visual = MakeVisual(AnnotationKind.Redact, auto: true);
            PlaceVisual(visual, annotation);
            _marks.Add(new Mark(annotation, visual, Auto: true));
            added++;
        }
        SetStatus(added switch
        {
            0 => null,
            1 => "1 possible secret blacked out (click it to undo)",
            _ => $"{added} possible secrets blacked out (click one to undo)",
        });
    }

    private async void Commit()
    {
        if (_committing || _phase != Phase.Editing)
            return;
        CommitLabel(); // the ✓ button keeps a label still being typed
        _committing = true;
        // A scan can finish before its continuation applies it; apply it here (idempotent).
        if (_scanTask is { IsCompletedSuccessfully: true } done)
            ApplyScan(done.Result);

        // Enter during a scan waits for it, so a quick Enter still hides what the scan finds.
        if (_scanTask is { } scan && !_scanApplied && !_scanWaitExpired)
        {
            SetStatus("Finishing secret scan...");
            var finished = await Task.WhenAny(scan, Task.Delay(ScanWaitMs));
            if (_closed)
                return;
            if (finished == scan && scan.IsCompletedSuccessfully)
                ApplyScan(scan.Result);
            else
            {
                // Saving unscanned is the user's call, not a timeout's: the next Enter confirms it.
                _scanWaitExpired = true;
                _committing = false;
                SetStatus("Secret scan not finished. Press Enter again to save without automatic redaction.");
                return;
            }
        }
        string? warning = _scanTask is null || _scanApplied ? _scanWarning
            : "The secret scan did not finish, so nothing was blacked out automatically. Check the capture before sharing it.";

        // Marks are stored in screen pixels; the composer wants them crop-relative.
        var relative = _marks
            .Select(m => m.Annotation.Offset(-_selectionPx.X, -_selectionPx.Y))
            .ToList();
        _session.Complete(new OverlayResult(_frozen.Image, _selectionPx, relative, warning));
    }

    private void RemoveMark(Mark mark)
    {
        _marks.Remove(mark);
        OverlayCanvas.Children.Remove(mark.Visual);
    }

    // ---- visuals -----------------------------------------------------------

    private void SetHover(DrawingRectangle hover)
    {
        if (hover == _hoverPx)
            return;
        _hoverPx = hover;
        if (hover.IsEmpty)
        {
            HoverBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            HoverBorder.Visibility = Visibility.Visible;
            PlaceOnCanvas(HoverBorder, DipFromPx(hover));
        }
        UpdateDim();
    }

    private void RenderSelection()
    {
        SelectionBorder.Visibility = Visibility.Visible;
        PlaceOnCanvas(SelectionBorder, DipFromPx(_selectionPx));
        UpdateDim();
    }

    private void UpdateDim()
    {
        // Mutated in place: this runs on every mouse move, so no geometry is allocated here.
        _dimFull.Rect = new Rect(0, 0, RootGrid.ActualWidth, RootGrid.ActualHeight);
        var bright = _phase == Phase.Idle ? _hoverPx : _selectionPx;
        _dimHole.Rect = bright.IsEmpty ? new Rect() : DipFromPx(bright); // zero-size hole: all dimmed
    }

    private void UpdateSizeBadge(DrawingPoint cursorPx)
    {
        SizeBadge.Visibility = Visibility.Visible;
        SizeText.Text = $"{_selectionPx.Width} × {_selectionPx.Height}";
        var (sx, sy) = PxPerDip();
        double x = cursorPx.X / sx + 16;
        double y = cursorPx.Y / sy + 16;
        SizeBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        x = Math.Min(x, RootGrid.ActualWidth - SizeBadge.DesiredSize.Width - 8);
        y = Math.Min(y, RootGrid.ActualHeight - SizeBadge.DesiredSize.Height - 8);
        Canvas.SetLeft(SizeBadge, x);
        Canvas.SetTop(SizeBadge, y);
    }

    private void PlaceIdleHint()
    {
        IdleHint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(IdleHint, Math.Max(8, (RootGrid.ActualWidth - IdleHint.DesiredSize.Width) / 2));
        Canvas.SetTop(IdleHint, 16);
    }

    private void SetStatus(string? text)
    {
        if (_closed)
            return;
        StatusText.Text = text ?? "";
        StatusText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (_phase is Phase.Editing or Phase.Drawing)
            PlaceHint();
    }

    private void ShowEditChrome()
    {
        HintBadge.Visibility = Visibility.Visible;
        PlaceHint();

        var sel = DipFromPx(_selectionPx);
        Toolbar.Visibility = Visibility.Visible;
        Toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Toolbar.DesiredSize;
        double y = sel.Bottom + 10;
        if (y + size.Height > RootGrid.ActualHeight - 8)
            y = sel.Bottom - size.Height - 10; // full-screen or bottom-edge selections: inside
        double x = Math.Max(8, Math.Min(sel.Right - size.Width, RootGrid.ActualWidth - size.Width - 8));
        Canvas.SetLeft(Toolbar, x);
        Canvas.SetTop(Toolbar, y);
    }

    private void PlaceHint()
    {
        var sel = DipFromPx(_selectionPx);
        HintBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double hintY = sel.Top - HintBadge.DesiredSize.Height - 10;
        if (hintY < 8)
            hintY = sel.Top + 10;
        double hintX = Math.Max(8, Math.Min(sel.Left, RootGrid.ActualWidth - HintBadge.DesiredSize.Width - 8));
        Canvas.SetLeft(HintBadge, hintX);
        Canvas.SetTop(HintBadge, hintY);
    }

    private FrameworkElement MakeVisual(AnnotationKind kind, bool auto)
    {
        FrameworkElement visual;
        int z;
        switch (kind)
        {
            case AnnotationKind.Arrow:
                var (sx, _) = PxPerDip();
                var shaft = new Line
                {
                    Stroke = ArrowBrush,
                    StrokeThickness = ArrowGeometry.StrokePx / sx,
                    StrokeStartLineCap = PenLineCap.Round,
                };
                var head = new Polygon { Fill = ArrowBrush };
                var canvas = new Canvas();
                canvas.Children.Add(shaft);
                canvas.Children.Add(head);
                visual = canvas;
                z = 2;
                break;
            case AnnotationKind.Highlight:
                // WPF draws a Rectangle's stroke inside its bounds, matching the composer's
                // inset frame; the thickness converts physical pixels to DIPs.
                visual = new WpfRectangle
                {
                    Fill = HighlightBrush,
                    Stroke = HighlightBorderBrush,
                    StrokeThickness = ImageComposer.HighlightBorderPx / PxPerDip().X,
                };
                z = 1;
                break;
            default:
                // Auto boxes get an amber dashed outline so you can tell them from your own.
                visual = auto
                    ? new WpfRectangle { Fill = Brushes.Black, Stroke = AutoOutlineBrush, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 } }
                    : new WpfRectangle { Fill = Brushes.Black };
                z = 4;
                break;
        }
        visual.IsHitTestVisible = false;
        Panel.SetZIndex(visual, z);
        OverlayCanvas.Children.Add(visual);
        return visual;
    }

    private void PlaceVisual(FrameworkElement visual, Annotation a)
    {
        if (a.Kind != AnnotationKind.Arrow)
        {
            PlaceOnCanvas(visual, DipFromPx(a.Box));
            return;
        }
        var canvas = (Canvas)visual;
        var shaft = (Line)canvas.Children[0];
        var head = (Polygon)canvas.Children[1];
        var (shaftEnd, tip, left, right) = ArrowGeometry.Compute(a.Start, a.End);
        var s = DipFromPx((DrawingPointF)a.Start);
        var se = DipFromPx(shaftEnd);
        shaft.X1 = s.X; shaft.Y1 = s.Y; shaft.X2 = se.X; shaft.Y2 = se.Y;
        head.Points = new PointCollection { DipFromPx(tip), DipFromPx(left), DipFromPx(right) };
    }

    private static void PlaceOnCanvas(FrameworkElement element, Rect dip)
    {
        Canvas.SetLeft(element, dip.X);
        Canvas.SetTop(element, dip.Y);
        element.Width = dip.Width;
        element.Height = dip.Height;
    }

    private DrawingPoint ClampPoint(DrawingPoint p) => new(
        Math.Clamp(p.X, _selectionPx.Left, _selectionPx.Right),
        Math.Clamp(p.Y, _selectionPx.Top, _selectionPx.Bottom));

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
