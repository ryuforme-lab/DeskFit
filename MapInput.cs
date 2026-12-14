using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static partial class Native
{
    [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr QueryWindow(IntPtr w, uint message, IntPtr wp, IntPtr lp, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window,ref Point point);
    [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent,Point point,uint flags);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,int x,int y,uint data,UIntPtr extra);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr w,int command);
    [DllImport("user32.dll",EntryPoint="GetClassLongPtrW")] static extern IntPtr ClassData(IntPtr w,int field);
    internal static IntPtr Root(Point p) { return GetAncestor(WindowFromPoint(p),2); }
    internal static uint ProcessOf(IntPtr w) { uint id; GetWindowThreadProcessId(w,out id); return id; }
    internal static int Scale(IntPtr w,int value)
    {
        return (int)Math.Round(value*Math.Max(96U,GetDpiForWindow(w))/96.0);
    }

    static IntPtr Coordinates(Point p) { return (IntPtr)((p.Y<<16)|(p.X&65535)); }
    internal static bool Caption(IntPtr w,Point p)
    {
        IntPtr hit;
        if(QueryWindow(w,0x84,IntPtr.Zero,Coordinates(p),3,20,out hit)==IntPtr.Zero)return false;
        if(hit==(IntPtr)2)return true; // HTCAPTION
        if(hit!=(IntPtr)1)return false; // Never override a resize border or system button.
        // Explorer hosts the non-client title area inside its client area.
        // Start at the app HWND so the floating badge cannot intercept this test.
        Point client=p;
        if(!ScreenToClient(w,ref client))return false;
        IntPtr child=ChildWindowFromPointEx(w,client,1);
        return child!=IntPtr.Zero && child!=w &&
            QueryWindow(child,0x84,IntPtr.Zero,Coordinates(p),3,20,out hit)!=IntPtr.Zero && hit==(IntPtr)2;
    }

    internal static void CancelMenu(IntPtr w)
    {
        IntPtr result;
        QueryWindow(w,0x1F,IntPtr.Zero,IntPtr.Zero,3,40,out result);
    }

    internal static bool StandardMenu(IntPtr w,Point p)
    {
        if(Pressed(1) || Pressed(2))return false;
        SetForegroundWindow(w);
        // A browser may ignore WM_CONTEXTMENU. Only replay a short click on the
        // exact original title area after confirming the window is still there.
        if(Root(p)!=w || !Caption(w,p) || !SetCursorPos(p.X,p.Y))return false;
        Point actual;
        if(!GetCursorPos(out actual) || actual!=p || Root(actual)!=w)return false;
        uint down=GetSystemMetrics(23)==0 ? 8U : 2U;
        mouse_event(down|down*2,0,0,0,UIntPtr.Zero);
        return true;
    }

    internal static bool TitleWindow(IntPtr w,Point p)
    {
        if(w==IntPtr.Zero || !CanMove(w) || !IsWindowVisible(w) || IsIconic(w)) return false;
        var box=Frame(w);
        return box.Contains(p) && p.Y-box.Top<Scale(w,58);
    }

    internal static Rectangle ButtonSlot(IntPtr w,bool left)
    {
        Rectangle box=Frame(w);
        int size=Scale(w,22), step=Scale(w,30);
        int min=box.Left+Scale(w,36),max=box.Right-Scale(w,145)-size;
        for(int i=0;i<24;i++)
        {
            // Prefer the configured side. Try the opposite side if tabs fill it.
            bool fromLeft=i<12 ? left : !left;
            int offsetX=step*(i%12);
            int x=fromLeft ? min+offsetX : max-offsetX;
            if(x<min || x>max) continue;
            // All candidate heights share this row. Reject tabs and controls first.
            var center=new Point(x+size/2,box.Top+Scale(w,18));
            if(Root(center)!=w || !Caption(w,center))continue;
            foreach(int offset in new[]{7,10,12,5})
            {
                int y=box.Top+Scale(w,offset);
                var middle=new Point(x+size/2,y+size/2);
                if(middle!=center && (Root(middle)!=w || !Caption(w,middle)))continue;
                bool free=true;
                foreach(var p in new[]{new Point(x,y),new Point(x+size-1,y),new Point(x,y+size-1),new Point(x+size-1,y+size-1)})
                    if(Root(p)!=w || !Caption(w,p)) { free=false; break; }
                if(free)return new Rectangle(x,y,size,size);
            }
            // A standard caption at 100% is exactly as tall as the button, so the
            // fixed offsets above miss it. Measure the draggable span in this column.
            int top=center.Y,bottom=center.Y,limit=box.Top+Scale(w,58);
            while(top-1>=box.Top && Caption(w,new Point(center.X,top-1)))top--;
            while(bottom+1<limit && Caption(w,new Point(center.X,bottom+1)))bottom++;
            int room=bottom-top+1,fit=Math.Min(size,room);
            if(fit<Scale(w,16))continue;
            int fitY=top+(room-fit)/2;
            bool clear=true;
            foreach(var corner in new[]{new Point(x,fitY),new Point(x+fit-1,fitY),new Point(x,fitY+fit-1),new Point(x+fit-1,fitY+fit-1)})
                if(Root(corner)!=w || !Caption(w,corner)) { clear=false; break; }
            if(clear)return new Rectangle(x,fitY,fit,fit);
        }
        return Rectangle.Empty;
    }

    internal static Icon SmallIcon(IntPtr w)
    {
        IntPtr handle;
        if(QueryWindow(w,0x7F,(IntPtr)2,IntPtr.Zero,3,20,out handle)==IntPtr.Zero || handle==IntPtr.Zero)
            handle=ClassData(w,-34);
        if(handle==IntPtr.Zero) handle=ClassData(w,-14);
        try { return (Icon)(handle==IntPtr.Zero ? SystemIcons.Application : Icon.FromHandle(handle)).Clone(); }
        catch(ArgumentException) { return (Icon)SystemIcons.Application.Clone(); }
    }

    internal static List<Position> MapWindows(IntPtr source, Rectangle work)
    {
        var result=new List<Position>();
        var shell=GetShellWindow();
        EnumWindows(delegate(IntPtr w,IntPtr ignored){
            Rect raw;
            int hidden;
            if(w==source || w==shell || !IsWindowVisible(w) || IsIconic(w) ||
               (GetWindowLong(w,-20)&(ToolWindow|NoActivate))!=0 || !GetWindowRect(w,out raw) ||
               !raw.Bounds.IntersectsWith(work) || (DwmGetWindowAttribute(w,14,out hidden,4)==0 && hidden!=0))
                return true;
            var bounds=VisibleFrame(w,raw.Bounds);
            var clipped=Rectangle.Intersect(bounds,work);
            if(clipped.IsEmpty || clipped.Width<3 || clipped.Height<3)return true;
            if(raw.Left<=work.Left+2 && raw.Right>=work.Right-2 && clipped.Top<=work.Top+2 && raw.Bottom>=work.Bottom-2)return false;
            if(!result.Exists(t=>t.Area.Contains(clipped))) result.Add(new Position(w,bounds));
            return true;
        },IntPtr.Zero);
        return result;
    }
}

internal sealed class MapBadge : Form
{
    internal IntPtr Target;
    internal Point CaptionPoint;
    internal MapBadge()
    {
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(16,52,75);
        TopMost=true;
        ShowInTaskbar=false;
        Cursor=Cursors.Hand;
        DoubleBuffered=true;
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams
    {
        get {var cp=base.CreateParams;cp.ExStyle|=0x08000088;return cp;}
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        int u=Width/6;
        int l=Width/2;
        e.Graphics.FillRectangle(Brushes.White,u,u,l-u-1,Height-2*u);
        e.Graphics.FillRectangle(Brushes.White,l+1,u,Width-u-l-1,l-u-1);
        using(var b=new SolidBrush(Color.FromArgb(68,243,186)))
            e.Graphics.FillRectangle(b,l+1,l+1,Width-u-l-1,Height-u-l-1);
    }
}

internal sealed partial class DeskFit
{
    readonly Timer hover=new Timer {Interval=90};
    readonly Timer longPress=new Timer {Interval=400};
    readonly MapBadge badge=new MapBadge();
    MiniMap map;
    Point pressAt;
    IntPtr pressOwner;
    bool movedForHover;
    void StartMapTools()
    {
        badge.MouseUp+=delegate(object sender,MouseEventArgs e) {
            if(!badge.ClientRectangle.Contains(e.Location))return;
            var w=badge.Target;
            var point=badge.CaptionPoint;
            badge.Hide();
            badge.BeginInvoke((Action)delegate {
                if(e.Button==MouseButtons.Left) OpenMap(w,point,false);
                else if(e.Button==MouseButtons.Right) Native.StandardMenu(w,point);
            });
        };
        hover.Tick+=HoverTitle;
        longPress.Tick+=delegate {
            longPress.Stop();
            Point p;
            if(!paused && !held && options.HoldMenu && Native.Pressed(Native.GetSystemMetrics(23)==0?2:1) &&
               Native.GetCursorPos(out p) && Math.Abs(p.X-pressAt.X)<=5 && Math.Abs(p.Y-pressAt.Y)<=5 &&
               Native.Root(p)==pressOwner && Native.TitleWindow(pressOwner,p) && Native.Caption(pressOwner,p))
                OpenMap(pressOwner,p,true);
        };
    }

    void HideMapTools()
    {
        hover.Stop();
        longPress.Stop();
        badge.Hide();
        if(map!=null) map.Close();
    }

    // The original right button events always go to Windows. Only a confirmed
    // long press on HTCAPTION cancels the native caption tracking loop.
    bool MapMouse(int msg,IntPtr data)
    {
        if(map!=null)
        {
            if(msg==0x201 || msg==0x204)
            {
                Point p=new Point(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4));
                var open=map;
                if(!open.Bounds.Contains(p) && open.IsHandleCreated)
                    open.BeginInvoke((Action)delegate { if(!open.IsDisposed)open.Close(); });
            }
            return true;
        }
        if(msg==0x200)
        {
            if(longPress.Enabled && (Math.Abs(Marshal.ReadInt32(data)-pressAt.X)>5 ||
                Math.Abs(Marshal.ReadInt32(data,4)-pressAt.Y)>5)) longPress.Stop();
            if(options.Linked && options.Tips && !held && !edgeHover.Enabled)edgeHover.Start();
            if(options.MapButton && !held && !longPress.Enabled)
            {
                movedForHover=true;
                if(!hover.Enabled)hover.Start();
            }
            return false;
        }
        if(msg!=0x201 && msg!=0x202 && msg!=0x204 && msg!=0x205)return false;
        int right=Native.GetSystemMetrics(23)==0 ? 0x204 : 0x201;
        if(msg==right+1)longPress.Stop();
        if(msg==0x201 || msg==0x204)
        {
            Point p=new Point(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4));
            if(badge.Visible && badge.Bounds.Contains(p))return true;
            badge.Hide();
            longPress.Stop();
            if(msg==right && options.HoldMenu && !held)
            {
                pressAt=p;
                pressOwner=Native.Root(p);
                if(Native.TitleWindow(pressOwner,p)) longPress.Start();
            }
        }
        return false;
    }

    void HoverTitle(object sender,EventArgs e)
    {
        hover.Stop();
        bool changed=movedForHover;
        movedForHover=false;
        Point p;
        if(paused || held || map!=null || !options.MapButton ||
            !Native.GetCursorPos(out p)) {badge.Hide();return;}
        if(badge.Visible && badge.Bounds.Contains(p) && Native.IsWindowVisible(badge.Target) &&
            Native.Frame(badge.Target).Contains(badge.Bounds) && !Native.IsIconic(badge.Target))
        { hover.Start(); return; }
        if(Native.Pressed(1) || Native.Pressed(2)) {badge.Hide();return;}
        var w=Native.Root(p);
        if(!Native.TitleWindow(w,p)) {badge.Hide();return;}
        if(badge.Visible && badge.Target==w)
        {
            if(Native.Caption(w,badge.CaptionPoint) && Native.Frame(w).Contains(badge.Bounds))
            {hover.Start();return;}
        }
        badge.Hide();
        if(!changed || !Native.Caption(w,p))return;
        Rectangle slot=Native.ButtonSlot(w,options.ButtonLeft);
        if(slot.IsEmpty)return;
        badge.Target=w;
        badge.CaptionPoint=new Point(slot.Left+slot.Width/2,slot.Top+slot.Height/2);
        badge.Opacity=options.ButtonOpacity/100.0;
        badge.Bounds=slot;
        badge.Show();
        badge.Bounds=slot;
        hover.Start();
    }

    void OpenMap(IntPtr w,Point p,bool fromHold)
    {
        if(paused || map!=null || !Native.TitleWindow(w,p))return;
        hover.Stop();
        badge.Hide();
        ResetDrag();
        if(fromHold)Native.CancelMenu(w);
        map=new MiniMap(w,p,options,overlay,history.Count!=0,MapAction);
        map.FormClosed+=delegate {overlay.Hide();map=null;};
        map.Show();
        map.Activate();
        if(fromHold && map!=null) map.Capture=true;
    }

    void MapAction(IntPtr w,Point p,MapCommand command,Rectangle to,IntPtr other)
    {
        if(command==MapCommand.Undo) { Undo();return; }
        if(command==MapCommand.Standard)
        {
            if(!Native.StandardMenu(w,p))Notice(Ui.T("タイトルバーの空白を短く右クリックしてください。","Briefly right-click an empty part of the title bar."));
            return;
        }
        if(command==MapCommand.Maximize)
        {
            if(!Native.IsZoomed(w)) Remember(new[]{new Native.Position(w,Native.Frame(w),false,true)});
            Native.ShowWindow(w,Native.IsZoomed(w)?9:3);
            Native.SetForegroundWindow(w);
            return;
        }
        if(other!=IntPtr.Zero && (!Native.Available(other) || Native.Frame(other)!=to))return;
        bool maximized=Native.IsZoomed(w);
        if(maximized)Native.ShowWindow(w,9);
        if(!Native.Available(w))return;
        Place(w,Native.Frame(w),to,other,maximized);
        Native.SetForegroundWindow(w);
    }
}
