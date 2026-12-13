using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal sealed partial class DeskFit
{
    readonly Timer track = new Timer { Interval = 40 };
    readonly Preview overlay = new Preview();
    Native.MouseProc mouseProc;
    IntPtr mouseHook;
    IntPtr moving, origin, destination, pressedWindow;
    Rectangle before;
    Point start, drop;
    bool held;
    Native.BrowserDrag browser;

    void StartInput()
    {
        mouseProc = Mouse;
        mouseHook = Native.SetWindowsHookEx(14, mouseProc, Native.GetModuleHandle(null), 0);
        if (mouseHook == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            Native.UnhookWinEvent(hook);
            throw new System.ComponentModel.Win32Exception(error);
        }
        track.Tick += UpdatePreview;
        settle.Tick += Apply;
    }

    void ResetDrag()
    {
        track.Stop();
        settle.Stop();
        held = false;
        moving = pressedWindow = IntPtr.Zero;
        browser = null;
        overlay.Hide();
    }

    // Observe button edges only. Keep layout calculations outside this callback.
    IntPtr Mouse(int code, IntPtr message, IntPtr data)
    {
        int msg = (int)message;
        if (code >= 0 && !paused && (msg == 0x201 || msg == 0x202 || msg == 0x204 || msg == 0x205))
        {
            int press = Native.GetSystemMetrics(23) == 0 ? 0x201 : 0x204;
            Point p = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
            if (msg == press)
            {
                ResetDrag();
                held = true;
                start = p;
                origin = Native.MonitorFromPoint(p, 0);
                pressedWindow = Native.GetAncestor(Native.WindowFromPoint(p), 2);
                browser = Native.BrowserDrag.Begin(pressedWindow, p);
                if (browser != null) track.Start();
            }
            else if (msg == press + 1 && held)
            {
                held = false;
                track.Stop();
                overlay.Hide();
                drop = p;
                destination = Native.MonitorFromPoint(p, 0);
                if ((moving != IntPtr.Zero || browser != null) && Dragged(p) &&
                    Layout.Enabled(origin, destination, Native.Pressed(0x11), Native.Pressed(0x10)))
                    settle.Start();
                else ResetDrag();
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    bool Dragged(Point p)
    {
        return Math.Abs(p.X - start.X) >= 4 || Math.Abs(p.Y - start.Y) >= 4;
    }

    void OnMove(IntPtr hookId, uint type, IntPtr window, int obj, int child, uint thread, uint time)
    {
        if (paused || !held || window == IntPtr.Zero || window != pressedWindow) return;
        if (type == MoveEnd)
        {
            // Escape or a cancelled system move while the button is still down.
            moving = IntPtr.Zero;
            overlay.Hide();
            if (browser == null) track.Stop();
            return;
        }
        Native.Rect raw;
        if (!Native.CanMove(window) || !Native.GetWindowRect(window, out raw)) return;
        moving = window;
        before = raw.Bounds;
        track.Start();
    }

    IntPtr Target(Point p)
    {
        if (browser != null)
        {
            IntPtr tab = browser.Find(p);
            if (tab != IntPtr.Zero || browser.SawNewWindow) return tab;
        }
        Native.Rect raw;
        if (moving == IntPtr.Zero || !Native.GetWindowRect(moving, out raw) ||
            !Layout.Moved(before, raw.Bounds)) return IntPtr.Zero;
        return moving;
    }

    void UpdatePreview(object sender, EventArgs e)
    {
        Point p;
        if (!held || Native.Pressed(0x1B) || !Native.GetCursorPos(out p))
        {
            ResetDrag();
            return;
        }
        IntPtr monitor = Native.MonitorFromPoint(p, 0);
        if (!Dragged(p) || !Layout.Enabled(origin, monitor, Native.Pressed(0x11), Native.Pressed(0x10)))
        {
            overlay.Hide();
            return;
        }
        IntPtr w = Target(p);
        Rectangle outer;
        Rectangle gap = w == IntPtr.Zero || Native.IsZoomed(w) ? Rectangle.Empty :
            Native.Plan(w, monitor, p, out outer);
        if (!held || paused || gap.IsEmpty) overlay.Hide();
        else overlay.Display(gap);
    }

    void Apply(object sender, EventArgs e)
    {
        settle.Stop();
        IntPtr window = Target(drop);
        ResetDrag();
        if (window == IntPtr.Zero || Native.Pressed(1) || Native.Pressed(2) ||
            !Native.CanMove(window) || Native.IsZoomed(window) || Native.IsIconic(window) ||
            !Native.IsWindowVisible(window) || Native.MonitorFromPoint(drop, 0) != destination) return;
        Native.Fit(window, destination, drop);
    }
}

internal sealed class Preview : Form
{
    internal Preview()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(24, 131, 255);
        Opacity = 0.28;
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

    internal void Display(Rectangle area)
    {
        if (Visible && Bounds == area) return;
        Bounds = area;
        if (!Visible) Show();
        // Moving between different DPIs may have changed the suggested size.
        if (Bounds != area) Bounds = area;
    }
}

internal static partial class Native
{
    internal delegate IntPtr MouseProc(int code, IntPtr msg, IntPtr data);
    [DllImport("user32.dll", SetLastError=true)] internal static extern IntPtr SetWindowsHookEx(int type, MouseProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr w, uint flag);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr w);

    internal sealed class BrowserDrag
    {
        readonly HashSet<IntPtr> original = new HashSet<IntPtr>();
        uint process;
        string kind;
        internal bool SawNewWindow { get; private set; }

        static string ClassOf(IntPtr window)
        {
            var text = new StringBuilder(64);
            GetClassName(window, text, text.Capacity);
            return text.ToString();
        }

        bool Matches(IntPtr w)
        {
            uint pid;
            GetWindowThreadProcessId(w, out pid);
            return pid == process && IsWindowVisible(w) && ClassOf(w) == kind;
        }

        internal static BrowserDrag Begin(IntPtr source, Point p)
        {
            Rect rect;
            if (source == IntPtr.Zero || !GetWindowRect(source, out rect) ||
                p.Y - rect.Top > 90 * (int)GetDpiForWindow(source) / 96) return null;
            string name = ClassOf(source);
            if (name != "Chrome_WidgetWin_1" && name != "MozillaWindowClass") return null;
            var drag = new BrowserDrag { kind = name };
            GetWindowThreadProcessId(source, out drag.process);
            if (drag.process == 0) return null;
            drag.original.Add(source);
            EnumWindows(delegate(IntPtr w, IntPtr unused) {
                if (drag.Matches(w)) drag.original.Add(w);
                return true;
            }, IntPtr.Zero);
            return drag;
        }

        // The detached tab may have a new HWND without a system move event.
        // Never fit an existing destination browser when the tab rejoins it.
        internal IntPtr Find(Point p)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr w, IntPtr unused) {
                Rect rect;
                if (original.Contains(w) || !Matches(w) || IsIconic(w) ||
                    !GetWindowRect(w, out rect) || (GetWindowLong(w, -16) & ThickFrame) == 0)
                    return true;
                int pad = 48 * (int)GetDpiForWindow(w) / 96;
                if (!Rectangle.Inflate(rect.Bounds, pad, pad).Contains(p)) return true;
                found = w;
                SawNewWindow = true;
                return false;
            }, IntPtr.Zero);
            return found;
        }
    }
}
