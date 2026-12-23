using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LiangYiLiang.App.Services;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Views;

/// <summary>
/// One item on the line: glass frame, aluminium clip, swing, hover controls,
/// click / double-click / hold / drag gestures. Plain WPF controls, no images
/// are reused from the macOS project.
/// </summary>
public sealed class PegCard : UserControl
{
    private readonly IPegCardHost _host;
    private readonly LineMetrics _metrics;
    private readonly Random _random = new();
    private readonly Grid _root;
    private readonly Grid _cardHost;
    private readonly Grid _contentGrid;
    private readonly Border _frame;
    private readonly Image _image;
    private readonly Grid _textContent;
    private readonly TextBlock _typeGlyph;
    private readonly TextBlock _typeText;
    private readonly Border _typeBadge;
    private readonly TextBlock _primaryText;
    private readonly TextBlock _secondaryText;
    private readonly Button _discardButton;
    private readonly Border _toast;
    private readonly TranslateTransform _toastTranslate;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly RotateTransform _rotate = new();
    private readonly TranslateTransform _translate = new();
    private readonly DispatcherTimer _holdTimer;
    private DispatcherTimer? _clickTimer;
    private bool _down;
    private bool _dragging;
    private bool _longPressed;
    private bool _hover;
    private bool _removing;
    private Point _downPoint;
    private int _clickToken;
    private int _toastVersion;
    private double _frameWidth;
    private double _frameHeight;

    private const double HoldMilliseconds = 460;
    private const double FrameTop = 14;
    private const double PinAbove = 9.5;
    private const double ReservedToastHeight = 24;

    internal PegCard(LineItem item, IPegCardHost host, LineMetrics metrics)
    {
        Item = item;
        _host = host;
        _metrics = metrics;
        _root = new Grid
        {
            Background = Brushes.Transparent,
            Width = metrics.CardWidth,
            ClipToBounds = false,
            SnapsToDevicePixels = true,
            RenderTransformOrigin = new Point(0.5, 0.04),
            UseLayoutRounding = true,
        };
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_rotate);
        group.Children.Add(_translate);
        _root.RenderTransform = group;
        Content = _root;
        Width = metrics.CardWidth;
        VerticalAlignment = VerticalAlignment.Top;
        HorizontalAlignment = HorizontalAlignment.Left;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _cardHost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Transparent,
            ClipToBounds = false,
        };
        _root.Children.Add(_cardHost);

        _frame = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, FrameTop, 0, 0),
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 21,
                ShadowDepth = 5,
                Direction = 270,
                Opacity = 0.23,
                RenderingBias = RenderingBias.Performance,
            },
        };
        _cardHost.Children.Add(_frame);

        _contentGrid = new Grid();
        _frame.Child = _contentGrid;

        _image = new Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            Visibility = Visibility.Collapsed,
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _image.SizeChanged += (_, _) => UpdateImageClip();
        _contentGrid.Children.Add(_image);

        _textContent = new Grid { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        _textContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _textContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        _typeBadge = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 2, 7, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var badgeStack = new StackPanel { Orientation = Orientation.Horizontal };
        _typeGlyph = new TextBlock
        {
            FontFamily = IconFont,
            FontSize = Scaled(10),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        };
        _typeText = new TextBlock
        {
            FontFamily = UiFont,
            FontSize = Scaled(10.2),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        badgeStack.Children.Add(_typeGlyph);
        badgeStack.Children.Add(_typeText);
        _typeBadge.Child = badgeStack;
        header.Children.Add(_typeBadge);
        Grid.SetRow(header, 0);
        _textContent.Children.Add(header);

        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        _primaryText = new TextBlock
        {
            FontFamily = UiFont,
            FontSize = Scaled(12.6),
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(31, 46, 43)),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = Scaled(17),
            MaxHeight = Scaled(39),
        };
        _secondaryText = new TextBlock
        {
            FontFamily = UiFont,
            FontSize = Scaled(10.5),
            Foreground = new SolidColorBrush(Color.FromRgb(92, 108, 104)),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = Scaled(15),
            MaxHeight = Scaled(46),
            Margin = new Thickness(0, Scaled(4), 0, 0),
        };
        body.Children.Add(_primaryText);
        body.Children.Add(_secondaryText);
        Grid.SetRow(body, 1);
        body.Margin = new Thickness(0, Scaled(5), 0, 0);
        _textContent.Children.Add(body);
        _contentGrid.Children.Add(_textContent);

        _cardHost.Children.Add(CreatePin());

        _discardButton = new Button
        {
            Style = (Style)System.Windows.Application.Current.FindResource("RoundGlassButton"),
            Content = "\uE711",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(5, FrameTop + 5, 0, 0),
            Opacity = 0,
            IsHitTestVisible = false,
            ToolTip = "取下",
        };
        Panel.SetZIndex(_discardButton, 12);
        _discardButton.Click += (_, e) =>
        {
            e.Handled = true;
            if (!_removing && !_dragging)
            {
                StopTimers();
                _host.RequestDiscard(this);
            }
        };
        _cardHost.Children.Add(_discardButton);

        _toastTranslate = new TranslateTransform(0, 6);
        _toast = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(9, 3, 10, 3),
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransform = _toastTranslate,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 9, ShadowDepth = 2, Opacity = 0.2, RenderingBias = RenderingBias.Performance,
            },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock
                    {
                        Text = "\uE73E", FontFamily = IconFont, FontSize = 9.5, Margin = new Thickness(0, 1, 4, 0),
                        Foreground = new SolidColorBrush(Color.FromRgb(28, 107, 102)), VerticalAlignment = VerticalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = "已复制", FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(31, 46, 43)), VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            },
        };
        _root.Children.Add(_toast);

        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HoldMilliseconds) };
        _holdTimer.Tick += OnHoldElapsed;

        MouseEnter += OnMouseEnter;
        MouseLeave += OnMouseLeave;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        MouseRightButtonUp += OnMouseRightButtonUp;
        LostMouseCapture += OnLostMouseCapture;

        UpdateContent(item, reloadImage: true);
    }

    public LineItem Item { get; private set; }

    public bool IsRemoving => _removing;

    public bool IsDragging => _dragging;

    private static FontFamily UiFont => (FontFamily)System.Windows.Application.Current.FindResource("UiFont");

    private static FontFamily IconFont => (FontFamily)System.Windows.Application.Current.FindResource("IconFont");

    private double Scaled(double value) => Math.Round(value * _metrics.Scale * 10) / 10;

    public void UpdateContent(LineItem item, bool reloadImage)
    {
        Item = item;
        _rotate.Angle = item.TiltDegrees;

        if (item.IsImage)
        {
            var pixelWidth = item.PixelWidth > 0 ? item.PixelWidth : 320;
            var pixelHeight = item.PixelHeight > 0 ? item.PixelHeight : 200;
            var maxW = Math.Max(20, _metrics.CardWidth - 14);
            var maxH = Math.Max(20, _metrics.PhotoMaxHeight);
            var fit = Math.Min(maxW / pixelWidth, maxH / pixelHeight);
            var displayW = Math.Max(24, Math.Round(pixelWidth * fit));
            var displayH = Math.Max(24, Math.Round(pixelHeight * fit));
            _frameWidth = displayW + 8;
            _frameHeight = displayH + 8;
            _image.Width = displayW;
            _image.Height = displayH;
            _image.Visibility = Visibility.Visible;
            _textContent.Visibility = Visibility.Collapsed;
            _frame.Padding = new Thickness(4);
            _frame.Background = MakeFrameBrush(ItemKind.Image);
            if (reloadImage || _image.Source is null)
            {
                LoadImage(item);
            }
        }
        else
        {
            _frameWidth = _metrics.CardWidth;
            _frameHeight = Math.Max(60, _metrics.PhotoMaxHeight);
            _frame.Padding = new Thickness(Scaled(11), Scaled(9), Scaled(10), Scaled(9));
            _image.Visibility = Visibility.Collapsed;
            _textContent.Visibility = Visibility.Visible;
            ApplyText(item.Kind, item.Kind == ItemKind.Link ? "链接" : "文本",
                item.Kind == ItemKind.Link ? "\uE71B" : "\uE8A5",
                item.Kind == ItemKind.Link ? item.LinkHost : LineItem.CollapseWhitespace(item.Text ?? ""),
                item.Kind == ItemKind.Link ? (item.Text ?? "") : "");
            _frame.Background = MakeFrameBrush(item.Kind);
        }

        _frame.Width = _frameWidth;
        _frame.Height = _frameHeight;
        _cardHost.Width = _frameWidth;
        _cardHost.Height = FrameTop + _frameHeight;
        _discardButton.Margin = new Thickness(Math.Min(5, Math.Max(2, (_frameWidth - _metrics.CardWidth) / 2 + 5)),
            FrameTop + 5, 0, 0);
        _root.Width = _metrics.CardWidth;
        _root.Height = FrameTop + _frameHeight + ReservedToastHeight;
        Width = _metrics.CardWidth;
        Height = FrameTop + _frameHeight + ReservedToastHeight;
        _frame.BorderBrush = new LinearGradientBrush(
            Color.FromArgb(245, 255, 255, 255), Color.FromArgb(62, 255, 255, 255), 90);
    }

    private void ApplyText(ItemKind kind, string label, string glyph, string primary, string secondary)
    {
        _typeBadge.Background = new SolidColorBrush(kind == ItemKind.Link
            ? Color.FromArgb(34, 58, 119, 158)
            : Color.FromArgb(34, 160, 96, 58));
        var ink = new SolidColorBrush(kind == ItemKind.Link
            ? Color.FromRgb(44, 96, 126)
            : Color.FromRgb(142, 82, 48));
        _typeBadge.Background.Freeze();
        ink.Freeze();
        _typeGlyph.Foreground = ink;
        _typeText.Foreground = ink;
        _typeGlyph.Text = glyph;
        _typeText.Text = label;
        _primaryText.Text = primary;
        _secondaryText.Text = secondary;
        _secondaryText.Visibility = string.IsNullOrWhiteSpace(secondary) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void LoadImage(LineItem item)
    {
        var path = _host is LineWindow window ? window.Controller.GetImagePath(item) : null;
        if (path is null)
        {
            _image.Source = null;
            return;
        }

        try
        {
            _image.Source = ImageCodec.LoadThumbnail(path, item.PixelWidth, item.PixelHeight, _metrics.ThumbMaxPixel);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not load an image thumbnail.", ex);
            _image.Source = null;
        }
    }

    private void UpdateImageClip()
    {
        if (_image.ActualWidth <= 0 || _image.ActualHeight <= 0)
        {
            return;
        }

        _image.Clip = new RectangleGeometry(new Rect(0, 0, _image.ActualWidth, _image.ActualHeight), 12, 12);
    }

    private static Brush MakeFrameBrush(ItemKind kind)
    {
        var (top, bottom) = kind switch
        {
            ItemKind.Text => (Color.FromArgb(252, 255, 253, 246), Color.FromArgb(242, 247, 238, 223)),
            ItemKind.Link => (Color.FromArgb(252, 249, 253, 255), Color.FromArgb(242, 232, 243, 250)),
            _ => (Color.FromArgb(246, 255, 255, 255), Color.FromArgb(218, 238, 241, 239)),
        };
        var brush = new LinearGradientBrush(top, bottom, new Point(0.15, 0), new Point(0.85, 1));
        brush.Freeze();
        return brush;
    }

    private UIElement CreatePin()
    {
        var metal = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };
        metal.GradientStops.Add(new GradientStop(Color.FromRgb(172, 172, 172), 0));
        metal.GradientStops.Add(new GradientStop(Color.FromRgb(237, 237, 237), 0.35));
        metal.GradientStops.Add(new GradientStop(Color.FromRgb(209, 209, 209), 0.65));
        metal.GradientStops.Add(new GradientStop(Color.FromRgb(154, 154, 154), 1));
        metal.Freeze();
        var edge = new LinearGradientBrush(Color.FromArgb(230, 255, 255, 255),
            Color.FromArgb(50, 0, 0, 0), 90);
        edge.Freeze();
        var pin = new Border
        {
            Width = 9,
            Height = 26,
            CornerRadius = new CornerRadius(3.5),
            BorderThickness = new Thickness(0.6),
            BorderBrush = edge,
            Background = metal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1.5, Opacity = 0.3, RenderingBias = RenderingBias.Performance,
            },
        };
        var grip = new Border
        {
            Width = 5,
            Height = 1.4,
            CornerRadius = new CornerRadius(0.7),
            Background = new SolidColorBrush(Color.FromArgb(82, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8.5, 0, 0),
            IsHitTestVisible = false,
        };
        pin.Child = grip;
        return pin;
    }

    // MARK: Animations

    public void PlayArrival()
    {
        if (_removing)
        {
            return;
        }

        var swing = new DoubleAnimation(Item.TiltDegrees - 13, Item.TiltDegrees, TimeSpan.FromMilliseconds(760))
        {
            EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 4.4, EasingMode = EasingMode.EaseOut },
        };
        _rotate.BeginAnimation(RotateTransform.AngleProperty, swing);
        _translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-38, 0, TimeSpan.FromMilliseconds(430))
            {
                EasingFunction = new CircleEase { EasingMode = EasingMode.EaseOut },
            });
    }

    public void PlayBreeze()
    {
        if (_removing || _dragging || !_hover)
        {
            _ = NudgeAsync(_random.NextDouble() * 1.7 + 1.5);
        }
    }

    public async Task NudgeAsync(double degrees)
    {
        if (_removing || _dragging)
        {
            return;
        }

        var target = Item.TiltDegrees + degrees;
        _rotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
        await Task.Delay(270);
        if (_removing || _dragging)
        {
            return;
        }

        _rotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(Item.TiltDegrees, TimeSpan.FromMilliseconds(640))
            {
                EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 4, EasingMode = EasingMode.EaseOut },
            });
    }

    public async void PlayCopied()
    {
        if (_removing)
        {
            return;
        }

        _toastVersion++;
        var version = _toastVersion;
        _toast.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(90)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        _toastTranslate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _ = NudgeAsync(2.4);
        try
        {
            await Task.Delay(1120);
            if (version != _toastVersion || _removing)
            {
                return;
            }

            _toast.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
            _toastTranslate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(4, TimeSpan.FromMilliseconds(180)));
        }
        catch (TaskCanceledException)
        {
            // The card went away while the toast was visible.
        }
    }

    public void PlayRemoval(Action finished)
    {
        if (_removing)
        {
            return;
        }

        _removing = true;
        StopTimers();
        _down = false;
        _dragging = false;
        _discardButton.IsHitTestVisible = false;
        _host.CardPressedChanged(this, false);
        var duration = TimeSpan.FromMilliseconds(235);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        _rotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(Item.TiltDegrees + 17, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(86, duration) { EasingFunction = ease });
        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) => finished();
        BeginAnimation(OpacityProperty, fade);
    }

    private void AnimateScale(double value, double milliseconds, IEasingFunction? easing = null)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        var ease = easing ?? new QuadraticEase { EasingMode = EasingMode.EaseOut };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(value, time) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(value, time) { EasingFunction = ease });
    }

    private void AnimateDiscardOpacity(double value)
    {
        _discardButton.BeginAnimation(OpacityProperty,
            new DoubleAnimation(value, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
    }

    // MARK: Mouse gestures

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        _hover = true;
        if (_removing)
        {
            return;
        }

        _discardButton.IsHitTestVisible = !_dragging;
        AnimateDiscardOpacity(1);
        if (!_down && !_dragging && !_longPressed)
        {
            var magnify = _host is LineWindow window && window.Controller.Settings.HoverMagnify;
            AnimateScale(magnify ? 1.075 : 1.0, 160);
        }

        _host.CardHoverChanged(this, true);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        _hover = false;
        _host.CardHoverChanged(this, false);
        _discardButton.IsHitTestVisible = false;
        AnimateDiscardOpacity(0);
        if (!_down && !_dragging && !_longPressed && !_removing)
        {
            AnimateScale(1.0, 180);
        }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_removing)
        {
            return;
        }

        _host.CardHoverChanged(this, false);

        if (e.ClickCount >= 2)
        {
            _down = false;
            _longPressed = true;
            StopTimers();
            CancelClick();
            _host.CardPressedChanged(this, false);
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }

            AnimateScale(1.0, 120);
            _host.RequestOpen(this);
            e.Handled = true;
            return;
        }

        CancelClick();
        _down = true;
        _dragging = false;
        _longPressed = false;
        _downPoint = e.GetPosition(this);
        CaptureMouse();
        _host.CardPressedChanged(this, true);
        AnimateScale(0.95, 430, new QuadraticEase { EasingMode = EasingMode.EaseIn });
        _holdTimer.Stop();
        _holdTimer.Start();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_down || _dragging || _longPressed || _removing || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var point = e.GetPosition(this);
        var thresholdX = Math.Max(4, SystemParameters.MinimumHorizontalDragDistance);
        var thresholdY = Math.Max(4, SystemParameters.MinimumVerticalDragDistance);
        if (Math.Abs(point.X - _downPoint.X) < thresholdX && Math.Abs(point.Y - _downPoint.Y) < thresholdY)
        {
            return;
        }

        _down = false;
        _dragging = true;
        StopTimers();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        _host.CardPressedChanged(this, false);
        _discardButton.IsHitTestVisible = false;
        var restoreOpacity = Opacity;
        Opacity = 0.5;
        AnimateScale(1.0, 100);
        DragDropEffects effect;
        try
        {
            effect = _host.StartCardDrag(this);
        }
        catch (Exception ex)
        {
            AppLog.Error("Drag and drop failed.", ex);
            effect = DragDropEffects.None;
        }
        finally
        {
            _dragging = false;
            if (!_removing)
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(restoreOpacity, TimeSpan.FromMilliseconds(160)));
                AnimateScale(_hover ? 1.035 : 1.0, 180);
            }
        }

        _host.CardDragFinished(this, effect);
        e.Handled = true;
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_down || _dragging || _longPressed || _removing)
        {
            return;
        }

        _down = false;
        _holdTimer.Stop();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        _host.CardPressedChanged(this, false);
        AnimateScale(_hover ? 1.035 : 1.0, 190, new BackEase { Amplitude = 0.18, EasingMode = EasingMode.EaseOut });
        StartClickTimer();
        e.Handled = true;
    }

    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_removing)
        {
            return;
        }

        _host.CardHoverChanged(this, false);
        StopTimers();
        CancelClick();
        if (_down)
        {
            _down = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }

            _host.CardPressedChanged(this, false);
            AnimateScale(_hover ? 1.035 : 1.0, 150);
        }

        _host.RequestContextMenu(this);
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_down)
        {
            return;
        }

        _down = false;
        _holdTimer.Stop();
        _host.CardPressedChanged(this, false);
        AnimateScale(_hover ? 1.035 : 1.0, 160);
    }

    private void OnHoldElapsed(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        if (!_down || _dragging || _longPressed || _removing)
        {
            return;
        }

        _longPressed = true;
        _down = false;
        CancelClick();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        _host.CardPressedChanged(this, false);
        AnimateScale(1.0, 180);
        if (Item.IsImage)
        {
            _host.RequestAnnotate(this);
        }
        else
        {
            _host.RequestEditText(this);
        }
    }

    private void StartClickTimer()
    {
        _clickToken++;
        var token = _clickToken;
        var delay = Math.Max(180, System.Windows.Forms.SystemInformation.DoubleClickTime - 1);
        _clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delay) };
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer?.Stop();
            _clickTimer = null;
            if (token == _clickToken && !_removing)
            {
                _host.RequestCopy(this);
            }
        };
        _clickTimer.Start();
    }

    private void CancelClick()
    {
        _clickToken++;
        _clickTimer?.Stop();
        _clickTimer = null;
    }

    private void StopTimers()
    {
        _holdTimer.Stop();
        _clickTimer?.Stop();
        _clickTimer = null;
    }
}
