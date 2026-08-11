using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using QuickSnip.Core;
using QuickSnip.Interop;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace QuickSnip.Capture;

/// <summary>
/// Full-screen overlay for one monitor: dimmed frozen screenshot, drag selection,
/// then an optional redact phase before commit. All geometry is tracked in physical
/// pixels of the frozen bitmap; DIPs are only used to place WPF visuals.
/// </summary>
public partial class OverlayWindow : Window
{
    private enum Phase { Idle, Selecting, Redacting, RedactDragging }

    private readonly FrozenScreen _frozen;
    private readonly CaptureSession _session;

    private Phase _phase = Phase.Idle;
    private DrawingPoint _dragStartPx;
    private DrawingRectangle _selectionPx;
    private readonly List<DrawingRectangle> _redactionsPx = new();
    private readonly List<WpfRectangle> _redactionVisuals = new();
    private DrawingPoint _redactStartPx;
    private WpfRectangle? _activeRedactVisual;

    public DrawingRectangle ScreenBoundsPx => _frozen.Screen.Bounds;

    public OverlayWindow(FrozenScreen frozen, CaptureSession session)
    {
        _frozen = frozen;
        _session = session;
        InitializeComponent();
        ScreenImage.Source = ImageInterop.ToBitmapSource(frozen.Image);
        session.Attach(this);

        RootGrid.MouseLeftButtonDown += OnMouseDown;
        RootGrid.MouseMove += OnMouseMove;
        RootGrid.MouseLeftButtonUp += OnMouseUp;
        PreviewKeyDown += OnKeyDown;
        Loaded += (_, _) => UpdateDim();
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

    // ---- mouse -------------------------------------------------------------

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var px = PxFromDip(e.GetPosition(RootGrid));
        switch (_phase)
        {
            case Phase.Idle:
                _phase = Phase.Selecting;
                _dragStartPx = px;
                _session.ClaimActive(this);
                RootGrid.CaptureMouse();
                break;
            case Phase.Redacting when _selectionPx.Contains(px):
                _phase = Phase.RedactDragging;
                _redactStartPx = px;
                _activeRedactVisual = MakeRedactionVisual();
                RootGrid.CaptureMouse();
                break;
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var px = PxFromDip(e.GetPosition(RootGrid));
        switch (_phase)
        {
            case Phase.Selecting:
                _selectionPx = SelectionMath.FromDrag(_dragStartPx, px);
                RenderSelection();
                UpdateSizeBadge(px);
                break;
            case Phase.RedactDragging when _activeRedactVisual is not null:
                var box = ClampToSelection(SelectionMath.FromDrag(_redactStartPx, px));
                PlaceOnCanvas(_activeRedactVisual, DipFromPx(box));
                break;
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        var px = PxFromDip(e.GetPosition(RootGrid));
        switch (_phase)
        {
            case Phase.Selecting:
                RootGrid.ReleaseMouseCapture();
                _selectionPx = SelectionMath.FromDrag(_dragStartPx, px);
                if (!SelectionMath.IsViableSelection(_selectionPx))
                {
                    // A click without a drag: treat as cancel, same as Snipping Tool.
                    _session.Cancel();
                    return;
                }
                _phase = Phase.Redacting;
                RenderSelection();
                SizeBadge.Visibility = Visibility.Collapsed;
                ShowRedactChrome();
                break;
            case Phase.RedactDragging:
                RootGrid.ReleaseMouseCapture();
                var box = ClampToSelection(SelectionMath.FromDrag(_redactStartPx, px));
                if (SelectionMath.IsViableSelection(box) && _activeRedactVisual is not null)
                {
                    _redactionsPx.Add(box);
                    _redactionVisuals.Add(_activeRedactVisual);
                    PlaceOnCanvas(_activeRedactVisual, DipFromPx(box));
                }
                else if (_activeRedactVisual is not null)
                {
                    OverlayCanvas.Children.Remove(_activeRedactVisual);
                }
                _activeRedactVisual = null;
                _phase = Phase.Redacting;
                break;
        }
    }

    // ---- keyboard ----------------------------------------------------------

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _session.Cancel();
        }
        else if (e.Key == Key.Enter && _phase == Phase.Redacting)
        {
            e.Handled = true;
            Commit();
        }
        else if (e.Key == Key.Z
                 && Keyboard.Modifiers == ModifierKeys.Control
                 && _phase == Phase.Redacting
                 && _redactionsPx.Count > 0)
        {
            e.Handled = true;
            _redactionsPx.RemoveAt(_redactionsPx.Count - 1);
            var visual = _redactionVisuals[^1];
            _redactionVisuals.RemoveAt(_redactionVisuals.Count - 1);
            OverlayCanvas.Children.Remove(visual);
        }
    }

    private void CommitButton_Click(object sender, RoutedEventArgs e) => Commit();

    private void Commit()
    {
        // Redactions are stored in screen pixels; the composer wants them crop-relative.
        var relative = _redactionsPx
            .Select(r => new DrawingRectangle(r.X - _selectionPx.X, r.Y - _selectionPx.Y, r.Width, r.Height))
            .ToList();
        _session.Complete(new OverlayResult(_frozen.Image, _selectionPx, relative));
    }

    // ---- visuals -----------------------------------------------------------

    private void RenderSelection()
    {
        var dip = DipFromPx(_selectionPx);
        SelectionBorder.Visibility = Visibility.Visible;
        PlaceOnCanvas(SelectionBorder, dip);
        UpdateDim();
    }

    private void UpdateDim()
    {
        var full = new RectangleGeometry(new Rect(0, 0, RootGrid.ActualWidth, RootGrid.ActualHeight));
        if (_phase == Phase.Idle || _selectionPx.IsEmpty)
        {
            DimPath.Data = full;
            return;
        }
        DimPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full,
            new RectangleGeometry(DipFromPx(_selectionPx)));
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

    private void ShowRedactChrome()
    {
        var sel = DipFromPx(_selectionPx);

        HintBadge.Visibility = Visibility.Visible;
        HintBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double hintY = sel.Top - HintBadge.DesiredSize.Height - 10;
        if (hintY < 8)
            hintY = sel.Top + 10;
        double hintX = Math.Max(8, Math.Min(sel.Left, RootGrid.ActualWidth - HintBadge.DesiredSize.Width - 8));
        Canvas.SetLeft(HintBadge, hintX);
        Canvas.SetTop(HintBadge, hintY);

        CommitButton.Visibility = Visibility.Visible;
        double btnY = sel.Bottom + 10;
        if (btnY + CommitButton.Height > RootGrid.ActualHeight - 8)
            btnY = sel.Bottom - CommitButton.Height - 10;
        double btnX = Math.Max(8, Math.Min(sel.Right - CommitButton.Width, RootGrid.ActualWidth - CommitButton.Width - 8));
        Canvas.SetLeft(CommitButton, btnX);
        Canvas.SetTop(CommitButton, btnY);
    }

    private WpfRectangle MakeRedactionVisual()
    {
        var r = new WpfRectangle { Fill = Brushes.Black, IsHitTestVisible = false };
        OverlayCanvas.Children.Insert(1, r); // above the selection border, below the badges
        return r;
    }

    private static void PlaceOnCanvas(FrameworkElement element, Rect dip)
    {
        Canvas.SetLeft(element, dip.X);
        Canvas.SetTop(element, dip.Y);
        element.Width = dip.Width;
        element.Height = dip.Height;
    }

    private DrawingRectangle ClampToSelection(DrawingRectangle r) =>
        SelectionMath.Clamp(r, _selectionPx);
}
