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
    bool held, linkOnly;
    Native.BrowserDrag browser;
    Rectangle sourceSlot;
    IntPtr wheelMonitor, wheelWindow;
    bool wheelReady, swap;
    int steps, remainder;
    List<Rectangle> choices;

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
        edgeHover.Tick += EdgeHover;
        settle.Tick += Apply;
        correction.Tick += CorrectFrames;
    }

    void ResetDrag()
    {
        CancelLinks();
        track.Stop();
        settle.Stop();
        held = false;
        linkOnly = false;
        moving = pressedWindow = IntPtr.Zero;
        browser = null;
        ClearWheel();
        swap = false;
        overlay.Hide();
        tip.Hide();
    }

    void ClearWheel()
    {
        choices = null;
        wheelMonitor = wheelWindow = IntPtr.Zero;
        steps = remainder = 0;
        wheelReady = false;
    }

    // Consume wheel input only during a confirmed window move, never a page drag.
    IntPtr Mouse(int code, IntPtr message, IntPtr data)
    {
        int msg = (int)message;
        if (code >= 0 && !paused && MapMouse(msg,data))
            return Native.CallNextHookEx(IntPtr.Zero, code, message, data);
        if (code >= 0 && !paused && msg == 0x20A && held && wheelReady &&
            options.Wheel && !Native.Pressed(options.Skip) && !Swapping())
        {
            remainder -= Marshal.ReadInt16(data, 10);
            steps += remainder / 120;
            remainder %= 120;
            return (IntPtr)1;
        }
        if (code >= 0 && !paused && (msg == 0x201 || msg == 0x202 || msg == 0x204 || msg == 0x205))
        {
            int press = Native.GetSystemMetrics(23) == 0 ? 0x201 : 0x204;
            Point p = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
            if (msg == press)
            {
                // Keep the tip up from hovering an edge through to dragging it.
                bool keepTip = EdgeTipShown;
                ResetDrag();
                if (keepTip) ShowLinkTip(p);
                correction.Stop();
                held = true;
                start = p;
                origin = Native.MonitorFromPoint(p, 0);
                pressedWindow = Native.GetAncestor(Native.WindowFromPoint(p), 2);
                sourceSlot = Native.IsZoomed(pressedWindow) ? Rectangle.Empty : Native.Frame(pressedWindow);
                browser = options.Tabs ? Native.BrowserDrag.Begin(pressedWindow, p) : null;
                if (browser != null) track.Start();
            }
            else if (msg == press + 1 && held)
            {
                held = false;
                track.Stop();
                overlay.Hide();
                tip.Hide();
                drop = p;
                destination = Native.MonitorFromPoint(p, 0);
                if (destination != wheelMonitor) ClearWheel();
                swap = Swapping();
                if (Native.Pressed(options.Skip)) CancelLinks();
                linkOnly = !Dragged(p) || !EnabledOn(destination);
                if (links != null || ((moving != IntPtr.Zero || browser != null) && !linkOnly))
                    settle.Start();
                else ResetDrag();
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    bool Swapping() { return options.Swap && Native.Pressed(options.Exchange); }

    bool EnabledOn(IntPtr monitor)
    {
        return Layout.Enabled(origin, monitor, Swapping() || Native.Pressed(options.Fit) ||
            steps != 0 || choices != null, Native.Pressed(options.Skip), options.Auto);
    }

    bool Dragged(Point p)
    {
        return Math.Abs(p.X - start.X) >= 4 || Math.Abs(p.Y - start.Y) >= 4;
    }

    void OnMove(IntPtr hookId, uint type, IntPtr window, int obj, int child, uint thread, uint time)
    {
        if (type == MoveEnd) RefreshSoon();
        if (paused || !held || window == IntPtr.Zero || window != pressedWindow) return;
        if (type == MoveEnd)
        {
            CancelLinks();
            // Escape or a cancelled system move while the button is still down.
            moving = IntPtr.Zero;
            ClearWheel();
            overlay.Hide();
            tip.Hide();
            if (browser == null) track.Stop();
            return;
        }
        Native.Rect raw;
        if (!Native.CanMove(window) || !Native.GetWindowRect(window, out raw)) return;
        moving = window;
        before = raw.Bounds;
        BeginLinks();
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

    Rectangle SelectGap(IntPtr w, IntPtr monitor, Point p)
    {
        if (choices == null && steps == 0) return Native.Plan(w, monitor, p, null, options.Gap);
        if (choices == null)
        {
            choices = new List<Rectangle>();
            Rectangle initial = Native.Plan(w, monitor, p, choices, options.Gap);
            if (initial.IsEmpty && steps > 0) steps--;
        }
        int n = choices.Count;
        if (n == 0) { ClearWheel(); return Rectangle.Empty; }
        return choices[((steps % n) + n) % n];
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
        if (!Dragged(p) || Native.Pressed(options.Skip))
        {
            RestoreLinks();
            ClearWheel();
            overlay.Hide();
            if (links == null || Native.Pressed(options.Skip)) tip.Hide();
            return;
        }
        if (UpdateLinks(false))
        {
            ClearWheel();
            overlay.Hide();
            if (links != null) ShowLinkTip(p); else tip.Hide();
            return;
        }
        if (links == null) tip.Hide();
        IntPtr w = Target(p);
        if (wheelMonitor != monitor || wheelWindow != w) ClearWheel();
        wheelMonitor = monitor;
        wheelWindow = w;
        wheelReady = w != IntPtr.Zero && !Native.IsZoomed(w);
        bool exchange = Swapping();
        Rectangle gap = Rectangle.Empty;
        if (wheelReady && EnabledOn(monitor))
        {
            if (exchange)
            {
                if (w == pressedWindow && !sourceSlot.IsEmpty)
                    gap = Native.SwapPreview(w,p);
            }
            else if (options.Preview || choices != null || steps != 0)
                gap = SelectGap(w, monitor, p);
        }
        if (!options.Preview) gap = Rectangle.Empty;
        if (!held || paused || gap.IsEmpty) overlay.Hide();
        else overlay.Display(gap, exchange);
    }

    void Apply(object sender, EventArgs e)
    {
        settle.Stop();
        IntPtr window = Target(drop);
        try
        {
            if (UpdateLinks(true) || linkOnly) return;
            if (window == IntPtr.Zero || Native.Pressed(1) || Native.Pressed(2) ||
                !Native.Available(window) || Native.MonitorFromPoint(drop, 0) != destination) return;
            bool original = window == pressedWindow && !sourceSlot.IsEmpty;
            if (swap)
            {
                if (!original) return;
                IntPtr other = Native.Beneath(window, drop);
                if (other != IntPtr.Zero) Place(window, sourceSlot, Native.Frame(other), other);
                return;
            }
            if (wheelWindow != window) ClearWheel();
            Rectangle choice = SelectGap(window, destination, drop);
            if (!choice.IsEmpty) Place(window, original ? sourceSlot : Native.Frame(window), choice, IntPtr.Zero);
        }
        finally { ResetDrag(); }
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

    internal void Display(Rectangle area, bool exchange)
    {
        BackColor = exchange ? Color.FromArgb(0, 188, 126) : Color.FromArgb(24, 131, 255);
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
