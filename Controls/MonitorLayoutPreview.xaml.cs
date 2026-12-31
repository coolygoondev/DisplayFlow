using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DisplayFlow.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using UserControl = System.Windows.Controls.UserControl;

namespace DisplayFlow.Controls;

public partial class MonitorLayoutPreview : UserControl
{
    public static readonly DependencyProperty MonitorsProperty = DependencyProperty.Register(
        nameof(Monitors),
        typeof(IEnumerable<MonitorConfig>),
        typeof(MonitorLayoutPreview),
        new PropertyMetadata(null, OnMonitorsChanged));

    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact),
        typeof(bool),
        typeof(MonitorLayoutPreview),
        new PropertyMetadata(false, OnLayoutOptionChanged));

    public static readonly DependencyProperty LayoutVersionProperty = DependencyProperty.Register(
        nameof(LayoutVersion),
        typeof(int),
        typeof(MonitorLayoutPreview),
        new PropertyMetadata(0, OnLayoutOptionChanged));

    public static readonly DependencyProperty AllowDragProperty = DependencyProperty.Register(
        nameof(AllowDrag),
        typeof(bool),
        typeof(MonitorLayoutPreview),
        new PropertyMetadata(false, OnLayoutOptionChanged));

    public event Action? LayoutChanged;

    public IEnumerable<MonitorConfig>? Monitors
    {
        get => (IEnumerable<MonitorConfig>?)GetValue(MonitorsProperty);
        set => SetValue(MonitorsProperty, value);
    }

    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public int LayoutVersion
    {
        get => (int)GetValue(LayoutVersionProperty);
        set => SetValue(LayoutVersionProperty, value);
    }

    public bool AllowDrag
    {
        get => (bool)GetValue(AllowDragProperty);
        set => SetValue(AllowDragProperty, value);
    }

    private INotifyCollectionChanged? _subscribedCollection;

    // Drag state
    private Border? _dragElement;
    private MonitorConfig? _dragMonitor;
    private Point _dragStartCanvas;
    private double _dragStartPixelX;
    private double _dragStartPixelY;
    private bool _wasCtrlHeld;
    private double _currentScale = 1.0;
    private double _currentMinX;
    private double _currentMinY;
    private double _currentStartX;
    private double _currentStartY;
    private List<MonitorConfig> _currentActive = [];
    private TextBlock? _dragPosLabel;

    public MonitorLayoutPreview()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw(animate: false);
        Loaded += (_, _) => Redraw(animate: false);
    }

    private static void OnMonitorsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (MonitorLayoutPreview)d;
        if (control._subscribedCollection != null)
            control._subscribedCollection.CollectionChanged -= control.OnCollectionChanged;

        if (e.NewValue is INotifyCollectionChanged ncc)
        {
            control._subscribedCollection = ncc;
            ncc.CollectionChanged += control.OnCollectionChanged;
        }
        else
        {
            control._subscribedCollection = null;
        }

        control.Redraw(animate: !control.Compact);
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Redraw(animate: !Compact);

    private static void OnLayoutOptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (MonitorLayoutPreview)d;
        if (control._dragMonitor != null) return;
        control.Redraw(animate: !control.Compact && e.Property == LayoutVersionProperty);
    }

    private void Redraw(bool animate)
    {
        PreviewCanvas.Children.Clear();

        double canvasW = ActualWidth;
        double canvasH = ActualHeight;
        if (canvasW <= 2 || canvasH <= 2 || Monitors == null)
            return;

        var active = Monitors.Where(m => m.IsActive && m.Width > 0 && m.Height > 0).ToList();
        if (active.Count == 0)
            return;

        _currentActive = active;

        // Exact 1:1 bounding box in real Windows virtual desktop pixels
        double minX = active.Min(m => (double)m.PositionX);
        double minY = active.Min(m => (double)m.PositionY);
        double maxX = active.Max(m => (double)m.PositionX + m.Width);
        double maxY = active.Max(m => (double)m.PositionY + m.Height);

        double totalW = Math.Max(1, maxX - minX);
        double totalH = Math.Max(1, maxY - minY);

        double pad = Compact ? 2.0 : (AllowDrag ? 28.0 : 18.0);
        double availW = Math.Max(1, canvasW - pad * 2.0);
        double availH = Math.Max(1, canvasH - pad * 2.0);

        // Strictly uniform scale so aspect ratios, alignment, and vertical offsets stay 1:1
        double scale = Math.Min(availW / totalW, availH / totalH);
        double drawW = totalW * scale;
        double drawH = totalH * scale;
        double startX = (canvasW - drawW) / 2.0;
        double startY = (canvasH - drawH) / 2.0;

        _currentScale = scale;
        _currentMinX = minX;
        _currentMinY = minY;
        _currentStartX = startX;
        _currentStartY = startY;

        Brush accentBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
        Brush cardFill = new SolidColorBrush(Color.FromRgb(30, 30, 36));
        Brush primaryFill = new SolidColorBrush(Color.FromRgb(40, 29, 31));
        Brush borderNormal = new SolidColorBrush(Color.FromRgb(98, 98, 114));
        Brush textPrimary = new SolidColorBrush(Color.FromRgb(244, 244, 245));
        Brush textMuted = new SolidColorBrush(Color.FromRgb(161, 161, 170));

        // Draw primary last so its accent border is cleanly visible on shared edges
        foreach (var mon in active.OrderBy(m => m.IsPrimary))
        {
            double x = startX + (mon.PositionX - minX) * scale;
            double y = startY + (mon.PositionY - minY) * scale;
            double w = mon.Width * scale;
            double h = mon.Height * scale;

            if (Compact)
            {
                var rect = new Border
                {
                    Width = Math.Max(2, w),
                    Height = Math.Max(2, h),
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(28, 28, 32)),
                    BorderThickness = new Thickness(0.6),
                    CornerRadius = new CornerRadius(1.0),
                    Opacity = mon.IsPrimary ? 1.0 : 0.88
                };
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
                PreviewCanvas.Children.Add(rect);
            }
            else
            {
                var stack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    Margin = new Thickness(4, 2, 4, 2)
                };

                var nameText = new TextBlock
                {
                    Text = mon.FriendlyName,
                    Foreground = textPrimary,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = Math.Clamp(h * 0.19, 9.5, 13.5),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center
                };
                stack.Children.Add(nameText);

                if (h >= 40 && w >= 64)
                {
                    var resText = new TextBlock
                    {
                        Text = $"{mon.Width}×{mon.Height}",
                        Foreground = textMuted,
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = Math.Clamp(h * 0.125, 8.5, 10.5),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        Margin = new Thickness(0, 1, 0, 0)
                    };
                    stack.Children.Add(resText);
                }

                TextBlock? posText = null;
                if (h >= 56 && w >= 74)
                {
                    posText = new TextBlock
                    {
                        Text = $"({mon.PositionX}, {mon.PositionY})",
                        Foreground = new SolidColorBrush(Color.FromRgb(126, 126, 138)),
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = 9,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        Margin = new Thickness(0, 1, 0, 0)
                    };
                    stack.Children.Add(posText);
                }

                var border = new Border
                {
                    Width = w,
                    Height = h,
                    Background = mon.IsPrimary ? primaryFill : cardFill,
                    BorderBrush = mon.IsPrimary ? accentBrush : borderNormal,
                    BorderThickness = new Thickness(mon.IsPrimary ? 1.8 : 1.0),
                    CornerRadius = new CornerRadius(2),
                    Child = stack,
                    Cursor = AllowDrag ? Cursors.SizeAll : Cursors.Arrow,
                    ToolTip = AllowDrag
                        ? $"{mon.FriendlyName} — Ziehen zum Anordnen\n{mon.Width}×{mon.Height} @ {mon.RefreshRateRounded} Hz • ({mon.PositionX}, {mon.PositionY})"
                        : $"{mon.FriendlyName}\nAuflösung: {mon.Width}×{mon.Height} @ {mon.RefreshRateRounded} Hz\nPosition: ({mon.PositionX}, {mon.PositionY}) • DPI: {mon.DpiPercent}%"
                };

                if (AllowDrag)
                {
                    MonitorConfig capturedMon = mon;
                    TextBlock? capturedPosLabel = posText;
                    border.MouseLeftButtonDown += (_, e) => BeginDrag(border, capturedMon, capturedPosLabel, e);
                    border.MouseMove += (_, e) => ContinueDrag(e);
                    border.MouseLeftButtonUp += (_, e) => EndDrag(e);
                    border.LostMouseCapture += (_, _) => FinishDragState();
                }

                Canvas.SetLeft(border, x);
                Canvas.SetTop(border, y);
                Canvas.SetZIndex(border, mon.IsPrimary ? 10 : 1);
                PreviewCanvas.Children.Add(border);

                if (animate && IsLoaded)
                {
                    border.Opacity = 0;
                    var scaleTransform = new ScaleTransform(0.95, 0.95);
                    border.RenderTransformOrigin = new Point(0.5, 0.5);
                    border.RenderTransform = scaleTransform;

                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    border.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                    scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                    scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                }
            }
        }
    }

    private void BeginDrag(Border element, MonitorConfig monitor, TextBlock? posLabel, MouseButtonEventArgs e)
    {
        _dragElement = element;
        _dragMonitor = monitor;
        _dragPosLabel = posLabel;
        _dragStartCanvas = e.GetPosition(PreviewCanvas);
        _dragStartPixelX = monitor.PositionX;
        _dragStartPixelY = monitor.PositionY;
        _wasCtrlHeld = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        Canvas.SetZIndex(element, 100);
        element.Opacity = 0.88;
        element.CaptureMouse();
        e.Handled = true;
    }

    private void ContinueDrag(MouseEventArgs e)
    {
        if (_dragElement == null || _dragMonitor == null || _currentScale <= 0)
            return;

        Point current = e.GetPosition(PreviewCanvas);
        bool ctrlHeld = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        // Re-anchor on Ctrl toggle so the monitor never jumps when entering/leaving precision mode
        if (ctrlHeld != _wasCtrlHeld)
        {
            _wasCtrlHeld = ctrlHeld;
            _dragStartCanvas = current;
            _dragStartPixelX = _dragMonitor.PositionX;
            _dragStartPixelY = _dragMonitor.PositionY;
        }

        double speedFactor = ctrlHeld ? 0.2 : 1.0;
        double dxPixels = ((current.X - _dragStartCanvas.X) / _currentScale) * speedFactor;
        double dyPixels = ((current.Y - _dragStartCanvas.Y) / _currentScale) * speedFactor;

        double rawX = _dragStartPixelX + dxPixels;
        double rawY = _dragStartPixelY + dyPixels;

        var (finalX, finalY) = ctrlHeld
            ? (rawX, rawY) // No magnetic snap while holding Ctrl for exact pixel placement
            : ApplyMagneticSnap(_dragMonitor, rawX, rawY);

        _dragMonitor.PositionX = (int)Math.Round(finalX);
        _dragMonitor.PositionY = (int)Math.Round(finalY);

        double canvasX = _currentStartX + (_dragMonitor.PositionX - _currentMinX) * _currentScale;
        double canvasY = _currentStartY + (_dragMonitor.PositionY - _currentMinY) * _currentScale;
        Canvas.SetLeft(_dragElement, canvasX);
        Canvas.SetTop(_dragElement, canvasY);

        if (_dragPosLabel != null)
            _dragPosLabel.Text = $"({_dragMonitor.PositionX}, {_dragMonitor.PositionY})";
    }

    private void EndDrag(MouseButtonEventArgs e)
    {
        if (_dragElement == null || _dragMonitor == null)
            return;

        e.Handled = true;
        _dragElement.ReleaseMouseCapture();
        FinishDragState();
    }

    private void FinishDragState()
    {
        if (_dragMonitor == null)
            return;

        // Normalize coordinates so the Primary monitor stays at (0, 0)
        var primary = _currentActive.FirstOrDefault(m => m.IsPrimary) ?? _currentActive.FirstOrDefault();
        if (primary != null && (primary.PositionX != 0 || primary.PositionY != 0))
        {
            int offX = primary.PositionX;
            int offY = primary.PositionY;
            foreach (var m in _currentActive)
            {
                m.PositionX -= offX;
                m.PositionY -= offY;
            }
        }

        if (_dragElement != null)
            _dragElement.Opacity = 1.0;

        _dragElement = null;
        _dragMonitor = null;
        _dragPosLabel = null;

        Redraw(animate: false);
        LayoutChanged?.Invoke();
    }

    private (double X, double Y) ApplyMagneticSnap(MonitorConfig dragged, double rawX, double rawY)
    {
        double snapThreshold = 14.0 / Math.Max(0.001, _currentScale);
        double bestX = rawX;
        double bestY = rawY;
        double bestDx = snapThreshold;
        double bestDy = snapThreshold;

        double dw = dragged.Width;
        double dh = dragged.Height;

        foreach (var other in _currentActive)
        {
            if (ReferenceEquals(other, dragged))
                continue;

            double ox = other.PositionX;
            double oy = other.PositionY;
            double ow = other.Width;
            double oh = other.Height;

            // Horizontal edge snaps: left-to-right, right-to-left, left-to-left, right-to-right, center-to-center
            double[] xTargets =
            [
                ox + ow,           // dragged left touches other right
                ox - dw,           // dragged right touches other left
                ox,                // align left edges
                ox + ow - dw,      // align right edges
                ox + (ow - dw) / 2 // align horizontal centers
            ];

            foreach (var target in xTargets)
            {
                double diff = Math.Abs(rawX - target);
                if (diff < bestDx)
                {
                    bestDx = diff;
                    bestX = target;
                }
            }

            // Vertical edge snaps: top-to-bottom, bottom-to-top, top-to-top, bottom-to-bottom, center-to-center
            double[] yTargets =
            [
                oy + oh,           // dragged top touches other bottom
                oy - dh,           // dragged bottom touches other top
                oy,                // align top edges
                oy + oh - dh,      // align bottom edges
                oy + (oh - dh) / 2 // align vertical centers
            ];

            foreach (var target in yTargets)
            {
                double diff = Math.Abs(rawY - target);
                if (diff < bestDy)
                {
                    bestDy = diff;
                    bestY = target;
                }
            }
        }

        return (bestX, bestY);
    }
}
