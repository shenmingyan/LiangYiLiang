using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LiangYiLiang.App.Views;

internal enum AnnotationTool
{
    Rectangle,
    Ellipse,
    Arrow,
    Brush,
    Text,
    Crop,
    None,
}

internal enum AnnotationShape
{
    Rectangle,
    Ellipse,
    Arrow,
}

internal abstract class AnnotationOp
{
    public Color Color { get; init; }
    public double Thickness { get; init; }

    public abstract void Render(DrawingContext dc, double scale, double pixelsPerDip);
    public abstract AnnotationOp Clone();

    protected Pen MakePen(double scale)
    {
        var brush = new SolidColorBrush(Color);
        brush.Freeze();
        return new Pen(brush, Math.Max(1, Thickness * scale))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
    }
}

internal sealed class ShapeOp : AnnotationOp
{
    public AnnotationShape Shape { get; init; }
    public Point Start { get; set; }
    public Point End { get; set; }

    public override void Render(DrawingContext dc, double scale, double pixelsPerDip)
    {
        var start = new Point(Start.X * scale, Start.Y * scale);
        var end = new Point(End.X * scale, End.Y * scale);
        var pen = MakePen(scale);
        if (Shape == AnnotationShape.Rectangle)
        {
            dc.DrawRectangle(null, pen, new Rect(start, end));
            return;
        }

        if (Shape == AnnotationShape.Ellipse)
        {
            dc.DrawEllipse(null, pen, new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2),
                Math.Abs(end.X - start.X) / 2, Math.Abs(end.Y - start.Y) / 2);
            return;
        }

        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.5)
        {
            return;
        }

        var ux = dx / length;
        var uy = dy / length;
        var thickness = Math.Max(1, Thickness * scale);
        var head = Math.Max(11 * scale, thickness * 3.4);
        head = Math.Min(head, length * 0.8);
        var halfWidth = head * 0.55;
        var baseX = end.X - ux * head;
        var baseY = end.Y - uy * head;
        var shaftEnd = new Point(end.X - ux * head * 0.65, end.Y - uy * head * 0.65);
        dc.DrawLine(pen, start, shaftEnd);

        var brush = new SolidColorBrush(Color);
        brush.Freeze();
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(end, isFilled: true, isClosed: true);
            ctx.LineTo(new Point(baseX - uy * halfWidth, baseY + ux * halfWidth), true, false);
            ctx.LineTo(new Point(baseX + uy * halfWidth, baseY - ux * halfWidth), true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    public override AnnotationOp Clone() => new ShapeOp
    {
        Color = Color, Thickness = Thickness, Shape = Shape, Start = Start, End = End,
    };
}

internal sealed class StrokeOp : AnnotationOp
{
    public List<Point> Points { get; init; } = [];

    public override void Render(DrawingContext dc, double scale, double pixelsPerDip)
    {
        if (Points.Count == 0)
        {
            return;
        }

        var pen = MakePen(scale);
        if (Points.Count == 1)
        {
            var brush = new SolidColorBrush(Color);
            brush.Freeze();
            var radius = Math.Max(1, Thickness * scale / 2);
            dc.DrawEllipse(brush, null, new Point(Points[0].X * scale, Points[0].Y * scale), radius, radius);
            return;
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(Points[0].X * scale, Points[0].Y * scale), isFilled: false, isClosed: false);
            ctx.PolyLineTo(Points.Skip(1).Select(p => new Point(p.X * scale, p.Y * scale)).ToList(), isStroked: true, isSmoothJoin: true);
        }

        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    public override AnnotationOp Clone() => new StrokeOp
    {
        Color = Color, Thickness = Thickness, Points = Points.ToList(),
    };
}

internal sealed class TextOp : AnnotationOp
{
    public string Text { get; init; } = "";
    public Point Position { get; init; }
    public double FontSize { get; init; }
    public double MaxWidth { get; init; }

    public override void Render(DrawingContext dc, double scale, double pixelsPerDip)
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            return;
        }

        var typeface = new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var textBrush = new SolidColorBrush(Color);
        textBrush.Freeze();
        var formatted = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, Math.Max(8, FontSize * scale), textBrush, pixelsPerDip)
        {
            MaxTextWidth = Math.Max(24, MaxWidth * scale),
            LineHeight = Math.Max(8, FontSize * scale * 1.24),
        };
        var padding = Math.Max(3, 5 * scale);
        var x = Position.X * scale;
        var y = Position.Y * scale;
        var background = new SolidColorBrush(Color.FromArgb(168, 15, 24, 24));
        background.Freeze();
        var rect = new Rect(x - padding, y - padding,
            formatted.WidthIncludingTrailingWhitespace + padding * 2, formatted.Height + padding * 2);
        dc.DrawRoundedRectangle(background, null, rect, 5 * scale, 5 * scale);
        dc.DrawText(formatted, new Point(x, y));
    }

    public override AnnotationOp Clone() => new TextOp
    {
        Color = Color, Thickness = Thickness, Text = Text, Position = Position, FontSize = FontSize, MaxWidth = MaxWidth,
    };
}

/// <summary>
/// Renders the image and its vector annotations at the fitted view scale.
/// Editing coordinates are always the original image's pixels, so saving is
/// crisp at full resolution no matter how small the preview was.
/// </summary>
internal sealed class AnnotationSurface : FrameworkElement
{
    private sealed record State(BitmapSource Base, List<AnnotationOp> Ops);

    private readonly List<State> _undo = [];
    private readonly List<AnnotationOp> _ops = [];
    private BitmapSource _baseBitmap;
    private readonly BitmapSource _originalBase;
    private AnnotationOp? _live;
    private bool _dragging;
    private Point _start;
    private Rect? _cropRect;
    private double? _cropAspect;
    private double _zoom = 1;
    private BitmapSource[]? _frames;
    private int[]? _frameDelays;
    private DispatcherTimer? _frameTimer;
    private int _frameIndex;

    public AnnotationSurface(BitmapSource image) : this([image], [0])
    {
    }

    public AnnotationSurface(IReadOnlyList<BitmapSource> frames, IReadOnlyList<int> frameDelays)
    {
        if (frames.Count == 0)
        {
            throw new ArgumentException("至少需要一帧图片。", nameof(frames));
        }

        _baseBitmap = frames[0];
        _originalBase = frames[0];
        if (frames.Count > 1)
        {
            _frames = frames.ToArray();
            _frameDelays = Enumerable.Range(0, frames.Count)
                .Select(i => i < frameDelays.Count ? Math.Clamp(frameDelays[i], 30, 10000) : 100)
                .ToArray();
            _frameTimer = new DispatcherTimer(DispatcherPriority.Render);
            _frameTimer.Tick += (_, _) => AdvanceFrame();
            Loaded += (_, _) => StartAnimation();
            Unloaded += (_, _) => StopAnimation();
        }

        ClipToBounds = true;
        Focusable = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Cursor = Cursors.Cross;
    }

    public event Action? Changed;
    public event Action? DocumentSizeChanged;
    public event Action<Point>? TextRequested;

    public AnnotationTool Tool { get; private set; } = AnnotationTool.Rectangle;
    public Color AnnotationColor { get; private set; } = Color.FromRgb(255, 84, 72);
    public int ThicknessLevel { get; private set; } = 1;
    public bool CanUndo => _undo.Count > 0;
    public int OperationCount => _ops.Count;
    public double Zoom => _zoom;
    public int ImageWidth => _baseBitmap.PixelWidth;
    public int ImageHeight => _baseBitmap.PixelHeight;
    public double ViewWidth => _baseBitmap.PixelWidth * _zoom;
    public double ViewHeight => _baseBitmap.PixelHeight * _zoom;
    public bool HasChanges => !ReferenceEquals(_baseBitmap, _originalBase) || _ops.Count > 0;
    public double MediumThickness => Math.Max(5, Math.Min(ImageWidth, ImageHeight) * 0.0055);
    public double? CropAspectRatio => _cropAspect;
    public bool IsAnimated => _frames is { Length: > 1 };
    public int FrameCount => _frames?.Length ?? 1;

    public void SetTool(AnnotationTool tool)
    {
        CancelLive();
        Tool = tool;
        Cursor = tool switch
        {
            AnnotationTool.Text => Cursors.IBeam,
            AnnotationTool.None => Cursors.Arrow,
            _ => Cursors.Cross,
        };
    }

    public void SetColor(Color color)
    {
        AnnotationColor = color;
    }

    public void SetThicknessLevel(int level)
    {
        ThicknessLevel = Math.Clamp(level, 0, 2);
    }

    public double CurrentThickness
    {
        get
        {
            var minDimension = Math.Max(1, Math.Min(ImageWidth, ImageHeight));
            return ThicknessLevel switch
            {
                0 => Math.Max(3, minDimension * 0.0030),
                2 => Math.Max(9, minDimension * 0.0090),
                _ => Math.Max(5, minDimension * 0.0055),
            };
        }
    }

    public void Fit(double maxWidth, double maxHeight)
    {
        if (maxWidth < 40 || maxHeight < 40 || ImageWidth <= 0 || ImageHeight <= 0)
        {
            return;
        }

        var fit = Math.Min(maxWidth / ImageWidth, maxHeight / ImageHeight);
        fit = Math.Clamp(fit, 0.01, 2.0);
        _zoom = fit;
        Width = Math.Max(1, ImageWidth * _zoom);
        Height = Math.Max(1, ImageHeight * _zoom);
        InvalidateVisual();
    }

    public void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.02, 8.0);
        Width = Math.Max(1, ImageWidth * _zoom);
        Height = Math.Max(1, ImageHeight * _zoom);
        InvalidateVisual();
    }

    public void SetCropAspectRatio(double? ratio)
    {
        _cropAspect = ratio is > 0 ? ratio : null;
        CancelLive();
        InvalidateVisual();
    }

    public bool Rotate90(bool clockwise)
    {
        var composite = RenderComposite();
        var rotated = new TransformedBitmap(composite, new RotateTransform(clockwise ? 90 : -90));
        rotated.Freeze();
        PushUndo();
        _baseBitmap = rotated;
        _ops.Clear();
        _live = null;
        _cropRect = null;
        StopAnimation();
        _frames = null;
        _frameDelays = null;
        InvalidateVisual();
        DocumentSizeChanged?.Invoke();
        Changed?.Invoke();
        return true;
    }

    public bool FlipHorizontal()
    {
        var composite = RenderComposite();
        var flipped = new TransformedBitmap(composite, new ScaleTransform(-1, 1));
        flipped.Freeze();
        PushUndo();
        _baseBitmap = flipped;
        _ops.Clear();
        _live = null;
        _cropRect = null;
        StopAnimation();
        _frames = null;
        _frameDelays = null;
        InvalidateVisual();
        Changed?.Invoke();
        return true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_baseBitmap.PixelWidth <= 0 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var displayed = _frames is { Length: > 0 } && !HasChanges
            ? _frames[_frameIndex % _frames.Length]
            : _baseBitmap;
        dc.DrawImage(displayed, new Rect(0, 0, ActualWidth, ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var op in _ops)
        {
            op.Render(dc, _zoom, dpi.PixelsPerDip);
        }

        _live?.Render(dc, _zoom, dpi.PixelsPerDip);
        if (Tool == AnnotationTool.Crop && _cropRect is { } crop)
        {
            DrawCropOverlay(dc, crop);
        }
    }

    private void DrawCropOverlay(DrawingContext dc, Rect imageRect)
    {
        var rect = new Rect(imageRect.X * _zoom, imageRect.Y * _zoom,
            imageRect.Width * _zoom, imageRect.Height * _zoom);
        var dim = new SolidColorBrush(Color.FromArgb(128, 8, 15, 16));
        dim.Freeze();
        dc.DrawRectangle(dim, null, new Rect(0, 0, ActualWidth, Math.Max(0, rect.Top)));
        dc.DrawRectangle(dim, null, new Rect(0, rect.Bottom, ActualWidth, Math.Max(0, ActualHeight - rect.Bottom)));
        dc.DrawRectangle(dim, null, new Rect(0, rect.Top, Math.Max(0, rect.Left), Math.Max(0, rect.Height)));
        dc.DrawRectangle(dim, null, new Rect(rect.Right, rect.Top, Math.Max(0, ActualWidth - rect.Right), Math.Max(0, rect.Height)));
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var borderBrush = new SolidColorBrush(Color.FromRgb(255, 166, 110));
        borderBrush.Freeze();
        var pen = new Pen(borderBrush, 1.5) { DashStyle = new DashStyle([4, 3], 0) };
        dc.DrawRectangle(null, pen, rect);
        var fill = Brushes.White;
        foreach (var p in new[]
                 {
                     rect.TopLeft, rect.TopRight, rect.BottomLeft, rect.BottomRight,
                 })
        {
            dc.DrawRectangle(fill, null, new Rect(p.X - 3.5, p.Y - 3.5, 7, 7));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var point = ToImagePoint(e.GetPosition(this));
        if (point is null)
        {
            return;
        }

        if (Tool == AnnotationTool.None)
        {
            return;
        }

        if (Tool == AnnotationTool.Text)
        {
            TextRequested?.Invoke(point.Value);
            e.Handled = true;
            return;
        }

        _dragging = true;
        _start = point.Value;
        CaptureMouse();
        if (Tool == AnnotationTool.Crop)
        {
            _cropRect = new Rect(_start, _start);
        }
        else
        {
            _live = Tool switch
            {
                AnnotationTool.Brush => new StrokeOp
                {
                    Color = AnnotationColor, Thickness = CurrentThickness, Points = { _start },
                },
                AnnotationTool.Ellipse => new ShapeOp
                {
                    Color = AnnotationColor, Thickness = CurrentThickness, Shape = AnnotationShape.Ellipse,
                    Start = _start, End = _start,
                },
                AnnotationTool.Arrow => new ShapeOp
                {
                    Color = AnnotationColor, Thickness = CurrentThickness, Shape = AnnotationShape.Arrow,
                    Start = _start, End = _start,
                },
                _ => new ShapeOp
                {
                    Color = AnnotationColor, Thickness = CurrentThickness, Shape = AnnotationShape.Rectangle,
                    Start = _start, End = _start,
                },
            };
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelLive();
            return;
        }

        var point = ClampToImage(e.GetPosition(this));
        if (Tool == AnnotationTool.Crop)
        {
            _cropRect = GetCropRect(point);
        }
        else if (_live is ShapeOp shape)
        {
            shape.End = point;
        }
        else if (_live is StrokeOp stroke)
        {
            var last = stroke.Points[^1];
            if (Math.Abs(point.X - last.X) + Math.Abs(point.Y - last.Y) >= 1.25 / Math.Max(0.01, _zoom))
            {
                stroke.Points.Add(point);
            }
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        var point = ClampToImage(e.GetPosition(this));
        if (Tool == AnnotationTool.Crop)
        {
            var crop = _cropRect ?? GetCropRect(point);
            _cropRect = null;
            InvalidateVisual();
            CommitCrop(crop);
            e.Handled = true;
            return;
        }

        if (_live is ShapeOp shape)
        {
            shape.End = point;
        }

        var finished = _live;
        _live = null;
        InvalidateVisual();
        var valid = finished switch
        {
            ShapeOp s => (s.End - s.Start).Length * _zoom >= 3,
            StrokeOp s => s.Points.Count > 1,
            _ => false,
        };
        if (valid && finished is not null)
        {
            PushUndo();
            _ops.Add(finished);
            Changed?.Invoke();
        }

        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            _dragging = false;
            _live = null;
            _cropRect = null;
            InvalidateVisual();
        }
    }

    public bool CancelLive()
    {
        if (!_dragging)
        {
            return false;
        }

        _dragging = false;
        _live = null;
        _cropRect = null;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        InvalidateVisual();
        return true;
    }

    public void AddText(Point imagePoint, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var fontSize = Math.Clamp(Math.Min(ImageWidth, ImageHeight) / 22.0, 22, 64);
        var op = new TextOp
        {
            Color = AnnotationColor,
            Thickness = 1,
            Text = text.Trim(),
            Position = imagePoint,
            FontSize = fontSize,
            MaxWidth = ImageWidth * 0.68,
        };
        PushUndo();
        _ops.Add(op);
        Changed?.Invoke();
        InvalidateVisual();
    }

    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        var last = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        var sizeChanged = last.Base.PixelWidth != _baseBitmap.PixelWidth || last.Base.PixelHeight != _baseBitmap.PixelHeight;
        _baseBitmap = last.Base;
        _ops.Clear();
        _ops.AddRange(last.Ops.Select(op => op.Clone()));
        _live = null;
        _cropRect = null;
        InvalidateVisual();
        if (sizeChanged)
        {
            DocumentSizeChanged?.Invoke();
        }

        Changed?.Invoke();
        return true;
    }

    public bool ClearAnnotations()
    {
        if (_ops.Count == 0)
        {
            return false;
        }

        PushUndo();
        _ops.Clear();
        InvalidateVisual();
        Changed?.Invoke();
        return true;
    }

    private Point? ToImagePoint(Point viewPoint)
    {
        if (viewPoint.X < 0 || viewPoint.Y < 0 || viewPoint.X > ActualWidth || viewPoint.Y > ActualHeight)
        {
            return null;
        }

        return ClampToImage(viewPoint);
    }

    private Point ClampToImage(Point viewPoint)
    {
        return new Point(
            Math.Clamp(viewPoint.X / _zoom, 0, ImageWidth),
            Math.Clamp(viewPoint.Y / _zoom, 0, ImageHeight));
    }

    private Rect GetCropRect(Point point)
    {
        if (_cropAspect is not { } ratio)
        {
            return new Rect(_start, point);
        }

        var dx = point.X - _start.X;
        var dy = point.Y - _start.Y;
        var maxWidth = dx >= 0 ? ImageWidth - _start.X : _start.X;
        var maxHeight = dy >= 0 ? ImageHeight - _start.Y : _start.Y;
        var width = Math.Abs(dx);
        var height = width / ratio;
        if (height > Math.Abs(dy))
        {
            height = Math.Abs(dy);
            width = height * ratio;
        }

        if (width > maxWidth)
        {
            width = maxWidth;
            height = width / ratio;
        }

        if (height > maxHeight)
        {
            height = maxHeight;
            width = height * ratio;
        }

        var x = dx >= 0 ? _start.X : _start.X - width;
        var y = dy >= 0 ? _start.Y : _start.Y - height;
        return new Rect(x, y, Math.Max(0, width), Math.Max(0, height));
    }

    private void StartAnimation()
    {
        if (_frameTimer is null || _frames is null || _frameDelays is null)
        {
            return;
        }

        _frameTimer.Interval = TimeSpan.FromMilliseconds(_frameDelays[_frameIndex % _frameDelays.Length]);
        _frameTimer.Start();
    }

    private void StopAnimation()
    {
        _frameTimer?.Stop();
    }

    private void AdvanceFrame()
    {
        if (_frames is null || _frameDelays is null || _frames.Length == 0 || !IsVisible)
        {
            return;
        }

        _frameIndex = (_frameIndex + 1) % _frames.Length;
        _frameTimer!.Interval = TimeSpan.FromMilliseconds(_frameDelays[_frameIndex % _frameDelays.Length]);
        InvalidateVisual();
    }

    private void PushUndo()
    {
        _undo.Add(new State(_baseBitmap, _ops.Select(op => op.Clone()).ToList()));
        if (_undo.Count > 14)
        {
            _undo.RemoveAt(0);
        }
    }

    private void CommitCrop(Rect imageRect)
    {
        var bounds = Rect.Intersect(imageRect, new Rect(0, 0, ImageWidth, ImageHeight));
        if (bounds.Width < 4 || bounds.Height < 4)
        {
            return;
        }

        var x = Math.Clamp((int)Math.Round(bounds.X), 0, ImageWidth - 1);
        var y = Math.Clamp((int)Math.Round(bounds.Y), 0, ImageHeight - 1);
        var w = Math.Clamp((int)Math.Round(bounds.Right) - x, 1, ImageWidth - x);
        var h = Math.Clamp((int)Math.Round(bounds.Bottom) - y, 1, ImageHeight - y);
        if (w < 4 || h < 4)
        {
            return;
        }

        PushUndo();
        var composite = RenderComposite();
        var cropped = new CroppedBitmap(composite, new Int32Rect(x, y, w, h));
        cropped.Freeze();
        _baseBitmap = cropped;
        _ops.Clear();
        StopAnimation();
        _frames = null;
        _frameDelays = null;
        InvalidateVisual();
        DocumentSizeChanged?.Invoke();
        Changed?.Invoke();
    }

    private BitmapSource RenderComposite()
    {
        var width = ImageWidth;
        var height = ImageHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(_baseBitmap, new Rect(0, 0, width, height));
            foreach (var op in _ops)
            {
                op.Render(dc, 1.0, 1.0);
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public byte[] RenderFinalPng()
    {
        var bitmap = RenderComposite();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
