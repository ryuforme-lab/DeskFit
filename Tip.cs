using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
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

// A small glass label that follows the pointer, in the style of the minimap.
// It never takes focus or mouse input.
internal sealed class Tip : Form
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref Point position,
        ref Size size, IntPtr src, ref Point origin, int key, ref Blend blend, int flags);

    string label = "";
    Font font;
    int dpi;
    Size pill;
    Bitmap frost;
    bool dark;
    Point sampled;

    internal Tip()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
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
        bool redraw = false;
        if (font == null || scale != dpi)
        {
            if (font != null) font.Dispose();
            dpi = scale;
            font = new Font("Yu Gothic UI", 13F * dpi / 96, FontStyle.Regular, GraphicsUnit.Pixel);
            label = "";
        }
        if (text != label)
        {
            label = text;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                SizeF measured = g.MeasureString(label, font, Int32.MaxValue, StringFormat.GenericTypographic);
                pill = new Size((int)Math.Ceiling(measured.Width) + 30 * dpi / 96, (int)Math.Ceiling(measured.Height) + 13 * dpi / 96);
            }
            redraw = true;
        }
        // Below and to the right of the resize pointer, kept inside its monitor.
        Rectangle area = Screen.FromPoint(pointer).WorkingArea;
        int x = pointer.X + 14 * dpi / 96, y = pointer.Y + 22 * dpi / 96;
        if (x + pill.Width > area.Right) x = pointer.X - 14 * dpi / 96 - pill.Width;
        if (y + pill.Height > area.Bottom) y = pointer.Y - 22 * dpi / 96 - pill.Height;
        var body = new Rectangle(Math.Max(area.Left, x), Math.Max(area.Top, y), pill.Width, pill.Height);
        // The backdrop is a blurred sample of the screen behind the label. Take a new
        // one as the label travels, so that it keeps matching what it floats over.
        int reach = 24 * dpi / 96;
        if (redraw || !Visible || Math.Abs(body.X - sampled.X) >= reach || Math.Abs(body.Y - sampled.Y) >= reach)
        {
            if (frost != null) frost.Dispose();
            frost = MiniMap.Frost(body, Math.Max(6, 8 * dpi / 96), out dark);
            if (SystemInformation.HighContrast) dark = SystemColors.Window.GetBrightness() < 0.5f;
            sampled = body.Location;
            redraw = true;
        }
        int margin = 7 * dpi / 96;
        Rectangle bounds = Rectangle.Inflate(body, margin, margin);
        if (redraw) Render(bounds, margin);
        else if (Location != bounds.Location) Location = bounds.Location;
        if (!Visible) Show();
    }

    // Per-pixel alpha gives the label smooth round ends and a soft shadow.
    void Render(Rectangle bounds, int margin)
    {
        float s = dpi / 96f;
        using (var image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(image))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                var body = new RectangleF(margin, margin, bounds.Width - 2 * margin, bounds.Height - 2 * margin);
                float radius = body.Height / 2;
                for (int i = 4; i > 0; i--)
                {
                    RectangleF shade = body;
                    shade.Offset(0, i * s * .7f);
                    shade.Inflate(i * s * .55f, i * s * .55f);
                    using (var brush = new SolidBrush(Color.FromArgb(dark ? 15 : 10, 6, 26, 49)))
                    using (var outline = MiniMap.Round(shade, radius + i * s * .55f)) g.FillPath(brush, outline);
                }
                using (var shape = MiniMap.Round(body, radius))
                {
                    var state = g.Save();
                    g.SetClip(shape, CombineMode.Intersect);
                    using (var back = new SolidBrush(dark ? Color.FromArgb(20, 41, 73) : Color.FromArgb(219, 231, 247)))
                        g.FillRectangle(back, body);
                    if (frost != null)
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        using (var attr = new ImageAttributes())
                        {
                            attr.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(frost, Rectangle.Round(body), 0, 0, frost.Width, frost.Height, GraphicsUnit.Pixel, attr);
                        }
                    }
                    using (var wash = new LinearGradientBrush(body,
                        dark ? Color.FromArgb(166, 37, 49, 73) : Color.FromArgb(186, 247, 251, 255),
                        dark ? Color.FromArgb(198, 19, 29, 52) : Color.FromArgb(194, 209, 224, 248), 68f))
                        g.FillRectangle(wash, body);
                    MiniMap.Glow(g, body.Left + body.Width * .08f, body.Top + body.Height * .3f, body.Width * .45f, body.Height * 1.5f,
                        Color.FromArgb(dark ? 84 : 100, 84, 190, 255));
                    MiniMap.Glow(g, body.Right - body.Width * .06f, body.Top + body.Height * .2f, body.Width * .42f, body.Height * 1.4f,
                        Color.FromArgb(dark ? 72 : 86, 187, 146, 255));
                    MiniMap.Glow(g, body.Left + body.Width * .5f, body.Bottom, body.Width * .4f, body.Height * .9f,
                        Color.FromArgb(dark ? 46 : 70, 75, 231, 217));
                    // The highlight along the top of the curved surface.
                    MiniMap.Glow(g, body.Left + body.Width * .3f, body.Top, body.Width * .55f, body.Height * .62f,
                        Color.FromArgb(dark ? 44 : 96, 255, 255, 255));
                    g.Restore(state);
                }
                float line = Math.Max(1f, s);
                RectangleF rim = body;
                rim.Inflate(-line / 2, -line / 2);
                int strength = dark ? 170 : 235;
                using (var edge = MiniMap.Round(rim, radius))
                using (var light = new LinearGradientBrush(rim, Color.White, Color.White, 64f))
                {
                    light.InterpolationColors = new ColorBlend {
                        Positions = new[] { 0f, .28f, .56f, .78f, 1f },
                        Colors = new[] { Color.FromArgb(strength, Color.White), Color.FromArgb(strength / 3, Color.White),
                            Color.FromArgb(strength / 8, Color.White), Color.FromArgb(strength / 2, Color.White),
                            Color.FromArgb(strength, Color.White) } };
                    using (var pen = new Pen(light, line * 1.25f)) g.DrawPath(pen, edge);
                }
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var style = (StringFormat)StringFormat.GenericTypographic.Clone())
                using (var ink = new SolidBrush(dark ? Color.FromArgb(250, 252, 255) : Color.FromArgb(16, 36, 59)))
                {
                    style.Alignment = StringAlignment.Center;
                    style.LineAlignment = StringAlignment.Center;
                    style.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(label, font, ink, body, style);
                }
            }
            Bounds = bounds;
            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen);
            IntPtr bitmap = image.GetHbitmap(Color.FromArgb(0)), previous = SelectObject(memory, bitmap);
            try
            {
                Point position = bounds.Location, origin = Point.Empty;
                Size size = bounds.Size;
                var blend = new Blend { Op = 0, Flags = 0, Alpha = 255, Format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
                UpdateLayeredWindow(Handle, screen, ref position, ref size, memory, ref origin, 0, ref blend, 2);
            }
            finally
            {
                SelectObject(memory, previous);
                DeleteObject(bitmap);
                DeleteDC(memory);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (font != null) font.Dispose();
            if (frost != null) frost.Dispose();
        }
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
