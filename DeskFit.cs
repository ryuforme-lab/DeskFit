using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("DeskFit")]
[assembly: AssemblyDescription("Places dragged windows and detached tabs in free space / ドラッグしたウィンドウや切り離したタブを空き領域に配置")]
[assembly: AssemblyVersion("1.5.0.0")]

internal sealed partial class DeskFit : ApplicationContext
{
    [STAThread]
    static void Main()
    {
        bool first;
        using (var instance = new System.Threading.Mutex(true, @"Local\DeskFit.1", out first))
        {
            if (!first)
            {
                Ui.Language = Preferences.Load().Language;
                MessageBox.Show(Ui.T("DeskFit は起動中です。旧版をお使いの場合はタスクトレイから終了してください。", "DeskFit is already running. If you are using an older version, exit it from the system tray."), "DeskFit 1.5");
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
    readonly Timer settle = new Timer { Interval = 120 };
    readonly Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    bool paused;
    readonly ToolStripItem settingsItem, exitItem;
    readonly ToolStripMenuItem pauseItem;

    DeskFit()
    {
        Ui.Language = options.Language;
        callback = OnMove;
        // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
        hook = Native.SetWinEventHook(MoveStart, MoveEnd, IntPtr.Zero, callback, 0, 0, 2);
        if (hook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        StartInput();
        StartMapTools();
        StartNeighbors();
        menu.Items.Add("DeskFit 1.5").Enabled = false;
        settingsItem = menu.Items.Add("", null, delegate { OpenSettings(); });
        tray.DoubleClick += delegate { OpenSettings(); };
        menu.Items.Add(undoItem);
        undoItem.Click += delegate { Undo(); };
        menu.Opening += delegate { undoItem.Enabled = history.Count != 0; };
        shortcut = new UndoShortcut(Undo);
        ConfigureShortcut();
        menu.Items.Add(new ToolStripSeparator());
        pauseItem = new ToolStripMenuItem { CheckOnClick = true };
        pauseItem.CheckedChanged += delegate {
            paused = pauseItem.Checked;
            HideMapTools();
            ResetDrag();
            ConfigureFill();
            tray.Text = TrayText();
            tray.Icon = paused ? SystemIcons.Information : icon;
        };
        menu.Items.Add(pauseItem);
        exitItem = menu.Items.Add("", null, delegate { ExitThread(); });
        ApplyLanguage();
        tray.Icon = icon;
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        if (options.UndoKey != 0 && !shortcut.Active) Notice(Ui.T("元に戻すキーが使用中です。設定で変更できます。", "The Undo shortcut is in use by another app. Change it in Settings."));
    }

    string TrayText()
    {
        return "DeskFit 1.5" + (paused ? Ui.T("　｜　一時停止中", "  |  Paused") : Ui.T("　｜　ダブルクリックで設定", "  |  Double-click for settings"));
    }

    void ApplyLanguage()
    {
        Ui.Language = options.Language;
        settingsItem.Text = Ui.T("設定…", "Settings…");
        undoItem.Text = Ui.T("元に戻す", "Undo");
        pauseItem.Text = Ui.T("一時停止", "Pause");
        exitItem.Text = Ui.T("終了", "Exit");
        tray.Text = TrayText();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Native.UnhookWinEvent(hook);
            Native.UnhookWindowsHookEx(mouseHook);
            HideMapTools();
            hover.Dispose();
            longPress.Dispose();
            badge.Dispose();
            StopNeighbors();
            shortcut.Dispose();
            correction.Dispose();
            if (settings != null) settings.Dispose();
            track.Dispose();
            overlay.Dispose();
            edgeHover.Dispose();
            tip.Dispose();
            settle.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
        }
        base.Dispose(disposing);
    }

}

internal static partial class Native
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
        bool maximizedBackground;
        return Obstacles(target, work, out maximizedBackground);
    }

    static List<Rectangle> Obstacles(IntPtr target, Rectangle work, out bool maximizedBackground)
    {
        var blocks = new List<Rectangle>();
        bool maximized = false;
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
            // Compare the outer rectangle: a full-size window keeps its grips on screen.
            if (raw.Left <= work.Left + 2 && raw.Right >= work.Right - 2 && r.Top <= work.Top + 2 &&
                raw.Bottom >= work.Bottom - 2)
            {
                maximized = IsZoomed(w);
                return false;
            }
            blocks.Add(r);
            return true;
        }, IntPtr.Zero);
        maximizedBackground = maximized;
        return blocks;
    }

    internal static Rectangle Plan(IntPtr w, IntPtr monitor, Point drop, List<Rectangle> choices, int spacing)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        Rect raw;
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(w, out raw)) return Rectangle.Empty;
        Rectangle work = info.Work.Bounds;
        if (!raw.Bounds.IntersectsWith(work)) return Rectangle.Empty;
        Rectangle frame = VisibleFrame(w, raw.Bounds);
        // SetWindowPos includes the invisible DWM resizing borders.
        int l = frame.Left - raw.Left, t = frame.Top - raw.Top;
        int r = raw.Right - frame.Right, b = raw.Bottom - frame.Bottom;
        if (Math.Min(Math.Min(l, r), Math.Min(t, b)) < -1 ||
            Math.Max(Math.Max(l, r), Math.Max(t, b)) > 64) return Rectangle.Empty;

        uint dpi, dy;
        if (GetDpiForMonitor(monitor, 0, out dpi, out dy) != 0) dpi = 96;
        var limit = new MinMaxInfo();
        IntPtr result;
        // WM_GETMINMAXINFO, SMTO_ABORTIFHUNG | SMTO_BLOCK
        if (SendMessageTimeout(w, 0x24, IntPtr.Zero, ref limit, 3, 45, out result) == IntPtr.Zero)
            return Rectangle.Empty;
        var minimum = new Size(Math.Max(240 * (int)dpi / 96, limit.MinTrack.X - l - r),
                               Math.Max(160 * (int)dpi / 96, limit.MinTrack.Y - t - b));
        // The resize hit zones can be entirely outside the visible DWM frame.
        // Keep them above the taskbar and inside the desktop, including in previews.
        work = KeepGrip(work, l, r, b);
        bool maximizedBackground;
        var blockers = Obstacles(w, work, out maximizedBackground);
        return Layout.PlanDrop(work, blockers, drop, minimum, choices, spacing, frame, maximizedBackground);
    }
}
