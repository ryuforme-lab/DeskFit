using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class MiniMap
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,
        IntPtr src,int sx,int sy,int sw,int sh,uint rop);

    Bitmap frost, surface;
    Point shine;
    bool dark;
    Color ink, muted;
    static readonly Color Snow=Color.White, Ocean=Color.FromArgb(20,41,73);
    static readonly Color Blue=Color.FromArgb(17,117,253), Mint=Color.FromArgb(19,193,143);
    static readonly Color Amber=Color.FromArgb(253,142,21);
    internal static Color Tint(Color color,int alpha) { return Color.FromArgb(alpha,color); }

    // Downsample directly into a thumbnail. Never retain full-size desktop pixels.
    internal static Bitmap Frost(Rectangle area,int step,out bool dim)
    {
        dim=false;
        if(SystemInformation.HighContrast)return null;
        int w=Math.Max(3,area.Width/step),h=Math.Max(3,area.Height/step);
        IntPtr desktop=GetDC(IntPtr.Zero);
        if(desktop==IntPtr.Zero)return null;
        using(var thumb=new Bitmap(w,h,PixelFormat.Format32bppRgb))
        {
            try
            {
                using(var g=Graphics.FromImage(thumb))
                {
                    IntPtr dest=g.GetHdc();
                    try
                    {
                        SetStretchBltMode(dest,4);
                        if(!StretchBlt(dest,0,0,w,h,desktop,area.X,area.Y,area.Width,area.Height,0x00CC0020))
                            return null;
                    }
                    finally {g.ReleaseHdc(dest);}
                }
            }
            finally {ReleaseDC(IntPtr.Zero,desktop);}
            // Two separable binomial passes remove readable details and keep broad colors.
            int[] weights={1,4,6,4,1};
            var a=new Color[w*h];var b=new Color[w*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)a[y*w+x]=thumb.GetPixel(x,y);
            for(int pass=0;pass<4;pass++)
            {
                for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                {
                    int red=0,green=0,blue=0;
                    for(int k=-2;k<=2;k++)
                    {
                        int xx=pass%2==0 ? Math.Max(0,Math.Min(w-1,x+k)) : x;
                        int yy=pass%2==0 ? y : Math.Max(0,Math.Min(h-1,y+k));
                        Color c=a[yy*w+xx];
                        red+=c.R*weights[k+2]; green+=c.G*weights[k+2]; blue+=c.B*weights[k+2];
                    }
                    b[y*w+x]=Color.FromArgb(red/16,green/16,blue/16);
                }
                var tmp=a;a=b;b=tmp;
            }
            var image=new Bitmap(w,h,PixelFormat.Format32bppRgb);
            long luminance=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {
                Color c=a[y*w+x];
                luminance+=c.R*21+c.G*72+c.B*7;
                image.SetPixel(x,y,c);
            }
            dim=luminance<13600L*w*h;
            return image;
        }
    }

    internal static GraphicsPath Round(RectangleF r,float radius)
    {
        var p=new GraphicsPath();
        float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        if(d<1) {p.AddRectangle(r);return p;}
        p.AddArc(r.Left,r.Top,d,d,180,90);
        p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
        p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        p.CloseFigure();
        return p;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        using(var curve=Round(ClientRectangle,U(28)))Region=new Region(curve);
        frost=Frost(RectangleToScreen(ClientRectangle),Math.Max(10,U(14)),out dark);
        if(SystemInformation.HighContrast)dark=SystemColors.Window.GetBrightness()<0.5f;
        ink=dark?Color.FromArgb(250,252,255):Color.FromArgb(16,36,59);
        muted=dark?Color.FromArgb(220,233,250):Color.FromArgb(48,70,97);
    }

    void DisposeGlass()
    {
        if(frost!=null)frost.Dispose();
        if(surface!=null)surface.Dispose();
    }

    internal static void Glow(Graphics g,float x,float y,float rx,float ry,Color color)
    {
        using(var path=new GraphicsPath())
        {
            path.AddEllipse(x-rx,y-ry,rx*2,ry*2);
            using(var brush=new PathGradientBrush(path))
            {
                brush.CenterPoint=new PointF(x,y);
                brush.CenterColor=color;
                brush.SurroundColors=new[]{Tint(color,0)};
                g.FillPath(brush,path);
            }
        }
    }

    void Rim(Graphics g,RectangleF box,int radius,int strength)
    {
        float w=Math.Max(1f,(float)scale);
        box.Inflate(-w/2,-w/2);
        if(box.Width<2 || box.Height<2)return;
        using(var edge=Round(box,radius))
        using(var light=new LinearGradientBrush(box,Snow,Snow,64f))
        {
            light.InterpolationColors=new ColorBlend {
                Positions=new[]{0f,.28f,.56f,.78f,1f},
                Colors=new[]{Tint(Snow,strength),Tint(Snow,strength/3),Tint(Snow,strength/8),
                    Tint(Snow,strength/2),Tint(Snow,strength)} };
            using(var pen=new Pen(light,w*1.25f))g.DrawPath(pen,edge);
        }
    }

    void Lens(Graphics g,Rectangle rect,int corner,Color high,Color low,int depth)
    {
        if(rect.Width<3 || rect.Height<3)return;
        for(int i=depth;i>0;i--)
        {
            RectangleF s=rect;
            s.Offset(0,i*(float)scale*.65f);
            s.Inflate(i*(float)scale*.38f,i*(float)scale*.38f);
            using(var shade=new SolidBrush(Tint(Color.FromArgb(6,26,49),dark?9:6)))
            using(var outline=Round(s,corner+i*.5f))g.FillPath(shade,outline);
        }
        using(var path=Round(rect,corner))
        using(var brush=new LinearGradientBrush(rect,high,low,78f))
        {
            g.FillPath(brush,path);
            var state=g.Save();
            g.SetClip(path,CombineMode.Intersect);
            Glow(g,rect.Left+rect.Width*.14f,rect.Top,rect.Width*.72f,Math.Min(rect.Height,U(80)),Tint(Snow,55));
            Glow(g,rect.Right-rect.Width*.12f,rect.Bottom,rect.Width*.56f,Math.Min(rect.Height/2f,U(36)),Tint(Snow,47));
            if(rect.Height>U(16) && rect.Width>U(16))
            {
                // The highlight and its darker inner edge follow the curved surface.
                using(var band=new LinearGradientBrush(rect,Tint(Snow,65),Tint(Ocean,38),27f))
                using(var bevel=new Pen(band,U(6)))g.DrawPath(bevel,path);
                using(var glow=new LinearGradientBrush(rect,Tint(Snow,10),Tint(Snow,100),47f))
                using(var fine=new Pen(glow,U(3)))g.DrawPath(fine,path);
            }
            g.Restore(state);
        }
        Rim(g,rect,corner,dark?170:235);
    }

    void TextIn(Graphics g,string label,Font font,Color color,Rectangle r,bool left=false)
    {
        if(r.Width<1 || r.Height<1)return;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using(var style=(StringFormat)StringFormat.GenericTypographic.Clone())
        using(var brush=new SolidBrush(color))
        {
            style.Alignment=left?StringAlignment.Near:StringAlignment.Center;
            style.LineAlignment=StringAlignment.Center;
            style.FormatFlags=StringFormatFlags.NoWrap;
            style.Trimming=StringTrimming.EllipsisCharacter;
            g.DrawString(label,font,brush,r,style);
        }
    }

    void DrawWindow(Graphics g,Rectangle r,IntPtr w,bool active)
    {
        if(r.Width<U(6)||r.Height<U(6))return;
        r.Inflate(-U(2),-U(2));
        int radius=U(12);
        Color top=active?Color.FromArgb(239,61,165,255):dark?Color.FromArgb(232,105,124,154):Color.FromArgb(230,238,244,255);
        Color bottom=active?Color.FromArgb(246,25,82,228):dark?Color.FromArgb(237,55,70,98):Color.FromArgb(232,180,197,222);
        Lens(g,r,radius,top,bottom,3);
        int size=U(25);
        if(r.Width<size+4 || r.Height<size+4)return;
        bool showName=r.Height>=U(63) && r.Width>=U(61);
        int midY=r.Top+r.Height/2;
        int iy=midY-size/2-(showName?U(10):0);
        g.DrawIcon(icons[w],new Rectangle(r.Left+(r.Width-size)/2,iy,size,size));
        if(showName)TextIn(g,names[w],small,active||dark?Snow:ink,new Rectangle(r.Left+3,midY+U(4),r.Width-6,U(19)));
    }

    void Monitor(Graphics g,Display d)
    {
        var r=d.Map;
        int rad=U(16);
        Lens(g,r,rad,dark?Color.FromArgb(185,39,133,128):Color.FromArgb(186,165,242,224),
            dark?Color.FromArgb(205,20,78,91):Color.FromArgb(185,101,221,188),6);
        var state=g.Save();
        using(var clip=Round(r,rad))g.SetClip(clip,CombineMode.Intersect);
        if(d.EmptyLabel.Width>U(50) && d.EmptyLabel.Height>U(30))
            TextIn(g,Ui.T("空き","Free"),regular,dark?Color.FromArgb(196,255,240):Color.FromArgb(10,89,78),d.EmptyLabel);
        for(int i=d.Windows.Count-1;i>=0;i--)
        {
            var t=d.Windows[i];
            DrawWindow(g,d.Project(t.Area),t.Window,false);
        }
        Rectangle self=d.Project(original);
        if(!self.IsEmpty && !zoomed)DrawWindow(g,self,source,true);
        g.Restore(state);
        Rim(g,r,rad,225);
        if(zoomed && !self.IsEmpty)
            using(var p=Round(r,rad))using(var pen=new Pen(Blue,U(2)))g.DrawPath(pen,p);
        if(r.Width<U(100)||r.Height<U(54))return;
        int tagWidth=Math.Min(r.Width-U(14),U(159));
        Rectangle tag=new Rectangle(r.Left+U(7),r.Top+U(6),tagWidth,U(23));
        Lens(g,tag,U(12),Color.FromArgb(210,53,72,95),Color.FromArgb(222,16,39,64),2);
        using(var pen=new Pen(Snow,Math.Max(1f,(float)scale)))
        {
            int x=tag.X+U(9),y=tag.Y+U(7);
            using(var monitor=Round(new Rectangle(x,y,U(12),U(8)),U(1)))g.DrawPath(pen,monitor);
            g.DrawLine(pen,x+U(3),y+U(10),x+U(9),y+U(10));
        }
        TextIn(g,d.Label,small,Snow,new Rectangle(tag.X+U(25),tag.Y,tag.Width-U(30),tag.Height));
    }

    void Backdrop(Graphics g,int width,int height)
    {
        g.Clear(dark?Ocean:Color.FromArgb(219,231,247));
        if(frost!=null)
        {
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            using(var attr=new ImageAttributes())
            {
                attr.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(frost,ClientRectangle,0,0,frost.Width,frost.Height,GraphicsUnit.Pixel,attr);
            }
        }
        using(var wash=new LinearGradientBrush(ClientRectangle,
            dark?Color.FromArgb(158,37,49,73):Color.FromArgb(181,247,251,255),
            dark?Color.FromArgb(192,19,29,52):Color.FromArgb(190,209,224,248),68f))
            g.FillRectangle(wash,ClientRectangle);
        Glow(g,width*.06f,height*.22f,width*.7f,height*.6f,Color.FromArgb(dark?90:105,84,190,255));
        Glow(g,width*.92f,height*.1f,width*.66f,height*.51f,Color.FromArgb(dark?78:90,187,146,255));
        Glow(g,width*.23f,height*.83f,width*.68f,height*.55f,Color.FromArgb(dark?54:79,75,231,217));
        Glow(g,width*.95f,height*.98f,width*.65f,height*.5f,Color.FromArgb(dark?58:98,255,166,185));
        using(var inner=new Pen(Tint(dark?Snow:Ocean,dark?13:10),U(7)))
        using(var frame=Round(ClientRectangle,U(28)))g.DrawPath(inner,frame);
        Lens(g,new Rectangle(U(17),U(13),U(40),U(40)),U(13),Tint(Snow,224),Tint(Snow,150),4);
        g.DrawIcon(icons[source],new Rectangle(U(24),U(20),U(26),U(26)));
        TextIn(g,Ui.T(names[source]+" の配置先","Place "+names[source]),strong,ink,new Rectangle(U(69),0,width-U(132),U(66)),true);
        foreach(var d in screens)Monitor(g,d);
        int row=height-U(134);
        Color[] colors={Blue,Mint,dark?Color.FromArgb(180,198,225):Color.FromArgb(101,121,153),Amber};
        string[] keys={Ui.T("操作中","Active"),Ui.T("空き","Free"),Ui.T("ほかの窓","Others"),Ui.T("配置先","Target")};
        for(int i=0;i<4;i++)
        {
            int x=U(58+i*106);
            var dot=new Rectangle(x,row+U(10),U(11),U(11));
            using(var brush=new SolidBrush(colors[i]))g.FillEllipse(brush,dot);
            using(var light=new Pen(Tint(Snow,150),1))g.DrawEllipse(light,dot);
            TextIn(g,keys[i],small,ink,new Rectangle(x+U(17),row,U(80),U(30)),true);
        }
        Rim(g,ClientRectangle,U(28),248);
    }

    void Symbol(Graphics g,int i,int center,int y,Color color)
    {
        var state=g.Save();
        g.TranslateTransform(center,y);
        g.ScaleTransform((float)scale,(float)scale);
        using(var pen=new Pen(color,1.55f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
        {
            if(i==0)
            {
                g.DrawLines(pen,new Point[]{new Point(1,-6),new Point(6,-6),new Point(6,-1)});
                g.DrawLines(pen,new Point[]{new Point(-1,6),new Point(-6,6),new Point(-6,1)});
                g.DrawLine(pen,-5,5,5,-5);
            }
            else if(i==1)
            {
                g.DrawEllipse(pen,-5,-5,10,10);
                g.DrawLine(pen,0,-8,0,-4);g.DrawLine(pen,0,4,0,8);
                g.DrawLine(pen,-8,0,-4,0);g.DrawLine(pen,4,0,8,0);
            }
            else if(i==2)
            {
                g.DrawLines(pen,new Point[]{new Point(-2,-7),new Point(-6,-3),new Point(-2,1)});
                g.DrawLine(pen,-6,-3,1,-3);
                g.DrawArc(pen,-4,-3,10,10,-90,180);
                g.DrawLine(pen,1,7,-3,7);
            }
            else if(i==3)
            {
                using(var brush=new SolidBrush(color))for(int j=-1;j<=1;j++)g.FillEllipse(brush,j*5-1.35f,-1.35f,2.7f,2.7f);
            }
            else {g.DrawLine(pen,-5,-5,5,5);g.DrawLine(pen,5,-5,-5,5);}
        }
        g.Restore(state);
    }

    void DrawAction(Graphics g,int i)
    {
        bool disabled=i==2 && !canUndo;
        bool active=i==hot && !disabled;
        var r=actions[i];
        var text=disabled ? (dark?Color.FromArgb(158,172,190):Color.FromArgb(98,112,132)) : active?Snow:ink;
        Color top=active?(i==4?Color.FromArgb(255,125,112):Color.FromArgb(53,156,255)):Tint(Snow,dark?55:187);
        Color bottom=active?(i==4?Color.FromArgb(219,49,56):Color.FromArgb(19,92,225)):Tint(Snow,dark?20:100);
        if(disabled){top=Tint(Snow,38);bottom=Tint(Snow,18);}
        Lens(g,r,r.Height/2,top,bottom,disabled?0:3);
        if(i==4){Symbol(g,i,r.Left+r.Width/2,r.Top+r.Height/2,text);return;}
        int labelWidth=(int)Math.Ceiling(g.MeasureString(labels[i],regular,Int32.MaxValue,StringFormat.GenericTypographic).Width);
        int labelLeft=r.X+(r.Width-labelWidth-U(22))/2;
        Symbol(g,i,labelLeft+U(8),r.Y+r.Height/2,text);
        TextIn(g,labels[i],regular,text,new Rectangle(labelLeft+U(21),r.Y,labelWidth+U(2),r.Height),true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        int width=ClientSize.Width,height=ClientSize.Height;
        if(width<=0 || height<=0)return;
        if(surface==null || surface.Size!=ClientSize)
        {
            if(surface!=null)surface.Dispose();
            surface=new Bitmap(width,height,PixelFormat.Format32bppRgb);
            using(var baseLayer=Graphics.FromImage(surface))
            {
                baseLayer.SmoothingMode=SmoothingMode.AntiAlias;
                Backdrop(baseLayer,width,height);
            }
        }
        g.DrawImageUnscaled(surface,0,0);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(!shine.IsEmpty)Glow(g,shine.X,shine.Y,U(118),U(104),Tint(Snow,dark?29:54));
        if(!selected.IsEmpty)
            foreach(var d in screens)
            {
                var r=d.Project(selected);
                if(r.Width<3 || r.Height<3)continue;
                int radius=U(12);
                r.Inflate(-1,-1);
                using(var path=Round(r,radius))
                using(var light=new LinearGradientBrush(r,Color.FromArgb(35,255,229,154),Color.FromArgb(78,255,148,33),66f))
                using(var edge=new Pen(Amber,Math.Max(2,U(2.5))){Alignment=PenAlignment.Inset})
                {
                    g.FillPath(light,path);g.DrawPath(edge,path);
                }
                Rim(g,r,radius,210);
            }
        TextIn(g,hint,regular,muted,new Rectangle(U(12),height-U(103),width-U(24),U(29)));
        for(int i=0;i<actions.Count;i++)DrawAction(g,i);
    }
}
