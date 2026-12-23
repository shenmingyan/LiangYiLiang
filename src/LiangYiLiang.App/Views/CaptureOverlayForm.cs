using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace LiangYiLiang.App.Views;

/// <summary>
/// Full-virtual-screen freeze frame for choosing a screenshot region. It never
/// touches the Desktop folder or the system screenshot UI: the frozen pixels
/// stay in memory and the chosen crop goes straight into the app's own store.
/// </summary>
public sealed class CaptureOverlayForm : Form
{
    private readonly Bitmap _screenshot;
    private readonly Rectangle _virtualBounds;
    private Font _font;
    private Point _start;
    private Rectangle _selection;
    private bool _selecting;
    private bool _finished;

    public CaptureOverlayForm(Bitmap screenshot, Rectangle virtualBounds)
    {
        _screenshot = screenshot;
        _virtualBounds = virtualBounds;
        _font = CreateFont();

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = virtualBounds;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Color.Black;
        Cursor = Cursors.Cross;
        Text = "LiangYiLiang · 选择截图区域";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public event Action<Rectangle>? RegionSelected;
    public event Action? Cancelled;

    private Font CreateFont()
    {
        var scale = Math.Max(1f, DeviceDpi / 96f);
        return new Font("Microsoft YaHei UI", 13f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var old = _font;
        _font = CreateFont();
        old.Dispose();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Finish(null);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _selection.Width > 0 && _selection.Height > 0)
        {
            Finish(_selection);
            e.Handled = true;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (e.Clicks >= 2)
        {
            _selecting = false;
            Finish(new Rectangle(0, 0, _screenshot.Width, _screenshot.Height));
            return;
        }

        _start = e.Location;
        _selection = new Rectangle(e.Location, Size.Empty);
        _selecting = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_selecting)
        {
            return;
        }

        _selection = Rectangle.FromLTRB(
            Math.Min(_start.X, e.X), Math.Min(_start.Y, e.Y),
            Math.Max(_start.X, e.X), Math.Max(_start.Y, e.Y));
        _selection.Intersect(ClientRectangle);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_selecting || e.Button != MouseButtons.Left)
        {
            return;
        }

        _selecting = false;
        _selection.Intersect(ClientRectangle);
        if (_selection.Width >= 4 && _selection.Height >= 4)
        {
            Finish(_selection);
        }
        else
        {
            _selection = Rectangle.Empty;
            Invalidate();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!_finished)
        {
            _finished = true;
            Cancelled?.Invoke();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImageUnscaled(_screenshot, 0, 0);

        var scale = Math.Max(1f, DeviceDpi / 96f);
        using (var dim = new SolidBrush(Color.FromArgb(116, 9, 17, 18)))
        {
            g.FillRectangle(dim, ClientRectangle);
        }

        if (_selection.Width > 0 && _selection.Height > 0)
        {
            g.DrawImage(_screenshot, _selection, _selection, GraphicsUnit.Pixel);
            using var pen = new Pen(Color.FromArgb(255, 232, 142, 98), 2f * scale);
            g.DrawRectangle(pen, _selection);
            DrawHandles(g, _selection, scale);
        }

        DrawInstruction(g, scale);
        if (_selection.Width > 4 && _selection.Height > 4)
        {
            DrawSizeBadge(g, scale);
        }
    }

    private void DrawHandles(Graphics g, Rectangle rect, float scale)
    {
        const int size = 8;
        using var fill = new SolidBrush(Color.White);
        using var edge = new Pen(Color.FromArgb(255, 28, 107, 102), 1.5f * scale);
        var positions = new[]
        {
            new Point(rect.Left, rect.Top), new Point(rect.Right, rect.Top),
            new Point(rect.Left, rect.Bottom), new Point(rect.Right, rect.Bottom),
        };
        foreach (var p in positions)
        {
            var handle = new Rectangle(p.X - size / 2, p.Y - size / 2, size, size);
            g.FillRectangle(fill, handle);
            g.DrawRectangle(edge, handle);
        }
    }

    private void DrawInstruction(Graphics g, float scale)
    {
        var text = "拖动框选截图区域  ·  Esc 取消  ·  双击截取整个屏幕";
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var textBrush = new SolidBrush(Color.White);
        var measured = g.MeasureString(text, _font, 2000, format);
        var padX = 20 * scale;
        var padY = 10 * scale;
        var width = (int)Math.Ceiling(measured.Width + padX * 2);
        var height = (int)Math.Ceiling(measured.Height + padY * 2);
        var bounds = Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
        var centerX = bounds.Left - _virtualBounds.Left + bounds.Width / 2;
        var top = Math.Max(24, bounds.Top - _virtualBounds.Top + (int)(32 * scale));
        var pill = new Rectangle(centerX - width / 2, top, width, height);
        using var path = RoundedRect(pill, height / 2);
        using var background = new SolidBrush(Color.FromArgb(224, 18, 39, 38));
        using var border = new Pen(Color.FromArgb(90, 255, 255, 255), 1f);
        g.FillPath(background, path);
        g.DrawPath(border, path);
        g.DrawString(text, _font, textBrush, pill, format);
    }

    private void DrawSizeBadge(Graphics g, float scale)
    {
        var text = $"{_selection.Width} × {_selection.Height}";
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var measured = g.MeasureString(text, _font, 1000, format);
        var width = (int)Math.Ceiling(measured.Width + 22 * scale);
        var height = (int)Math.Ceiling(measured.Height + 10 * scale);
        var x = Math.Min(ClientRectangle.Right - width - 8, _selection.Right - width);
        var y = _selection.Bottom + (int)(10 * scale);
        if (y + height > ClientRectangle.Bottom - 8)
        {
            y = _selection.Bottom - height - (int)(10 * scale);
        }

        x = Math.Max(8, x);
        y = Math.Max(8, y);
        var badge = new Rectangle(x, y, width, height);
        using var path = RoundedRect(badge, 8 * scale);
        using var background = new SolidBrush(Color.FromArgb(232, 18, 39, 38));
        g.FillPath(background, path);
        using var textBrush = new SolidBrush(Color.White);
        g.DrawString(text, _font, textBrush, badge, format);
    }

    private static GraphicsPath RoundedRect(Rectangle rect, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(1, radius * 2);
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void Finish(Rectangle? selection)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        Hide();
        if (selection is { Width: > 0, Height: > 0 } rect)
        {
            RegionSelected?.Invoke(rect);
        }
        else
        {
            Cancelled?.Invoke();
        }

        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
        }

        base.Dispose(disposing);
    }
}
