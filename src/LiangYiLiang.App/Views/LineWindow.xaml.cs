using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LiangYiLiang.App.Interop;
using LiangYiLiang.App.Services;
using LiangYiLiang.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace LiangYiLiang.App.Views;

/// <summary>
/// The transparent window along the top edge of the active monitor. It never
/// activates on a normal click, lets the mouse pass through everything except
/// its cards and search button, and slides like an auto-hiding dock.
/// </summary>
public partial class LineWindow : Window, IPegCardHost
{
    private const double RopeTop = 10;
    private const double PinAbove = 9.5;
    private const double RevealDelayMs = 250;
    private const double RetractDelayMs = 480;
    private const double PeekSeconds = 2.5;
    private const double HiddenExtra = 28;

    private readonly LineController _controller;
    private readonly DispatcherTimer _mouseTimer;
    private readonly DispatcherTimer _breezeTimer;
    private readonly DispatcherTimer _screenshotPreviewTimer;
    private readonly Random _random = new();
    private readonly Dictionary<string, PegCard> _cards = new();
    private readonly HashSet<string> _newCardIds = [];
    private readonly List<string> _dragCaches = [];
    private LineMetrics _metrics;
    private Forms.Screen _screen;
    private IntPtr _hwnd;
    private bool _handlePrepared;
    private bool _revealed;
    private bool _pinned;
    private bool _keepOpen;
    private bool _welcome;
    private bool _overlayUnpinOnEnd;
    private bool _dragBusy;
    private bool _clickThrough = true;
    private bool _offscreenRender;
    private bool _suppressHoverUntilLeave;
    private int _menuBusy;
    private int _overlayBusy;
    private int _modalDepth;
    private int _captureHoldDepth;
    private bool _captureLineWasRevealed;
    private readonly ScreenshotPreviewService _screenshotPreview = new();
    private string? _hoveredImageCardId;
    private int _hideVersion;
    private int _emptyHideVersion;
    private string? _pressedCardId;
    private DateTime _peekUntil = DateTime.MinValue;
    private DateTime _awaySince;
    private DateTime? _hotZoneSince;
    private double _scroll;
    private double _widthDip;

    public LineWindow(LineController controller)
    {
        _controller = controller;
        InitializeComponent();
        _metrics = LineMetrics.ForSize(controller.Settings.Size);
        _screen = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];

        _mouseTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _mouseTimer.Tick += (_, _) => OnMouseTick();
        _breezeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        _breezeTimer.Tick += (_, _) => BlowBreeze();
        _screenshotPreviewTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(260),
        };
        _screenshotPreviewTimer.Tick += (_, _) => ShowHoveredScreenshotPreview();

        SourceInitialized += OnSourceInitialized;
        SizeChanged += OnWindowSizeChanged;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => PlaceOnScreen(_screen)), DispatcherPriority.Loaded);
        Closed += OnClosed;

        _controller.ItemsChanged += OnItemsChanged;
        _controller.ItemAdded += OnItemAdded;
        _controller.ItemUpdated += OnItemUpdated;
        _controller.ItemCopied += OnItemCopied;

        _mouseTimer.Start();
        _breezeTimer.Start();
        // Items restored from the previous session already exist in the
        // controller, so the window must build their cards itself once.
        ReconcileCards();
    }

    public event Action? SearchRequested;
    public event Action<LineItem>? AnnotateRequested;
    public event Action<LineItem>? EditTextRequested;
    public event Action<string>? ViewImageRequested;

    public LineController Controller => _controller;

    public bool IsRevealed => _revealed;

    internal int CardCount => _cards.Count;

    internal IReadOnlyCollection<PegCard> Cards => _cards.Values;

    // MARK: Window setup

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle).ToInt64();
        style |= NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow;
        style &= ~NativeMethods.WsExAppWindow;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle, new IntPtr(style));
        _clickThrough = false;
        SetClickThrough(true);

        if (!_handlePrepared)
        {
            _handlePrepared = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position) ?? _screen);
                UpdateEmptyHint();
            }), DispatcherPriority.Loaded);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _mouseTimer.Stop();
        _breezeTimer.Stop();
        _screenshotPreviewTimer.Stop();
        _hoveredImageCardId = null;
        _screenshotPreview.Dispose();
        _controller.ItemsChanged -= OnItemsChanged;
        _controller.ItemAdded -= OnItemAdded;
        _controller.ItemUpdated -= OnItemUpdated;
        _controller.ItemCopied -= OnItemCopied;
    }

    private void SetClickThrough(bool on)
    {
        if (_hwnd == IntPtr.Zero || _clickThrough == on)
        {
            return;
        }

        _clickThrough = on;
        var style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle).ToInt64();
        style = on ? style | NativeMethods.WsExTransparent : style & ~NativeMethods.WsExTransparent;
        style |= NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GwlExStyle, new IntPtr(style));
    }

    private double GetDpiScaleY()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            return dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    private double GetDpiScaleX()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            return dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    public void PlaceOnScreen(Forms.Screen? target = null)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        target ??= Forms.Screen.FromPoint(Forms.Cursor.Position) ?? _screen;
        var newMetrics = LineMetrics.ForSize(_controller.Settings.Size);
        if (newMetrics != _metrics)
        {
            _metrics = newMetrics;
            RebuildCards();
        }

        _screen = target;
        var work = target.WorkingArea;
        var scaleX = GetDpiScaleX();
        var scaleY = GetDpiScaleY();
        var heightPx = (int)Math.Ceiling(_metrics.PanelHeight * scaleY);

        if (_offscreenRender)
        {
            _widthDip = Math.Max(220, work.Width / Math.Max(0.5, scaleX));
            UpdateRopeGeometry(_widthDip);
            UpdateCapacityFromLayout();
            LayoutCards(animate: false);
            UpdateEmptyHint();
            return;
        }

        NativeMethods.GetWindowRect(_hwnd, out var currentRect);
        var same = currentRect.Left == work.Left && currentRect.Top == work.Top
            && currentRect.Right - currentRect.Left == work.Width
            && currentRect.Bottom - currentRect.Top == heightPx;
        if (!same)
        {
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HwndTopmost, work.Left, work.Top, work.Width, heightPx,
                NativeMethods.SwpNoActivate);
        }

        _widthDip = Math.Max(220, work.Width / Math.Max(0.5, scaleX));
        UpdateRopeGeometry(_widthDip);
        UpdateCapacityFromLayout();
        LayoutCards(animate: false);
        UpdateEmptyHint();
    }

    public void RefreshSettings()
    {
        if (!_controller.Settings.HoverMagnify)
        {
            CancelScreenshotPreview();
        }

        var newMetrics = LineMetrics.ForSize(_controller.Settings.Size);
        if (newMetrics != _metrics)
        {
            _metrics = newMetrics;
            RebuildCards();
            ResetSlide();
        }

        PlaceOnScreen(_screen);
        UpdateEmptyHint();
    }

    /// <summary>Used by the diagnostics command: lay the real window out at full width, far off-screen.</summary>
    internal void PrepareOffscreenRender()
    {
        _offscreenRender = true;
        var target = Forms.Screen.FromPoint(Forms.Cursor.Position) ?? _screen;
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = Math.Max(700, target.WorkingArea.Width / scaleX);
        Height = Math.Max(100, _metrics.PanelHeight);
        Left = -20000;
        Top = -20000;
        PlaceOnScreen(target);
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 50 || _hwnd == IntPtr.Zero)
        {
            return;
        }

        if (Math.Abs(e.NewSize.Width - _widthDip) > 0.75)
        {
            _widthDip = e.NewSize.Width;
            UpdateRopeGeometry(_widthDip);
            UpdateCapacityFromLayout();
            LayoutCards(animate: false);
        }
    }

    private void UpdateRopeGeometry(double width)
    {
        if (width <= 1)
        {
            return;
        }

        var sag = Math.Min(30, width * 0.018);
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = new Point(-20, RopeTop), IsClosed = false };
        figure.Segments.Add(new QuadraticBezierSegment(
            new Point(width / 2, RopeTop + 2 * sag), new Point(width + 20, RopeTop), isStroked: true));
        geometry.Figures.Add(figure);
        geometry.Freeze();
        RopeShadow.Data = geometry;
        RopeCore.Data = geometry;
        RopeHighlight.Data = geometry;
        EmptyHint.Margin = new Thickness(0, Math.Round(RopeTop + sag + 30), 0, 0);
    }

    private void UpdateCapacityFromLayout()
    {
        if (_widthDip <= 1)
        {
            return;
        }

        var visible = CapacityRules.VisibleCount(_widthDip, _metrics.Spacing);
        _controller.SetVisibleCount(visible);
    }

    // MARK: Reveal / retract

    public void ToggleFromUser()
    {
        if (_revealed)
        {
            HideAnimated(suppressHover: true);
            return;
        }

        _welcome = false;
        _keepOpen = true;
        _pinned = true;
        _suppressHoverUntilLeave = false;
        _hotZoneSince = null;
        _peekUntil = DateTime.MinValue;
        PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
        Reveal(pinned: true);
    }

    public void ShowWelcomeOnce()
    {
        _welcome = true;
        _keepOpen = true;
        _pinned = true;
        _suppressHoverUntilLeave = false;
        PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
        Reveal(pinned: true);
        _ = FinishWelcomeAsync();
    }

    public void PeekOnStartup()
    {
        if (_controller.Items.Count == 0 || _welcome || _revealed)
        {
            return;
        }

        PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
        Reveal(peekFor: PeekSeconds);
    }

    private async Task FinishWelcomeAsync()
    {
        try
        {
            await Task.Delay(5000);
            if (!_welcome)
            {
                return;
            }

            _welcome = false;
            _keepOpen = false;
            _pinned = false;
            if (_controller.Items.Count == 0 && _revealed)
            {
                HideAnimated();
            }
        }
        catch (TaskCanceledException)
        {
            // Window is closing.
        }
    }

    private void OnItemAdded(LineItem item)
    {
        if (_modalDepth > 0 || (_captureHoldDepth > 0 && _captureLineWasRevealed))
        {
            return;
        }

        if (!SettingsPeekAtNew())
        {
            return;
        }

        _welcome = false;
        _keepOpen = false;
        _pinned = false;
        _suppressHoverUntilLeave = false;
        PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
        Reveal(peekFor: PeekSeconds);
    }

    private bool SettingsPeekAtNew() => _controller.Settings.PeeksAtNew;

    /// <summary>Called by the search palette so the line stays down while the palette is open.</summary>
    public void BeginOverlay()
    {
        _overlayBusy++;
        if (!_revealed)
        {
            _welcome = false;
            _keepOpen = false;
            _overlayUnpinOnEnd = true;
            PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
            Reveal(pinned: true);
        }
        else if (!_pinned)
        {
            _pinned = true;
            _overlayUnpinOnEnd = true;
        }
        else
        {
            _overlayUnpinOnEnd = false;
        }
    }

    public void EndOverlay()
    {
        if (_overlayBusy == 0)
        {
            return;
        }

        _overlayBusy--;
        if (_overlayBusy == 0 && _overlayUnpinOnEnd)
        {
            _overlayUnpinOnEnd = false;
            _pinned = false;
            _awaySince = default;
        }
    }

    /// <summary>Hide and pause hover reveal while an annotation or text editor is open.</summary>
    public void BeginModal()
    {
        _modalDepth++;
        _welcome = false;
        _keepOpen = false;
        _pinned = false;
        _overlayUnpinOnEnd = false;
        _peekUntil = DateTime.MinValue;
        HideImmediately();
    }

    public void EndModal()
    {
        if (_modalDepth > 0)
        {
            _modalDepth--;
        }

        _awaySince = default;
        _hotZoneSince = null;
        _suppressHoverUntilLeave = false;
    }

    /// <summary>
    /// Keeps the line at its current revealed/hidden state during a screenshot.
    /// If it was revealed, it is pinned and stays revealed after the screenshot
    /// ends, so the user can keep taking screenshots.
    /// </summary>
    public bool BeginScreenshotHold()
    {
        CancelScreenshotPreview();
        if (_captureHoldDepth == 0)
        {
            _captureLineWasRevealed = _revealed && IsVisible;
            if (_captureLineWasRevealed)
            {
                _welcome = false;
                _keepOpen = true;
                _pinned = true;
                _peekUntil = DateTime.MinValue;
                _awaySince = default;
                _hotZoneSince = null;
                _suppressHoverUntilLeave = false;
            }

            AppLog.Info($"Screenshot hold begin: wasRevealed={_captureLineWasRevealed}.");
        }

        _captureHoldDepth++;
        return _captureLineWasRevealed;
    }

    public void EndScreenshotHold()
    {
        if (_captureHoldDepth == 0)
        {
            return;
        }

        _captureHoldDepth--;
        if (_captureHoldDepth > 0)
        {
            return;
        }

        var keepRevealed = _captureLineWasRevealed;
        _captureLineWasRevealed = false;
        if (!keepRevealed)
        {
            return;
        }

        // The line was already on screen when the screenshot started. Leave it
        // revealed and pinned, exactly as if the user had opened it from the tray.
        _welcome = false;
        _keepOpen = true;
        _pinned = true;
        _peekUntil = DateTime.MinValue;
        _awaySince = default;
        _hotZoneSince = null;
        _suppressHoverUntilLeave = false;
        if (!_revealed || !IsVisible)
        {
            PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
            Reveal(pinned: true);
        }

        AppLog.Info("Screenshot hold ended: line kept revealed.");
    }

    /// <summary>Used only while grabbing the frozen screen frame so the line itself is not in the image.</summary>
    public void SetCaptureInvisible(bool invisible)
    {
        Opacity = invisible ? 0.0 : 1.0;
    }

    private void Reveal(bool pinned = false, double peekFor = 0)
    {
        if (_hwnd == IntPtr.Zero || _modalDepth > 0)
        {
            return;
        }

        if (FullscreenDetector.IsAnotherAppFullscreen(_hwnd))
        {
            _hotZoneSince = null;
            _pinned = false;
            _keepOpen = false;
            _peekUntil = DateTime.MinValue;
            return;
        }

        _hideVersion++;
        if (pinned)
        {
            _pinned = true;
        }

        if (peekFor > 0)
        {
            _peekUntil = DateTime.UtcNow.AddSeconds(peekFor);
        }

        _awaySince = default;
        _hotZoneSince = null;

        if (!IsVisible)
        {
            Slide.BeginAnimation(TranslateTransform.YProperty, null);
            Slide.Y = -(_metrics.PanelHeight + HiddenExtra);
            Show();
        }

        _revealed = true;
        _scroll = 0;
        AppLog.Info($"Line revealed (items={_controller.Items.Count}, width={_widthDip:0}).");
        var from = Slide.Y;
        Slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(310))
            {
                EasingFunction = new CircleEase { EasingMode = EasingMode.EaseOut },
            });
        SetClickThrough(true);
        LayoutCards(animate: true);
        UpdateEmptyHint();
    }

    private void HideAnimated(bool suppressHover = false)
    {
        if (!_revealed && !IsVisible)
        {
            return;
        }

        CancelScreenshotPreview();
        _revealed = false;
        AppLog.Info("Line tucking away.");
        _pinned = false;
        _keepOpen = false;
        _welcome = false;
        _overlayUnpinOnEnd = false;
        _peekUntil = DateTime.MinValue;
        _awaySince = default;
        _hotZoneSince = null;
        _pressedCardId = null;
        _emptyHideVersion++;
        _suppressHoverUntilLeave = suppressHover;
        UpdateEmptyHint();
        SetClickThrough(true);
        var version = ++_hideVersion;
        if (!IsVisible)
        {
            ResetSlide();
            return;
        }

        var animation = new DoubleAnimation(0, -(_metrics.PanelHeight + HiddenExtra), TimeSpan.FromMilliseconds(215))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };
        animation.Completed += (_, _) =>
        {
            if (version != _hideVersion || _revealed)
            {
                return;
            }

            Hide();
            SetClickThrough(true);
            ResetSlide();
        };
        Slide.BeginAnimation(TranslateTransform.YProperty, animation);
    }

    private void HideImmediately()
    {
        CancelScreenshotPreview();
        _hideVersion++;
        _emptyHideVersion++;
        _revealed = false;
        _pinned = false;
        _keepOpen = false;
        _welcome = false;
        _overlayUnpinOnEnd = false;
        _peekUntil = DateTime.MinValue;
        _awaySince = default;
        _hotZoneSince = null;
        _pressedCardId = null;
        _suppressHoverUntilLeave = true;
        UpdateEmptyHint();
        if (IsVisible)
        {
            Hide();
        }

        ResetSlide();
        SetClickThrough(true);
    }

    private void ResetSlide()
    {
        Slide.BeginAnimation(TranslateTransform.YProperty, null);
        Slide.Y = -(_metrics.PanelHeight + HiddenExtra);
    }

    // MARK: Cursor tracking and click-through

    private void OnMouseTick()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        // 30 Hz while the line is open (snappy hover/retract); lower the idle wake-up rate
        // when it is tucked away, which is where the tray app spends almost all its time.
        var interval = _revealed ? 33 : 80;
        if (Math.Abs(_mouseTimer.Interval.TotalMilliseconds - interval) > 0.5)
        {
            _mouseTimer.Interval = TimeSpan.FromMilliseconds(interval);
        }

        // Other apps in fullscreen (games, videos, fullscreen browser/editor) own the screen:
        // never slide the line over them. This is built-in behavior, not a user setting.
        if (FullscreenDetector.IsAnotherAppFullscreen(_hwnd))
        {
            _hotZoneSince = null;
            if (_revealed && _menuBusy == 0 && !_dragBusy && _overlayBusy == 0
                && _captureHoldDepth == 0 && _modalDepth == 0)
            {
                HideAnimated(suppressHover: true);
            }

            if (!_revealed)
            {
                SetClickThrough(true);
            }

            return;
        }

        var now = DateTime.UtcNow;
        var cursor = Forms.Cursor.Position;
        var screen = Forms.Screen.FromPoint(cursor) ?? _screen;

        if (!_revealed)
        {
            SetClickThrough(true);
            _awaySince = default;
            if (_modalDepth > 0 || _overlayBusy > 0 || _captureHoldDepth > 0 || _dragBusy || _controller.Items.Count == 0
                || !_controller.Settings.OpensFromTopEdge)
            {
                _hotZoneSince = null;
                return;
            }

            if (IsInTopBand(cursor, screen))
            {
                if (_suppressHoverUntilLeave)
                {
                    _hotZoneSince = null;
                    return;
                }

                _hotZoneSince ??= now;
                if ((now - _hotZoneSince.Value).TotalMilliseconds >= RevealDelayMs)
                {
                    _hotZoneSince = null;
                    PlaceOnScreen(screen);
                    Reveal();
                }
            }
            else
            {
                _suppressHoverUntilLeave = false;
                _hotZoneSince = null;
            }

            return;
        }

        UpdateClickThrough(cursor);
        var inside = IsInLineZone(cursor, _screen);
        if (inside && _pinned)
        {
            _pinned = false;
        }

        var busy = _pinned || _dragBusy || _menuBusy > 0 || _overlayBusy > 0 || _captureHoldDepth > 0
            || _pressedCardId is not null || now < _peekUntil || _modalDepth > 0;
        if (inside || busy)
        {
            _awaySince = default;
            return;
        }

        if (_awaySince == default)
        {
            _awaySince = now;
        }
        else if ((now - _awaySince).TotalMilliseconds >= RetractDelayMs)
        {
            _awaySince = default;
            HideAnimated();
        }
    }

    private bool IsInTopBand(Drawing.Point cursor, Forms.Screen screen)
    {
        var work = screen.WorkingArea;
        var band = Math.Max(4, 7 * GetDpiScaleY());
        return cursor.X >= work.Left && cursor.X < work.Right && cursor.Y >= work.Top && cursor.Y <= work.Top + band;
    }

    private bool IsInLineZone(Drawing.Point cursor, Forms.Screen screen)
    {
        if (screen is null)
        {
            return false;
        }

        var work = screen.WorkingArea;
        var height = (_metrics.PanelHeight + 2) * GetDpiScaleY();
        return cursor.X >= work.Left && cursor.X < work.Right && cursor.Y >= work.Top - 1 && cursor.Y <= work.Top + height;
    }

    private void UpdateClickThrough(Drawing.Point cursor)
    {
        if (!_revealed || !IsVisible)
        {
            SetClickThrough(true);
            return;
        }

        if (_dragBusy)
        {
            SetClickThrough(false);
            return;
        }

        var overInteractive = IsCursorOver(SearchButton, cursor)
            || _cards.Values.Any(card => !card.IsRemoving && IsCursorOver(card, cursor));
        SetClickThrough(!overInteractive);
    }

    private static bool IsCursorOver(FrameworkElement element, Drawing.Point cursor)
    {
        if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return false;
        }

        try
        {
            var topLeft = element.PointToScreen(new Point(0, 0));
            var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
            var left = Math.Min(topLeft.X, bottomRight.X) - 2;
            var right = Math.Max(topLeft.X, bottomRight.X) + 2;
            var top = Math.Min(topLeft.Y, bottomRight.Y) - 2;
            var bottom = Math.Max(topLeft.Y, bottomRight.Y) + 2;
            return cursor.X >= left && cursor.X <= right && cursor.Y >= top && cursor.Y <= bottom;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void BlowBreeze()
    {
        if (!_revealed || _dragBusy || _pressedCardId is not null)
        {
            return;
        }

        _controller.PruneMissing();
        var active = _cards.Values.Where(card => !card.IsRemoving && !card.IsDragging).ToList();
        if (active.Count > 0)
        {
            active[_random.Next(active.Count)].PlayBreeze();
        }
    }

    // MARK: Layout

    private double RopeY(double x, double width)
    {
        if (width <= 0)
        {
            return RopeTop;
        }

        var sag = Math.Min(30, width * 0.018);
        var f = x / width;
        return RopeTop + 4 * sag * f * (1 - f);
    }

    private double CardX(int index, int count, double width, int visible, double scroll)
    {
        var keep = _controller.Settings.KeepOnLine != 0;
        if (keep && count > visible)
        {
            var newest = width / 2 + (visible - 1) * _metrics.Spacing / 2;
            return newest - (count - 1 - index) * _metrics.Spacing + scroll;
        }

        var gaps = Math.Max(count - 1, 0);
        var step = gaps > 0 ? Math.Min(_metrics.Spacing, Math.Max(0, width - 200) / gaps) : _metrics.Spacing;
        return width / 2 - gaps * step / 2 + index * step;
    }

    private void RebuildCards()
    {
        foreach (var card in _cards.Values)
        {
            CardLayer.Children.Remove(card);
        }

        _cards.Clear();
        _newCardIds.Clear();
        _pressedCardId = null;
        ReconcileCards();
        LayoutCards(animate: false);
    }

    private void ReconcileCards()
    {
        var ids = new HashSet<string>(_controller.Items.Select(item => item.Id));
        foreach (var id in _cards.Keys.ToList())
        {
            if (!ids.Contains(id))
            {
                CardLayer.Children.Remove(_cards[id]);
                _cards.Remove(id);
                _newCardIds.Remove(id);
                if (_pressedCardId == id)
                {
                    _pressedCardId = null;
                }
            }
        }

        foreach (var item in _controller.Items)
        {
            if (_cards.TryGetValue(item.Id, out var existing))
            {
                existing.UpdateContent(item, reloadImage: false);
            }
            else
            {
                var card = new PegCard(item, this, _metrics);
                _cards[item.Id] = card;
                _newCardIds.Add(item.Id);
                CardLayer.Children.Add(card);
            }
        }
    }

    private void LayoutCards(bool animate)
    {
        if (_widthDip <= 1)
        {
            return;
        }

        var count = _controller.Items.Count;
        var visible = _controller.VisibleCount;
        var maxScroll = Math.Max(0, count - visible) * _metrics.Spacing;
        _scroll = Math.Clamp(_scroll, 0, maxScroll);
        var duration = animate && !_dragBusy ? TimeSpan.FromMilliseconds(340) : TimeSpan.Zero;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        for (var i = 0; i < count; i++)
        {
            var item = _controller.Items[i];
            if (!_cards.TryGetValue(item.Id, out var card) || card.IsRemoving)
            {
                continue;
            }

            var x = CardX(i, count, _widthDip, visible, _scroll);
            var left = x - _metrics.CardWidth / 2;
            var top = RopeY(x, _widthDip) - PinAbove;
            var edge = Math.Clamp(Math.Min(x, _widthDip - x) / 90.0, 0, 1);

            if (_newCardIds.Remove(item.Id))
            {
                card.BeginAnimation(Canvas.LeftProperty, null);
                card.BeginAnimation(Canvas.TopProperty, null);
                Canvas.SetLeft(card, left);
                Canvas.SetTop(card, top);
                card.Opacity = edge;
                card.PlayArrival();
                continue;
            }

            var oldLeft = Canvas.GetLeft(card);
            var oldTop = Canvas.GetTop(card);
            if (double.IsNaN(oldLeft))
            {
                oldLeft = left;
            }

            if (double.IsNaN(oldTop))
            {
                oldTop = top;
            }

            card.BeginAnimation(Canvas.LeftProperty, null);
            card.BeginAnimation(Canvas.TopProperty, null);
            card.Opacity = edge;
            Canvas.SetLeft(card, left);
            Canvas.SetTop(card, top);
            if (duration > TimeSpan.Zero && (Math.Abs(oldLeft - left) > 0.5 || Math.Abs(oldTop - top) > 0.5))
            {
                var leftAnimation = new DoubleAnimation(oldLeft, left, duration) { EasingFunction = ease };
                var topAnimation = new DoubleAnimation(oldTop, top, duration) { EasingFunction = ease };
                leftAnimation.Freeze();
                topAnimation.Freeze();
                card.BeginAnimation(Canvas.LeftProperty, leftAnimation);
                card.BeginAnimation(Canvas.TopProperty, topAnimation);
            }
        }
    }

    private void OnItemsChanged()
    {
        if (_hoveredImageCardId is not null && _controller.Find(_hoveredImageCardId) is null)
        {
            CancelScreenshotPreview();
        }

        ReconcileCards();
        LayoutCards(animate: true);
        UpdateEmptyHint();
        _emptyHideVersion++;
        if (_controller.Items.Count == 0)
        {
            _ = AutoHideEmptyAsync(_emptyHideVersion);
        }
    }

    private void OnItemUpdated(LineItem item, bool reloadImage)
    {
        if (_cards.TryGetValue(item.Id, out var card))
        {
            card.UpdateContent(item, reloadImage);
        }
    }

    private void OnItemCopied(LineItem item)
    {
        if (_cards.TryGetValue(item.Id, out var card))
        {
            card.PlayCopied();
        }
    }

    private async Task AutoHideEmptyAsync(int version)
    {
        try
        {
            await Task.Delay(700);
            if (version != _emptyHideVersion || _controller.Items.Count > 0 || !_revealed || _keepOpen
                 || _pinned || _overlayBusy > 0 || _menuBusy > 0 || _dragBusy || _modalDepth > 0
                 || _captureHoldDepth > 0
                || _pressedCardId is not null)
            {
                return;
            }

            HideAnimated();
        }
        catch (TaskCanceledException)
        {
            // The window is closing.
        }
    }

    private void UpdateEmptyHint()
    {
        EmptyHint.Visibility = _revealed && _controller.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void FocusItem(string id)
    {
        var item = _controller.Find(id);
        if (item is null)
        {
            return;
        }

        _welcome = false;
        _keepOpen = false;
        _pinned = true;
        PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
        var index = IndexOf(item);
        var count = _controller.Items.Count;
        var visible = _controller.VisibleCount;
        if (index >= 0 && _controller.Settings.KeepOnLine != 0 && count > visible)
        {
            _scroll = index < count - visible ? (count - visible - index) * _metrics.Spacing : 0;
            _scroll = Math.Clamp(_scroll, 0, Math.Max(0, count - visible) * _metrics.Spacing);
        }
        else
        {
            _scroll = 0;
        }

        Reveal(pinned: true);
        if (_cards.TryGetValue(id, out var card))
        {
            _ = card.NudgeAsync(3.2);
        }
    }

    private void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchRequested?.Invoke();
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (!_revealed || _controller.Settings.KeepOnLine == 0)
        {
            return;
        }

        var count = _controller.Items.Count;
        var visible = _controller.VisibleCount;
        var maxScroll = Math.Max(0, count - visible) * _metrics.Spacing;
        if (maxScroll <= 0)
        {
            return;
        }

        _scroll = Math.Clamp(_scroll + e.Delta * 0.6, 0, maxScroll);
        LayoutCards(animate: false);
        e.Handled = true;
    }

    // MARK: IPegCardHost

    public void RequestCopy(PegCard card)
    {
        // The controller raises ItemCopied, which shows the "copied" toast on the card.
        _controller.CopyItem(card.Item.Id);
    }

    public void RequestOpen(PegCard card)
    {
        var item = _controller.Find(card.Item.Id) ?? card.Item;
        if (item.IsImage)
        {
            // Images always open in LiangYiLiang's own annotation editor,
            // never in the system's associated image viewer (e.g. WPS).
            AnnotateRequested?.Invoke(item);
            return;
        }

        _controller.OpenItem(item.Id);
    }

    public void RequestDiscard(PegCard card)
    {
        if (card.IsRemoving)
        {
            return;
        }

        CancelScreenshotPreview();
        var id = card.Item.Id;
        card.PlayRemoval(() => _controller.DiscardItem(id));
    }

    public void RequestAnnotate(PegCard card)
    {
        var item = _controller.Find(card.Item.Id);
        if (item is not null)
        {
            AnnotateRequested?.Invoke(item);
        }
    }

    public void RequestEditText(PegCard card)
    {
        var item = _controller.Find(card.Item.Id);
        if (item is not null)
        {
            EditTextRequested?.Invoke(item);
        }
    }

    public void RequestContextMenu(PegCard card)
    {
        var item = _controller.Find(card.Item.Id);
        if (item is null)
        {
            return;
        }

        CancelScreenshotPreview();
        var menu = new TrayMenuWindow(BuildContextMenu(item));
        _menuBusy++;
        var released = false;
        menu.Closed += (_, _) =>
        {
            if (released)
            {
                return;
            }

            released = true;
            _menuBusy = Math.Max(0, _menuBusy - 1);
            _awaySince = default;
            UpdateClickThrough(Forms.Cursor.Position);
        };
        menu.Show();
    }

    public void CardPressedChanged(PegCard card, bool pressed)
    {
        if (pressed)
        {
            _pressedCardId = card.Item.Id;
        }
        else if (_pressedCardId == card.Item.Id)
        {
            _pressedCardId = null;
        }
    }

    public void CardHoverChanged(PegCard card, bool hovered)
    {
        if (hovered)
        {
            if (!card.Item.IsImage || !_controller.Settings.HoverMagnify || !_revealed
                || _captureHoldDepth > 0 || _modalDepth > 0)
            {
                return;
            }

            _hoveredImageCardId = card.Item.Id;
            _screenshotPreviewTimer.Stop();
            _screenshotPreview.Hide();
            _screenshotPreviewTimer.Start();
            return;
        }

        if (string.Equals(_hoveredImageCardId, card.Item.Id, StringComparison.Ordinal))
        {
            CancelScreenshotPreview();
        }
    }

    private void ShowHoveredScreenshotPreview()
    {
        _screenshotPreviewTimer.Stop();
        var id = _hoveredImageCardId;
        if (id is null || !_controller.Settings.HoverMagnify || !_revealed
            || _dragBusy || _pressedCardId is not null || _menuBusy > 0 || _modalDepth > 0)
        {
            return;
        }

        var item = _controller.Find(id);
        if (item is null || !item.IsImage)
        {
            return;
        }

        var path = _controller.GetImagePath(item);
        if (!string.IsNullOrWhiteSpace(path))
        {
            _screenshotPreview.Show(path);
        }
    }

    private void CancelScreenshotPreview()
    {
        _screenshotPreviewTimer.Stop();
        _hoveredImageCardId = null;
        _screenshotPreview.Hide();
    }

    /// <summary>After an annotation is saved as a new image, bring the line down briefly so the new card is visible.</summary>
    public void PeekAfterAnnotation()
    {
        if (_revealed || _controller.Items.Count == 0)
        {
            return;
        }

        _welcome = false;
        _keepOpen = false;
        _pinned = false;
        _suppressHoverUntilLeave = false;
        PlaceOnScreen(Forms.Screen.FromPoint(Forms.Cursor.Position));
        Reveal(peekFor: PeekSeconds);
    }

    public DragDropEffects StartCardDrag(PegCard card)
    {
        var item = _controller.Find(card.Item.Id);
        if (item is null)
        {
            return DragDropEffects.None;
        }

        var data = new DataObject();
        var files = new StringCollection();
        string? cachePath = null;

        if (item.IsImage)
        {
            var path = _controller.GetImagePath(item);
            if (path is null || !File.Exists(path))
            {
                return DragDropEffects.None;
            }

            var bytes = File.ReadAllBytes(path);
            data.SetData("PNG", new MemoryStream(bytes));
            data.SetImage(ImageCodec.Decode(bytes));
            files.Add(path);
        }
        else
        {
            data.SetText(item.Text ?? "");
            Directory.CreateDirectory(_controller.DragCacheDirectory);
            cachePath = Path.Combine(_controller.DragCacheDirectory,
                $"drag-{item.Id}.{(item.Kind == ItemKind.Link ? "url" : "txt")}");
            var content = item.Kind == ItemKind.Link
                ? "[InternetShortcut]\r\nURL=" + (item.Text ?? "") + "\r\n"
                : (item.Text ?? "");
            File.WriteAllText(cachePath, content, new UTF8Encoding(false));
            files.Add(cachePath);
            _dragCaches.Add(cachePath);
        }

        data.SetFileDropList(files);
        _dragBusy = true;
        _pressedCardId = null;
        UpdateClickThrough(Forms.Cursor.Position);
        try
        {
            return DragDrop.DoDragDrop(card, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            _dragBusy = false;
        }
    }

    public void CardDragFinished(PegCard card, DragDropEffects effect)
    {
        var item = card.Item;
        var id = item.Id;
        var isImage = item.IsImage;
        var cache = isImage
            ? null
            : Path.Combine(_controller.DragCacheDirectory,
                $"drag-{id}.{(item.Kind == ItemKind.Link ? "url" : "txt")}");
        _ = FinishDragAsync(id, isImage, cache);
    }

    private async Task FinishDragAsync(string id, bool isImage, string? cachePath)
    {
        try
        {
            await Task.Delay(700);
            if (!isImage && cachePath is not null)
            {
                if (File.Exists(cachePath))
                {
                    File.Delete(cachePath);
                    _dragCaches.Remove(cachePath);
                }
                else
                {
                    _controller.DiscardItem(id);
                }
            }

            _controller.PruneMissing();
            await Task.Delay(1200);
            _controller.PruneMissing();
            if (!isImage && cachePath is not null && File.Exists(cachePath))
            {
                File.Delete(cachePath);
                _dragCaches.Remove(cachePath);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not finish a drag operation.", ex);
        }
    }

    private IReadOnlyList<MacMenuEntry> BuildContextMenu(LineItem item)
    {
        var entries = new List<MacMenuEntry>();
        var index = IndexOf(item);

        entries.Add(new MacMenuEntry
        {
            Text = "复制",
            Invoke = () => _controller.CopyItem(item.Id),
        });
        if (item.IsImage)
        {
            entries.Add(new MacMenuEntry
            {
                Text = "标注…",
                Invoke = () => OpenAnnotationFromMenu(item.Id),
            });
            entries.Add(new MacMenuEntry
            {
                Text = "打开图片",
                Invoke = () => OpenViewerFromMenu(item.Id),
            });
            entries.Add(new MacMenuEntry
            {
                Text = item.Kind == ItemKind.Screenshot ? "打开截图文件夹" : "打开图片文件夹",
                Invoke = () => OpenImageFolderFromMenu(item.Id),
            });
        }
        else
        {
            entries.Add(new MacMenuEntry
            {
                Text = item.Kind == ItemKind.Link ? "打开链接" : "打开文本",
                Invoke = () => _controller.OpenItem(item.Id),
            });
            entries.Add(new MacMenuEntry
            {
                Text = "编辑…",
                Invoke = () => OpenEditTextFromMenu(item.Id),
            });
        }

        entries.Add(MacMenuEntry.Divider);
        entries.Add(new MacMenuEntry
        {
            Text = "取下",
            Invoke = () => TakeDownFromMenu(item.Id),
        });
        entries.Add(new MacMenuEntry
        {
            Text = "取下左侧全部",
            IsEnabled = index > 0,
            Invoke = ()=> _controller.TakeDownNeighbours(item.Id, toTheLeft: true),
        });
        entries.Add(new MacMenuEntry
        {
            Text = "取下右侧全部",
            IsEnabled = index >= 0 && index < _controller.Items.Count - 1,
            Invoke = () => _controller.TakeDownNeighbours(item.Id, toTheLeft: false),
        });
        return entries;
    }

    private void OpenAnnotationFromMenu(string id)
    {
        var current = _controller.Find(id);
        if (current is not null)
        {
            AnnotateRequested?.Invoke(current);
        }
    }

    private void OpenEditTextFromMenu(string id)
    {
        var current = _controller.Find(id);
        if (current is not null)
        {
            EditTextRequested?.Invoke(current);
        }
    }

    private void OpenImageFolderFromMenu(string id)
    {
        var current = _controller.Find(id);
        var path = current is null ? null : _controller.GetImagePath(current);
        var folder = !string.IsNullOrWhiteSpace(path) && File.Exists(path)
            ? Path.GetDirectoryName(path)
            : _controller.ScreenshotDirectory;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not open the image folder.", ex);
        }
    }

    private void OpenViewerFromMenu(string id)
    {
        var current = _controller.Find(id);
        var path = current is null ? null : _controller.GetImagePath(current);
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            ViewImageRequested?.Invoke(path);
        }
    }

    private void TakeDownFromMenu(string id)
    {
        if (_cards.TryGetValue(id, out var currentCard))
        {
            RequestDiscard(currentCard);
        }
        else
        {
            _controller.DiscardItem(id);
        }
    }

    private int IndexOf(LineItem item)
    {
        for (var i = 0; i < _controller.Items.Count; i++)
        {
            if (ReferenceEquals(_controller.Items[i], item))
            {
                return i;
            }
        }

        return -1;
    }
}
