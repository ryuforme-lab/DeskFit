using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal enum Edge { None, Left, Right, Top, Bottom }

internal static class Tiling
{
    internal static Edge Changed(Rectangle a, Rectangle b)
    {
        if (a.IsEmpty || b.IsEmpty || a == b) return Edge.None;
        if (a.Top == b.Top && a.Bottom == b.Bottom)
        {
            if (a.Right == b.Right) return Edge.Left;
            if (a.Left == b.Left) return Edge.Right;
        }
        if (a.Left == b.Left && a.Right == b.Right)
        {
            if (a.Bottom == b.Bottom) return Edge.Top;
            if (a.Top == b.Top) return Edge.Bottom;
        }
        return Edge.None;
    }

    internal static Edge Opposite(Edge side)
    {
        switch (side)
        {
            case Edge.Left: return Edge.Right;
            case Edge.Right: return Edge.Left;
            case Edge.Top: return Edge.Bottom;
            default: return Edge.Top;
        }
    }

    internal static Rectangle Grow(Rectangle area, Edge side, int d)
    {
        int l=area.Left, r=area.Right, t=area.Top, b=area.Bottom;
        switch(side)
        {
            case Edge.Left: l-=d; break;
            case Edge.Right: r+=d; break;
            case Edge.Top: t-=d; break;
            case Edge.Bottom: b+=d; break;
        }
        return Rectangle.FromLTRB(l,t,r,b);
    }

    internal static int Distance(Rectangle a, Rectangle b, Edge side)
    {
        switch(side)
        {
            case Edge.Left: return a.Left-b.Right;
            case Edge.Right: return b.Left-a.Right;
            case Edge.Top: return a.Top-b.Bottom;
            default: return b.Top-a.Bottom;
        }
    }

    // Each neighbor must fit along the shared edge. Filling a closed tile
    // additionally requires a matching span so the union is a rectangle.
    internal static Edge Adjacent(Rectangle a, Rectangle b, int gap, bool equal)
    {
        foreach (Edge side in new[] { Edge.Left, Edge.Right, Edge.Top, Edge.Bottom })
        {
            int distance=Distance(a,b,side);
            if (distance < -2 || (distance>2 && Math.Abs(distance-gap)>2)) continue;
            bool vertical = side==Edge.Left || side==Edge.Right;
            int offset=vertical ? b.Top-a.Top : b.Left-a.Left;
            int tail=vertical ? a.Bottom-b.Bottom : a.Right-b.Right;
            if (offset>=-2 && tail>=-2 && (!equal || (offset<=2 && tail<=2))) return side;
        }
        return Edge.None;
    }
}

internal static partial class Native
{
    internal static bool IsTile(IntPtr w, Rectangle work, Rectangle box)
    {
        Rectangle bounds=Rectangle.Inflate(work,2,2);
        return Available(w) && bounds.Contains(box) && !box.IsEmpty &&
            (box.Width<work.Width-2 || box.Height<work.Height-2);
    }

    // Ignore background windows that are covered by the visible arrangement.
    internal static List<Position> Tiles(Rectangle work, IntPtr exclude)
    {
        var list=new List<Position>();
        var occupied=new List<Rectangle>();
        IntPtr shell=GetShellWindow();
        EnumWindows(delegate(IntPtr w,IntPtr ignored) {
            int hidden;
            Rect raw;
            if (w==exclude || w==shell || !IsWindowVisible(w) || IsIconic(w) ||
                (GetWindowLong(w,-20) & (ToolWindow|NoActivate))!=0 ||
                !GetWindowRect(w,out raw) || !raw.Bounds.IntersectsWith(work) ||
                (DwmGetWindowAttribute(w,14,out hidden,4)==0 && hidden!=0)) return true;
            Rectangle box=VisibleFrame(w,raw.Bounds);
            if (box.Width>=work.Width-2 && box.Left<=work.Left+2 && box.Right>=work.Right-2 &&
                box.Top<=work.Top+2 && raw.Bottom>=work.Bottom-2) return false;
            if (IsTile(w,work,box) && !occupied.Exists(r=>r.IntersectsWith(Rectangle.Inflate(box,-2,-2))))
                list.Add(new Position(w,box));
            occupied.Add(box);
            return true;
        },IntPtr.Zero);
        return list;
    }

    internal static Size Minimum(IntPtr w)
    {
        Rect raw;
        var info=new MinMaxInfo();
        IntPtr result;
        if (!GetWindowRect(w,out raw) ||
            SendMessageTimeout(w,0x24,IntPtr.Zero,ref info,3,45,out result)==IntPtr.Zero) return Size.Empty;
        Rectangle box=VisibleFrame(w,raw.Bounds);
        return new Size(Math.Max(1,info.MinTrack.X-raw.Bounds.Width+box.Width),
                        Math.Max(1,info.MinTrack.Y-raw.Bounds.Height+box.Height));
    }
}

internal sealed partial class DeskFit
{
    sealed class Link
    {
        internal Native.Position Initial;
        internal Edge Side;
        internal int Space, Limit;
        internal bool Adjusted;
    }

    List<Link> links;
    void BeginLinks()
    {
        if (!options.Linked || sourceSlot.IsEmpty || !Native.Available(moving)) return;
        var box=sourceSlot;
        if (Rectangle.Inflate(box,-16,-16).Contains(start)) return;
        var area=Screen.FromPoint(start).WorkingArea;
        if (!Native.IsTile(moving,area,box)) return;
        foreach (var neighbor in Native.Tiles(area,moving))
        {
            var side=Tiling.Adjacent(box,neighbor.Area,options.Gap,false);
            if (side==Edge.None) continue;
            int cursorDistance=side==Edge.Left ? start.X-box.Left : side==Edge.Right ? start.X-box.Right :
                               side==Edge.Top ? start.Y-box.Top : start.Y-box.Bottom;
            if (Math.Abs(cursorDistance)>24) continue;
            Size min=Native.Minimum(neighbor.Window);
            if (min.IsEmpty) continue;
            int space=Tiling.Distance(box,neighbor.Area,side);
            int slack=(side==Edge.Left || side==Edge.Right) ?
                neighbor.Area.Width-min.Width : neighbor.Area.Height-min.Height;
            if (links==null) links=new List<Link>();
            links.Add(new Link { Initial=neighbor, Side=side, Space=space,
                Limit=Math.Max(0,slack+space-options.Gap) });
        }
    }

    void RestoreLinks()
    {
        if (links==null) return;
        foreach (var link in links)
            if (link.Adjusted) { link.Initial.Move(); link.Adjusted=false; }
    }

    void CancelLinks()
    {
        RestoreLinks();
        links=null;
    }

    bool UpdateLinks(bool finish)
    {
        if (links==null) return false;
        var current=Native.Frame(moving);
        Edge edge=Tiling.Changed(sourceSlot,current);
        if (edge==Edge.None || !Native.Available(moving) || !links.Exists(l=>l.Side==edge))
        {
            RestoreLinks();
            return false;
        }
        bool horizontal=edge==Edge.Left || edge==Edge.Right;
        int delta=horizontal ? current.Width-sourceSlot.Width : current.Height-sourceSlot.Height;
        foreach (var link in links)
        {
            if (link.Side!=edge) continue;
            if (!link.Initial.Valid()) { CancelLinks(); return true; }
            delta=Math.Min(delta,link.Limit);
        }
        var previous=new List<Native.Position>();
        var next=new List<Native.Position>();
        if (finish)
        {
            previous.Add(new Native.Position(moving,sourceSlot));
            next.Add(new Native.Position(moving,Tiling.Grow(sourceSlot,edge,delta)));
        }
        foreach (var link in links)
        {
            if (link.Side!=edge) continue;
            var neighbor=link.Initial;
            var bounds=Tiling.Grow(neighbor.Area,Tiling.Opposite(edge),link.Space-options.Gap-delta);
            var target=new Native.Position(neighbor.Window,bounds);
            if (finish) { previous.Add(neighbor); next.Add(target); }
            else if (Native.Frame(neighbor.Window)!=bounds)
            {
                if (!target.Move()) { CancelLinks(); return true; }
                link.Adjusted=true;
            }
        }
        if (finish && MoveTogether(next.ToArray()))
        {
            links=null;
            Remember(previous.ToArray());
        }
        return true;
    }

    readonly Dictionary<IntPtr,Rectangle> known=new Dictionary<IntPtr,Rectangle>();
    readonly List<Rectangle> closed=new List<Rectangle>();
    readonly Timer refresh=new Timer {Interval=300};
    readonly Timer fillDelay=new Timer {Interval=170};
    Native.WinEvent onWindow;
    IntPtr lifecycle, focus;
    void StartNeighbors()
    {
        onWindow=WindowEvent;
        refresh.Tick+=delegate { refresh.Stop(); Snapshot(); };
        fillDelay.Tick+=FillClosed;
        ConfigureFill();
    }

    void ConfigureFill()
    {
        refresh.Stop();
        fillDelay.Stop();
        known.Clear();
        closed.Clear();
        if (lifecycle!=IntPtr.Zero) Native.UnhookWinEvent(lifecycle);
        if (focus!=IntPtr.Zero) Native.UnhookWinEvent(focus);
        lifecycle=focus=IntPtr.Zero;
        if (paused || !options.Fill) return;
        // Top-level destroy and show notifications, plus foreground changes.
        lifecycle=Native.SetWinEventHook(0x8001,0x8002,IntPtr.Zero,onWindow,0,0,2);
        focus=Native.SetWinEventHook(3,3,IntPtr.Zero,onWindow,0,0,2);
        if (lifecycle==IntPtr.Zero) Notice(Ui.T("隙間補完のためのウィンドウ監視を開始できませんでした。","Couldn't start window monitoring for gap filling."));
        Snapshot();
    }

    void StopNeighbors()
    {
        if (lifecycle!=IntPtr.Zero) Native.UnhookWinEvent(lifecycle);
        if (focus!=IntPtr.Zero) Native.UnhookWinEvent(focus);
        refresh.Dispose();
        fillDelay.Dispose();
    }

    void RefreshSoon()
    {
        if (lifecycle!=IntPtr.Zero && !refresh.Enabled) refresh.Start();
    }

    void Snapshot()
    {
        if (held || settle.Enabled || fillDelay.Enabled) { RefreshSoon(); return; }
        known.Clear();
        foreach (Screen screen in Screen.AllScreens)
            foreach (var tile in Native.Tiles(screen.WorkingArea,IntPtr.Zero))
                known[tile.Window]=tile.Area;
    }

    void WindowEvent(IntPtr hookId,uint type,IntPtr window,int obj,int child,uint thread,uint time)
    {
        if (paused || !options.Fill || obj!=0 || child!=0 || window==IntPtr.Zero) return;
        Rectangle old;
        if (type==0x8001 && known.TryGetValue(window,out old))
        {
            known.Remove(window);
            if (!held && !settle.Enabled && !Native.Pressed(options.Skip))
            {
                closed.Add(old);
                fillDelay.Stop();
                fillDelay.Start();
            }
        }
        else if (type==0x8002 && Native.GetAncestor(window,2)!=window) return;
        RefreshSoon();
    }

    void FillClosed(object sender,EventArgs args)
    {
        fillDelay.Stop();
        // Avoid racing app shutdown, desktop changes or a new user gesture.
        if (closed.Count==1 && !held && !paused && !settle.Enabled && !Native.Pressed(options.Skip))
            FillArea(closed[0]);
        closed.Clear();
        RefreshSoon();
    }

    void FillArea(Rectangle vacant)
    {
        Rectangle work=Screen.FromRectangle(vacant).WorkingArea;
        if (!Rectangle.Inflate(work,2,2).Contains(vacant)) return;
        Native.Position best=null;
        int longest=0;
        foreach (var tile in Native.Tiles(work,IntPtr.Zero))
        {
            Rectangle old;
            if (!known.TryGetValue(tile.Window,out old) || old!=tile.Area) continue;
            Edge side=Tiling.Adjacent(vacant,tile.Area,options.Gap,true);
            if (side==Edge.None) continue;
            int length=side==Edge.Left || side==Edge.Right ? vacant.Height : vacant.Width;
            if (length>longest) { best=tile; longest=length; }
        }
        if (best==null) return;
        var expanded=Rectangle.Union(vacant,best.Area);
        var inside=Rectangle.Inflate(expanded,-2,-2);
        if (Native.Obstacles(best.Window,work).Exists(r=>r.IntersectsWith(inside))) return;
        Place(best.Window,best.Area,expanded,IntPtr.Zero);
    }
}
