using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal enum MapCommand { Place, Maximize, Center, Undo, Standard, Close }

internal sealed class MiniMap : Form
{
    internal delegate void Choose(IntPtr w,Point p,MapCommand command,Rectangle target,IntPtr other);
    sealed class Display
    {
        internal Rectangle Work, Map, EmptyLabel;
        internal string Label;
        internal List<Native.Position> Windows;
        internal List<Rectangle> Blockers;
        internal Point DesktopPoint(Point p)
        {
            return new Point(Work.Left+(int)((p.X-Map.X)*(double)Work.Width/Map.Width),
                Work.Top+(int)((p.Y-Map.Y)*(double)Work.Height/Map.Height));
        }
        internal Rectangle Project(Rectangle area)
        {
            var r=Rectangle.Intersect(area,Work);
            if(r.Width<=0 || r.Height<=0)return Rectangle.Empty;
            return Rectangle.FromLTRB(Map.Left+(int)Math.Round((r.Left-Work.X)*(double)Map.Width/Work.Width),
                Map.Top+(int)Math.Round((r.Top-Work.Y)*(double)Map.Height/Work.Height),
                Map.Left+(int)Math.Round((r.Right-Work.X)*(double)Map.Width/Work.Width),
                Map.Top+(int)Math.Round((r.Bottom-Work.Y)*(double)Map.Height/Work.Height));
        }
    }
    readonly List<Display> screens=new List<Display>();
    readonly Dictionary<IntPtr,Icon> icons=new Dictionary<IntPtr,Icon>();
    readonly Dictionary<IntPtr,string> names=new Dictionary<IntPtr,string>();
    readonly List<Rectangle> actions=new List<Rectangle>();
    readonly IntPtr source;
    readonly uint process;
    readonly Point anchor;
    readonly Choose choose;
    readonly Preview preview;
    readonly Preferences settings;
    readonly Rectangle original;
    readonly bool zoomed,canUndo;
    readonly Size minimum;
    readonly int border;
    readonly double scale;
    readonly Font regular,strong,small;
    readonly string[] labels;
    readonly Color navy=Color.FromArgb(18,47,68), ink=Color.FromArgb(25,50,71);
    readonly Color blue=Color.FromArgb(30,102,191),green=Color.FromArgb(203,242,222);
    readonly Color slate=Color.FromArgb(214,225,237),orange=Color.FromArgb(255,173,67);
    const string Hint="クリックで配置・交換　／　ドラッグで範囲を指定";
    string hint=Hint;
    int hot=-1,pressed=-1;
    Point down;
    Display dragScreen;
    bool drawing;
    Rectangle selected;
    IntPtr swapTarget;
    int U(double v) {return (int)Math.Round(v*scale);}

    internal MiniMap(IntPtr target,Point at,Preferences options,Preview overlay,bool undo,Choose callback)
    {
        source=target;
        process=Native.ProcessOf(source);
        anchor=at;
        choose=callback;
        settings=options;
        canUndo=undo;
        preview=overlay;
        original=Native.Frame(source);
        zoomed=Native.IsZoomed(source);
        Native.Rect raw;
        border=Native.GetWindowRect(source,out raw) && !zoomed ? Math.Max(0,raw.Bottom-original.Bottom) : 0;
        Size min=Native.Minimum(source);
        minimum=new Size(Math.Max(160,min.Width),Math.Max(100,min.Height));
        labels=new[]{zoomed?"元のサイズ":"最大化","中央配置","元に戻す","標準メニュー","×"};
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        DoubleBuffered=true;
        TopMost=true;
        KeyPreview=true;
        BackColor=Color.White;
        var local=Screen.FromPoint(at).WorkingArea;
        var all=Screen.AllScreens;
        Rectangle union=all[0].Bounds;
        foreach(var s in all)union=Rectangle.Union(union,s.Bounds);
        scale=Math.Min(Native.Scale(source,100)/100.0,Math.Min((local.Width-16)/520.0,(local.Height-16)/646.0));
        scale=Math.Max(0.55,scale);
        regular=new Font("Yu Gothic UI",U(14),FontStyle.Regular,GraphicsUnit.Pixel);
        strong=new Font("Yu Gothic UI",U(15),FontStyle.Bold,GraphicsUnit.Pixel);
        small=new Font("Yu Gothic UI",U(12),FontStyle.Regular,GraphicsUnit.Pixel);
        int width=U(508);
        double factor=Math.Min(U(462)/(double)union.Width,U(418)/(double)union.Height);
        int canvasHeight=Math.Max(U(140),(int)(union.Height*factor));
        int height=canvasHeight+U(210);
        int x=Math.Max(local.Left+6,Math.Min(at.X-U(88),local.Right-width-6));
        int y=at.Y+U(18);
        if(y+height>local.Bottom-6)y=Math.Max(local.Top+6,at.Y-height-U(14));
        Bounds=new Rectangle(x,y,width,height);
        int ox=(width-(int)(union.Width*factor))/2;
        int oy=U(78)+(canvasHeight-(int)(union.Height*factor))/2;
        int index=0;
        RememberIcon(source);
        foreach(var screen in all)
        {
            var b=screen.Bounds;
            var outer=new Rectangle(ox+(int)((b.X-union.X)*factor),oy+(int)((b.Y-union.Y)*factor),
                (int)(b.Width*factor),(int)(b.Height*factor));
            outer.Inflate(-U(4),-U(4));
            if(outer.Width<4 || outer.Height<4)continue;
            var d=new Display { Work=screen.WorkingArea, Map=outer,
                Label=(screen.Primary?"メイン":"サブ "+(++index))+"   "+b.Width+" × "+b.Height };
            d.Windows=Native.MapWindows(source,d.Work);
            d.Blockers=new List<Rectangle>();
            foreach(var window in d.Windows)
            {
                d.Blockers.Add(Rectangle.Intersect(d.Work,window.Area));
                RememberIcon(window.Window);
            }
            var occupied=new List<Rectangle>(d.Blockers);
            if(!zoomed && d.Work.IntersectsWith(original))occupied.Add(Rectangle.Intersect(original,d.Work));
            var free=global::Layout.Find(d.Work,occupied,new Point(d.Work.Left+d.Work.Width/2,d.Work.Top+d.Work.Height/2),
                new Size(1,1));
            d.EmptyLabel=d.Project(free);
            screens.Add(d);
        }
        for(int i=0;i<4;i++) actions.Add(new Rectangle(U(16+i*121),height-U(54),U(113),U(38)));
        actions.Add(new Rectangle(width-U(47),U(10),U(36),U(34)));
    }

    protected override CreateParams CreateParams
    {
        get {var cp=base.CreateParams;cp.ExStyle|=0x80;cp.ClassStyle|=0x20000;return cp;}
    }

    void RememberIcon(IntPtr w)
    {
        if(names.ContainsKey(w))return;
        string name="ウィンドウ";
        try
        {
            using(var app=Process.GetProcessById((int)Native.ProcessOf(w))) name=app.ProcessName;
        }
        catch(ArgumentException) {}
        catch(InvalidOperationException) {}
        catch(System.ComponentModel.Win32Exception) {}
        if(name=="chrome")name="Chrome";
        if(name=="explorer")name="エクスプローラー";
        if(name=="msedge")name="Edge";
        names[w]=name;
        icons[w]=Native.SmallIcon(w);
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing)
        {
            foreach(var icon in icons.Values)icon.Dispose();
            regular.Dispose();strong.Dispose();small.Dispose();
        }
        base.Dispose(disposing);
    }

    void Box(Graphics g,Color color,Rectangle r)
    {
        if(r.Width<=0 || r.Height<=0)return;
        using(var brush=new SolidBrush(color))g.FillRectangle(brush,r);
    }
    void TextIn(Graphics g,string label,Font font,Color color,Rectangle r,bool left=false)
    {
        if(r.Width<1 || r.Height<1)return;
        TextRenderer.DrawText(g,label,font,r,color,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|
            TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|
            (left?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
    }
    void DrawWindow(Graphics g,Rectangle r,IntPtr w,bool active)
    {
        if(r.Width<3 || r.Height<3)return;
        Box(g,Color.White,r);
        r.Inflate(-1,-1);
        Box(g,active?blue:slate,r);
        int size=U(20);
        if(r.Width<size+4 || r.Height<size+4)return;
        bool showName=r.Height>=U(53) && r.Width>=U(62);
        int midY=r.Top+r.Height/2;
        g.DrawIcon(icons[w],new Rectangle(r.Left+(r.Width-size)/2,midY-size/2-(showName?U(10):0),size,size));
        if(showName) TextIn(g,names[w],small,active?Color.White:ink,
            new Rectangle(r.Left+3,midY+U(1),r.Width-6,U(19)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        int width=ClientSize.Width, height=ClientSize.Height;
        Box(g,navy,new Rectangle(0,0,width,U(54)));
        g.DrawIcon(icons[source],new Rectangle(U(17),U(15),U(24),U(24)));
        TextIn(g,names[source]+" の配置先",strong,Color.White,new Rectangle(U(52),0,width-U(111),U(54)),true);
        Box(g,Color.FromArgb(243,247,250),new Rectangle(0,U(54),width,height-U(169)));
        foreach(var d in screens)
        {
            var r=d.Map;
            Box(g,green,r);
            if(d.EmptyLabel.Width>U(58) && d.EmptyLabel.Height>U(32))
                TextIn(g,"空き",regular,Color.FromArgb(19,109,80),d.EmptyLabel);
            for(int i=d.Windows.Count-1;i>=0;i--)
            {
                var t=d.Windows[i]; DrawWindow(g,d.Project(t.Area),t.Window,false);
            }
            var self=d.Project(original);
            if(!self.IsEmpty && !zoomed)DrawWindow(g,self,source,true);
            var hotArea=d.Project(selected);
            if(!hotArea.IsEmpty)
            {
                Box(g,Color.FromArgb(130,orange),hotArea);
                using(var pen=new Pen(Color.FromArgb(220,113,10),U(2)){Alignment=PenAlignment.Inset})
                    g.DrawRectangle(pen,hotArea);
            }
            using(var line=new Pen(zoomed && !self.IsEmpty?blue:navy,U(2)))g.DrawRectangle(line,r);
            if(r.Width>U(100) && r.Height>U(54))
            {
                Rectangle tag=new Rectangle(r.Left,r.Top,Math.Min(r.Width,U(145)),U(19));
                Box(g,navy,tag);
                TextIn(g,d.Label,small,Color.White,tag);
            }
        }
        int row=height-U(110);
        Color[] colors={blue,green,slate,orange};
        string[] keys={"操作中","空き","ほかの窓","配置先"};
        for(int i=0;i<4;i++)
        {
            int x=U(49+i*109);
            Box(g,colors[i],new Rectangle(x,row+U(7),U(12),U(12)));
            TextIn(g,keys[i],small,ink,new Rectangle(x+U(18),row,U(87),U(26)),true);
        }
        TextIn(g,hint,regular,ink,new Rectangle(U(12),height-U(86),width-U(24),U(26)));
        for(int i=0;i<actions.Count;i++)
        {
            bool disabled=i==2 && !canUndo;
            if(i!=4 || i==hot) Box(g,i==hot && !disabled?Color.FromArgb(0,105,109):Color.FromArgb(235,242,246),actions[i]);
            TextIn(g,labels[i],i==4?strong:regular,disabled?Color.SlateGray:i==hot||i==4?Color.White:ink,actions[i]);
        }
        using(var outline=new Pen(navy))g.DrawRectangle(outline,0,0,width-1,height-1);
    }

    Rectangle Centered()
    {
        var work=Screen.FromHandle(source).WorkingArea;
        int width=zoomed ? work.Width*2/3 : Math.Min(work.Width,original.Width);
        int height=zoomed ? work.Height*2/3 : Math.Min(work.Height,original.Height);
        return new Rectangle(work.X+(work.Width-width)/2,work.Y+(work.Height-height)/2,width,height);
    }

    void Pick(Point p)
    {
        hot=actions.FindIndex(r=>r.Contains(p));
        selected=Rectangle.Empty;
        swapTarget=IntPtr.Zero;
        hint=Hint;
        Display display=screens.Find(d=>d.Map.Contains(p));
        if(dragScreen!=null && (drawing || Math.Abs(p.X-down.X)>U(4) || Math.Abs(p.Y-down.Y)>U(4)))
        {
            drawing=true;
            hot=-1;
            var box=dragScreen.Map;
            var a=dragScreen.DesktopPoint(down);
            var b=dragScreen.DesktopPoint(new Point(Math.Max(box.Left,Math.Min(p.X,box.Right)),
                Math.Max(box.Top,Math.Min(p.Y,box.Bottom))));
            var area=Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
            if(area.Width>=minimum.Width && area.Height>=minimum.Height)
            {
                selected=Native.KeepGrip(area,border);
                hint="指定した範囲に配置   "+selected.Width+" × "+selected.Height;
            }
            else hint="もう少し広い範囲を指定してください";
        }
        else if(display!=null)
        {
            var at=display.DesktopPoint(p);
            var tile=display.Windows.Find(t=>t.Area.Contains(at));
            if(tile!=null && (zoomed || !original.Contains(at)))
            {
                if(settings.Swap && tile.Valid() && tile.Area.Width>=minimum.Width && tile.Area.Height>=minimum.Height)
                {
                    selected=tile.Area;
                    swapTarget=tile.Window;
                    hint=display.Label+"   ・   "+names[tile.Window]+" と交換";
                }
                else hint="この窓とは交換できません";
            }
            else
            {
                selected=global::Layout.Find(display.Work,new List<Rectangle>(display.Blockers),at,minimum,null,settings.Gap);
                selected=Native.KeepGrip(selected,border);
                hint=display.Label+(selected.IsEmpty?"   ・   空きなし":"   ・   "+selected.Width+" × "+selected.Height);
            }
        }
        else if(hot==1) {selected=Centered();hint="現在のモニターの中央に配置";}
        else if(hot==2)hint=canUndo?"直前の配置を元に戻す":"元に戻せる配置はありません";
        else if(hot==3)hint="元の右クリックメニューを表示";
        Cursor= drawing ? Cursors.Cross : !selected.IsEmpty || (hot>=0 && (hot!=2 || canUndo)) ? Cursors.Hand : Cursors.Default;
        if(selected.IsEmpty || !settings.Preview)preview.Hide();
        else
        {
            preview.Display(Native.KeepGrip(selected,border),swapTarget!=IntPtr.Zero);
            // Keep the chooser above the translucent preview.
            BringToFront();
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { Pick(e.Location); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if(e.Button!=MouseButtons.Left)return;
        down=e.Location;
        dragScreen=screens.Find(d=>d.Map.Contains(down));
        pressed=actions.FindIndex(r=>r.Contains(down));
        drawing=false;
        Capture=true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        Capture=false;
        if(e.Button!=MouseButtons.Left)return;
        Pick(e.Location);
        bool fromDisplay=dragScreen!=null;
        dragScreen=null;
        drawing=false;
        MapCommand command=MapCommand.Place;
        if(!fromDisplay)
        {
            if(hot<0 || hot!=pressed || (hot==2 && !canUndo))return;
            if(hot==4){Close();return;}
            command=(MapCommand)(hot+1);
        }
        else if(selected.IsEmpty || hot>=0)return;
        Rectangle target=selected;
        IntPtr other=swapTarget;
        Close();
        if(Native.ProcessOf(source)==process && Native.IsWindowVisible(source) && !Native.IsIconic(source))
            choose(source,anchor,command,target,other);
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        if(ClientRectangle.Contains(PointToClient(Cursor.Position)))return;
        if(dragScreen==null) {hot=-1; selected=Rectangle.Empty; hint=Hint; preview.Hide(); Invalidate();}
    }
    // The non-activating preview can temporarily transfer focus to the source app.
    // MapMouse handles clicks outside the chooser independently of focus.
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==Keys.Escape){Close();return true;}
        return base.ProcessCmdKey(ref msg,keyData);
    }
}
