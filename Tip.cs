using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static partial class Native
{
    internal static int DpiAt(Point p)
    {
        uint x, y;
        IntPtr monitor = MonitorFromPoint(p, 2);
        return monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out x, out y) == 0 ? (int)x : 96;
    }

    // The side a drag from this point would resize. Corners resize two sides, so they are left out.
    internal static Edge ResizeEdge(IntPtr w, Point p)
    {
        IntPtr hit;
        if (QueryWindow(w, 0x84, IntPtr.Zero, Coordinates(p), 3, 20, out hit) == IntPtr.Zero) return Edge.None;
        switch ((long)hit)
        {
            case 10: return Edge.Left;
            case 11: return Edge.Right;
            case 12: return Edge.Top;
            case 15: return Edge.Bottom;
            default: return Edge.None;
        }
    }
}

// A small label that follows the pointer. It never takes focus or mouse input.
internal sealed class Tip : Form
{
    string label = "";
    Font font;
    int dpi;

    internal Tip()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(19, 48, 68);
        Opacity = 0.94;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; // no activate, tool, transparent, layered
            return cp;
        }
    }

    internal void Display(string text, Point pointer)
    {
        int scale = Native.DpiAt(pointer);
        if (font == null || scale != dpi)
        {
            if (font != null) font.Dispose();
            dpi = scale;
            font = new Font("Yu Gothic UI", 13F * dpi / 96, FontStyle.Regular, GraphicsUnit.Pixel);
            label = "";
        }
        Size size = Size;
        if (text != label)
        {
            label = text;
            Size measured = TextRenderer.MeasureText(label, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            size = new Size(measured.Width + 20 * dpi / 96, measured.Height + 10 * dpi / 96);
        }
        // Below and to the right of the resize pointer, kept inside its monitor.
        Rectangle area = Screen.FromPoint(pointer).WorkingArea;
        int x = pointer.X + 14 * dpi / 96, y = pointer.Y + 22 * dpi / 96;
        if (x + size.Width > area.Right) x = pointer.X - 14 * dpi / 96 - size.Width;
        if (y + size.Height > area.Bottom) y = pointer.Y - 22 * dpi / 96 - size.Height;
        var bounds = new Rectangle(Math.Max(area.Left, x), Math.Max(area.Top, y), size.Width, size.Height);
        if (Bounds != bounds)
        {
            bool resized = Size != bounds.Size;
            Bounds = bounds;
            if (resized)
            {
                int d = Math.Min(bounds.Height, 12 * dpi / 96);
                using (var path = new GraphicsPath())
                {
                    path.AddArc(0, 0, d, d, 180, 90);
                    path.AddArc(bounds.Width - d, 0, d, d, 270, 90);
                    path.AddArc(bounds.Width - d, bounds.Height - d, d, d, 0, 90);
                    path.AddArc(0, bounds.Height - d, d, d, 90, 90);
                    path.CloseFigure();
                    Region = new Region(path);
                }
                Invalidate();
            }
        }
        if (!Visible)
        {
            Show();
            // Moving between different DPIs may have changed the suggested size.
            if (Bounds != bounds) Bounds = bounds;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (font == null) return;
        TextRenderer.DrawText(e.Graphics, label, font, ClientRectangle, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && font != null) font.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed partial class DeskFit
{
    readonly Tip tip = new Tip();
    readonly Timer edgeHover = new Timer { Interval = 130 };
    IntPtr edgeWindow;
    Edge edgeSide;

    // Shown when the pointer rests on an edge that a neighbor will follow, and while it follows.
    void ShowLinkTip(Point pointer)
    {
        if (!options.Tips) { tip.Hide(); return; }
        string key = options.Skip == 16 ? "Shift" : options.Skip == 17 ? "Ctrl" : "Alt";
        tip.Display(Ui.T("隣の窓も一緒にサイズ変更（" + key + " を押している間は、この窓だけ）",
            "Resizes the neighbor too (hold " + key + " for this window only)"), pointer);
    }

    bool EdgeTipShown { get { return edgeWindow != IntPtr.Zero && tip.Visible; } }

    // Same conditions as BeginLinks, without asking the neighbor for its minimum size.
    Edge LinkedEdgeAt(Point p, out IntPtr w)
    {
        w = Native.Root(p);
        if (w == IntPtr.Zero || !Native.Available(w)) return Edge.None;
        Rectangle box = Native.Frame(w);
        if (box.IsEmpty || Rectangle.Inflate(box, -16, -16).Contains(p)) return Edge.None;
        Edge edge = Native.ResizeEdge(w, p);
        if (edge == Edge.None) return Edge.None;
        Rectangle area = Screen.FromPoint(p).WorkingArea;
        if (!Native.IsTile(w, area, box)) return Edge.None;
        foreach (var neighbor in Native.Tiles(area, w))
            if (Tiling.Adjacent(box, neighbor.Area, options.Gap, false) == edge) return edge;
        return Edge.None;
    }

    void EdgeHover(object sender, EventArgs e)
    {
        edgeHover.Stop();
        // A drag in progress owns the tip.
        if (held) { edgeWindow = IntPtr.Zero; return; }
        Point p;
        IntPtr w = IntPtr.Zero;
        Edge edge = Edge.None;
        if (!paused && map == null && options.Linked && options.Tips && Native.GetCursorPos(out p) &&
            !Native.Pressed(1) && !Native.Pressed(2) && !Native.Pressed(options.Skip))
            edge = LinkedEdgeAt(p, out w);
        else p = Point.Empty;
        if (edge == Edge.None)
        {
            if (edgeWindow != IntPtr.Zero) tip.Hide();
            edgeWindow = IntPtr.Zero;
            return;
        }
        // Wait for a second look, so that a pointer passing over the edge shows nothing.
        if (w == edgeWindow && edge == edgeSide) ShowLinkTip(p);
        else tip.Hide();
        edgeWindow = w;
        edgeSide = edge;
        edgeHover.Start();
    }
}
