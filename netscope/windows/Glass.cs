using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace NetScope {
    // Colour tokens shared with the browser and Mac editions. Light and dark differ only here.
    internal sealed class Theme {
        internal bool Dark;
        internal Color Mist,Mist2,Ink,InkSoft,Muted,Faint,Pine,PineHi,PineLo,Signal,SignalGlow,Amber,AmberInk,Coral,CoralInk,Slate,
            Glass,GlassStrong,GlassEdge,Rim,Hair,HairStrong,Well,WellEdge,Track,OkBg,OkFg,PartialBg,PartialFg,FailBg,FailFg,NeutralBg,NeutralFg,
            FieldA,FieldB,FieldC,FieldD,Shade,Field,Sky1,Sky2,Sky3,Ribbon,Edge1,Edge2,Edge3,Edge4,Spec,Shine;
        internal static readonly Color[] Spectrum={Color.FromArgb(45,212,167),Color.FromArgb(56,189,248),Color.FromArgb(167,139,250),Color.FromArgb(249,168,212),Color.FromArgb(252,211,77),Color.FromArgb(45,212,167)};
        internal static readonly Color[] Cool={Color.FromArgb(45,212,167),Color.FromArgb(56,189,248),Color.FromArgb(129,140,248),Color.FromArgb(192,132,252),Color.FromArgb(56,189,248),Color.FromArgb(45,212,167)};
        // Colour at position t (0..1) along a looping gradient.
        internal static Color Along(Color[] stops,float t){
            t=t-(float)Math.Floor(t);float x=t*(stops.Length-1);int i=Math.Min(stops.Length-2,(int)x);
            return Gfx.Mix(stops[i],stops[i+1],x-i);
        }
        static Color A(int a,int r,int g,int b){return Color.FromArgb(a,r,g,b);}
        static Color C(int r,int g,int b){return Color.FromArgb(r,g,b);}
        internal static Theme Light(){
            return new Theme{Dark=false,Mist=C(231,238,234),Mist2=C(214,226,221),Ink=C(15,42,38),InkSoft=C(44,70,65),Muted=C(86,107,101),Faint=C(135,152,147),
                Pine=C(21,94,82),PineHi=C(31,122,106),PineLo=C(13,66,57),Signal=C(23,166,115),SignalGlow=C(63,214,155),Amber=C(213,147,37),AmberInk=C(135,86,9),
                Coral=C(212,85,63),CoralInk=C(162,58,39),Slate=C(154,170,165),Glass=A(146,255,255,255),GlassStrong=A(204,255,255,255),GlassEdge=A(236,255,255,255),
                Rim=A(20,15,42,38),Hair=A(25,15,42,38),HairStrong=A(42,15,42,38),Well=A(13,15,42,38),WellEdge=A(17,15,42,38),Track=A(26,15,42,38),
                OkBg=A(34,23,166,115),OkFg=C(14,106,74),PartialBg=A(42,213,147,37),PartialFg=C(135,86,9),FailBg=A(34,212,85,63),FailFg=C(162,58,39),
                NeutralBg=A(16,15,42,38),NeutralFg=C(79,100,94),FieldA=A(170,45,212,167),FieldB=A(140,56,189,248),FieldC=A(135,251,170,150),FieldD=A(128,167,139,250),
                Shade=C(13,66,57),Field=C(250,252,251),Sky1=C(238,245,242),Sky2=C(233,238,248),Sky3=C(244,236,233),Ribbon=A(150,255,255,255),
                Edge1=A(250,255,255,255),Edge2=A(90,255,255,255),Edge3=A(26,255,255,255),Edge4=A(185,255,255,255),Spec=A(120,255,255,255),Shine=C(20,184,138)};
        }
        internal static Theme Night(){
            return new Theme{Dark=true,Mist=C(7,18,15),Mist2=C(12,27,24),Ink=C(228,240,236),InkSoft=C(195,214,208),Muted=C(143,164,157),Faint=C(102,128,122),
                Pine=C(93,211,169),PineHi=C(123,230,190),PineLo=C(47,157,123),Signal=C(61,214,154),SignalGlow=C(124,242,195),Amber=C(240,180,81),AmberInk=C(243,194,122),
                Coral=C(240,122,98),CoralInk=C(245,154,134),Slate=C(108,129,123),Glass=A(146,20,35,31),GlassStrong=A(222,28,46,42),GlassEdge=A(26,255,255,255),
                Rim=A(105,0,0,0),Hair=A(20,255,255,255),HairStrong=A(37,255,255,255),Well=A(52,0,0,0),WellEdge=A(14,255,255,255),Track=A(23,255,255,255),
                OkBg=A(37,61,214,154),OkFg=C(123,230,190),PartialBg=A(39,240,180,81),PartialFg=C(243,194,122),FailBg=A(39,240,122,98),FailFg=C(245,154,134),
                NeutralBg=A(19,255,255,255),NeutralFg=C(169,188,182),FieldA=A(110,16,185,129),FieldB=A(92,14,140,233),FieldC=A(56,219,39,119),FieldD=A(96,124,58,237),
                Shade=C(0,0,0),Field=C(18,32,29),Sky1=C(3,16,13),Sky2=C(4,10,20),Sky3=C(11,7,20),Ribbon=A(30,94,234,212),
                Edge1=A(66,255,255,255),Edge2=A(18,255,255,255),Edge3=A(6,255,255,255),Edge4=A(66,124,242,195),Spec=A(30,124,242,195),Shine=C(167,243,208)};
        }
        internal Color Status(string status){
            switch(status){case "ok":return Signal;case "partial":return Amber;case "fail":return Coral;case "working":return Signal;case "unknown":case "skipped":return Slate;default:return Track;}
        }
        internal Color StatusBg(string status){
            switch(status){case "ok":case "working":return OkBg;case "partial":return PartialBg;case "fail":return FailBg;default:return NeutralBg;}
        }
        internal Color StatusFg(string status){
            switch(status){case "ok":case "working":return OkFg;case "partial":return PartialFg;case "fail":return FailFg;default:return NeutralFg;}
        }
    }

    internal static class Gfx {
        internal static float S=1f;
        internal static float Opacity=1f;
        internal static bool Mono=Type.GetType("Mono.Runtime")!=null;
        // True when Windows "Show animations" is off: decorative motion is skipped and transitions finish at once.
        internal static bool Calm;
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SystemParametersInfo(int action,int param,ref bool value,int ini);
        static readonly Dictionary<string,Font> fonts=new Dictionary<string,Font>();
        static string ui,num,mono;
        static string Pick(params string[] names){
            using(var installed=new InstalledFontCollection()){
                var set=new HashSet<string>(installed.Families.Select(f=>f.Name),StringComparer.OrdinalIgnoreCase);
                foreach(var name in names)if(set.Contains(name))return name;
            }
            return names[names.Length-1];
        }
        internal static void Init(float dpi){
            S=Math.Max(1f,dpi/96f);
            if(!Mono){try{bool on=true;if(SystemParametersInfo(0x1042,0,ref on,0))Calm=!on;}catch(Exception){}}
            ui=Pick("Microsoft YaHei UI","Microsoft YaHei","Noto Sans CJK SC","Noto Sans SC","Segoe UI");
            num=Pick("Segoe UI Variable Display","Segoe UI","Noto Sans",ui);
            mono=Pick("Cascadia Mono","Consolas","DejaVu Sans Mono","Courier New");
        }
        internal static float D(float v){return v*S;}
        internal static Font Ui(float px,bool bold=false){return Get(ui,px,bold);}
        internal static Font Num(float px,bool bold=true){return Get(num,px,bold);}
        internal static Font Code(float px,bool bold=false){return Get(mono,px,bold);}
        static Font Get(string family,float px,bool bold){
            string key=family+"|"+px+"|"+bold;Font f;
            if(!fonts.TryGetValue(key,out f)){f=new Font(family,px*S,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);fonts[key]=f;}
            return f;
        }
        internal static Color Fade(Color c,float a){a=Math.Max(0,Math.Min(1,a*Opacity));return Color.FromArgb((int)Math.Round(c.A*a),c.R,c.G,c.B);}
        internal static Color Mix(Color a,Color b,float t){
            t=Math.Max(0,Math.Min(1,t));
            return Color.FromArgb((int)(a.A+(b.A-a.A)*t),(int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));
        }
        // GDI text has no alpha; fading text is mixed toward the surface beneath it instead.
        internal static Color Over(Color text,Color under){return Mix(Color.FromArgb(255,under.R,under.G,under.B),text,Opacity);}
        internal static GraphicsPath Round(RectangleF r,float radius){
            var path=new GraphicsPath();radius=Math.Max(0.5f,Math.Min(radius,Math.Min(r.Width,r.Height)/2));float d=radius*2;
            path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        internal static void Fill(Graphics g,RectangleF r,float radius,Color c){
            if(c.A==0||r.Width<=0||r.Height<=0)return;
            using(var p=Round(r,radius))using(var b=new SolidBrush(Fade(c,1)))g.FillPath(b,p);
        }
        internal static void Stroke(Graphics g,RectangleF r,float radius,Color c,float width=1f){
            if(c.A==0)return;
            using(var p=Round(r,radius))using(var pen=new Pen(Fade(c,1),width))g.DrawPath(pen,p);
        }
        // One soft shadow fill: a path gradient that stays flat under the surface and fades past its edge.
        internal static void Shadow(Graphics g,RectangleF r,float radius,Color shade,float strength,float reach){
            if(r.Width<=0||r.Height<=0||Opacity<=0)return;
            var box=new RectangleF(r.X-reach*.7f,r.Y-reach*.35f+reach*.45f,r.Width+reach*1.4f,r.Height+reach*1.1f);
            // Like CSS box-shadow, nothing is painted under the surface itself, so translucent glass stays clean.
            using(var path=Round(box,radius+reach*.8f))using(var brush=new PathGradientBrush(path))using(var self=Round(r,radius)){
                brush.CenterColor=Fade(Color.FromArgb((int)Math.Min(255,strength*30),shade),1);
                brush.SurroundColors=new[]{Color.FromArgb(0,shade)};
                brush.CenterPoint=new PointF(box.X+box.Width/2,box.Y+box.Height/2);
                brush.FocusScales=new PointF(Math.Max(0,1-reach*2.2f/box.Width),Math.Max(0,1-reach*2.2f/box.Height));
                var saved=g.Save();g.SetClip(self,CombineMode.Exclude);g.FillPath(brush,path);g.Restore(saved);
            }
        }
        internal static void Glass(Graphics g,RectangleF r,float radius,Theme t,bool strong=false,float lift=1f){
            if(lift>0)Shadow(g,r,radius,t.Shade,t.Dark?2.2f*lift:1.1f*lift,D(26));
            Fill(g,r,radius,strong?t.GlassStrong:t.Glass);
            using(var p=Round(r,radius)){
                var top=new RectangleF(r.X,r.Y,r.Width,Math.Max(1,Math.Min(r.Height,D(60))));
                using(var sheen=new LinearGradientBrush(new RectangleF(top.X,top.Y-1,top.Width,top.Height+2),Fade(Color.FromArgb(t.Dark?14:70,255,255,255),1),Color.FromArgb(0,255,255,255),90f)){
                    var saved=g.Save();g.SetClip(p,CombineMode.Intersect);g.FillRectangle(sheen,top);g.Restore(saved);
                }
                using(var rim=new Pen(Fade(t.Rim,1),1f))g.DrawPath(rim,p);
            }
            var inner=new RectangleF(r.X+.75f,r.Y+.75f,r.Width-1.5f,r.Height-1.5f);
            using(var p=Round(inner,radius-.75f))using(var edge=new LinearGradientBrush(new RectangleF(inner.X-1,inner.Y-1,inner.Width+2,inner.Height+2),Color.White,Color.White,LinearGradientMode.ForwardDiagonal)){
                edge.InterpolationColors=new ColorBlend{Colors=new[]{Fade(t.Edge1,1),Fade(t.Edge2,1),Fade(t.Edge3,1),Fade(t.Edge4,1)},Positions=new[]{0f,.32f,.6f,1f}};
                using(var pen=new Pen(edge,1.3f))g.DrawPath(pen,p);
            }
        }
        internal static void Well(Graphics g,RectangleF r,float radius,Theme t){
            Fill(g,r,radius,t.Well);Stroke(g,r,radius,t.WellEdge);
        }
        internal static void Text(Graphics g,string s,Font f,Color c,RectangleF r,TextFormatFlags flags=TextFormatFlags.Left|TextFormatFlags.Top|TextFormatFlags.WordBreak){
            if(String.IsNullOrEmpty(s)||Opacity<=0.02f)return;
            TextRenderer.DrawText(g,s,f,Rectangle.Round(r),c,flags|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsTranslateTransform|TextFormatFlags.PreserveGraphicsClipping);
        }
        internal static void Line(Graphics g,string s,Font f,Color c,float x,float y,float w,bool right=false,bool center=false){
            var flags=TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.Top|(right?TextFormatFlags.Right:center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left);
            Text(g,s,f,c,new RectangleF(x,y,Math.Max(1,w),f.Height*1.4f),flags);
        }
        internal static SizeF Measure(string s,Font f,float width=0){
            if(String.IsNullOrEmpty(s))return SizeF.Empty;
            var flags=TextFormatFlags.NoPadding|(width>0?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine);
            return TextRenderer.MeasureText(s,f,new Size(width>0?(int)width:int.MaxValue,int.MaxValue),flags);
        }
        internal static float Wrap(string s,Font f,float width){return String.IsNullOrEmpty(s)?0:Measure(s,f,width).Height;}
        internal static void Quality(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;g.CompositingQuality=CompositingQuality.HighQuality;
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
        }
        internal static float Ease(float t){t=Math.Max(0,Math.Min(1,t));return 1-(float)Math.Pow(1-t,3);}
        internal static float Spring(float t){t=Math.Max(0,Math.Min(1,t));return 1+2.2f*(float)Math.Pow(t-1,3)+1.2f*(float)Math.Pow(t-1,2);}
        // The ambient scene behind every surface, rendered once per size and theme.
        // The aurora is rendered at quarter size and scaled up: the upscale itself softens it like a blur,
        // and resizing stays fast. The result is 12% larger than asked so the window can let it drift.
        internal static Bitmap Scene(Size size,Theme t){
            int w=Math.Max(1,(int)(size.Width*1.12f)),h=Math.Max(1,(int)(size.Height*1.12f));
            using(var small=new Bitmap(Math.Max(1,w/4),Math.Max(1,h/4),System.Drawing.Imaging.PixelFormat.Format32bppPArgb)){
                using(var g=Graphics.FromImage(small)){
                    Quality(g);
                    var all=new RectangleF(0,0,small.Width,small.Height);
                    using(var b=new LinearGradientBrush(new RectangleF(-1,-1,small.Width+2,small.Height+2),t.Sky1,t.Sky3,LinearGradientMode.ForwardDiagonal)){
                        b.InterpolationColors=new ColorBlend{Colors=new[]{t.Sky1,t.Sky2,t.Sky3},Positions=new[]{0f,.55f,1f}};g.FillRectangle(b,all);
                    }
                    float m=Math.Max(small.Width,small.Height),W=small.Width,H=small.Height;
                    Blob(g,new RectangleF(-m*.32f,-m*.5f,m*1.05f,m*1.05f),t.FieldA);
                    Blob(g,new RectangleF(W-m*.66f,-m*.38f,m*1f,m*1f),t.FieldB);
                    Blob(g,new RectangleF(W*.05f,H-m*.36f,m*.95f,m*.8f),t.FieldC);
                    Blob(g,new RectangleF(W-m*.6f,H-m*.48f,m*.95f,m*.95f),t.FieldD);
                    // A pale ribbon of light across the sky. It is drawn from a tiny soft bitmap, stretched and tilted.
                    var st=g.Save();g.TranslateTransform(W/2,H*.38f);g.RotateTransform(-12);
                    g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                    using(var ribbon=Ribbon(t.Ribbon))using(var attrs=new System.Drawing.Imaging.ImageAttributes()){
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(ribbon,new Rectangle((int)(-W*.8f),(int)(-H*.2f),(int)(W*1.6f),(int)(H*.4f)),0,0,ribbon.Width,ribbon.Height,GraphicsUnit.Pixel,attrs);
                    }
                    g.Restore(st);
                }
                var bmp=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(bmp)){
                    g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    using(var attrs=new System.Drawing.Imaging.ImageAttributes()){
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(small,new Rectangle(0,0,w,h),0,0,small.Width,small.Height,GraphicsUnit.Pixel,attrs);
                    }
                }
                return bmp;
            }
        }
        static Bitmap Ribbon(Color c){
            int w=96,h=24;
            var bmp=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            for(int y=0;y<h;y++){
                float fy=(y+.5f)/h*2-1,k=(float)Math.Exp(-fy*fy*4.5);
                for(int x=0;x<w;x++){
                    float fx=x/(float)(w-1),along=fx<.3f?fx/.3f:fx<.5f?1-(fx-.3f)/.2f:fx<.7f?(fx-.5f)/.2f:1-(fx-.7f)/.3f;
                    bmp.SetPixel(x,y,Color.FromArgb((int)(c.A*along*k),c.R,c.G,c.B));
                }
            }
            return bmp;
        }
        // Renders a square bitmap pixel by pixel. shade gets the distance from the centre (1 = half the size)
        // and the turn clockwise from twelve o'clock (0..1), and returns a straight-alpha colour.
        internal static Bitmap Radial(int size,Func<float,float,Color> shade){
            size=Math.Max(2,size);
            var bmp=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data=bmp.LockBits(new Rectangle(0,0,size,size),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try{
                var row=new int[size];float c=size/2f;
                for(int y=0;y<size;y++){
                    float dy=(y+.5f-c)/c;
                    for(int x=0;x<size;x++){
                        float dx=(x+.5f-c)/c;
                        float r=(float)Math.Sqrt(dx*dx+dy*dy);
                        float turn=(float)(Math.Atan2(dy,dx)/(2*Math.PI))+.25f;if(turn<0)turn+=1;
                        row[x]=shade(r,turn).ToArgb();
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row,0,data.Scan0+y*data.Stride,size);
                }
            }finally{bmp.UnlockBits(data);}
            return bmp;
        }
        static Color Alpha(Color c,float a){return Color.FromArgb(Math.Max(0,Math.Min(255,(int)(a*255))),c.R,c.G,c.B);}
        // A soft ring whose colour runs around the circle, like a conic gradient seen through frosted glass.
        internal static Bitmap Halo(int size,Color[] colors,float peak,float width,float strength){
            return Radial(size,(r,turn)=>{float d=(r-peak)/width;return Alpha(Theme.Along(colors,turn),(float)Math.Exp(-d*d*2.2)*strength);});
        }
        // Two pale highlights that hug the inside edge of a glass lens.
        internal static Bitmap Caustic(int size,float strength){
            float aa=2f/size;
            return Radial(size,(r,turn)=>{
                if(r>=1)return Color.Transparent;
                float rim=Math.Max(0,(r-.8f)/.2f);rim*=rim;rim*=Math.Min(1,(1-r)/aa);
                float t=turn-20f/360f;if(t<0)t+=1;
                float arc=Peak(t,.18f,.25f,.33f)*.75f+Peak(t,.58f,.66f,.74f)*.4f;
                return Alpha(Color.White,rim*arc*strength);
            });
        }
        static float Peak(float t,float a,float b,float c){return t<=a||t>=c?0:t<b?(t-a)/(b-a):(c-t)/(c-b);}
        // A round glow, brightest in the middle.
        internal static Bitmap Sprite(int size,Color color,float strength){
            return Radial(size,(r,turn)=>Alpha(color,r>=1?0:(float)Math.Exp(-r*r*5)*(1-r*r)*strength));
        }
        // The flash that spreads from the dial when a run completes.
        internal static Bitmap Burst(int size,Color inner,Color outer){
            return Radial(size,(r,turn)=>{
                if(r>=.7f)return Color.Transparent;
                if(r<.42f)return Alpha(Mix(inner,outer,r/.42f),.7f-(.7f-.28f)*(r/.42f));
                return Alpha(outer,.28f*(1-(r-.42f)/.28f));
            });
        }
        // Light-catching outline for a pill: a conic gradient sampled along the edge.
        internal static void Spectrum(Graphics g,RectangleF r,Color[] colors,float spin,float width,float alpha){
            if(alpha<=0.01f||Opacity<=0.01f)return;
            float rad=r.Height/2,cx=r.X+r.Width/2,cy=r.Y+r.Height/2,straight=Math.Max(0,r.Width-r.Height);
            float total=2*straight+(float)Math.PI*r.Height;int n=Math.Max(48,(int)(total/(3*S)));
            Func<float,PointF> at=d=>{
                d=((d%total)+total)%total;
                if(d<straight)return new PointF(r.X+rad+d,r.Y);d-=straight;
                if(d<Math.PI*rad){double a=-Math.PI/2+d/rad;return new PointF(r.Right-rad+(float)Math.Cos(a)*rad,cy+(float)Math.Sin(a)*rad);}d-=(float)Math.PI*rad;
                if(d<straight)return new PointF(r.Right-rad-d,r.Bottom);d-=straight;
                double b=Math.PI/2+d/rad;return new PointF(r.X+rad+(float)Math.Cos(b)*rad,cy+(float)Math.Sin(b)*rad);
            };
            var prev=at(0);
            for(int i=1;i<=n;i++){
                var next=at(total*i/n);
                float mx=(prev.X+next.X)/2-cx,my=(prev.Y+next.Y)/2-cy;
                float turn=(float)(Math.Atan2(my,mx)/(2*Math.PI))+.25f-spin;
                using(var pen=new Pen(Fade(Alpha(Theme.Along(colors,turn),alpha),1),width){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLine(pen,prev,next);
                prev=next;
            }
        }
        static void Blob(Graphics g,RectangleF r,Color c){
            using(var path=new GraphicsPath()){
                path.AddEllipse(r);
                using(var b=new PathGradientBrush(path)){
                    b.CenterColor=c;b.SurroundColors=new[]{Color.FromArgb(0,c)};
                    var blend=new Blend{Factors=new[]{0f,.35f,.8f,1f},Positions=new[]{0f,.4f,.75f,1f}};b.Blend=blend;
                    g.FillPath(b,path);
                }
            }
        }
    }

    // Line icons drawn on a 24-unit grid, matching the browser edition's sprite.
    internal static class Icons {
        internal static void Draw(Graphics g,string name,RectangleF box,Color color,float weight=1.7f){
            var state=g.Save();
            g.TranslateTransform(box.X,box.Y);g.ScaleTransform(box.Width/24f,box.Height/24f);
            using(var pen=new Pen(Gfx.Fade(color,1),weight){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            using(var fill=new SolidBrush(Gfx.Fade(color,1))){
                switch(name){
                    case "scope":g.DrawEllipse(pen,4,4,16,16);g.DrawEllipse(pen,8.8f,8.8f,6.4f,6.4f);g.DrawLine(pen,12,2,12,5);g.DrawLine(pen,12,19,12,22);g.DrawLine(pen,2,12,5,12);g.DrawLine(pen,19,12,22,12);break;
                    case "shield":g.DrawLines(pen,new[]{new PointF(12,3),new PointF(19,6),new PointF(19,11.5f)});g.DrawBezier(pen,19,11.5f,19,15.9f,16,19.5f,12,21);g.DrawBezier(pen,12,21,8,19.5f,5,15.9f,5,11.5f);g.DrawLines(pen,new[]{new PointF(5,11.5f),new PointF(5,6),new PointF(12,3)});g.DrawLines(pen,new[]{new PointF(9,12),new PointF(11,14),new PointF(15,10)});break;
                    case "pulse":g.DrawLines(pen,new[]{new PointF(3,12),new PointF(7,12),new PointF(9.5f,6),new PointF(13.5f,18),new PointF(16,12),new PointF(21,12)});break;
                    case "list":for(int i=0;i<3;i++){g.DrawLine(pen,9,6+i*6,20,6+i*6);g.FillEllipse(fill,3.6f,5.1f+i*6,1.8f,1.8f);}break;
                    case "download":g.DrawLine(pen,12,4,12,15);g.DrawLines(pen,new[]{new PointF(7,10),new PointF(12,15),new PointF(17,10)});g.DrawLine(pen,5,20,19,20);break;
                    case "sun":g.DrawEllipse(pen,8,8,8,8);for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(pen,12+(float)Math.Cos(a)*7.2f,12+(float)Math.Sin(a)*7.2f,12+(float)Math.Cos(a)*9.3f,12+(float)Math.Sin(a)*9.3f);}break;
                    case "moon":using(var p=new GraphicsPath()){p.AddArc(4,4,16,16,-30,300);p.AddBezier(9.9f,5.1f,8.5f,11f,12.5f,16.5f,19.4f,15.4f);g.DrawPath(pen,p);}break;
                    case "power":g.DrawLine(pen,12,3,12,11);g.DrawArc(pen,4,5,16,16,-50,280);break;
                    case "play":g.FillPolygon(fill,new[]{new PointF(8.5f,5.8f),new PointF(19.2f,12),new PointF(8.5f,18.2f)});break;
                    case "stop":Gfx.Fill(g,new RectangleF(7,7,10,10),2.2f,color);break;
                    case "retry":g.DrawArc(pen,4,4,16,16,0,300);g.DrawLines(pen,new[]{new PointF(20,5),new PointF(20,11),new PointF(14,11)});break;
                    case "globe":g.DrawEllipse(pen,3,3,18,18);g.DrawLine(pen,3,12,21,12);g.DrawEllipse(pen,8.1f,3,7.8f,18);break;
                    case "link":g.DrawLines(pen,new[]{new PointF(6,8.5f),new PointF(17.5f,8.5f),new PointF(14,5)});g.DrawLines(pen,new[]{new PointF(18,15.5f),new PointF(6.5f,15.5f),new PointF(10,19)});break;
                    case "wave":g.FillEllipse(fill,10.2f,10.2f,3.6f,3.6f);g.DrawArc(pen,7.2f,7.2f,9.6f,9.6f,135,90);g.DrawArc(pen,7.2f,7.2f,9.6f,9.6f,-45,90);g.DrawArc(pen,3.1f,3.1f,17.8f,17.8f,135,90);g.DrawArc(pen,3.1f,3.1f,17.8f,17.8f,-45,90);break;
                    case "apps":Gfx.Stroke(g,new RectangleF(4,4,7,7),2,color,weight);Gfx.Stroke(g,new RectangleF(13,4,7,7),2,color,weight);Gfx.Stroke(g,new RectangleF(4,13,7,7),2,color,weight);g.DrawEllipse(pen,13,13,7,7);break;
                    case "route":g.DrawEllipse(pen,3.3f,3.8f,4.4f,4.4f);g.DrawEllipse(pen,16.3f,15.8f,4.4f,4.4f);g.DrawLine(pen,7.7f,6,15,6);g.DrawArc(pen,11.5f,6,7,7,-90,180);g.DrawLine(pen,15,13,9,13);g.DrawArc(pen,5.5f,13,7,7,90,180);g.DrawLine(pen,9,20,16.3f,20);break;
                    case "chevron":g.DrawLines(pen,new[]{new PointF(7,10),new PointF(12,15),new PointF(17,10)});break;
                    case "check":g.DrawLines(pen,new[]{new PointF(5,12.5f),new PointF(9.5f,17),new PointF(19,7.5f)});break;
                    case "copy":Gfx.Stroke(g,new RectangleF(8,8,12,12),2.5f,color,weight);g.DrawLines(pen,new[]{new PointF(16,8),new PointF(16,6),new PointF(14,4),new PointF(6,4),new PointF(4,6),new PointF(4,14),new PointF(6,16),new PointF(8,16)});break;
                }
            }
            g.Restore(state);
        }
    }

    // Immediate-mode animation: callers ask for a value with its target and get the eased current value.
    // A conic-gradient glow around a pill, recoloured each frame as the gradient turns.
    internal sealed class PillGlow:IDisposable {
        internal readonly float Width,Height,Pad;
        readonly int w,h;
        readonly float[] glow,edge,turn;
        readonly int[] pixels;
        readonly Bitmap bmp;
        internal PillGlow(float width,float height,float pad,float sigma){
            Width=width;Height=height;Pad=pad;
            w=Math.Max(1,(int)Math.Ceiling(width+pad*2));h=Math.Max(1,(int)Math.Ceiling(height+pad*2));
            glow=new float[w*h];edge=new float[w*h];turn=new float[w*h];pixels=new int[w*h];
            bmp=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            float r=height/2,cx=pad+width/2,cy=pad+height/2,left=pad+r,right=pad+width-r;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                float px=x+.5f,py=y+.5f,nx=Math.Max(left,Math.Min(right,px));
                float dist=(float)Math.Sqrt((px-nx)*(px-nx)+(py-cy)*(py-cy))-r;
                int i=y*w+x;
                // Outside the pill the glow falls off softly; inside it fades within two pixels.
                glow[i]=dist<0?(float)Math.Exp(-dist*dist/2.2f):(float)Math.Exp(-dist*dist/(2*sigma*sigma));
                edge[i]=Math.Max(0,1-Math.Abs(dist-.7f)/1.25f);
                float t=(float)(Math.Atan2(py-cy,px-cx)/(2*Math.PI))+.25f;if(t<0)t+=1;turn[i]=t;
            }
        }
        internal Bitmap Paint(Color[] colors,float spin,float glowAlpha,float edgeAlpha){
            for(int i=0;i<pixels.Length;i++){
                float a=Math.Min(1,glow[i]*glowAlpha+edge[i]*edgeAlpha);
                if(a<.004f){pixels[i]=0;continue;}
                var c=Theme.Along(colors,turn[i]-spin);
                pixels[i]=((int)(a*255)<<24)|(c.R<<16)|(c.G<<8)|c.B;
            }
            var data=bmp.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try{for(int y=0;y<h;y++)System.Runtime.InteropServices.Marshal.Copy(pixels,y*w,data.Scan0+y*data.Stride,w);}
            finally{bmp.UnlockBits(data);}
            return bmp;
        }
        public void Dispose(){bmp.Dispose();}
    }

    internal sealed class Motion {
        sealed class Tween { internal float From,To,Value;internal long Start;internal int Ms;internal bool Done;internal bool Spring; }
        readonly Dictionary<string,Tween> tweens=new Dictionary<string,Tween>();
        readonly Stopwatch clock=Stopwatch.StartNew();
        internal bool Busy;
        internal long Now{get{return clock.ElapsedMilliseconds;}}
        internal float Seconds{get{return clock.ElapsedMilliseconds/1000f;}}
        internal float Get(string key,float target,int ms=260,float? initial=null,bool spring=false){
            Tween t;long now=Now;
            if(!tweens.TryGetValue(key,out t)){
                float start=initial.HasValue?initial.Value:target;
                t=new Tween{From=start,To=target,Value=start,Start=now,Ms=ms,Done=start==target,Spring=spring};tweens[key]=t;
            }else if(t.To!=target){t.From=t.Value;t.To=target;t.Start=now;t.Ms=Gfx.Calm?1:ms;t.Done=false;t.Spring=spring;}
            if(!t.Done){
                float p=Math.Min(1f,(now-t.Start)/(float)Math.Max(1,t.Ms));
                t.Value=t.From+(t.To-t.From)*(t.Spring?Gfx.Spring(p):Gfx.Ease(p));
                if(p>=1){t.Done=true;t.Value=t.To;}else Busy=true;
            }
            return t.Value;
        }
        internal void Set(string key,float value){Tween t;if(tweens.TryGetValue(key,out t)){t.From=t.To=t.Value=value;t.Done=true;}}
        internal void Forget(string prefix){foreach(var k in tweens.Keys.Where(k=>k.StartsWith(prefix)).ToArray())tweens.Remove(k);}
        internal Color Tint(string key,Color target,int ms=500){
            float a=Get(key+".a",target.A,ms),r=Get(key+".r",target.R,ms),g=Get(key+".g",target.G,ms),b=Get(key+".b",target.B,ms);
            return Color.FromArgb(Clamp(a),Clamp(r),Clamp(g),Clamp(b));
        }
        static int Clamp(float v){return Math.Max(0,Math.Min(255,(int)Math.Round(v)));}
    }
}
