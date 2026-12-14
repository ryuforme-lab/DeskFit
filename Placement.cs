using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static partial class Native
{
    internal static Rectangle Frame(IntPtr w)
    {
        Rect rect;
        return w != IntPtr.Zero && GetWindowRect(w, out rect) ?
            VisibleFrame(w, rect.Bounds) : Rectangle.Empty;
    }

    internal static bool Available(IntPtr w)
    {
        int hidden;
        return w != IntPtr.Zero && CanMove(w) && IsWindowVisible(w) &&
            !IsIconic(w) && !IsZoomed(w) &&
            (DwmGetWindowAttribute(w, 14, out hidden, 4) != 0 || hidden == 0);
    }

    internal static Rectangle KeepGrip(Rectangle area, int border)
    {
        return KeepGrip(area, border, border, border);
    }

    // The resize grips lie outside the visible frame. Keep them where the pointer
    // can reach: above the taskbar, and inside the desktop on a side that has no
    // neighbouring monitor.
    internal static Rectangle KeepGrip(Rectangle area, int left, int right, int bottom)
    {
        if (area.IsEmpty) return area;
        Screen screen = Screen.FromRectangle(area);
        Rectangle work = screen.WorkingArea, full = screen.Bounds;
        if (bottom > 0 && bottom <= 64)
        {
            int room = work.Bottom - area.Bottom;
            if (room >= 0 && room < bottom && area.Height > bottom)
                area.Height -= bottom - room;
        }
        int l = area.Left, r = area.Right, middle = area.Top + area.Height / 2;
        if (left > 0 && left <= 64)
        {
            int room = l - work.Left;
            if (room >= 0 && room < left && (work.Left > full.Left ||
                MonitorFromPoint(new Point(full.Left - 1, middle), 0) == IntPtr.Zero)) l += left - room;
        }
        if (right > 0 && right <= 64)
        {
            int room = work.Right - r;
            if (room >= 0 && room < right && (work.Right < full.Right ||
                MonitorFromPoint(new Point(full.Right, middle), 0) == IntPtr.Zero)) r -= right - room;
        }
        if (r - l <= left + right) return area;
        return Rectangle.FromLTRB(l, area.Top, r, area.Bottom);
    }

    internal static Rectangle SwapPreview(IntPtr w, Point p)
    {
        Rect raw;
        Rectangle destination = Frame(Beneath(w,p));
        return GetWindowRect(w,out raw) ? KeepGrip(destination,raw.Bottom-VisibleFrame(w,raw.Bounds).Bottom)
                                        : Rectangle.Empty;
    }

    // EnumWindows visits top-level windows in z-order, including the moving window.
    internal static IntPtr Beneath(IntPtr moving, Point p)
    {
        IntPtr match = IntPtr.Zero;
        EnumWindows(delegate(IntPtr w, IntPtr unused) {
            Rect raw;
            int hidden;
            if (w == moving || !IsWindowVisible(w) || IsIconic(w) ||
                (GetWindowLong(w,-20) & (ToolWindow | NoActivate)) != 0 ||
                !GetWindowRect(w,out raw) || !raw.Bounds.Contains(p) ||
                !VisibleFrame(w,raw.Bounds).Contains(p) ||
                (DwmGetWindowAttribute(w,14,out hidden,4) == 0 && hidden != 0)) return true;
            // Never reach through a foreground dialog or maximized window.
            if (CanMove(w) && !IsZoomed(w)) match = w;
            return false;
        }, IntPtr.Zero);
        return match;
    }

    internal sealed class Position
    {
        internal readonly IntPtr Window;
        internal readonly Rectangle Area;
        readonly bool keepGrip;
        readonly bool restoreNormal, restoreMax;
        readonly uint pid, thread;

        internal Position(IntPtr window, Rectangle area, bool protectBottom=false,
            bool undoMaximize=false, bool wasMaximized=false)
        {
            Window = window;
            Area = area;
            keepGrip = protectBottom;
            restoreNormal=undoMaximize;
            restoreMax=wasMaximized;
            thread = GetWindowThreadProcessId(window, out pid);
        }

        internal bool Valid()
        {
            uint current;
            if (thread == 0 || thread != GetWindowThreadProcessId(Window, out current) ||
                current != pid || Area.IsEmpty) return false;
            if (!Available(Window) && !((restoreNormal || restoreMax) && IsZoomed(Window) &&
                IsWindowVisible(Window) && !IsIconic(Window))) return false;
            return MonitorFromPoint(new Point(Area.Left + Area.Width/2, Area.Top + Area.Height/2),0) != IntPtr.Zero;
        }

        internal bool Move()
        {
            Rect raw;
            if (!Valid())return false;
            if (restoreNormal && IsZoomed(Window)) ShowWindow(Window,9);
            if (restoreMax && IsZoomed(Window)) return true;
            if (!GetWindowRect(Window, out raw)) return false;
            Rectangle frame = VisibleFrame(Window, raw.Bounds);
            int l = frame.Left - raw.Left, t = frame.Top - raw.Top;
            int r = raw.Right - frame.Right, b = raw.Bottom - frame.Bottom;
            // Re-evaluate after a monitor change, since the border may change with DPI.
            var target = keepGrip ? KeepGrip(Area,l,r,b) : Area;
            if (frame == target && !restoreMax) return true;
            if (Math.Max(Math.Max(Math.Abs(l),Math.Abs(t)), Math.Max(Math.Abs(r),Math.Abs(b))) > 64)
                return false;
            bool ok=SetWindowPos(Window, IntPtr.Zero, target.Left-l, target.Top-t,
                target.Width+l+r, target.Height+t+b, 0x0014 | 0x0200 | (restoreMax ? 0U : 0x4000U));
            if (ok && restoreMax)ShowWindow(Window,3);
            return ok;
        }
    }
}

internal sealed partial class DeskFit
{
    readonly List<Native.Position[]> history = new List<Native.Position[]>();
    readonly ToolStripMenuItem undoItem = new ToolStripMenuItem(Ui.T("元に戻す","Undo"));
    readonly Timer correction = new Timer { Interval = 190 };
    Native.Position[] pending;

    void Notice(string message)
    {
        tray.ShowBalloonTip(2400, "DeskFit", message, ToolTipIcon.Info);
    }

    void Place(IntPtr w, Rectangle from, Rectangle to, IntPtr other, bool wasMaximized=false)
    {
        if (from.IsEmpty || to.IsEmpty) return;
        var previous = new List<Native.Position> { new Native.Position(w,from,false,false,wasMaximized) };
        var next = new List<Native.Position> { new Native.Position(w,to,true) };
        if (other != IntPtr.Zero)
        {
            previous.Add(new Native.Position(other,to));
            next.Add(new Native.Position(other,from,true));
        }
        if (!MoveTogether(next.ToArray())) return;
        Remember(previous.ToArray());
    }

    void Remember(Native.Position[] previous)
    {
        history.Add(previous);
        if (history.Count > 10) history.RemoveAt(0);
    }

    bool MoveTogether(Native.Position[] targets)
    {
        correction.Stop();
        foreach (var item in targets) if (!item.Valid()) return false;
        var rollback = new List<Native.Position>();
        foreach (var item in targets)
        {
            var current = new Native.Position(item.Window, Native.Frame(item.Window));
            if (!item.Move())
            {
                foreach (var old in rollback) old.Move();
                Notice(Ui.T("位置を変更できませんでした。ウィンドウの状態を確認してください。","Couldn't move the window. Check its state."));
                return false;
            }
            rollback.Add(current);
        }
        pending = targets;
        correction.Start();
        RefreshSoon();
        return true;
    }

    void CorrectFrames(object sender, EventArgs e)
    {
        correction.Stop();
        // Different monitor scale factors can change the invisible border after the move.
        if (held || Native.Pressed(1) || Native.Pressed(2)) return;
        foreach (var target in pending)
            target.Move();
    }

    void Undo()
    {
        if (held || settle.Enabled) return;
        if (history.Count == 0) { Notice(Ui.T("元に戻せる配置はありません。","Nothing to undo.")); return; }
        int last = history.Count-1;
        var previous = history[last];
        foreach (var item in previous)
        {
            if (!item.Valid())
            {
                history.RemoveAt(last);
                Notice(Ui.T("対象のウィンドウが閉じているか、現在の状態では復元できません。","The window is closed or can't be restored in its current state."));
                return;
            }
        }
        if (MoveTogether(previous)) history.RemoveAt(last);
    }
}
