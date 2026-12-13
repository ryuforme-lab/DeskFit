using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("DeskFit")]
[assembly: AssemblyDescription("モニター間で移動したウィンドウを空き領域に配置")]
[assembly: AssemblyVersion("1.0.0.0")]

internal sealed class DeskFit : ApplicationContext
{
    [STAThread]
    static void Main()
    {
        bool first;
        using (var instance = new System.Threading.Mutex(true, @"Local\DeskFit.1", out first))
        {
            if (!first)
            {
                MessageBox.Show("DeskFit は起動中です。タスクトレイから操作できます。", "DeskFit");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { using (var app = new DeskFit()) Application.Run(app); }
            catch (System.ComponentModel.Win32Exception e)
            {
                MessageBox.Show(e.Message, "DeskFit", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    const uint MoveStart = 0x000A, MoveEnd = 0x000B;
    readonly Native.WinEvent callback;
    readonly IntPtr hook;
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly Timer settle = new Timer { Interval = 100 };
    readonly Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    bool paused;
    IntPtr moving, origin, destination;
    Rectangle before;
    Point drop;

    DeskFit()
    {
        callback = OnMove;
        // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
        hook = Native.SetWinEventHook(MoveStart, MoveEnd, IntPtr.Zero, callback, 0, 0, 2);
        if (hook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        settle.Tick += Apply;
        menu.Items.Add("DeskFit　｜　Shift を押しながら離すと調整しません").Enabled = false;
        menu.Items.Add(new ToolStripSeparator());
        var pause = new ToolStripMenuItem("一時停止") { CheckOnClick = true };
        pause.CheckedChanged += delegate {
            paused = pause.Checked;
            ResetDrag();
            tray.Text = paused ? "DeskFit　｜　一時停止中" : "DeskFit　｜　自動配置オン";
            tray.Icon = paused ? SystemIcons.Information : icon;
        };
        menu.Items.Add(pause);
        menu.Items.Add("終了", null, delegate { ExitThread(); });
        tray.Text = "DeskFit　｜　自動配置オン";
        tray.Icon = icon;
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
    }

    void ResetDrag()
    {
        settle.Stop();
        moving = IntPtr.Zero;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Native.UnhookWinEvent(hook);
            settle.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
        }
        base.Dispose(disposing);
    }

    void OnMove(IntPtr h, uint type, IntPtr window, int obj, int child, uint thread, uint time)
    {
        if (paused || window == IntPtr.Zero) return;
        Point cursor;
        Native.Rect raw;
        bool down = Native.Pressed(Native.GetSystemMetrics(23) != 0 ? 2 : 1); // SM_SWAPBUTTON
        if (type == MoveStart)
        {
            ResetDrag();
            if (!down || !Native.CanMove(window) || !Native.GetCursorPos(out cursor) ||
                !Native.GetWindowRect(window, out raw)) return;
            before = raw.Bounds;
            origin = Native.MonitorFromPoint(cursor, 0);
            moving = window;
            return;
        }
        if (window != moving) return;
        if (!Native.GetCursorPos(out drop) || !Native.GetWindowRect(window, out raw))
        {
            ResetDrag();
            return;
        }
        destination = Native.MonitorFromPoint(drop, 0);
        if (!Layout.ShouldFit(origin, destination, before, raw.Bounds, Native.Pressed(0x10), down))
        {
            ResetDrag();
            return;
        }
        // Give the app time to handle its final WM_DPICHANGED and frame updates.
        settle.Start();
    }

    void Apply(object sender, EventArgs e)
    {
        IntPtr window = moving;
        ResetDrag();
        if (window == IntPtr.Zero || Native.Pressed(1) || Native.Pressed(2) ||
            !Native.CanMove(window) || Native.IsZoomed(window) || Native.IsIconic(window) ||
            !Native.IsWindowVisible(window) || Native.MonitorFromPoint(drop, 0) != destination) return;
        Native.Fit(window, destination, drop);
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MinMaxInfo
    {
        public Point Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack;
    }

    internal delegate void WinEvent(IntPtr hook, uint ev, IntPtr window, int obj, int child, uint thread, uint time);
    delegate bool EnumProc(IntPtr window, IntPtr param);

    [DllImport("user32.dll", SetLastError=true)] internal static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern IntPtr MonitorFromPoint(Point p, uint flags);
    [DllImport("user32.dll")] internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo data);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, uint msg, IntPtr wp, ref MinMaxInfo info, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    internal static bool Pressed(int key) { return GetAsyncKeyState(key) < 0; }

    const int Child = 0x40000000, ThickFrame = 0x40000, ToolWindow = 0x80, NoActivate = 0x08000000;
    internal static bool CanMove(IntPtr w)
    {
        return (GetWindowLong(w, -16) & (Child | ThickFrame)) == ThickFrame &&
               (GetWindowLong(w, -20) & (ToolWindow | NoActivate)) == 0;
    }

    internal static Rectangle VisibleFrame(IntPtr w, Rectangle fallback)
    {
        Rect frame;
        if (DwmGetWindowAttribute(w, 9, out frame, 16) == 0 &&
            frame.Right > frame.Left && frame.Bottom > frame.Top) return frame.Bounds;
        return fallback;
    }

    internal static List<Rectangle> Obstacles(IntPtr target, Rectangle work)
    {
        var blocks = new List<Rectangle>();
        IntPtr shell = GetShellWindow();
        // Top to bottom. Windows behind a maximized background do not occupy a gap.
        EnumWindows(delegate(IntPtr w, IntPtr unused) {
            if (w == target || w == shell || !IsWindowVisible(w) || IsIconic(w) ||
                (GetWindowLong(w, -20) & (ToolWindow | NoActivate)) != 0) return true;
            int hidden;
            if (DwmGetWindowAttribute(w, 14, out hidden, 4) == 0 && hidden != 0) return true;
            Rect raw;
            if (!GetWindowRect(w, out raw) || !work.IntersectsWith(raw.Bounds)) return true;
            Rectangle r = Rectangle.Intersect(work, VisibleFrame(w, raw.Bounds));
            if (r.Width <= 0 || r.Height <= 0) return true;
            if (r.Width >= work.Width - 2 && r.Height >= work.Height - 2) return false;
            blocks.Add(r);
            return true;
        }, IntPtr.Zero);
        return blocks;
    }

    internal static bool Fit(IntPtr w, IntPtr monitor, Point drop)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        Rect raw;
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(w, out raw)) return false;
        Rectangle work = info.Work.Bounds;
        if (!raw.Bounds.IntersectsWith(work)) return false;
        Rectangle frame = VisibleFrame(w, raw.Bounds);
        // SetWindowPos includes the invisible DWM resizing borders.
        int l = frame.Left - raw.Left, t = frame.Top - raw.Top;
        int r = raw.Right - frame.Right, b = raw.Bottom - frame.Bottom;
        if (Math.Min(Math.Min(l, r), Math.Min(t, b)) < -1 ||
            Math.Max(Math.Max(l, r), Math.Max(t, b)) > 64) return false;

        uint dpi, dy;
        if (GetDpiForMonitor(monitor, 0, out dpi, out dy) != 0) dpi = 96;
        var limit = new MinMaxInfo();
        IntPtr result;
        // WM_GETMINMAXINFO, SMTO_ABORTIFHUNG | SMTO_BLOCK
        if (SendMessageTimeout(w, 0x24, IntPtr.Zero, ref limit, 3, 100, out result) == IntPtr.Zero)
            return false;
        var minimum = new Size(Math.Max(240 * (int)dpi / 96, limit.MinTrack.X - l - r),
                               Math.Max(160 * (int)dpi / 96, limit.MinTrack.Y - t - b));
        Rectangle gap = Layout.Find(work, Obstacles(w, work), drop, minimum);
        if (gap.IsEmpty) return false;
        // Maintain activation, z-order and owner order. Avoid waiting on another process.
        return SetWindowPos(w, IntPtr.Zero, gap.Left - l, gap.Top - t,
            gap.Width + l + r, gap.Height + t + b, 0x0014 | 0x0200 | 0x4000);
    }
}
