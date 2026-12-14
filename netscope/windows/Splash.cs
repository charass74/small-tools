using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NetScope {
    // Startup sequence in a per-pixel-alpha window laid over the main window's future bounds.
    // Light streaks rush to the centre, the tile flashes in and traces its pulse, then an iris opens
    // from the tile onto the dashboard while the tile flies into the logo slot.
    internal sealed class Splash:Form {
        [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr hdcDst,ref POINT pptDst,ref SIZE psize,IntPtr hdcSrc,ref POINT pptSrc,int crKey,ref BLENDFUNCTION pblend,int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd,IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC,IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; public POINT(int x,int y){X=x;Y=y;} }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int CX,CY; public SIZE(int x,int y){CX=x;CY=y;} }
        [StructLayout(LayoutKind.Sequential,Pack=1)] struct BLENDFUNCTION { public byte BlendOp,BlendFlags,SourceConstantAlpha,AlphaFormat; }

        internal const float Handoff=2.05f,FlightTime=.74f,IrisTime=1f;
        static readonly PointF[] Trace={new PointF(12,33),new PointF(22,33),new PointF(28,17),new PointF(36,48),new PointF(42,31),new PointF(52,31)};
        // Directions the light streaks arrive from, in degrees clockwise from three o'clock.
        static readonly float[] Rays={-154,-112,-66,-22,24,68,112,156};
        static readonly System.Collections.Generic.Dictionary<int,Bitmap> sprites=new System.Collections.Generic.Dictionary<int,Bitmap>();
        readonly Theme theme;
        readonly Timer timer=new Timer{Interval=15};
        readonly Stopwatch clock=new Stopwatch();
        readonly Rectangle sheet;
        readonly Bitmap scene;
        Bitmap frame;
        Func<RectangleF> reveal;
        Action landed;
        RectangleF logo=RectangleF.Empty;
        float flightStart=-1;
        bool finished;

        // sheet is the visible part of the future window, in this window's coordinates.
        internal Splash(Theme theme,Rectangle bounds,Rectangle sheet){
            this.theme=theme;this.sheet=sheet;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=bounds;
            scene=Gfx.Scene(sheet.Size,theme);
            timer.Tick+=(s,e)=>Frame();
        }
        protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x80000|0x80;return cp;}}
        protected override bool ShowWithoutActivation{get{return true;}}

        // reveal shows the main window and returns the logo slot in screen coordinates.
        internal void Begin(Func<RectangleF> reveal,Action landed){
            this.reveal=reveal;this.landed=landed;
            Show();clock.Start();Frame();timer.Start();
        }
        void Frame(){
            if(finished)return;
            try{
                float t=(float)clock.Elapsed.TotalSeconds;
                if(flightStart<0&&t>=Handoff){
                    flightStart=t;
                    var slot=reveal();
                    logo=slot.IsEmpty?RectangleF.Empty:new RectangleF(slot.X-Left,slot.Y-Top,slot.Width,slot.Height);
                }
                float since=flightStart<0?0:t-flightStart;
                float flight=flightStart<0?0:Math.Min(1,since/FlightTime),iris=flightStart<0?0:Math.Min(1,since/IrisTime);
                if(frame==null)frame=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(frame)){g.Clear(Color.Transparent);Draw(g,theme,scene,sheet,t,flight,iris,logo);}
                Push(frame,(byte)(255*Math.Min(1,t/.28f)));
                if(flight>=1&&iris>=1)Finish();
            }catch(Exception){Finish();}
        }
        void Finish(){
            if(finished)return;
            finished=true;timer.Stop();
            if(flightStart<0&&reveal!=null){try{reveal();}catch(Exception){}}
            if(landed!=null){try{landed();}catch(Exception){}}
            Close();
        }
        void Push(Bitmap bmp,byte alpha){
            IntPtr screen=GetDC(IntPtr.Zero),mem=CreateCompatibleDC(screen),hbmp=IntPtr.Zero,old=IntPtr.Zero;
            try{
                hbmp=bmp.GetHbitmap(Color.FromArgb(0));old=SelectObject(mem,hbmp);
                var size=new SIZE(bmp.Width,bmp.Height);var src=new POINT(0,0);var dst=new POINT(Left,Top);
                var blend=new BLENDFUNCTION{BlendOp=0,BlendFlags=0,SourceConstantAlpha=alpha,AlphaFormat=1};
                if(!UpdateLayeredWindow(Handle,screen,ref dst,ref size,mem,ref src,0,ref blend,2))throw new InvalidOperationException("layered window");
            }finally{
                ReleaseDC(IntPtr.Zero,screen);
                if(hbmp!=IntPtr.Zero){SelectObject(mem,old);DeleteObject(hbmp);}
                DeleteDC(mem);
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){timer.Dispose();if(frame!=null)frame.Dispose();if(scene!=null)scene.Dispose();}
            base.Dispose(disposing);
        }

        static float Seg(float t,float start,float length){return Math.Max(0,Math.Min(1,(t-start)/length));}
        static float Lerp(float a,float b,float t){return a+(b-a)*t;}
        static float InOut(float t){t=Math.Max(0,Math.Min(1,t));return t<.5f?4*t*t*t:1-(float)Math.Pow(-2*t+2,3)/2;}
        static Bitmap Glow(Color c){
            int key=c.ToArgb();Bitmap b;
            if(!sprites.TryGetValue(key,out b)){b=Gfx.Sprite(160,c,1);sprites[key]=b;}
            return b;
        }
        static void Blot(Graphics g,Bitmap sprite,float x,float y,float radius,float alpha){
            if(alpha<=0.01f||radius<1)return;
            using(var attrs=new System.Drawing.Imaging.ImageAttributes()){
                attrs.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix{Matrix33=Math.Min(1,alpha)});
                g.DrawImage(sprite,new Rectangle((int)(x-radius),(int)(y-radius),(int)(radius*2),(int)(radius*2)),0,0,sprite.Width,sprite.Height,GraphicsUnit.Pixel,attrs);
            }
        }

        // Draws one frame. Kept static so previews and tests can render frames without a window.
        internal static void Draw(Graphics g,Theme th,Bitmap scene,RectangleF sheet,float t,float flight,float iris,RectangleF logo){
            Gfx.Quality(g);g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            float s=Gfx.S;
            float cx=sheet.X+sheet.Width/2,cy=sheet.Y+sheet.Height*.45f;
            float far=0;
            foreach(var p in new[]{new PointF(sheet.Left,sheet.Top),new PointF(sheet.Right,sheet.Top),new PointF(sheet.Left,sheet.Bottom),new PointF(sheet.Right,sheet.Bottom)})
                far=Math.Max(far,(float)Math.Sqrt((p.X-cx)*(p.X-cx)+(p.Y-cy)*(p.Y-cy)));
            float open=iris<=0?0:(far+s*30)*InOut(iris);
            using(var shape=Gfx.Round(sheet,s*9)){
                var st=g.Save();
                g.SetClip(shape);
                if(open>.5f)using(var hole=new GraphicsPath()){hole.AddEllipse(cx-open,cy-open,open*2,open*2);g.SetClip(hole,CombineMode.Exclude);}
                if(scene!=null)g.DrawImageUnscaled(scene,(int)(sheet.X-(scene.Width-sheet.Width)/2f),(int)(sheet.Y-(scene.Height-sheet.Height)/2f));
                else using(var b=new LinearGradientBrush(sheet,th.Mist,th.Mist2,90f))g.FillRectangle(b,sheet);
                Stage(g,th,cx,cy,far,t,s);
                g.Restore(st);
            }
            if(iris>0&&iris<1)Rim(g,th,sheet,cx,cy,open,iris,s);
            // The tile: pops in on the flash, traces the pulse, then travels to the logo slot with a short light trail.
            float pop=Seg(t,.42f,.62f);
            if(pop<=0)return;
            float size=s*104;
            Func<float,RectangleF> place=k=>{
                float x=cx,y=cy,w=size*Lerp(.62f,1,Gfx.Spring(pop));
                if(k>0&&!logo.IsEmpty){float e=InOut(k);x=Lerp(x,logo.X+logo.Width/2,e);y=Lerp(y,logo.Y+logo.Height/2,e);w=Lerp(w,logo.Width,e);}
                else if(k>0)w*=1-k*.4f;
                return new RectangleF(x-w/2,y-w/2,w,w);
            };
            float alpha=Math.Min(1,pop*2.4f)*(flight>0&&logo.IsEmpty?1-flight:1);
            if(flight>0&&flight<1&&!logo.IsEmpty)
                for(int i=3;i>=1;i--){float back=flight-i*.028f;if(back>0)DrawTile(g,place(back),1,0,alpha*(.26f-i*.065f),1);}
            DrawTile(g,place(flight),Seg(t,.64f,.85f),Seg(t,1.25f,.9f),alpha,flight);
        }

        // Everything that sits on the aurora sheet and is swallowed by the iris.
        static void Stage(Graphics g,Theme th,float cx,float cy,float far,float t,float s){
            float pop=Seg(t,.42f,.62f);
            if(pop>0)Blot(g,Glow(th.Dark?Color.FromArgb(61,214,154):Color.FromArgb(255,255,255)),cx,cy,s*(110+90*Gfx.Ease(pop)),(th.Dark?.42f:.9f)*Gfx.Ease(pop));
            for(int r=0;r<3;r++){
                float rp=Seg(t,1f+r*.18f,1.6f);
                if(rp<=0||rp>=1)continue;
                float rad=s*52*Lerp(.92f,3.6f,1-(float)Math.Pow(1-rp,2.2));
                int a=(int)((rp<.14f?rp/.14f:1-(rp-.14f)/.86f)*(th.Dark?170:150));
                using(var pen=new Pen(Color.FromArgb(Math.Max(0,a),th.Signal),s*1.6f))g.DrawEllipse(pen,cx-rad,cy-rad,rad*2,rad*2);
            }
            string word="NetScope";
            using(var font=new Font(Gfx.Num(1).FontFamily,s*34,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var fmt=new StringFormat(StringFormat.GenericTypographic)){
                float total=0;var widths=new float[word.Length];
                for(int i=0;i<word.Length;i++){widths[i]=g.MeasureString(word[i].ToString(),font,1000,fmt).Width;total+=widths[i];}
                float x=cx-total/2,y=cy+s*80;
                for(int i=0;i<word.Length;i++){
                    float lp=Gfx.Ease(Seg(t,1.02f+i*.05f,.6f));
                    using(var b=new SolidBrush(Color.FromArgb((int)(lp*255),th.Ink)))g.DrawString(word[i].ToString(),font,b,x,y+(1-lp)*s*14,fmt);
                    x+=widths[i];
                }
            }
            float sp=Gfx.Ease(Seg(t,1.45f,.5f));
            using(var font=new Font(Gfx.Ui(1).FontFamily,s*13.5f,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var b=new SolidBrush(Color.FromArgb((int)(sp*255),th.Muted)))
            using(var fmt=new StringFormat{Alignment=StringAlignment.Center})
                g.DrawString("正在准备网络体检",font,b,new RectangleF(cx-s*200,cy+s*132+(1-sp)*s*8,s*400,s*24),fmt);
            Streaks(g,th,cx,cy,far,t,s);
            float fp=Seg(t,.44f,.5f);
            if(fp>0&&fp<1)Blot(g,Glow(th.Dark?Color.FromArgb(235,255,248):Color.FromArgb(150,236,206)),cx,cy,s*(40+230*Gfx.Ease(fp)),(float)Math.Pow(1-fp,1.4)*(th.Dark?1:.95f));
            // A shock ring races outward from the flash.
            float wp=Seg(t,.45f,.55f);
            if(wp>0&&wp<1){
                float rad=s*(30+420*(1-(float)Math.Pow(1-wp,2.4)));int a=(int)((1-wp)*(th.Dark?200:170));
                using(var pen=new Pen(Color.FromArgb(a/4,th.SignalGlow),s*10))g.DrawEllipse(pen,cx-rad,cy-rad,rad*2,rad*2);
                using(var pen=new Pen(Color.FromArgb(a,th.Dark?Color.FromArgb(220,255,240):th.Signal),s*1.8f))g.DrawEllipse(pen,cx-rad,cy-rad,rad*2,rad*2);
            }
        }
        static void Streaks(Graphics g,Theme th,float cx,float cy,float far,float t,float s){
            Color[] colors=th.Dark?new[]{Color.FromArgb(124,242,195),Color.FromArgb(167,139,250),Color.FromArgb(56,189,248)}:new[]{Color.FromArgb(23,166,115),Color.FromArgb(124,92,240),Color.FromArgb(14,150,215)};
            float reach=far*.95f;
            for(int i=0;i<Rays.Length;i++){
                float p=Seg(t,.03f+i*.028f,.42f);
                if(p<=0||p>=1)continue;
                float head=reach*(1-(float)Math.Pow(p,1.55));
                float len=Math.Min(s*280,reach*.5f)*(1-p*.55f);
                if(len<2)continue;
                double a=Rays[i]*Math.PI/180;float ux=(float)Math.Cos(a),uy=(float)Math.Sin(a);
                var hp=new PointF(cx+ux*head,cy+uy*head);var tp=new PointF(cx+ux*(head+len),cy+uy*(head+len));
                float alpha=(float)Math.Sin(Math.PI*Math.Min(1,p*1.1f));
                var c=colors[i%colors.Length];
                foreach(var pass in new[]{new[]{s*10f,th.Dark?.16f:.22f},new[]{s*(i%2==0?3f:2.2f),1f}}){
                    using(var b=new LinearGradientBrush(tp,hp,Color.FromArgb(0,c),Color.FromArgb((int)(alpha*pass[1]*255),c)){WrapMode=WrapMode.TileFlipX})
                    using(var pen=new Pen(b,pass[0]){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLine(pen,tp,hp);
                }
                float dot=s*(i%2==0?2.4f:1.8f);
                using(var b=new SolidBrush(Color.FromArgb((int)(alpha*235),255,255,255)))g.FillEllipse(b,hp.X-dot,hp.Y-dot,dot*2,dot*2);
            }
        }
        // The glowing edge of the opening iris.
        static void Rim(Graphics g,Theme th,RectangleF sheet,float cx,float cy,float open,float iris,float s){
            float fade=Math.Min(1,iris*8)*(1-Seg(iris,.66f,.34f));
            if(fade<=0||open<2)return;
            var st=g.Save();
            using(var shape=Gfx.Round(sheet,s*9))g.SetClip(shape);
            float spin=iris*.4f;
            float[] widths={s*28,s*15,s*6.5f,s*2.4f},alphas={.07f,.15f,.4f,.95f};
            for(int pass=0;pass<widths.Length;pass++){
                for(int k=0;k<72;k++){
                    var c=Theme.Along(Theme.Cool,k/72f+spin);
                    if(pass==widths.Length-1)c=Gfx.Mix(c,Color.White,.45f);
                    using(var pen=new Pen(Color.FromArgb((int)(alphas[pass]*fade*255),c),widths[pass]))
                        g.DrawArc(pen,cx-open,cy-open,open*2,open*2,k*5f-90,5.25f);
                }
            }
            g.Restore(st);
        }
        internal static void DrawTile(Graphics g,RectangleF r,float trace,float sheen,float alpha,float flight){
            float unit=r.Width/64f;
            if(alpha<=0)return;
            int a=(int)(alpha*255);
            for(int i=5;i>=1;i--){
                float k=i/5f,spread=r.Width*.16f*k;
                using(var p=Gfx.Round(new RectangleF(r.X-spread*.5f,r.Y-spread*.2f+r.Width*.12f*(1-flight),r.Width+spread,r.Height+spread),r.Width*.27f+spread))
                using(var b=new SolidBrush(Color.FromArgb((int)(alpha*(1-k)*(1-k)*60*(1-flight)),13,66,57)))g.FillPath(b,p);
            }
            using(var p=Gfx.Round(r,r.Width*.27f)){
                using(var b=new LinearGradientBrush(r,Color.FromArgb(a,29,111,98),Color.FromArgb(a,13,63,55),45f))g.FillPath(b,p);
                if(sheen>0&&sheen<1){
                    var saved=g.Save();g.SetClip(p);
                    float x=r.X-r.Width+sheen*r.Width*3;
                    using(var band=new LinearGradientBrush(new RectangleF(x,r.Y,r.Width*.6f,r.Height),Color.FromArgb(0,255,255,255),Color.FromArgb((int)(alpha*90),255,255,255),0f)){
                        band.SetBlendTriangularShape(.5f);g.FillRectangle(band,x,r.Y,r.Width*.6f,r.Height);
                    }
                    g.Restore(saved);
                }
                using(var pen=new Pen(Color.FromArgb((int)(alpha*60),255,255,255),Math.Max(1,unit*.8f)))g.DrawPath(pen,p);
            }
            var pts=new PointF[Trace.Length];
            for(int i=0;i<Trace.Length;i++)pts[i]=new PointF(r.X+Trace[i].X*unit,r.Y+Trace[i].Y*unit);
            using(var faint=new Pen(Color.FromArgb((int)(alpha*40),195,244,169),unit*4.5f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLines(faint,pts);
            float e=InOut(trace);
            if(e<=0)return;
            float length=0;var seg=new float[pts.Length-1];
            for(int i=0;i<seg.Length;i++){seg[i]=(float)Math.Sqrt(Math.Pow(pts[i+1].X-pts[i].X,2)+Math.Pow(pts[i+1].Y-pts[i].Y,2));length+=seg[i];}
            float want=length*e;var drawn=new System.Collections.Generic.List<PointF>{pts[0]};PointF head=pts[0];
            for(int i=0;i<seg.Length&&want>0;i++){
                float part=Math.Min(1,want/seg[i]);
                head=new PointF(pts[i].X+(pts[i+1].X-pts[i].X)*part,pts[i].Y+(pts[i+1].Y-pts[i].Y)*part);
                drawn.Add(head);want-=seg[i];
            }
            if(drawn.Count<2)return;
            using(var glow=new Pen(Color.FromArgb((int)(alpha*70),195,244,169),unit*9){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLines(glow,drawn.ToArray());
            using(var pen=new Pen(Color.FromArgb(a,195,244,169),unit*4.5f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLines(pen,drawn.ToArray());
            if(trace<1){
                float dot=unit*6;
                using(var b=new SolidBrush(Color.FromArgb((int)(alpha*120),255,255,255)))g.FillEllipse(b,head.X-dot,head.Y-dot,dot*2,dot*2);
                using(var b=new SolidBrush(Color.FromArgb(a,255,255,255)))g.FillEllipse(b,head.X-unit*2.7f,head.Y-unit*2.7f,unit*5.4f,unit*5.4f);
            }
        }
    }
}
