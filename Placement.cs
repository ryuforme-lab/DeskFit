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
        readonly uint pid, thread;

        internal Position(IntPtr window, Rectangle area)
        {
            Window = window;
            Area = area;
            thread = GetWindowThreadProcessId(window, out pid);
        }

        internal bool Valid()
        {
            uint current;
            if (thread == 0 || thread != GetWindowThreadProcessId(Window, out current) ||
                current != pid || !Available(Window) || Area.IsEmpty) return false;
            return MonitorFromPoint(new Point(Area.Left + Area.Width/2, Area.Top + Area.Height/2),0) != IntPtr.Zero;
        }

        internal bool Move()
        {
            Rect raw;
            if (!Valid() || !GetWindowRect(Window, out raw)) return false;
            Rectangle frame = VisibleFrame(Window, raw.Bounds);
            if (frame == Area) return true;
            int l = frame.Left - raw.Left, t = frame.Top - raw.Top;
            int r = raw.Right - frame.Right, b = raw.Bottom - frame.Bottom;
            if (Math.Max(Math.Max(Math.Abs(l),Math.Abs(t)), Math.Max(Math.Abs(r),Math.Abs(b))) > 64)
                return false;
            return SetWindowPos(Window, IntPtr.Zero, Area.Left-l, Area.Top-t,
                Area.Width+l+r, Area.Height+t+b, 0x0014 | 0x0200 | 0x4000);
        }
    }
}

internal sealed partial class DeskFit
{
    readonly List<Native.Position[]> history = new List<Native.Position[]>();
    readonly ToolStripMenuItem undoItem = new ToolStripMenuItem("元に戻す");
    readonly Timer correction = new Timer { Interval = 190 };
    Native.Position[] pending;

    void Notice(string message)
    {
        tray.ShowBalloonTip(2400, "DeskFit", message, ToolTipIcon.Info);
    }

    void Place(IntPtr w, Rectangle from, Rectangle to, IntPtr other)
    {
        if (from.IsEmpty || to.IsEmpty) return;
        var previous = new List<Native.Position> { new Native.Position(w,from) };
        var next = new List<Native.Position> { new Native.Position(w,to) };
        if (other != IntPtr.Zero)
        {
            previous.Add(new Native.Position(other,to));
            next.Add(new Native.Position(other,from));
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
                Notice("位置を変更できませんでした。ウィンドウの状態を確認してください。");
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
            if (target.Valid() && Native.Frame(target.Window) != target.Area) target.Move();
    }

    void Undo()
    {
        if (held || settle.Enabled) return;
        if (history.Count == 0) { Notice("元に戻せる配置はありません。"); return; }
        int last = history.Count-1;
        var previous = history[last];
        foreach (var item in previous)
        {
            if (!item.Valid())
            {
                history.RemoveAt(last);
                Notice("対象のウィンドウが閉じているか、現在の状態では復元できません。");
                return;
            }
        }
        if (MoveTogether(previous)) history.RemoveAt(last);
    }
}
