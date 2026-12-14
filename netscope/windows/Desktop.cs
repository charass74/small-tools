using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Row=System.Collections.Generic.Dictionary<string,object>;

namespace NetScope {
    // The Windows dashboard. Everything below the title bar is drawn here; the only native child is the DNS range box.
    internal sealed class Desktop:Form {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
        static readonly string[] Pages={"网络概览","IP 评分","城市延迟","检测明细"};
        static readonly string[] PageIcons={"scope","shield","pulse","list"};
        static readonly string[][] Groups={new[]{"ip","出口 IP"},new[]{"dns","DNS"},new[]{"tcp","TCP"},new[]{"udp","UDP"},new[]{"platform","平台"}};
        static readonly Dictionary<string,string> Codes=new Dictionary<string,string>{{"shanghai","SHA"},{"tokyo","TYO"},{"washington","WAS"},{"san-francisco","SFO"},{"london","LON"}};
        static readonly Dictionary<string,string> Labels=new Dictionary<string,string>{{"ok","已验证"},{"partial","部分通过"},{"fail","未通过"},{"unknown","未确认"},{"skipped","已停止"},{"working","检测中"},{"idle","待检测"}};

        sealed class Hot { internal RectangleF R;internal string Id,Tip;internal Action Click,Double;internal bool Focusable; }
        sealed class Ping { internal string Key,Status;internal long Start; }
        sealed class Dialog { internal string Title,Body,Mono,Ok,Cancel,Link;internal TaskCompletionSource<bool> Done;internal long Start;internal bool Closing;internal long ClosedAt; }

        // Diagnostic state, carried over from the 1.3 client.
        readonly Dictionary<string,Sample> current=new Dictionary<string,Sample>();
        readonly Dictionary<string,Rating> profiles=new Dictionary<string,Rating>();
        readonly Dictionary<string,string> profileErrors=new Dictionary<string,string>();
        readonly HashSet<string> scoring=new HashSet<string>(),pending=new HashSet<string>();
        readonly Dictionary<string,CityResult> ping=new Dictionary<string,CityResult>();
        CancellationTokenSource scanToken,life=new CancellationTokenSource(),cityToken;
        bool scanning,pinging,closed,manualChoice,stoppedRun;
        string cityMode="",cityTarget="",started="",pingStarted="",selectedIp,finishedAt="";
        string cityStatus="从本机向五座城市测点各发出 3 次 ICMP 与 TCP 443 探测。";
        string[] ranges=new string[0];
        int family=4;

        // Interface state.
        Theme theme;
        Bitmap scene;bool resizing;
        // Decorative clock: advances only while frames are running, so an idle window stays still.
        float drift;long lastFrame;
        Bitmap dialHalo,dialCaustic,burst,spark,sparkViolet;string dialKey="";
        PillGlow startGlow;
        readonly Motion motion=new Motion();
        readonly System.Windows.Forms.Timer frames=new System.Windows.Forms.Timer{Interval=16};
        readonly List<Hot> hots=new List<Hot>();
        readonly ToolTip tips=new ToolTip{InitialDelay=350,ReshowDelay=100,AutoPopDelay=8000};
        readonly TextBox policy=new TextBox{BorderStyle=BorderStyle.None,Visible=false};
        readonly Dictionary<string,string> seen=new Dictionary<string,string>();
        readonly List<Ping> pings=new List<Ping>();
        readonly float[] scroll=new float[4];
        int page;string tab="ip";
        string hover,pressed,focus,tipShown;bool keyboard;
        float offsetY,maxScroll;bool clipHots,ticking;
        long pageShownAt,enteredAt,completedAt=-100000,themeAt=-100000,ipAt=-100000,landedAt=-100000;
        string shownIp="";
        string toastText="";long toastAt=-100000;bool toastSticky;
        Dialog dialog;
        Bitmap themeShot;PointF themeOrigin;
        bool logoHidden;
        RectangleF logoRect,viewRect;
        readonly Random noise=new Random();

        static float D(float v){return Gfx.D(v);}
        string Selected{get{var list=ExitList();return selectedIp!=null&&list.Contains(selectedIp)?selectedIp:list.FirstOrDefault();}}

        internal Desktop(bool splash){
            float dpi=96;
            try{using(var screen=Graphics.FromHwnd(IntPtr.Zero))dpi=screen.DpiX;}catch(Exception){}
            Gfx.Init(dpi);
            theme=SystemDark()?Theme.Night():Theme.Light();
            logoHidden=splash;
            Text="NetScope · 网络体检";AccessibleName="NetScope 网络体检";AutoScaleMode=AutoScaleMode.None;Font=Gfx.Ui(13);KeyPreview=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            DoubleBuffered=true;BackColor=theme.Mist;
            try{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch(Exception){}
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            var size=new Size((int)Math.Min(D(1180),area.Width*.94f),(int)Math.Min(D(790),area.Height*.94f));
            StartPosition=FormStartPosition.Manual;ClientSize=size;
            Location=new Point(area.X+(area.Width-Width)/2,area.Y+(area.Height-Height)/2);
            MinimumSize=new Size((int)Math.Min(D(960),area.Width),(int)Math.Min(D(660),area.Height));
            policy.Font=Gfx.Code(13);StylePolicy();Controls.Add(policy);
            policy.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;ApplyPolicy();}};
            frames.Tick+=(s,e)=>Invalidate();
            ResizeBegin+=(s,e)=>resizing=true;
            ResizeEnd+=(s,e)=>{resizing=false;Invalidate();};
            FormClosing+=(s,e)=>{closed=true;life.Cancel();if(scanToken!=null)scanToken.Cancel();if(cityToken!=null)cityToken.Cancel();frames.Stop();};
            pageShownAt=enteredAt=motion.Now;
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Chrome();}
        protected override void Dispose(bool disposing){
            if(disposing){frames.Dispose();tips.Dispose();if(scene!=null)scene.Dispose();if(themeShot!=null)themeShot.Dispose();DropDial();if(startGlow!=null)startGlow.Dispose();}
            base.Dispose(disposing);
        }
        internal static bool SystemDark(){
            try{
                using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")){
                    var value=key==null?null:key.GetValue("AppsUseLightTheme");
                    return value is int&&(int)value==0;
                }
            }catch(Exception){return false;}
        }
        // Tint the system title bar to the theme where Windows allows it.
        void Chrome(){
            if(Gfx.Mono||!IsHandleCreated)return;
            try{
                int dark=theme.Dark?1:0,caption=ColorTranslator.ToWin32(theme.Mist),text=ColorTranslator.ToWin32(theme.Ink);
                DwmSetWindowAttribute(Handle,20,ref dark,4);DwmSetWindowAttribute(Handle,35,ref caption,4);DwmSetWindowAttribute(Handle,36,ref text,4);
            }catch(Exception){}
        }
        void StylePolicy(){policy.BackColor=theme.Field;policy.ForeColor=theme.Ink;}
        // The logo slot is fixed by the layout, so the splash can aim for it before the first paint.
        static RectangleF LogoRect(){return new RectangleF(D(113),D(14)+(D(60)-D(34))/2,D(34),D(34));}
        internal RectangleF LogoScreenRect(){
            var r=LogoRect();var p=PointToScreen(new Point((int)r.X,(int)r.Y));
            return new RectangleF(p.X,p.Y,r.Width,r.Height);
        }
        internal void Entered(){pageShownAt=enteredAt=motion.Now;Invalidate();}
        internal void Landed(){logoHidden=false;landedAt=motion.Now;Invalidate();}

        // ---------- Painting ----------
        Color T(Color c){
            if(Gfx.Opacity>=.999f)return c;
            var surface=Gfx.Mix(theme.Mist,theme.Dark?Color.FromArgb(20,35,31):Color.White,.56f);
            return Gfx.Over(c,surface);
        }
        void Say(Graphics g,string s,Font f,Color c,RectangleF r,TextFormatFlags flags=TextFormatFlags.Left|TextFormatFlags.Top|TextFormatFlags.WordBreak){Gfx.Text(g,s,f,T(c),r,flags);}
        void One(Graphics g,string s,Font f,Color c,float x,float y,float w,bool right=false,bool center=false){Gfx.Line(g,s,f,T(c),x,y,w,right,center);}
        void AddHot(RectangleF r,string id,Action click,bool focusable=true,string tip=null,Action dbl=null){
            var box=new RectangleF(r.X,r.Y+offsetY,r.Width,r.Height);
            // Content scrolled under the top bar must not catch clicks meant for the bar.
            if(clipHots){box=RectangleF.Intersect(box,viewRect);if(box.Height<2||box.Width<2)return;}
            hots.Add(new Hot{R=box,Id=id,Click=click,Focusable=focusable,Tip=tip,Double=dbl});
        }
        float Hover(string id){return motion.Get("hover."+id,hover==id||(keyboard&&focus==id)?1:0,170);}

        protected override void OnPaint(PaintEventArgs e){PaintFrame(e.Graphics);}
        internal void PaintFrame(Graphics g){
            motion.Busy=false;ticking=false;hots.Clear();Gfx.Opacity=1;offsetY=0;
            Gfx.Quality(g);
            var size=ClientSize;
            if(size.Width<10||size.Height<10)return;
            var want=new Size(Math.Max(1,(int)(size.Width*1.12f)),Math.Max(1,(int)(size.Height*1.12f)));
            if(scene==null||(scene.Size!=want&&!resizing)){if(scene!=null)scene.Dispose();scene=Gfx.Scene(size,theme);}
            long tick=motion.Now;
            if(frames.Enabled&&!Gfx.Calm)drift+=Math.Min(60,tick-lastFrame);
            lastFrame=tick;
            if(scene.Size==want){
                // The aurora is larger than the window and wanders slowly inside it.
                float mx=(scene.Width-size.Width)/2f,my=(scene.Height-size.Height)/2f;
                float ox=mx+(float)Math.Sin(drift/9000.0)*mx*.9f,oy=my+(float)Math.Cos(drift/12500.0)*my*.9f;
                g.DrawImageUnscaled(scene,-(int)ox,-(int)oy);
            }else g.DrawImage(scene,new Rectangle(Point.Empty,size));
            float W=size.Width,H=size.Height;
            var top=new RectangleF(D(100),D(14),W-D(120),D(60));
            viewRect=new RectangleF(D(80),top.Bottom+D(6),W-D(80),H-top.Bottom-D(6));
            float chrome=Gfx.Ease(Math.Min(1,(motion.Now-enteredAt)/420f));
            if(chrome<1)motion.Busy=true;
            float y=-scroll[page];
            policyRect=RectangleF.Empty;
            var st=g.Save();
            g.SetClip(viewRect);g.TranslateTransform(0,y);offsetY=y;clipHots=true;
            float bottom=DrawPage(g,new RectangleF(D(100),viewRect.Y+D(12),W-D(120),0));
            g.Restore(st);offsetY=0;clipHots=false;Gfx.Opacity=1;
            maxScroll=Math.Max(0,bottom-viewRect.Bottom+D(22));
            scroll[page]=Math.Min(scroll[page],maxScroll);
            Gfx.Opacity=chrome;
            DrawTopbar(g,top);
            DrawRail(g,new RectangleF(D(16),top.Bottom+D(10),D(64),H-top.Bottom-D(30)));
            Gfx.Opacity=1;
            DrawScrollbar(g);
            PlacePolicy();
            DrawToast(g);
            DrawDialog(g);
            DrawThemeShot(g);
            // Transitions run at 60 fps; steady effects such as the radar sweep need only 30.
            bool live=scanning||pinging||scoring.Count>0||motion.Busy||ticking||pings.Count>0||motion.Now-completedAt<1600||
                (toastText!=""&&!toastSticky&&motion.Now-toastAt<4300)||logoHidden;
            frames.Interval=motion.Busy||pings.Count>0||motion.Now-completedAt<1600?16:33;
            if(live)frames.Start();else frames.Stop();
        }

        float Appear(int index){
            if(Gfx.Calm)return 1;
            long since=motion.Now-pageShownAt-60-index*70;
            if(since<0){motion.Busy=true;return 0;}
            float p=Math.Min(1,since/520f);if(p<1)motion.Busy=true;
            return Gfx.Ease(p);
        }
        float Card(Graphics g,int index,RectangleF r,float radius,Action<RectangleF> body,bool strong=false){
            float a=Appear(index);
            if(a<=0.001f)return r.Bottom;
            var st=g.Save();float dy=(1-a)*D(18);g.TranslateTransform(0,dy);
            float keep=offsetY;offsetY+=dy;Gfx.Opacity=a;
            Gfx.Glass(g,r,radius,theme,strong);
            body(r);
            Gfx.Opacity=1;offsetY=keep;g.Restore(st);
            return r.Bottom;
        }

        void DrawTopbar(Graphics g,RectangleF r){
            Gfx.Glass(g,r,r.Height/2,theme,false,.8f);
            logoRect=LogoRect();
            if(!logoHidden){
                float land=motion.Now-landedAt<700?(float)Math.Sin(Math.PI*(motion.Now-landedAt)/700f):0;
                if(land>0)motion.Busy=true;
                var box=RectangleF.Inflate(logoRect,land*D(3),land*D(3));
                if(land>0)Gfx.Fill(g,RectangleF.Inflate(box,D(5),D(5)),D(14),Color.FromArgb((int)(land*70),theme.Signal));
                Splash.DrawTile(g,box,1,0,Gfx.Opacity,1);
            }
            float x=logoRect.Right+D(11);
            One(g,"NetScope",Gfx.Num(19),theme.Ink,x,r.Y+D(17),D(120));
            float nameW=Gfx.Measure("NetScope",Gfx.Num(19)).Width;
            using(var pen=new Pen(Gfx.Fade(theme.HairStrong,1),1))g.DrawLine(pen,x+nameW+D(11),r.Y+D(21),x+nameW+D(11),r.Bottom-D(21));
            One(g,"网络体检",Gfx.Ui(13),theme.Muted,x+nameW+D(22),r.Y+D(20),D(80));
            // Right side: appearance switch and export.
            float right=r.Right-D(12);
            var export=new RectangleF(right-D(40),r.Y+D(10),D(40),D(40));
            IconButton(g,export,"export","download",current.Count>0||ping.Count>0,Export,"导出报告（Ctrl+S）");
            var seg=new RectangleF(export.X-D(10)-D(156),r.Y+D(11),D(156),D(38));
            Segmented(g,seg,"theme",new[]{"浅色","深色"},new[]{"sun","moon"},theme.Dark?1:0,i=>{if((i==1)!=theme.Dark)ToggleTheme(seg);},true);
            // Centre: live status capsule.
            float left=x+nameW+D(96),capRight=seg.X-D(16),capW=Math.Min(D(430),capRight-left);
            if(capW>D(150)){
                var cap=new RectangleF(left+(capRight-left-capW)/2,r.Y+D(10),capW,D(40));
                Gfx.Well(g,cap,cap.Height/2,theme);
                Orb(g,new RectangleF(cap.X+D(7),cap.Y+D(7),D(26),D(26)));
                One(g,StageText(),Gfx.Ui(13),theme.InkSoft,cap.X+D(42),cap.Y+D(11),cap.Width-D(56));
                float done=Catalog.Sites.Count(s=>current.ContainsKey(s.Key)),total=Catalog.Sites.Length;
                float prog=motion.Get("capsule.progress",scanning||current.Count>0?done/total:0,500);
                if(prog>0){
                    var line=new RectangleF(cap.X+D(18),cap.Bottom-D(2.5f),(cap.Width-D(36))*prog,D(2));
                    using(var b=new LinearGradientBrush(new RectangleF(line.X-1,line.Y,Math.Max(2,line.Width+2),line.Height),Gfx.Fade(theme.SignalGlow,1),Gfx.Fade(theme.Signal,1),0f))g.FillRectangle(b,line);
                }
            }
        }
        string StageText(){
            if(scanning)return "正在检测 · "+Catalog.Sites.Count(s=>current.ContainsKey(s.Key))+" / "+Catalog.Sites.Length;
            if(scoring.Count>0)return "正在分析出口 "+scoring.First();
            if(pinging)return cityMode=="remote"?"城市探针正在回测 "+cityTarget:"正在测量本机到城市的延迟";
            if(started=="")return "就绪 · 点「开始体检」检查当前网络";
            return (stoppedRun?"体检已停止":"体检完成")+" · "+finishedAt;
        }
        void Orb(Graphics g,RectangleF r){
            string mode=scanning||scoring.Count>0||pinging?"run":started==""?"idle":current.Values.Any(v=>v.Status=="fail")?"warn":"done";
            float spin=mode=="run"?motion.Seconds*160f:210f;
            using(var path=new GraphicsPath()){
                path.AddEllipse(r);
                Color[] colors=mode=="done"?new[]{theme.SignalGlow,theme.Signal,theme.SignalGlow}:mode=="warn"?new[]{Color.FromArgb(245,197,110),theme.Amber,Color.FromArgb(245,197,110)}:
                    new[]{Color.FromArgb(123,230,190),Color.FromArgb(90,169,240),Color.FromArgb(185,164,245),Color.FromArgb(243,179,143)};
                using(var b=new LinearGradientBrush(r,colors[0],colors[colors.Length-1],spin)){
                    var blend=new ColorBlend(colors.Length);blend.Colors=colors.Select(c=>Gfx.Fade(mode=="idle"?Gfx.Mix(c,Color.FromArgb(205,214,210),.55f):c,1)).ToArray();
                    blend.Positions=Enumerable.Range(0,colors.Length).Select(i=>i/(float)(colors.Length-1)).ToArray();b.InterpolationColors=blend;
                    g.FillPath(b,path);
                }
            }
            float breathe=mode=="run"?.78f+.22f*(float)Math.Sin(motion.Seconds*5.5):1f;
            var inner=RectangleF.Inflate(r,-r.Width*.2f*breathe+r.Width*.04f,-r.Height*.2f*breathe+r.Height*.04f);
            using(var path=new GraphicsPath()){
                path.AddEllipse(inner);
                using(var b=new PathGradientBrush(path)){b.CenterPoint=new PointF(inner.X+inner.Width*.35f,inner.Y+inner.Height*.3f);
                    b.CenterColor=Gfx.Fade(Color.FromArgb(235,255,255,255),1);b.SurroundColors=new[]{Gfx.Fade(Color.FromArgb(40,255,255,255),1)};g.FillPath(b,path);}
            }
        }
        void DrawRail(Graphics g,RectangleF area){
            float h=D(10)+Pages.Length*D(50)+D(6);
            var r=new RectangleF(area.X,area.Y+(area.Height-h)/2,area.Width,h);
            Gfx.Glass(g,r,D(30),theme,false,.8f);
            float glow=motion.Get("rail.glow",r.Y+D(8)+page*D(50),520,null,true);
            var gb=new RectangleF(r.X+D(9),glow,D(46),D(46));
            Gfx.Fill(g,gb,D(17),theme.GlassStrong);Gfx.Stroke(g,gb,D(17),theme.Hair);
            for(int i=0;i<Pages.Length;i++){
                int index=i;
                var b=new RectangleF(r.X+D(9),r.Y+D(8)+i*D(50),D(46),D(46));
                float hv=Hover("rail"+i);
                Color c=Gfx.Mix(i==page?theme.Pine:theme.Muted,theme.Ink,i==page?0:hv*.8f);
                Icons.Draw(g,PageIcons[i],new RectangleF(b.X+D(13),b.Y+D(13),D(20),D(20)),c,1.8f);
                AddHot(b,"rail"+i,()=>Go(index),true,Pages[i]+"（Ctrl+"+(i+1)+"）");
            }
        }
        void DrawScrollbar(Graphics g){
            if(maxScroll<=1)return;
            float vis=motion.Get("scrollbar",hover=="scrollbar"||motion.Now-lastScroll<900?1:.0f,300);
            if(vis<.02f)return;
            float trackH=viewRect.Height-D(24),thumbH=Math.Max(D(40),trackH*viewRect.Height/(viewRect.Height+maxScroll));
            float yy=viewRect.Y+D(12)+(trackH-thumbH)*scroll[page]/maxScroll;
            Gfx.Fill(g,new RectangleF(ClientSize.Width-D(10),yy,D(5),thumbH),D(3),Color.FromArgb((int)(vis*120),theme.Muted));
        }
        long lastScroll=-100000;

        float DrawPage(Graphics g,RectangleF area){
            switch(page){
                case 1:return ScorePage(g,area);
                case 2:return CityPage(g,area);
                case 3:return ChecksPage(g,area);
                default:return Overview(g,area);
            }
        }

        // ---------- Overview ----------
        float Overview(Graphics g,RectangleF a){
            float heroH=Math.Max(D(352),Math.Min(D(400),viewRect.Height*.5f));
            var hero=new RectangleF(a.X,a.Y,a.Width,heroH);
            Card(g,0,hero,D(34),r=>Hero(g,r),false);
            float y=hero.Bottom+D(16),gap=D(16),w=(a.Width-gap*2)/3;
            string[][] tiles={new[]{"dns","DNS 解析器","globe"},new[]{"tcp","TCP 连通","link"},new[]{"udp","UDP 回包","wave"}};
            for(int i=0;i<3;i++){
                var tile=tiles[i];var box=new RectangleF(a.X+i*(w+gap),y,w,D(140));
                Card(g,1+i,box,D(26),r=>Metric(g,r,tile[0],tile[1],tile[2]));
            }
            y+=D(140)+D(16);
            float pw=(a.Width-gap)/2;
            var platforms=new[]{new[]{"site-x","X","https://x.com/"},new[]{"site-tiktok","TikTok","https://www.tiktok.com/"}};
            float ph=D(150);
            for(int i=0;i<2;i++){
                var p=platforms[i];var box=new RectangleF(a.X+i*(pw+gap),y,pw,ph);
                Card(g,4+i,box,D(26),r=>PlatformCard(g,r,p[0],p[1],p[2]));
            }
            return y+ph;
        }
        void Hero(Graphics g,RectangleF r){
            float pad=D(40),dial=Math.Min(r.Height-D(64),Math.Min(D(300),r.Width*.36f));
            float copyW=r.Width-pad*2-dial-D(40);
            Say(g,"检查你的网络出口",Gfx.Ui(34,true),theme.Ink,new RectangleF(r.X+pad,r.Y+D(34),copyW,D(50)),TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            Say(g,"对照多个站点看到的公网 IP，并核对 DNS 解析器、TCP 与 TLS、UDP 回包和常用平台入口。",Gfx.Ui(13.5f),theme.Muted,new RectangleF(r.X+pad,r.Y+D(90),Math.Min(copyW,D(470)),D(44)));
            var well=new RectangleF(r.X+pad,r.Y+D(146),copyW,D(104));
            Gfx.Well(g,well,D(22),theme);
            One(g,"公网出口 IP",Gfx.Ui(12.5f,true),theme.Muted,well.X+D(20),well.Y+D(16),well.Width-D(40));
            string ip=Selected;
            if((ip??"")!=shownIp){shownIp=ip??"";ipAt=motion.Now;}
            string shown=ip==null?(scanning?"正在查询…":"—"):Decode(ip);
            var ipFont=ip!=null&&ip.Contains(":")?Gfx.Code(21,true):Gfx.Code(32,true);
            One(g,shown,ipFont,ip==null?theme.Faint:theme.Ink,well.X+D(18),well.Y+D(38),well.Width-D(36));
            One(g,ExitNote(ip),Gfx.Ui(12.5f),theme.Muted,well.X+D(20),well.Bottom-D(28),well.Width-D(40));
            float bx=r.X+pad,by=well.Bottom+D(22);
            var start=new RectangleF(bx,by,Gfx.Measure(started==""?"开始体检":"重新体检",Gfx.Ui(15,true)).Width+D(74),D(50));
            Button(g,start,"start",scanning?"正在检测":started==""?"开始体检":"重新体检","play",true,!scanning,()=>Run(false),"开始一轮检测（Ctrl+R）");
            bx=start.Right+D(12);
            if(scanning){var stop=new RectangleF(bx,by+D(4),D(118),D(42));Button(g,stop,"stop","停止体检","stop",false,true,()=>{if(scanToken!=null)scanToken.Cancel();});bx=stop.Right+D(10);}
            if(!scanning&&RetryAvailable()){var retry=new RectangleF(bx,by+D(4),D(156),D(42));Button(g,retry,"retry","重试未取得的 IP","retry",false,true,()=>Run(true));}
            var box=new RectangleF(r.Right-pad-dial,r.Y+(r.Height-dial)/2-D(10),dial,dial);
            Dial(g,box);
            var legend=new[]{new[]{"ok","通过"},new[]{"partial","部分通过"},new[]{"fail","未通过"},new[]{"unknown","未确认"}};
            float lw=legend.Sum(l=>Gfx.Measure(l[1],Gfx.Ui(11.5f)).Width+D(28)),lx=box.X+box.Width/2-lw/2,ly=Math.Min(r.Bottom-D(24),box.Bottom+D(4));
            foreach(var l in legend){
                Gfx.Fill(g,new RectangleF(lx,ly+D(4),D(9),D(9)),D(5),theme.Status(l[0]));
                One(g,l[1],Gfx.Ui(11.5f),theme.Muted,lx+D(14),ly,D(80));
                lx+=Gfx.Measure(l[1],Gfx.Ui(11.5f)).Width+D(28);
            }
        }
        string Decode(string ip){
            float t=(motion.Now-ipAt)/620f;
            if(t>=1||ip.Length>45||Gfx.Calm)return ip;
            motion.Busy=true;
            int locked=(int)(t*t*ip.Length);var sb=new StringBuilder();
            for(int i=0;i<ip.Length;i++){char c=ip[i];sb.Append(i<locked||c=='.'||c==':'?c:"0123456789abcdef"[noise.Next(Char.IsDigit(c)?10:16)]);}
            return sb.ToString();
        }
        string ExitNote(string ip){
            if(ip==null)return scanning?"正在向多个站点查询":started==""?"开始体检后显示各站点确认的地址":"本轮各路径均未取得公网 IP";
            var keys=Catalog.Sites.Where(s=>current.ContainsKey(s.Key)&&current[s.Key].IPs.Contains(ip)).ToArray();
            int https=keys.Count(s=>s.Group=="ip"),udp=keys.Count(s=>s.Group=="udp");
            return (ip.Contains(":")?"IPv6":"IPv4")+" · "+(https>0?https+" 个 HTTPS 站点观察到此地址":"仅由 UDP 站点观察到")+(udp>0&&https>0?"，UDP 也一致":"");
        }
        bool RetryAvailable(){return Catalog.Sites.Any(s=>s.Group=="ip"&&current.ContainsKey(s.Key)&&current[s.Key].IPs.Length==0);}
        string StatusOf(Site s){
            Sample sample;
            if(current.TryGetValue(s.Key,out sample))return sample.Status;
            return pending.Contains(s.Key)?"working":"idle";
        }
        void Dial(Graphics g,RectangleF box){
            float cx=box.X+box.Width/2,cy=box.Y+box.Height/2,R=box.Width*.38f,stroke=box.Width*.03f;
            float lens=R*.82f;
            DialHalo(g,cx,cy,box.Width);
            for(int i=4;i>=1;i--){float k=i/4f;Gfx.Fill(g,new RectangleF(cx-lens-k*D(14),cy-lens-k*D(8)+D(10),2*lens+k*D(28),2*lens+k*D(26)),lens+k*D(14),Color.FromArgb((int)((1-k)*(1-k)*(theme.Dark?60:26)),theme.Shade));}
            using(var path=new GraphicsPath()){
                path.AddEllipse(cx-lens,cy-lens,lens*2,lens*2);
                using(var b=new PathGradientBrush(path)){
                    b.CenterPoint=new PointF(cx,cy-lens*.4f);
                    b.CenterColor=Gfx.Fade(theme.Dark?Color.FromArgb(160,60,92,84):Color.FromArgb(245,255,255,255),1);
                    b.SurroundColors=new[]{Gfx.Fade(theme.Dark?Color.FromArgb(90,18,32,28):Color.FromArgb(120,255,255,255),1)};g.FillPath(b,path);
                }
            }
            Caustic(g,cx,cy,lens);
            using(var pen=new Pen(Gfx.Fade(theme.Hair,1),1))g.DrawEllipse(pen,cx-lens,cy-lens,lens*2,lens*2);
            using(var minor=new Pen(Gfx.Fade(theme.HairStrong,1),1))using(var major=new Pen(Gfx.Fade(theme.HairStrong,1),1.6f))
                for(int d=0;d<360;d+=6){
                    double ang=(d-90)*Math.PI/180;float r0=lens+(d%30==0?D(2):D(5)),r1=lens+D(9);
                    g.DrawLine(d%30==0?major:minor,cx+(float)Math.Cos(ang)*r0,cy+(float)Math.Sin(ang)*r0,cx+(float)Math.Cos(ang)*r1,cy+(float)Math.Sin(ang)*r1);
                }
            if(scanning){
                ticking=true;
                float spin=motion.Seconds*140f%360;
                using(var outer=new GraphicsPath())using(var inner=new GraphicsPath()){
                    outer.AddEllipse(cx-R+stroke*1.2f,cy-R+stroke*1.2f,(R-stroke*1.2f)*2,(R-stroke*1.2f)*2);inner.AddEllipse(cx-lens,cy-lens,lens*2,lens*2);
                    var st=g.Save();
                    using(var ring=new Region(outer)){ring.Exclude(inner);g.SetClip(ring,CombineMode.Intersect);}
                    for(int i=0;i<24;i++){
                        using(var b=new SolidBrush(Gfx.Fade(Color.FromArgb((int)(i/24f*i/24f*90),theme.Signal),1)))
                            g.FillPie(b,cx-R,cy-R,R*2,R*2,spin+i*3.5f-90,3.6f);
                    }
                    g.Restore(st);
                }
            }
            var groups=Groups.Select(gr=>new{Id=gr[0],Label=gr[1],Items=Catalog.Sites.Where(s=>s.Group==gr[0]).ToArray()}).Where(gr=>gr.Items.Length>0).ToArray();
            int total=groups.Sum(gr=>gr.Items.Length);
            float cap=(float)(stroke/2/R*180/Math.PI),gap=4.6f,groupGap=13f;
            float span=(360-groups.Length*groupGap-(total-groups.Length)*gap)/total,angle=groupGap/2;
            int order=0;
            foreach(var gr in groups){
                float first=angle;
                for(int i=0;i<gr.Items.Length;i++){
                    var site=gr.Items[i];string status=StatusOf(site);
                    string before;seen.TryGetValue(site.Key,out before);
                    if(before=="working"&&status!="working"&&status!="idle")pings.Add(new Ping{Key=site.Key,Status=status,Start=motion.Now});
                    seen[site.Key]=status;
                    Color c=status=="ok"?Gfx.Mix(theme.SignalGlow,theme.Signal,order/(float)Math.Max(1,total-1)):theme.Status(status);
                    c=motion.Tint("seg."+site.Key,c,520);
                    float alpha=status=="working"?.35f+.5f*(float)(.5+.5*Math.Sin(motion.Seconds*5-order*.55)):status=="unknown"||status=="skipped"?.75f:1;
                    float hv=Hover("seg."+site.Key);
                    float wave=0;
                    if(status=="ok"&&!Gfx.Calm){
                        float wt=(motion.Now-completedAt-order*45)/900f;
                        if(wt>0&&wt<1){wave=wt<.35f?wt/.35f:1-(wt-.35f)/.65f;motion.Busy=true;}
                    }
                    if(wave>0)c=Gfx.Mix(c,theme.SignalGlow,wave*.6f);
                    using(var pen=new Pen(Gfx.Fade(c,Math.Min(1,alpha+wave)),stroke+hv*D(3)+wave*stroke*.6f){StartCap=LineCap.Round,EndCap=LineCap.Round})
                        g.DrawArc(pen,cx-R,cy-R,R*2,R*2,angle+cap-90,Math.Max(.5f,span-cap*2));
                    double mid=(angle+span/2-90)*Math.PI/180;
                    var hit=new RectangleF(cx+(float)Math.Cos(mid)*R-D(12),cy+(float)Math.Sin(mid)*R-D(12),D(24),D(24));
                    var siteRef=site;
                    AddHot(hit,"seg."+site.Key,()=>{tab=siteRef.Group;Go(3);},false,site.Name+"（"+site.Path+"）："+(Labels.ContainsKey(status)?Labels[status]:status));
                    foreach(var burst in pings.Where(q=>q.Key==site.Key)){
                        float pt=(motion.Now-burst.Start)/950f;if(pt>=1)continue;
                        float pr=D(7)*(0.5f+2.9f*Gfx.Ease(pt));
                        using(var pen=new Pen(Gfx.Fade(Color.FromArgb((int)((1-pt)*240),theme.Status(burst.Status)),1),D(2)))
                            g.DrawEllipse(pen,cx+(float)Math.Cos(mid)*R-pr,cy+(float)Math.Sin(mid)*R-pr,pr*2,pr*2);
                    }
                    angle+=span+(i<gr.Items.Length-1?gap:0);order++;
                }
                double lm=((first+angle)/2-90)*Math.PI/180;float lr=R+D(24);
                var lf=Gfx.Ui(11,true);var ls=Gfx.Measure(gr.Label,lf);
                One(g,gr.Label,lf,theme.Muted,cx+(float)Math.Cos(lm)*lr-ls.Width/2-D(2),cy+(float)Math.Sin(lm)*lr-ls.Height/2,ls.Width+D(6));
                angle+=groupGap;
            }
            pings.RemoveAll(q=>motion.Now-q.Start>1000);
            Orbits(g,cx,cy,R);
            DialBurst(g,cx,cy,box.Width*.36f);
            float orbit=(motion.Now-completedAt)/1500f;
            if(orbit>=0&&orbit<1){
                float sweep=Math.Min(1,orbit/.6f)*360,fade=orbit<.6f?1:1-(orbit-.6f)/.4f;
                using(var pen=new Pen(Gfx.Fade(Color.FromArgb((int)(fade*230),theme.SignalGlow),1),D(2.5f)){StartCap=LineCap.Round,EndCap=LineCap.Round})
                    if(sweep>1)g.DrawArc(pen,cx-R-D(9),cy-R-D(9),(R+D(9))*2,(R+D(9))*2,-90,sweep);
            }
            int done=Catalog.Sites.Count(s=>current.ContainsKey(s.Key));
            float shownDone=motion.Get("dial.count",done,600);
            string count=(int)Math.Round(shownDone)+" / "+Catalog.Sites.Length;
            var cf=Gfx.Num(Math.Max(22,lens/D(1)*.36f));
            var cs=Gfx.Measure(count,cf);
            One(g,count,cf,theme.Ink,cx-cs.Width/2-D(4),cy-cs.Height*.72f,cs.Width+D(8));
            string state=scanning?"检测中":scoring.Count>0?"分析出口":started==""?"待开始":stoppedRun?"已停止":"已完成";
            var sf=Gfx.Ui(12.5f,true);var ss=Gfx.Measure(state,sf);
            One(g,state,sf,theme.Muted,cx-ss.Width/2-D(3),cy+cs.Height*.38f,ss.Width+D(6));
        }
        void DropDial(){
            foreach(var b in new[]{dialHalo,dialCaustic,burst,spark,sparkViolet})if(b!=null)b.Dispose();
            dialHalo=dialCaustic=burst=spark=sparkViolet=null;dialKey="";
        }
        // Bitmaps for the dial's glow are rendered once per size and theme.
        void DialArt(float size){
            string key=(int)size+"|"+theme.Dark;
            if(key==dialKey&&dialHalo!=null)return;
            DropDial();dialKey=key;
            int hs=(int)Math.Ceiling(size*1.1f);
            dialHalo=Gfx.Halo(hs,Theme.Cool,.8f,.14f,theme.Dark?.95f:.85f);
            dialCaustic=Gfx.Caustic((int)Math.Ceiling(size*.62f),theme.Dark?.4f:1f);
            burst=Gfx.Burst((int)Math.Ceiling(size*.8f),Color.FromArgb(124,242,195),Color.FromArgb(56,189,248));
            spark=Gfx.Sprite((int)D(44),Color.FromArgb(63,214,155),1);
            sparkViolet=Gfx.Sprite((int)D(36),Color.FromArgb(167,139,250),1);
        }
        static void Image(Graphics g,Bitmap bmp,RectangleF at,float alpha){
            alpha*=Gfx.Opacity;
            if(bmp==null||alpha<=0.01f)return;
            using(var attrs=new System.Drawing.Imaging.ImageAttributes()){
                attrs.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix{Matrix33=Math.Min(1,alpha)});
                g.DrawImage(bmp,new Rectangle((int)Math.Round(at.X),(int)Math.Round(at.Y),(int)Math.Round(at.Width),(int)Math.Round(at.Height)),0,0,bmp.Width,bmp.Height,GraphicsUnit.Pixel,attrs);
            }
        }
        // A soft aurora ring behind the dial. It turns slowly while the window is animating and brightens during a run.
        void DialHalo(Graphics g,float cx,float cy,float size){
            DialArt(size);
            float strength=motion.Get("dial.halo",scanning?1:0,900);
            float alpha=(theme.Dark?.5f:.42f)+strength*(theme.Dark?.45f:.4f);
            int hs=dialHalo.Width;
            var st=g.Save();
            g.TranslateTransform(cx,cy);g.RotateTransform(drift/16000f*360f%360f);
            Image(g,dialHalo,new RectangleF(-hs/2f,-hs/2f,hs,hs),alpha);
            g.Restore(st);
        }
        void Caustic(Graphics g,float cx,float cy,float lens){
            var st=g.Save();
            g.TranslateTransform(cx,cy);g.RotateTransform(drift/22000f*360f%360f);
            Image(g,dialCaustic,new RectangleF(-lens,-lens,lens*2,lens*2),.85f);
            g.Restore(st);
        }
        // Two pairs of sparks circle the dial while a run is in progress.
        void Orbits(Graphics g,float cx,float cy,float R){
            float show=motion.Get("dial.orbits",scanning&&!Gfx.Calm?1:0,700);
            if(show<=0.01f)return;
            if(scanning)ticking=true;
            float sec=drift/1000f;
            var rings=new[]{new{Radius=R,Turn=sec/2.8f},new{Radius=R*1.1f,Turn=-sec/4.6f}};
            foreach(var ring in rings){
                for(int k=0;k<2;k++){
                    double a=(ring.Turn+k*.5f)*2*Math.PI-Math.PI/2;
                    float px=cx+(float)Math.Cos(a)*ring.Radius,py=cy+(float)Math.Sin(a)*ring.Radius;
                    bool big=k==0;var glow=big?spark:sparkViolet;
                    // A short tail trails the larger spark.
                    if(big){
                        float dir=ring.Turn>=0?-1:1,deg=(float)(a*180/Math.PI);
                        for(int j=0;j<10;j++){
                            float fade=1-j/10f;
                            using(var pen=new Pen(Gfx.Fade(Color.FromArgb((int)(170*fade*fade*show),196,255,232),1),D(3.2f)*fade+D(.6f)))
                                g.DrawArc(pen,cx-ring.Radius,cy-ring.Radius,ring.Radius*2,ring.Radius*2,deg+dir*(j*2.2f),dir*2.6f);
                        }
                    }
                    float gr=glow.Width/2f;
                    Image(g,glow,new RectangleF(px-gr,py-gr,gr*2,gr*2),show*(theme.Dark?1:.85f));
                    float core=big?D(3.5f):D(2.5f);
                    using(var brush=new SolidBrush(Gfx.Fade(Color.FromArgb((int)(255*show),255,255,255),1)))g.FillEllipse(brush,px-core,py-core,core*2,core*2);
                }
            }
        }
        // When a run completes, light spreads out from the centre of the dial.
        void DialBurst(Graphics g,float cx,float cy,float radius){
            float t=(motion.Now-completedAt)/1500f;
            if(t<0||t>=1||Gfx.Calm)return;
            motion.Busy=true;
            float e=1-(float)Math.Pow(1-t,3);
            float scale=.55f+1.3f*e,alpha=t<.22f?t/.22f:1-(t-.22f)/.78f;
            float r=radius*scale/.7f;
            Image(g,burst,new RectangleF(cx-r,cy-r,r*2,r*2),alpha*(theme.Dark?1:.9f));
        }
        void Metric(Graphics g,RectangleF r,string group,string title,string icon){
            var chip=new RectangleF(r.X+D(20),r.Y+D(20),D(32),D(32));
            Gfx.Fill(g,chip,D(11),theme.OkBg);
            Icons.Draw(g,icon,new RectangleF(chip.X+D(7),chip.Y+D(7),D(18),D(18)),theme.Pine,1.7f);
            One(g,title,Gfx.Ui(13,true),theme.InkSoft,chip.Right+D(10),chip.Y+D(7),r.Width-D(140));
            var sites=Catalog.Sites.Where(s=>s.Group==group).ToArray();
            float dx=r.Right-D(22)-sites.Length*D(16);
            foreach(var s in sites){
                string status=StatusOf(s);
                float pulse=status=="working"?.45f+.4f*(float)Math.Sin(motion.Seconds*6):1;
                Gfx.Fill(g,new RectangleF(dx,r.Y+D(31),D(10),D(10)),D(5),Gfx.Fade(motion.Tint("dot."+s.Key,status=="idle"?theme.Track:theme.Status(status),500),pulse));
                AddHot(new RectangleF(dx-D(3),r.Y+D(28),D(16),D(16)),"dot."+s.Key,null,false,s.Name+"："+(Labels.ContainsKey(status)?Labels[status]:status));
                dx+=D(16);
            }
            string value="—",note;
            var samples=sites.Where(s=>current.ContainsKey(s.Key)).Select(s=>current[s.Key]).ToArray();
            if(group=="dns"){
                var ips=samples.SelectMany(s=>s.IPs).Distinct().ToArray();
                if(ips.Length>0||(scanning&&samples.Length>0))value=Count("m.dns",ips.Length)+" 个";
                note=DnsText(true);
            }else if(group=="tcp"){
                int connected=samples.Count(s=>s.Status=="ok"||s.Status=="partial"),tls=samples.Count(s=>s.Status=="ok");
                if(samples.Length>0)value=Count("m.tcp",connected)+" / "+sites.Length;
                note=samples.Length>0?tls+" 站完成 TLS 证书校验":scanning?"正在检查端口和证书":"三个站点的 443 端口";
            }else{
                int ok=samples.Count(s=>s.Status=="ok");
                if(samples.Length>0)value=Count("m.udp",ok)+" / "+sites.Length;
                note=samples.Length>0?"已取得有效 STUN 回包的站点":scanning?"正在等待 STUN 回包":"两个独立 STUN 服务";
            }
            var vf=Gfx.Num(30);
            One(g,value,vf,value=="—"?theme.Faint:theme.Ink,r.X+D(20),r.Y+D(62),r.Width-D(40));
            One(g,note,Gfx.Ui(12.5f),theme.Muted,r.X+D(20),Math.Max(r.Y+D(62)+vf.Height*1.12f,r.Bottom-D(32)),r.Width-D(40));
        }
        string Count(string key,int value){return ((int)Math.Round(motion.Get(key,value,700,0))).ToString();}
        void PlacePolicy(){
            bool show=page==3&&tab=="dns"&&!policyRect.IsEmpty&&dialog==null;
            var r=Rectangle.Round(new RectangleF(policyRect.X,policyRect.Y+(show?0:0),policyRect.Width,policyRect.Height));
            if(show&&(r.Top<viewRect.Top||r.Bottom>viewRect.Bottom))show=false;
            if(show&&policy.Bounds!=r)policy.Bounds=r;
            if(policy.Visible!=show)policy.Visible=show;
        }
        RectangleF policyRect;
        void PlatformCard(Graphics g,RectangleF r,string key,string name,string url){
            Sample s;current.TryGetValue(key,out s);
            string status=s!=null?s.Status:pending.Contains(key)?"working":"idle";
            var dot=new RectangleF(r.X+D(22),r.Y+D(27),D(10),D(10));
            Gfx.Fill(g,RectangleF.Inflate(dot,D(4),D(4)),D(9),theme.StatusBg(status));
            Gfx.Fill(g,dot,D(5),status=="idle"?theme.Slate:theme.Status(status));
            One(g,name,Gfx.Num(18),theme.Ink,dot.Right+D(12),r.Y+D(19),D(160));
            var link=new RectangleF(r.Right-D(130),r.Y+D(18),D(110),D(26));
            float hv=Hover("open."+key);
            One(g,"打开官方入口",Gfx.Ui(12.5f,true),Gfx.Mix(theme.Pine,theme.PineHi,hv),link.X,link.Y+D(4),link.Width,true);
            AddHot(link,"open."+key,()=>Open(url),true,url);
            string advice=s==null?(status=="working"?"正在访问官方网页入口。":"开始体检后实测官方网页入口。"):PlatformAdvice(s);
            Say(g,advice,Gfx.Ui(13.5f),theme.InkSoft,new RectangleF(r.X+D(22),r.Y+D(56),r.Width-D(44),D(44)));
            One(g,"本机 HTTPS · "+(s==null?"待测":s.Value+(s.Note==""?"":" · "+s.Note)),Gfx.Ui(12),theme.Muted,r.X+D(22),r.Bottom-D(32),r.Width-D(44));
        }
        static string PlatformAdvice(Sample s){
            switch(s.Value){
                case "网页入口可达":return "网页入口可访问，登录、发帖和视频播放请在 App 内确认。";
                case "入口要求登录":return "可以到官方登录入口继续验证账号。";
                case "探测请求被拒绝":case "入口要求验证":return "本机探测遇到访问限制，可打开官方页面查看是否为人机验证。";
                case "探测被限流":return "本次请求被限流，稍后再试并保留状态码和时间。";
                case "入口返回地区或法律限制":return "官方入口返回法律限制状态，请核对平台的地区说明。";
                default:return "当前证据尚不足以确认页面可用，可查看检测明细与官方入口。";
            }
        }

        // ---------- IP score ----------
        float ScorePage(Graphics g,RectangleF a){
            string ip=Selected;Rating r=null;if(ip!=null)profiles.TryGetValue(ip,out r);
            float headH=D(118);
            Card(g,0,new RectangleF(a.X,a.Y,a.Width,headH),D(28),box=>{
                Icons.Draw(g,"shield",new RectangleF(box.X+D(26),box.Y+D(26),D(20),D(20)),theme.Pine,1.8f);
                One(g,"IP 评分与建议",Gfx.Ui(19,true),theme.Ink,box.X+D(54),box.Y+D(22),D(300));
                string seenBy=ip==null?"开始体检后可按出口地址分别查看。":"观察到此地址的站点 · "+ObservedBy(ip);
                Say(g,seenBy,Gfx.Ui(12.5f),theme.Muted,new RectangleF(box.X+D(26),box.Y+D(58),box.Width-D(460),D(48)));
                float right=box.Right-D(24);
                if(ip!=null&&r==null&&!scoring.Contains(ip)){
                    var analyze=new RectangleF(right-D(122),box.Y+D(24),D(122),D(40));
                    Button(g,analyze,"analyze","分析此出口","shield",false,true,()=>BeginProfile());right=analyze.X-D(10);
                }
                Picker(g,new RectangleF(right-D(300),box.Y+D(24),D(300),D(40)),"exit-score",ip==null?"等待出口地址":(ip.Contains(":")?"IPv6 · ":"IPv4 · ")+ip,ExitList().Length>0,PickExit);
            });
            float y=a.Y+headH+D(16),scoreH=D(250);
            Card(g,1,new RectangleF(a.X,y,a.Width,scoreH),D(30),box=>ScoreBody(g,box,ip,r));
            y+=scoreH+D(16);
            if(r==null)return y-D(16);
            float adviceH=D(70)+r.Advice.Sum(t=>Math.Max(D(22),Gfx.Wrap(t,Gfx.Ui(13.5f),a.Width-D(80))+D(6)))+D(130);
            Card(g,2,new RectangleF(a.X,y,a.Width,adviceH),D(30),box=>AdviceBody(g,box,r));
            y+=adviceH+D(16);
            float evH=D(64)+r.Evidence.Count*D(30)+D(40);
            Card(g,3,new RectangleF(a.X,y,a.Width,evH),D(30),box=>EvidenceBody(g,box,r));
            return y+evH;
        }
        string ObservedBy(string ip){
            var by=Catalog.Sites.Where(s=>current.ContainsKey(s.Key)&&current[s.Key].IPs.Contains(ip)).GroupBy(s=>s.Path)
                .Select(gr=>gr.Key+"："+String.Join("、",gr.Select(s=>s.Name))).ToArray();
            return by.Length==0?"—":String.Join("；",by);
        }
        void ScoreBody(Graphics g,RectangleF box,string ip,Rating r){
            float size=box.Height-D(44);var gauge=new RectangleF(box.X+D(30),box.Y+D(22),size,size);
            float low=r==null?0:r.Low,high=r==null?0:r.Low+r.Missing;
            if(r!=null&&r.Missing==100){low=0;high=0;}
            float shownLow=motion.Get("gauge.low",low,1300,0),shownHigh=motion.Get("gauge.high",high,1300,0);
            Color a1=low>=80||r==null?theme.SignalGlow:low>=50?Color.FromArgb(246,207,125):Color.FromArgb(245,160,140);
            Color a2=low>=80||r==null?theme.PineHi:low>=50?theme.Amber:theme.Coral;
            float pw=D(13),inset=pw/2+D(2);var ring=RectangleF.Inflate(gauge,-inset,-inset);
            using(var pen=new Pen(Gfx.Fade(theme.Track,1),pw))g.DrawEllipse(pen,ring);
            if(shownHigh>shownLow+.5f)using(var pen=new Pen(Gfx.Fade(Color.FromArgb(60,a2),1),pw){StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawArc(pen,ring,-90+shownLow*3.6f,(shownHigh-shownLow)*3.6f);
            if(shownLow>.3f)using(var brush=new LinearGradientBrush(gauge,Gfx.Fade(a1,1),Gfx.Fade(a2,1),45f))using(var pen=new Pen(brush,pw){StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawArc(pen,ring,-90,shownLow*3.6f);
            string grade=r==null?"—":r.Missing==100?"—":r.Missing==0?((int)Math.Round(shownLow)).ToString():((int)Math.Round(shownLow))+"–"+((int)Math.Round(shownHigh));
            string label=r==null?"出口参考分":r.Missing==0?"出口参考分":r.Missing==100?"资料不足":"参考分区间";
            var lf=Gfx.Ui(12,true);
            One(g,label,lf,theme.Muted,gauge.X,gauge.Y+size*.27f,size,false,true);
            var gf=Gfx.Num(grade.Length>3?34:44);var gs=Gfx.Measure(grade,gf);
            One(g,grade,gf,theme.Ink,gauge.X,gauge.Y+size/2-gs.Height*.55f,size,false,true);
            string note=r!=null?(r.Missing==0?"4 项依据均已取得":"可核验权重 "+(100-r.Missing)+" / 100"):ip==null?"等待公网地址":scoring.Contains(ip)?"正在核对名单与归属":profileErrors.ContainsKey(ip)?profileErrors[ip]:"可分析这个出口";
            Say(g,note,Gfx.Ui(11.5f),theme.Muted,new RectangleF(gauge.X+size*.18f,gauge.Y+size*.62f,size*.64f,D(34)),TextFormatFlags.HorizontalCenter|TextFormatFlags.WordBreak);
            var id=new RectangleF(gauge.Right+D(30),box.Y+D(30),box.Right-gauge.Right-D(60),box.Height-D(60));
            Gfx.Well(g,id,D(24),theme);
            Evidence geo=r==null?null:r.Evidence[0],who=r==null?null:r.Evidence[1],route=r==null?null:r.Evidence[2];
            string place=r==null?"—":Place(geo,who),asn=r==null?"—":Asn(geo,who,route),kind=r==null?"—":r.NetworkType;
            string prefix=r!=null&&route.State=="ok"?route.Detail.Split(' ')[0]:"";
            string placeNote=r==null?"":"公网出口的大致位置",asNote=r==null?"":String.Join(" · ",new[]{geo.Org,who.Org,prefix}.Where(x=>x!="").Distinct()),
                kindNote=r==null?"":(geo.Tags.Length>0?"IPQuery 标记："+String.Join("、",geo.Tags):"类型线索来自 IPQuery 与 PeeringDB");
            string[][] cols={new[]{"地理位置",place,placeNote},new[]{"自治系统与运营商",asn,asNote},new[]{"网络类型",kind,kindNote}};
            float cw=id.Width/3;
            for(int i=0;i<3;i++){
                float cx=id.X+i*cw;
                if(i>0)using(var pen=new Pen(Gfx.Fade(theme.Hair,1),1))g.DrawLine(pen,cx,id.Y+D(18),cx,id.Bottom-D(18));
                One(g,cols[i][0],Gfx.Ui(12.5f),theme.Muted,cx+D(20),id.Y+D(20),cw-D(36));
                Say(g,cols[i][1],Gfx.Ui(16.5f,true),theme.Ink,new RectangleF(cx+D(20),id.Y+D(46),cw-D(36),D(48)));
                Say(g,cols[i][2],Gfx.Ui(12),theme.Muted,new RectangleF(cx+D(20),id.Y+D(98),cw-D(36),id.Height-D(108)));
            }
        }
        static string Place(Evidence geo,Evidence who){
            var parts=new[]{geo,who}.Where(e=>e.State=="ok").Select(e=>String.Join(" · ",new[]{e.Country,e.Region,e.City}.Where(x=>x!="").Distinct())).Where(x=>x!="").Distinct().ToArray();
            return parts.Length==0?"未知":String.Join(" / ",parts);
        }
        static string Asn(Evidence geo,Evidence who,Evidence route){
            var list=route.AS.Length>0?route.AS:new[]{geo.Asn,who.Asn}.Where(x=>x!="").Distinct().ToArray();
            return list.Length==0?"未知":String.Join(" / ",list.Select(x=>"AS"+x));
        }
        void AdviceBody(Graphics g,RectangleF box,Rating r){
            var hits=r.Evidence.Where(e=>e.State=="hit").Select(e=>e.Name).ToArray();
            int checkedLists=r.Evidence.Count(e=>(e.Name=="Spamhaus DROP"||e.Name=="blocklist.de")&&(e.State=="hit"||e.State=="clear"));
            string alert=hits.Length>0?"命中 "+hits.Length+" 家公开风险名单 · "+String.Join("、",hits):checkedLists>0?"已核对 "+checkedLists+"/2 家公开风险名单，未见命中":"两份公开风险名单均未能核验";
            Color tone=hits.Length>0?theme.Coral:theme.Signal;
            Gfx.Fill(g,new RectangleF(box.X+D(26),box.Y+D(29),D(18),D(18)),D(9),hits.Length>0?theme.FailBg:theme.OkBg);
            Gfx.Fill(g,new RectangleF(box.X+D(30.5f),box.Y+D(33.5f),D(9),D(9)),D(5),tone);
            One(g,alert,Gfx.Ui(14,true),hits.Length>0?theme.CoralInk:theme.Ink,box.X+D(54),box.Y+D(27),box.Width-D(80));
            float y=box.Y+D(64);
            foreach(var advice in r.Advice){
                float h=Gfx.Wrap(advice,Gfx.Ui(13.5f),box.Width-D(80));
                Gfx.Fill(g,new RectangleF(box.X+D(32),y+D(8),D(6),D(6)),D(2),Gfx.Fade(theme.Pine,.55f));
                Say(g,advice,Gfx.Ui(13.5f),theme.InkSoft,new RectangleF(box.X+D(50),y,box.Width-D(80),h+D(4)));
                y+=Math.Max(D(22),h+D(6));
            }
            y+=D(14);
            float gap=D(12),w=(box.Width-D(52)-gap*3)/4;
            for(int i=0;i<r.Parts.Count&&i<4;i++){
                var part=r.Parts[i];var cell=new RectangleF(box.X+D(26)+i*(w+gap),y,w,D(96));
                Gfx.Well(g,cell,D(18),theme);
                One(g,part.Item1,Gfx.Ui(13,true),theme.Ink,cell.X+D(15),cell.Y+D(13),w-D(30));
                One(g,(part.Item3.HasValue?part.Item3.Value.ToString():"待核实")+" / "+part.Item2,Gfx.Num(15),theme.Pine,cell.X+D(15),cell.Y+D(36),w-D(30));
                var bar=new RectangleF(cell.X+D(15),cell.Y+D(64),w-D(30),D(5));
                Gfx.Fill(g,bar,D(3),theme.Track);
                float fill=motion.Get("part."+r.IP+i,part.Item3.HasValue?part.Item3.Value/(float)part.Item2:1,1100,0);
                if(fill>.01f)Gfx.Fill(g,new RectangleF(bar.X,bar.Y,bar.Width*fill,bar.Height),D(3),part.Item3.HasValue?theme.Signal:Color.FromArgb(90,theme.Slate));
                One(g,part.Item3.HasValue?(part.Item3.Value==part.Item2?"满分":part.Item3.Value==0?"命中或不符":"部分相符"):"资料缺失，按区间计算",Gfx.Ui(11.5f),theme.Muted,cell.X+D(15),cell.Y+D(74),w-D(30));
            }
        }
        void EvidenceBody(Graphics g,RectangleF box,Rating r){
            One(g,"评分来源",Gfx.Ui(16,true),theme.Ink,box.X+D(26),box.Y+D(22),D(200));
            float y=box.Y+D(58);
            foreach(var e in r.Evidence){
                using(var pen=new Pen(Gfx.Fade(theme.Hair,1),1))g.DrawLine(pen,box.X+D(26),y,box.Right-D(26),y);
                One(g,e.Name,Gfx.Ui(12.5f,true),theme.Pine,box.X+D(26),y+D(7),D(130));
                string detail=(e.State=="ok"||e.State=="clear"||e.State=="hit"?e.Detail:(e.Detail==""?"未取得记录":e.Detail))+(e.Published==""?"":" · 发布于 "+e.Published);
                One(g,detail,Gfx.Ui(12.5f),theme.Muted,box.X+D(160),y+D(7),box.Width-D(190));
                y+=D(30);
            }
            Say(g,"评分只核对公开名单、BGP 宣告与地址库。平台能否登录或播放需要在平台内确认。",Gfx.Ui(12),theme.Faint,new RectangleF(box.X+D(26),y+D(10),box.Width-D(52),D(24)));
        }

        // ---------- City latency ----------
        float CityPage(Graphics g,RectangleF a){
            float ctlH=D(150);
            Card(g,0,new RectangleF(a.X,a.Y,a.Width,ctlH),D(28),box=>{
                Icons.Draw(g,"pulse",new RectangleF(box.X+D(26),box.Y+D(26),D(20),D(20)),theme.Pine,1.8f);
                One(g,"城市 Ping 延迟",Gfx.Ui(19,true),theme.Ink,box.X+D(54),box.Y+D(22),D(300));
                Chip(g,new PointF(box.Right-D(24),box.Y+D(26)),pinging?"测量中":ping.Count>0?"本轮结果":"待测量",pinging?"working":ping.Count>0?"ok":"idle",true);
                Say(g,cityStatus,Gfx.Ui(12.5f),theme.Muted,new RectangleF(box.X+D(26),box.Y+D(56),box.Width-D(52),D(22)),TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                float x=box.X+D(26),yy=box.Y+D(92);
                Segmented(g,new RectangleF(x,yy,D(150),D(40)),"family",new[]{"IPv4","IPv6"},null,family==6?1:0,i=>{if(!pinging)family=i==1?6:4;},!pinging);
                x+=D(162);
                var local=new RectangleF(x,yy,D(142),D(40));
                Button(g,local,"local",pinging&&cityMode=="local"?"本机测量中":ping.Count>0&&cityMode=="local"?"重测本机延迟":"测本机延迟",null,true,!pinging,()=>Measure(false));
                x=local.Right+D(22);
                using(var pen=new Pen(Gfx.Fade(theme.HairStrong,1),1))g.DrawLine(pen,x-D(11),yy+D(6),x-D(11),yy+D(34));
                string ip=Selected;
                Picker(g,new RectangleF(x,yy,D(250),D(40)),"exit-city",ip??"先完成体检",ExitList().Length>0&&!pinging,PickExit);
                x+=D(262);
                var remote=new RectangleF(x,yy,D(132),D(40));
                Button(g,remote,"remote","回测所选 IP",null,false,!pinging&&ip!=null,()=>Measure(true),"把所选出口提交给 Globalping，由五座城市的探针 Ping 它");
                if(pinging){var stop=new RectangleF(remote.Right+D(10),yy,D(104),D(40));Button(g,stop,"stopPing","停止测量","stop",false,true,()=>{if(cityToken!=null)cityToken.Cancel();});}
            });
            float y=a.Y+ctlH+D(16),rowH=D(86);
            float tableH=D(52)+Catalog.Cities.Length*(rowH+D(8))+D(44);
            Card(g,1,new RectangleF(a.X,y,a.Width,tableH),D(30),box=>{
                float c0=box.X+D(26),w=box.Width-D(52);
                float[] cols={c0,c0+w*.27f,c0+w*.46f,c0+w*.64f,c0+w*.82f};
                string[] heads={"城市与目标",cityMode=="remote"?"探针 ICMP":"ICMP","TCP 443","TLS 握手","测点与状态"};
                for(int i=0;i<heads.Length;i++)One(g,heads[i],Gfx.Ui(12,true),theme.Muted,cols[i]+D(16),box.Y+D(20),D(160));
                float ry=box.Y+D(48);
                foreach(var c in Catalog.Cities){
                    var row=new RectangleF(c0,ry,w,rowH);
                    float hv=Hover("city."+c.Key);
                    Gfx.Fill(g,row,D(18),theme.Well);
                    if(hv>0)Gfx.Fill(g,row,D(18),Color.FromArgb((int)(hv*14),theme.Dark?Color.White:theme.Ink));
                    CityResult res;ping.TryGetValue(c.Key,out res);
                    One(g,c.Name,Gfx.Ui(15,true),theme.Ink,c0+D(16),ry+D(14),D(130));
                    float nw=Gfx.Measure(c.Name,Gfx.Ui(15,true)).Width;
                    string code;if(Codes.TryGetValue(c.Key,out code)){var cb=new RectangleF(c0+D(24)+nw,ry+D(16),D(36),D(18));Gfx.Fill(g,cb,D(6),theme.OkBg);One(g,code,Gfx.Code(10.5f,true),theme.Pine,cb.X,cb.Y+D(2),cb.Width,false,true);}
                    One(g,c.Site,Gfx.Ui(12),theme.Pine,c0+D(16),ry+D(40),cols[1]-c0-D(28));
                    One(g,res==null?c.Host:(res.Probe!=""?res.Probe:res.Target),Gfx.Code(11),theme.Muted,c0+D(16),ry+D(60),cols[1]-c0-D(28));
                    bool waiting=pinging&&res==null;
                    LatencyCell(g,new RectangleF(cols[1]+D(16),ry+D(14),cols[2]-cols[1]-D(30),rowH-D(20)),"icmp."+c.Key,res==null?null:res.Icmp,res==null?0:res.Sent,"icmp",waiting);
                    bool local=cityMode!="remote";
                    LatencyCell(g,new RectangleF(cols[2]+D(16),ry+D(14),cols[3]-cols[2]-D(30),rowH-D(20)),"tcp."+c.Key,res==null||!local?null:res.Tcp,res==null?0:res.Sent,"tcp",waiting&&local);
                    LatencyCell(g,new RectangleF(cols[3]+D(16),ry+D(14),cols[4]-cols[3]-D(30),rowH-D(20)),"tls."+c.Key,res==null||!local?null:res.Tls,res==null?0:res.TlsSent,"tls",waiting&&local);
                    string note=res==null?(pinging?"等待样本":c.Site.Split(' ')[0]):String.Join(" · ",new[]{res.Source,res.Note}.Where(x=>x!=""));
                    Say(g,note,Gfx.Ui(12),theme.Muted,new RectangleF(cols[4]+D(16),ry+D(16),c0+w-cols[4]-D(30),rowH-D(24)));
                    var key=c;
                    AddHot(row,"city."+c.Key,null,false,null,()=>CityDetails(key));
                    ry+=rowH+D(8);
                }
                Say(g,"双击城市查看每次样本。本机方向受系统路由和 TUN 影响，TLS 握手经过证书校验，可用来对照被代答的 ICMP 或 TCP。",Gfx.Ui(12),theme.Faint,new RectangleF(c0,ry+D(6),w,D(36)));
            });
            return y+tableH;
        }
        void LatencyCell(Graphics g,RectangleF r,string key,List<double> values,int attempts,string proto,bool waiting){
            if(waiting){
                ticking=true;
                One(g,"测量中",Gfx.Ui(13.5f,true),theme.Pine,r.X,r.Y,r.Width);
                var bar=new RectangleF(r.X,r.Y+D(30),r.Width,D(4));Gfx.Fill(g,bar,D(2),theme.Track);
                float sweep=(motion.Seconds*.9f)%1.4f-.2f;
                var st=g.Save();g.SetClip(bar);
                Gfx.Fill(g,new RectangleF(bar.X+bar.Width*sweep,bar.Y,bar.Width*.35f,bar.Height),D(2),theme.Signal);
                g.Restore(st);
                return;
            }
            if(values==null){One(g,"—",Gfx.Ui(14),theme.Faint,r.X,r.Y,r.Width);return;}
            if(values.Count==0){
                One(g,attempts==0?"—":proto=="tcp"?"未建连":proto=="tls"?"未完成":"无回包",Gfx.Ui(13.5f,true),theme.Muted,r.X,r.Y,r.Width);
                if(attempts>0)One(g,"0/"+attempts+(proto=="icmp"?" 回包":" 成功"),Gfx.Ui(11.5f),theme.Muted,r.X,r.Y+D(40),r.Width);
                return;
            }
            var sorted=values.OrderBy(x=>x).ToArray();double median=(sorted[(sorted.Length-1)/2]+sorted[sorted.Length/2])/2;
            double tier=proto=="tls"?median/2:median;
            Color tone=tier<=80?theme.OkFg:tier<=180?theme.PartialFg:theme.FailFg;
            One(g,CityResult.Ms(median)+" ms",Gfx.Num(17),tone,r.X,r.Y-D(2),r.Width);
            var track=new RectangleF(r.X,r.Y+D(30),r.Width,D(4));Gfx.Fill(g,track,D(2),theme.Track);
            float want=(float)Math.Max(.04,Math.Min(1,Math.Sqrt(tier/300)));
            float shown=motion.Get("bar."+key+cityMode+pingStarted,want,1100,0);
            Color b1=tier<=80?theme.SignalGlow:tier<=180?Color.FromArgb(246,207,125):Color.FromArgb(245,160,140),b2=tier<=80?theme.Signal:tier<=180?theme.Amber:theme.Coral;
            var fill=new RectangleF(track.X,track.Y,Math.Max(D(4),track.Width*shown),track.Height);
            using(var brush=new LinearGradientBrush(new RectangleF(fill.X-1,fill.Y,fill.Width+2,fill.Height),Gfx.Fade(b1,1),Gfx.Fade(b2,1),0f))using(var p=Gfx.Round(fill,D(2)))g.FillPath(brush,p);
            string loss=proto=="icmp"&&attempts>0?" · 丢包 "+(int)Math.Round(100.0*(attempts-values.Count)/attempts)+"%":"";
            One(g,values.Count+"/"+attempts+(proto=="icmp"?" 回包":" 成功")+loss,Gfx.Ui(11.5f),theme.Muted,r.X,r.Y+D(40),r.Width);
        }

        // ---------- Check details ----------
        float ChecksPage(Graphics g,RectangleF a){
            float y=a.Y;
            string[] ids={"ip","dns","tcp","udp","platform"},names={"出口 IP","DNS","TCP / TLS","UDP","平台"};
            int selected=Array.IndexOf(ids,tab);if(selected<0)selected=0;
            float headH=D(128);
            Card(g,0,new RectangleF(a.X,y,a.Width,headH),D(28),box=>{
                Icons.Draw(g,"list",new RectangleF(box.X+D(26),box.Y+D(26),D(20),D(20)),theme.Pine,1.8f);
                One(g,"检测明细",Gfx.Ui(19,true),theme.Ink,box.X+D(54),box.Y+D(22),D(200));
                One(g,"双击一行查看完整结果和来源。",Gfx.Ui(12.5f),theme.Muted,box.X+D(26),box.Y+D(56),D(360));
                Segmented(g,new RectangleF(box.X+D(26),box.Y+D(82),D(430),D(38)),"tabs",names,null,selected,i=>{tab=ids[i];},true);
                Chip(g,new PointF(box.Right-D(24),box.Y+D(26)),Catalog.Sites.Length+" 项",null,true);
                if(tab=="ip"&&!scanning&&RetryAvailable()){var retry=new RectangleF(box.Right-D(180),box.Y+D(82),D(156),D(38));Button(g,retry,"retry2","重试未取得的 IP","retry",false,true,()=>Run(true));}
            });
            y+=headH+D(16);
            if(tab=="dns"){
                float dnsH=D(150);
                Card(g,1,new RectangleF(a.X,y,a.Width,dnsH),D(28),box=>{
                    One(g,"DNS 泄漏判断",Gfx.Ui(16,true),theme.Ink,box.X+D(26),box.Y+D(20),D(200));
                    Say(g,DnsText(false),Gfx.Ui(13.5f),DnsOutside().Length>0?theme.CoralInk:theme.InkSoft,new RectangleF(box.X+D(26),box.Y+D(50),box.Width-D(52),D(40)));
                    One(g,"预期递归出口 IP 或 CIDR",Gfx.Ui(12),theme.Muted,box.X+D(26),box.Y+D(100),D(170));
                    var field=new RectangleF(box.X+D(200),box.Y+D(92),box.Width-D(360),D(36));
                    Gfx.Fill(g,field,D(12),theme.Field);Gfx.Stroke(g,field,D(12),theme.HairStrong);
                    policyRect=new RectangleF(field.X+D(12),field.Y+D(9)+offsetY,field.Width-D(24),D(20));
                    var apply=new RectangleF(field.Right+D(12),field.Y-D(1),D(110),D(38));
                    Button(g,apply,"apply","应用范围",null,false,true,ApplyPolicy,"用这些范围重新比对本轮 DNS 样本");
                });
                y+=dnsH+D(16);
            }else policyRect=RectangleF.Empty;
            var sites=Catalog.Sites.Where(s=>s.Group==tab).ToArray();
            var rows=sites.Select(s=>{Sample v;current.TryGetValue(s.Key,out v);return new{Site=s,Sample=v};}).ToArray();
            float width=a.Width-D(52),valueW=width*.5f;
            var heights=rows.Select(rw=>Math.Max(D(64),D(40)+Gfx.Wrap(Note(rw.Site,rw.Sample),Gfx.Ui(12),valueW-D(20))+(rw.Sample!=null&&rw.Site.Group=="dns"?rw.Sample.IPs.Length*D(18):0))).ToArray();
            float listH=D(20)+heights.Sum()+D(70);
            Card(g,2,new RectangleF(a.X,y,a.Width,listH),D(30),box=>{
                float ry=box.Y+D(12);
                for(int i=0;i<rows.Length;i++){
                    var rw=rows[i];float h=heights[i];
                    var line=new RectangleF(box.X+D(14),ry,box.Width-D(28),h);
                    float hv=Hover("row."+rw.Site.Key);
                    if(hv>0)Gfx.Fill(g,line,D(16),Color.FromArgb((int)(hv*12),theme.Dark?Color.White:theme.Ink));
                    string status=StatusOf(rw.Site);
                    string before;bool fresh=false;
                    if(rowSeen.TryGetValue(rw.Site.Key,out before)&&before=="working"&&status!="working")rowFresh[rw.Site.Key]=motion.Now;
                    rowSeen[rw.Site.Key]=status;
                    long at;if(rowFresh.TryGetValue(rw.Site.Key,out at)&&motion.Now-at<1600){fresh=true;Gfx.Fill(g,line,D(16),Color.FromArgb((int)((1-(motion.Now-at)/1600f)*40),theme.Signal));motion.Busy=true;}
                    float lx=box.X+D(26);
                    One(g,rw.Site.Name,Gfx.Ui(14,true),theme.Ink,lx,ry+D(14),width*.3f);
                    One(g,rw.Site.Path,Gfx.Ui(12),theme.Muted,lx,ry+D(38),width*.3f);
                    float vx=lx+width*.34f;
                    string value=rw.Sample==null?(status=="working"?"检测中":"等待检测"):rw.Sample.Value;
                    bool isIp=rw.Sample!=null&&rw.Sample.IPs.Contains(value);
                    One(g,value,isIp?Gfx.Code(14,true):Gfx.Ui(14,true),rw.Sample==null?theme.Muted:theme.Ink,vx,ry+D(13),valueW);
                    float ny=ry+D(37);
                    if(rw.Sample!=null&&rw.Site.Group=="dns")foreach(var ipv in rw.Sample.IPs){One(g,ipv,Gfx.Code(12),theme.InkSoft,vx,ny,valueW);ny+=D(18);}
                    Say(g,Note(rw.Site,rw.Sample),Gfx.Ui(12),theme.Muted,new RectangleF(vx,ny,valueW-D(20),h-(ny-ry)));
                    Chip(g,new PointF(line.Right-D(12),ry+D(14)),Labels.ContainsKey(status)?Labels[status]:status,status,true,fresh?Gfx.Spring(Math.Min(1,(motion.Now-rowFresh[rw.Site.Key])/550f)):1);
                    var site=rw.Site;
                    AddHot(line,"row."+site.Key,null,false,null,()=>SiteDetails(site));
                    ry+=h;
                    if(i<rows.Length-1)using(var pen=new Pen(Gfx.Fade(theme.Hair,1),1))g.DrawLine(pen,lx,ry,line.Right-D(12),ry);
                }
                Say(g,TabNote(),Gfx.Ui(12),theme.Faint,new RectangleF(box.X+D(26),box.Bottom-D(52),box.Width-D(52),D(40)));
            });
            return y+listH;
        }
        readonly Dictionary<string,string> rowSeen=new Dictionary<string,string>();
        readonly Dictionary<string,long> rowFresh=new Dictionary<string,long>();
        static string Note(Site s,Sample v){
            if(v==null)return s.Path;
            if(s.Group=="dns"&&v.IPs.Length>0&&v.Note==String.Join("、",v.IPs))return s.Key=="dns-akamai"?"whoami.akamai.net · 系统 A 记录，可能命中缓存":"权威服务器从本轮专用查询名观察到的递归解析器";
            return v.Note==""?s.Path:v.Note;
        }
        string TabNote(){
            switch(tab){
                case "dns":return "bash.ws 按本轮专用域名记录查询来源，Akamai 用系统 A 记录独立抽样。填写预期范围后可以比对出口。";
                case "tcp":return "向三个站点的 443 端口实际建立 TCP 连接，再完成 TLS 证书校验，耗时分别列出。";
                case "udp":return "通过系统 UDP 发送 STUN 请求并校验回包，显示服务端看到的映射地址。超时只说明本次到该站未成功。";
                case "platform":return "HTTP 状态来自本机 HTTPS 探测。登录、视频播放和账号限制需要在平台内确认。";
                default:return "Windows HTTPS 使用系统的代理设置。分流时，不同站点可能看到不同的出口。";
            }
        }

        // ---------- Widgets ----------
        void Button(Graphics g,RectangleF r,string id,string text,string icon,bool primary,bool enabled,Action click,string tip=null){
            float hv=enabled?Hover(id):0,press=pressed==id&&enabled?1:0;
            float scale=1-motion.Get("press."+id,press,120)*.035f;
            var box=new RectangleF(r.X+r.Width*(1-scale)/2,r.Y+r.Height*(1-scale)/2,r.Width*scale,r.Height*scale);
            float keep=Gfx.Opacity;
            if(id=="start")StartHalo(g,r,enabled,hv);
            if(!enabled)Gfx.Opacity=keep*(primary?.74f:.5f);
            if(primary){
                Gfx.Shadow(g,box,box.Height/2,theme.Dark?Color.FromArgb(61,214,154):theme.Pine,enabled?1.4f+hv*.6f:.5f,D(14));
                using(var p=Gfx.Round(box,box.Height/2))using(var b=new LinearGradientBrush(box,Gfx.Fade(theme.Dark?Color.FromArgb(47,174,141):Color.FromArgb(35,131,113),1),Gfx.Fade(theme.Dark?Color.FromArgb(23,106,86):Color.FromArgb(16,75,65),1),90f))g.FillPath(b,p);
                if(hv>0)Gfx.Fill(g,box,box.Height/2,Color.FromArgb((int)(hv*26),255,255,255));
                using(var p=Gfx.Round(RectangleF.Inflate(box,-.8f,-.8f),box.Height/2))using(var pen=new Pen(Gfx.Fade(Color.FromArgb(60,255,255,255),1),1))g.DrawPath(pen,p);
            }else{
                Gfx.Fill(g,box,box.Height/2,theme.GlassStrong);
                Gfx.Stroke(g,box,box.Height/2,Gfx.Mix(theme.Hair,theme.HairStrong,hv));
                if(hv>0)Gfx.Fill(g,box,box.Height/2,Color.FromArgb((int)(hv*12),theme.Dark?Color.White:theme.Ink));
            }
            Color fg=primary?Color.White:theme.Ink;
            var font=Gfx.Ui(primary&&r.Height>D(46)?15:13,true);
            float tw=Gfx.Measure(text,font).Width,iw=icon==null?0:(primary&&r.Height>D(46)?D(30):D(18)),gap=icon==null?0:D(8);
            float x=box.X+(box.Width-tw-iw-gap)/2;
            if(icon!=null){
                if(primary&&r.Height>D(46)){
                    var orb=new RectangleF(x,box.Y+(box.Height-D(30))/2,D(30),D(30));
                    Gfx.Fill(g,orb,D(15),Color.FromArgb(46,255,255,255));
                    Icons.Draw(g,icon,new RectangleF(orb.X+D(8),orb.Y+D(8),D(14),D(14)),Color.White);
                }else Icons.Draw(g,icon,new RectangleF(x,box.Y+(box.Height-D(17))/2,D(17),D(17)),fg);
            }
            var tc=primary?Gfx.Mix(Color.FromArgb(19,84,73),Color.White,Gfx.Opacity):T(fg);
            Gfx.Line(g,text,font,primary&&theme.Dark?Gfx.Mix(Color.FromArgb(28,120,98),Color.White,Gfx.Opacity):tc,x+iw+gap,box.Y+(box.Height-font.Height)/2-D(1),tw+D(4));
            Gfx.Opacity=keep;
            if(enabled)AddHot(r,id,click,true,tip);
        }
        // A spectrum ring around the main action. It turns while the pointer rests on it or a run is going.
        void StartHalo(Graphics g,RectangleF box,bool enabled,float hv){
            if(startGlow==null||Math.Abs(startGlow.Width-box.Width)>1||Math.Abs(startGlow.Height-box.Height)>1){
                if(startGlow!=null)startGlow.Dispose();
                startGlow=new PillGlow(box.Width,box.Height,D(22),D(8));
            }
            if(hover=="start"&&!Gfx.Calm)ticking=true;
            float glow=enabled?.55f+.4f*hv:.18f,edge=enabled?.95f:.35f;
            var bmp=startGlow.Paint(Theme.Spectrum,drift/4500f,glow*Gfx.Opacity,edge*Gfx.Opacity);
            g.DrawImageUnscaled(bmp,(int)Math.Round(box.X-startGlow.Pad),(int)Math.Round(box.Y-startGlow.Pad));
        }
        void IconButton(Graphics g,RectangleF r,string id,string icon,bool enabled,Action click,string tip){
            float hv=enabled?Hover(id):0;
            Gfx.Fill(g,r,r.Height/2,theme.Well);Gfx.Stroke(g,r,r.Height/2,theme.WellEdge);
            if(hv>0)Gfx.Fill(g,r,r.Height/2,Color.FromArgb((int)(hv*40),theme.Signal));
            Icons.Draw(g,icon,new RectangleF(r.X+(r.Width-D(19))/2,r.Y+(r.Height-D(19))/2,D(19),D(19)),enabled?Gfx.Mix(theme.InkSoft,theme.Pine,hv):theme.Faint);
            if(enabled)AddHot(r,id,click,true,tip);
        }
        void Segmented(Graphics g,RectangleF r,string id,string[] items,string[] icons,int selected,Action<int> pick,bool enabled){
            Gfx.Fill(g,r,r.Height/2,theme.Well);Gfx.Stroke(g,r,r.Height/2,theme.WellEdge);
            var font=Gfx.Ui(13,true);
            float pad=D(4),inner=r.Width-pad*2;
            var widths=items.Select((t,i)=>Gfx.Measure(t,font).Width+(icons!=null?D(22):0)+D(24)).ToArray();
            float sum=widths.Sum();for(int i=0;i<widths.Length;i++)widths[i]=widths[i]/sum*inner;
            float sx=r.X+pad+widths.Take(selected).Sum();
            float ix=motion.Get("seg.x."+id,sx,480,null,true),iw=motion.Get("seg.w."+id,widths[selected],480,null,true);
            var ind=new RectangleF(ix,r.Y+pad,iw,r.Height-pad*2);
            Gfx.Fill(g,ind,ind.Height/2,theme.GlassStrong);Gfx.Stroke(g,ind,ind.Height/2,theme.Hair);
            float x=r.X+pad;
            for(int i=0;i<items.Length;i++){
                int index=i;var cell=new RectangleF(x,r.Y,widths[i],r.Height);
                float hv=Hover(id+i);
                Color c=i==selected?theme.Ink:Gfx.Mix(theme.Muted,theme.Ink,hv*.7f);
                if(!enabled)c=theme.Faint;
                float tw=Gfx.Measure(items[i],font).Width,iw2=icons!=null?D(16)+D(6):0,tx=cell.X+(cell.Width-tw-iw2)/2;
                if(icons!=null)Icons.Draw(g,icons[i],new RectangleF(tx,cell.Y+(cell.Height-D(16))/2,D(16),D(16)),c,1.7f);
                One(g,items[i],font,c,tx+iw2,cell.Y+(cell.Height-font.Height)/2-D(1),tw+D(4));
                if(enabled)AddHot(cell,id+i,()=>{pick(index);Invalidate();});
                x+=widths[i];
            }
        }
        void Picker(Graphics g,RectangleF r,string id,string text,bool enabled,Action<RectangleF> open){
            float hv=enabled?Hover(id):0;
            Gfx.Fill(g,r,r.Height/2,theme.GlassStrong);Gfx.Stroke(g,r,r.Height/2,Gfx.Mix(theme.Hair,theme.HairStrong,hv));
            One(g,text,Gfx.Code(13),enabled?theme.Ink:theme.Faint,r.X+D(16),r.Y+(r.Height-Gfx.Code(13).Height)/2,r.Width-D(48));
            Icons.Draw(g,"chevron",new RectangleF(r.Right-D(30),r.Y+(r.Height-D(16))/2,D(16),D(16)),theme.Muted,1.8f);
            var screen=new RectangleF(r.X,r.Y+offsetY,r.Width,r.Height);
            if(enabled)AddHot(r,id,()=>open(screen));
        }
        void Chip(Graphics g,PointF rightTop,string text,string status,bool alignRight,float pop=1){
            var font=Gfx.Ui(11.5f,true);float w=Gfx.Measure(text,font).Width+D(28),h=D(24);
            var box=new RectangleF(alignRight?rightTop.X-w:rightTop.X,rightTop.Y,w,h);
            if(pop<1){float k=.7f+.3f*pop;box=new RectangleF(box.X+box.Width*(1-k)/2,box.Y+box.Height*(1-k)/2,box.Width*k,box.Height*k);}
            string s=status??"idle";
            Gfx.Fill(g,box,h/2,s=="idle"?theme.NeutralBg:theme.StatusBg(s));
            Color fg=s=="idle"?theme.NeutralFg:theme.StatusFg(s);
            float blink=s=="working"?.4f+.6f*(float)Math.Abs(Math.Sin(motion.Seconds*3.4)):1;
            if(s=="working")ticking=true;
            Gfx.Fill(g,new RectangleF(box.X+D(10),box.Y+h/2-D(3),D(6),D(6)),D(3),Gfx.Fade(fg,blink));
            One(g,text,font,fg,box.X+D(20),box.Y+(h-font.Height)/2-D(1),w-D(24));
        }
        void DrawToast(Graphics g){
            if(toastText=="")return;
            float age=(motion.Now-toastAt)/1000f;
            float show=toastSticky?Gfx.Ease(Math.Min(1,age/.35f)):age<4f?Gfx.Ease(Math.Min(1,age/.35f)):Math.Max(0,1-(age-4f)/.3f);
            if(show<=0){toastText="";return;}
            var font=Gfx.Ui(13.5f,true);float w=Math.Min(ClientSize.Width-D(60),Gfx.Measure(toastText,font).Width+D(44));
            var box=new RectangleF((ClientSize.Width-w)/2+D(40),ClientSize.Height-D(70)+(1-show)*D(18),w,D(44));
            Gfx.Opacity=show;
            Gfx.Glass(g,box,D(22),theme,true);
            One(g,toastText,font,theme.Ink,box.X+D(22),box.Y+(box.Height-font.Height)/2-D(1),w-D(44));
            Gfx.Opacity=1;
        }
        void Toast(string text,bool sticky=false){toastText=text??"";toastSticky=sticky;toastAt=motion.Now;Invalidate();}
        void DrawDialog(Graphics g){
            if(dialog==null)return;
            float t=Math.Min(1,(motion.Now-dialog.Start)/360f);
            float k=dialog.Closing?Math.Max(0,1-(motion.Now-dialog.ClosedAt)/220f):Gfx.Spring(t);
            if(dialog.Closing&&k<=0){dialog=null;if(backdrop!=null){backdrop.Dispose();backdrop=null;}Invalidate();return;}
            motion.Busy=motion.Busy||t<1||dialog.Closing;
            float fade=dialog.Closing?k:Math.Min(1,t*1.6f);
            if(backdrop!=null){
                using(var attrs=new System.Drawing.Imaging.ImageAttributes()){
                    attrs.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix{Matrix33=fade});
                    g.DrawImage(backdrop,ClientRectangle,0,0,backdrop.Width,backdrop.Height,GraphicsUnit.Pixel,attrs);
                }
            }
            using(var scrim=new SolidBrush(Color.FromArgb((int)(fade*(theme.Dark?110:56)),theme.Dark?Color.Black:Color.FromArgb(10,28,24))))g.FillRectangle(scrim,ClientRectangle);
            float w=D(460),body=Gfx.Wrap(dialog.Body,Gfx.Ui(13.5f),w-D(64));
            float h=D(126)+body+D(16)+(dialog.Mono!=null?D(62):0)+D(4)+D(42)+D(30);
            // GDI text cannot be scaled, so the dialog rises and fades instead of zooming.
            var box=new RectangleF((ClientSize.Width-w)/2,(ClientSize.Height-h)/2+(1-k)*D(22),w,h);
            Gfx.Opacity=fade;
            var st=g.Save();
            g.TranslateTransform(box.X,box.Y);
            var r=new RectangleF(0,0,w,h);
            Gfx.Glass(g,r,D(30),theme,true,1.6f);
            Gfx.Fill(g,r,D(30),Color.FromArgb(theme.Dark?150:170,theme.Dark?Color.FromArgb(24,40,36):Color.White));
            var icon=new RectangleF(D(32),D(30),D(46),D(46));
            Gfx.Fill(g,icon,D(16),theme.OkBg);Icons.Draw(g,"globe",new RectangleF(icon.X+D(12),icon.Y+D(12),D(22),D(22)),theme.Pine,1.8f);
            One(g,dialog.Title,Gfx.Ui(19,true),theme.Ink,D(32),D(92),w-D(64));
            Say(g,dialog.Body,Gfx.Ui(13.5f),theme.Muted,new RectangleF(D(32),D(126),w-D(64),body+D(4)));
            float y=D(126)+body+D(16);
            if(dialog.Mono!=null){var well=new RectangleF(D(32),y,w-D(64),D(46));Gfx.Well(g,well,D(16),theme);One(g,dialog.Mono,Gfx.Code(16,true),theme.Ink,well.X+D(16),well.Y+D(12),well.Width-D(32));y+=D(62);}
            g.Restore(st);
            float bx=box.Right-D(32),by=box.Y+y+D(4);
            var ok=new RectangleF(bx-D(132),by,D(132),D(42));
            Button(g,ok,"dlg.ok",dialog.Ok,null,true,true,()=>CloseDialog(true));
            if(dialog.Cancel!=null){var cancel=new RectangleF(ok.X-D(10)-D(84),by,D(84),D(42));Button(g,cancel,"dlg.cancel",dialog.Cancel,null,false,true,()=>CloseDialog(false));}
            if(dialog.Link!=null){var link=new RectangleF(box.X+D(32),by,D(112),D(42));string url=dialog.Link;Button(g,link,"dlg.link","打开来源",null,false,true,()=>Open(url));}
            Gfx.Opacity=1;
            // The dialog is modal: only its own buttons stay interactive.
            hots.RemoveAll(hh=>!hh.Id.StartsWith("dlg."));
        }
        Task<bool> Ask(string title,string body,string mono,string ok,string cancel,string link=null){
            if(dialog!=null&&!dialog.Closing)dialog.Done.TrySetResult(false);
            if(backdrop!=null){backdrop.Dispose();backdrop=null;}
            backdrop=Frosted();
            dialog=new Dialog{Title=title,Body=body,Mono=mono,Ok=ok,Cancel=cancel,Link=link,Done=new TaskCompletionSource<bool>(),Start=motion.Now};
            focus="dlg.ok";keyboard=false;Invalidate();
            return dialog.Done.Task;
        }
        Bitmap backdrop;
        // A blurred snapshot of the window: shrink, then enlarge with smoothing.
        Bitmap Frosted(){
            try{
                if(ClientSize.Width<16||ClientSize.Height<16)return null;
                using(var full=new Bitmap(ClientSize.Width,ClientSize.Height)){
                    using(var g=Graphics.FromImage(full))PaintFrame(g);
                    int sw=Math.Max(8,full.Width/14),sh=Math.Max(8,full.Height/14);
                    using(var small=new Bitmap(sw,sh)){
                        using(var g=Graphics.FromImage(small)){g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.DrawImage(full,0,0,sw,sh);}
                        var blurred=new Bitmap(full.Width,full.Height);
                        using(var g=Graphics.FromImage(blurred))using(var attrs=new System.Drawing.Imaging.ImageAttributes()){
                            attrs.SetWrapMode(WrapMode.TileFlipXY);g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            g.DrawImage(small,new Rectangle(0,0,full.Width,full.Height),0,0,sw,sh,GraphicsUnit.Pixel,attrs);
                        }
                        return blurred;
                    }
                }
            }catch(Exception){return null;}
        }
        void CloseDialog(bool answer){
            if(dialog==null||dialog.Closing)return;
            dialog.Closing=true;dialog.ClosedAt=motion.Now;dialog.Done.TrySetResult(answer);Invalidate();
        }
        void DrawThemeShot(Graphics g){
            if(themeShot==null)return;
            float t=(motion.Now-themeAt)/650f;
            if(t>=1){themeShot.Dispose();themeShot=null;return;}
            motion.Busy=true;
            float W=ClientSize.Width,H=ClientSize.Height;
            float max=(float)Math.Sqrt(Math.Pow(Math.Max(themeOrigin.X,W-themeOrigin.X),2)+Math.Pow(Math.Max(themeOrigin.Y,H-themeOrigin.Y),2));
            float rad=max*Gfx.Ease(t);
            using(var hole=new GraphicsPath()){
                hole.AddEllipse(themeOrigin.X-rad,themeOrigin.Y-rad,rad*2,rad*2);
                var st=g.Save();g.SetClip(hole,CombineMode.Exclude);g.DrawImageUnscaled(themeShot,0,0);g.Restore(st);
            }
            // The clip edge is hard, so a soft light rim rides on it.
            float fade=Math.Min(1,t*6)*(1-t);
            if(rad>2&&fade>0){
                float[] widths={D(16),D(7),D(2)},alphas={.1f,.25f,.8f};
                for(int pass=0;pass<3;pass++)
                    for(int k=0;k<60;k++){
                        var c=Theme.Along(Theme.Cool,k/60f+t*.3f);if(pass==2)c=Gfx.Mix(c,Color.White,.4f);
                        using(var pen=new Pen(Color.FromArgb((int)(alphas[pass]*fade*255),c),widths[pass]))g.DrawArc(pen,themeOrigin.X-rad,themeOrigin.Y-rad,rad*2,rad*2,k*6f-90,6.3f);
                    }
            }
        }
        void ToggleTheme(RectangleF from){
            if(!Gfx.Calm)try{
                var shot=new Bitmap(ClientSize.Width,ClientSize.Height);
                using(var g=Graphics.FromImage(shot))PaintFrame(g);
                if(themeShot!=null)themeShot.Dispose();
                themeShot=shot;themeAt=motion.Now;themeOrigin=new PointF(from.X+from.Width/2,from.Y+from.Height/2);
            }catch(Exception){themeShot=null;}
            theme=theme.Dark?Theme.Light():Theme.Night();
            if(scene!=null){scene.Dispose();scene=null;}
            DropDial();
            BackColor=theme.Mist;StylePolicy();Chrome();Invalidate();
        }
        void PickExit(RectangleF at){
            var menu=new ContextMenuStrip{ShowImageMargin=false,Font=Gfx.Code(13),RenderMode=ToolStripRenderMode.System};
            menu.BackColor=theme.Dark?Color.FromArgb(24,40,36):Color.White;menu.ForeColor=theme.Ink;
            foreach(var ip in ExitList()){
                var choice=ip;
                var item=new ToolStripMenuItem((ip.Contains(":")?"IPv6 · ":"IPv4 · ")+ip){Checked=ip==Selected,Padding=new Padding(0,(int)D(4),0,(int)D(4))};
                item.Click+=(s,e)=>{selectedIp=choice;manualChoice=true;BeginProfile();Invalidate();};
                menu.Items.Add(item);
            }
            menu.Closed+=(s,e)=>BeginInvoke(new Action(menu.Dispose));
            menu.Show(this,new Point((int)at.X,(int)at.Bottom+(int)D(6)));
        }

        // ---------- Input ----------
        Hot HitTest(Point p){for(int i=hots.Count-1;i>=0;i--)if(hots[i].R.Contains(p))return hots[i];return null;}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            var hit=HitTest(e.Location);
            string id=hit==null?null:hit.Id;
            if(e.X>ClientSize.Width-D(16)&&maxScroll>0&&viewRect.Contains(e.Location)&&id==null)id="scrollbar";
            if(id!=hover){hover=id;keyboard=false;Invalidate();}
            Cursor=hit!=null&&(hit.Click!=null||hit.Double!=null)?Cursors.Hand:Cursors.Default;
            string tip=hit==null?null:hit.Tip;
            if(tip!=tipShown){tipShown=tip;tips.SetToolTip(this,tip??"");}
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=null;pressed=null;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            var hit=HitTest(e.Location);pressed=hit==null?null:hit.Id;
            if(hit!=null)focus=hit.Id;
            if(dialog!=null&&hit==null&&!dialog.Closing&&dialog.Cancel!=null)CloseDialog(false);
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);
            var hit=HitTest(e.Location);string was=pressed;pressed=null;
            if(hit!=null&&hit.Id==was&&hit.Click!=null&&e.Button==MouseButtons.Left)hit.Click();
            Invalidate();
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e){
            base.OnMouseDoubleClick(e);
            var hit=HitTest(e.Location);
            if(hit!=null&&hit.Double!=null)hit.Double();
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            base.OnMouseWheel(e);
            if(dialog!=null)return;
            ScrollBy(-e.Delta/120f*D(90));
        }
        void ScrollBy(float delta){
            scroll[page]=Math.Max(0,Math.Min(maxScroll,scroll[page]+delta));lastScroll=motion.Now;Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
            if(dialog!=null&&!dialog.Closing){
                if(keyData==Keys.Escape){CloseDialog(false);return true;}
                if(keyData==Keys.Enter){CloseDialog(focus!="dlg.cancel");return true;}
            }
            if(policy.Focused&&(keyData&Keys.Control)==0&&keyData!=Keys.Tab)return base.ProcessCmdKey(ref msg,keyData);
            switch(keyData){
                case Keys.Control|Keys.R:if(!scanning)Run(false);return true;
                case Keys.Control|Keys.S:Export();return true;
                case Keys.Control|Keys.D1:Go(0);return true;
                case Keys.Control|Keys.D2:Go(1);return true;
                case Keys.Control|Keys.D3:Go(2);return true;
                case Keys.Control|Keys.D4:Go(3);return true;
                case Keys.PageDown:ScrollBy(viewRect.Height*.8f);return true;
                case Keys.PageUp:ScrollBy(-viewRect.Height*.8f);return true;
                case Keys.Home:scroll[page]=0;Invalidate();return true;
                case Keys.End:scroll[page]=maxScroll;Invalidate();return true;
                case Keys.Down:ScrollBy(D(60));return true;
                case Keys.Up:ScrollBy(-D(60));return true;
                case Keys.Tab:case Keys.Shift|Keys.Tab:MoveFocus(keyData==Keys.Tab?1:-1);return true;
                case Keys.Enter:case Keys.Space:{
                    var target=hots.FirstOrDefault(h=>h.Id==focus);
                    if(keyboard&&target!=null&&target.Click!=null){target.Click();Invalidate();return true;}
                    break;
                }
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void MoveFocus(int step){
            var list=hots.Where(h=>h.Focusable&&h.Click!=null).ToList();
            if(list.Count==0)return;
            int index=list.FindIndex(h=>h.Id==focus);
            index=index<0?(step>0?0:list.Count-1):(index+step+list.Count)%list.Count;
            focus=list[index].Id;keyboard=true;hover=null;Invalidate();
        }
        void Go(int index){
            if(index==page){scroll[page]=0;Invalidate();return;}
            page=index;pageShownAt=motion.Now;focus=null;Invalidate();
        }
        static void Open(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception){}}

        // ---------- Diagnostics (behaviour from 1.3, now feeding the drawn interface) ----------
        string[] ExitList(){
            return Catalog.Sites.Where(s=>s.Group=="ip"||s.Group=="udp").Where(s=>current.ContainsKey(s.Key))
                .SelectMany(s=>current[s.Key].IPs.Select(ip=>new{ip,group=s.Group})).GroupBy(v=>v.ip)
                .OrderBy(g=>g.Any(v=>v.group=="ip")?0:1).ThenBy(g=>g.Key.Contains(":")).ThenByDescending(g=>g.Count()).Select(g=>g.Key).ToArray();
        }
        string[] DnsOutside(){
            var sample=Catalog.Sites.Where(s=>s.Group=="dns"&&current.ContainsKey(s.Key)).SelectMany(s=>current[s.Key].IPs).Distinct().ToArray();
            return ranges.Length==0?new string[0]:sample.Where(ip=>!ranges.Any(r=>Addresses.Matches(Addresses.Parse(ip),r))).ToArray();
        }
        string DnsText(bool brief){
            var sample=Catalog.Sites.Where(s=>s.Group=="dns"&&current.ContainsKey(s.Key)).SelectMany(s=>current[s.Key].IPs).Distinct().ToArray();
            var outside=DnsOutside();
            if(sample.Length==0)return brief?(scanning?"正在等待解析器回报":started==""?"浏览器与系统分别抽样":"未取得可验证的 DNS 样本"):"等待有效的解析器出口样本。";
            if(ranges.Length==0)return brief?"独立递归出口地址":"已观察到 "+sample.Length+" 个解析器出口。填写预期范围后可以标出范围外样本。";
            if(outside.Length==0)return brief?"已测样本均在范围内":"本次解析器样本均在预期范围内。";
            return brief?"存在预期范围外样本":"存在范围外样本，需核对分流或转发设置："+String.Join("、",outside.Take(3));
        }
        void ApplyPolicy(){
            try{ranges=Addresses.Policy(policy.Text);Toast(ranges.Length==0?"已清除预期 DNS 范围":"已用 "+ranges.Length+" 个范围重新比对");}
            catch(Exception err){Ask("DNS 范围无法识别",err.Message,null,"知道了",null);}
            Invalidate();
        }
        void UpdateExits(){
            var options=ExitList();
            if(options.Length>0&&(!manualChoice||!options.Contains(selectedIp)))selectedIp=options[0];
            Invalidate();
        }
        async void BeginProfile(){
            var ip=Selected;if(ip==null||profiles.ContainsKey(ip)||!scoring.Add(ip))return;var token=life.Token;
            profileErrors.Remove(ip);Invalidate();
            try{
                var result=await Task.Run(()=>Profile.Analyze(ip,token),token);
                if(!closed&&!token.IsCancellationRequested)profiles[ip]=result;
            }catch(OperationCanceledException){}
            catch(Exception e){if(!closed&&!token.IsCancellationRequested){profileErrors[ip]=Web.Reason(e);Toast("出口资料未取得 · "+Web.Reason(e));}}
            finally{if(!closed&&!token.IsCancellationRequested){scoring.Remove(ip);Invalidate();}}
        }
        async void Run(bool retryOnly){
            if(scanning)return;
            string policyError=null;
            try{ranges=Addresses.Policy(policy.Text);}catch(Exception e){policyError=e.Message;}
            if(policyError!=null){await Ask("DNS 范围无法识别",policyError,null,"知道了",null);return;}
            if(!retryOnly){
                life.Cancel();life.Dispose();life=new CancellationTokenSource();
                if(pinging&&cityMode=="remote"&&cityToken!=null)cityToken.Cancel();
                current.Clear();profiles.Clear();profileErrors.Clear();scoring.Clear();manualChoice=false;selectedIp=null;started=DateTimeOffset.Now.ToString("O");
                motion.Forget("gauge.");motion.Forget("part.");
            }
            var targets=Catalog.Sites.Where(s=>!retryOnly||(s.Group=="ip"&&current.ContainsKey(s.Key)&&current[s.Key].IPs.Length==0)).ToArray();
            foreach(var s in targets){current.Remove(s.Key);pending.Add(s.Key);}
            var run=new CancellationTokenSource();scanToken=run;scanning=true;stoppedRun=false;
            Invalidate();
            try{
                await Task.WhenAll(targets.Select(async s=>{
                    Sample sample;
                    try{sample=await Task.Run(()=>Network.Test(s,run.Token),run.Token);}
                    catch(OperationCanceledException){sample=new Sample("已停止").Is("skipped");}
                    if(closed)return;
                    pending.Remove(s.Key);current[s.Key]=sample;UpdateExits();
                    if(Catalog.Sites.Where(x=>x.Group=="ip").All(x=>current.ContainsKey(x.Key)))BeginProfile();
                }));
            }finally{
                if(!closed){
                    scanning=false;pending.Clear();stoppedRun=run.IsCancellationRequested;scanToken=null;finishedAt=DateTime.Now.ToString("HH:mm");
                    if(!stoppedRun)completedAt=motion.Now;
                    UpdateExits();if(!stoppedRun)BeginProfile();
                    Toast(stoppedRun?"本轮体检已停止":"体检完成 · "+Catalog.Sites.Count(s=>current.ContainsKey(s.Key)&&current[s.Key].Status=="ok")+" 项通过");
                }
                run.Dispose();
            }
        }
        void CityUpdate(string key,CityResult result){if(closed)return;ping[key]=result;Invalidate();}
        async void Measure(bool remote){
            string ip=Selected;if(pinging||(remote&&(ip==null||!ExitList().Contains(ip))))return;
            if(remote&&!await Ask("提交出口 IP 给 Globalping？","五座城市的公共探针会向这个地址发送 ICMP，测量记录可以被公开查询。",ip,"提交并回测","取消"))return;
            if(pinging)return;
            var run=new CancellationTokenSource();cityToken=run;pinging=true;cityMode=remote?"remote":"local";cityTarget=remote?ip:"";pingStarted=DateTimeOffset.Now.ToString("O");ping.Clear();
            cityStatus=remote?"城市探针正在回测 "+ip:"本机到五个城市测点 · IPv"+family+" · 各取三次样本";int fam=family;Invalidate();
            try{
                if(remote){var ui=SynchronizationContext.Current;
                    await Task.Run(()=>CityLatency.Remote(ip,(k,r)=>ui.Post(o=>{if(!closed&&Object.ReferenceEquals(cityToken,run))CityUpdate(k,r);},null),run.Token),run.Token);}
                else await Task.WhenAll(Catalog.Cities.Select(async c=>{var result=await Task.Run(()=>CityLatency.Local(c,fam,run.Token),run.Token);if(!closed)CityUpdate(c.Key,result);}));
                if(!closed)cityStatus="测量完成 · "+(remote?"城市探针回测 "+ip:"本机到城市 · IPv"+fam)+" · "+DateTime.Now.ToString("HH:mm:ss");
            }catch(OperationCanceledException){if(!closed)cityStatus="已停止测量。已提交给外部探针的任务可能继续执行。";}
            catch(Exception e){if(!closed)cityStatus=Web.Reason(e);}
            finally{
                if(!closed){
                    pinging=false;cityToken=null;
                    foreach(var c in Catalog.Cities.Where(c=>!ping.ContainsKey(c.Key)))ping[c.Key]=new CityResult{Target=remote?ip:"",Sent=0,Note=run.IsCancellationRequested?"已停止":cityStatus};
                    Invalidate();
                }
                run.Dispose();
            }
        }
        void SiteDetails(Site s){
            Sample v;current.TryGetValue(s.Key,out v);
            string body=v==null?"本项尚未取得结果。":v.Value+(v.Note==""?"":"\r\n"+v.Note)+(v.IPs.Length>0&&!v.IPs.Contains(v.Value)?"\r\n"+String.Join("、",v.IPs):"");
            Ask(s.Name+"（"+s.Path+"）",body,null,"关闭",null,s.Url);
        }
        void CityDetails(City c){
            CityResult r;
            if(!ping.TryGetValue(c.Key,out r)){Ask(c.Name,c.Site+"\r\n"+c.Host+"\r\n\r\n还没有这个测点的样本。到「城市延迟」点「测本机延迟」开始测量。",null,"关闭",null,c.Source);return;}
            var lines=new[]{r.Target,r.Source,r.Probe,r.Note,"ICMP · "+CityResult.Samples(r.Icmp),"TCP · "+CityResult.Samples(r.Tcp),"TLS · "+CityResult.Samples(r.Tls)}.Where(x=>!String.IsNullOrEmpty(x));
            Ask(c.Name+" · "+c.Site,String.Join("\r\n",lines),null,"关闭",null,c.Source);
        }
        void Export(){
            if(current.Count==0&&ping.Count==0){Toast("先完成一轮体检或城市测量，再导出报告。");return;}
            using(var dialogBox=new SaveFileDialog{FileName="NetScope-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json",Filter="JSON 报告 (*.json)|*.json"}){
                if(dialogBox.ShowDialog(this)!=DialogResult.OK)return;
                try{var data=new Row{{"version",AppInfo.Version},{"platform","Windows"},{"scan_started",started},{"exported",DateTimeOffset.Now.ToString("O")},
                    {"expected_dns",ranges},{"dns_observation",DnsText(false)},{"exits",ExitList()},{"selected_ip",Selected},
                    {"checks",Catalog.Sites.Where(s=>current.ContainsKey(s.Key)).Select(s=>new Row{{"key",s.Key},{"source",s.Name},{"url",s.Url},{"result",current[s.Key].AsData()}}).ToArray()},
                    {"profiles",profiles.ToDictionary(x=>x.Key,x=>x.Value.Data())},{"city_mode",cityMode},{"city_target",cityTarget},{"city_started",pingStarted},
                    {"cities",ping.ToDictionary(x=>x.Key,x=>x.Value.Data())}};
                    File.WriteAllText(dialogBox.FileName,Json.Write(data),new UTF8Encoding(false));Toast("报告已导出 · "+Path.GetFileName(dialogBox.FileName));}
                catch(Exception e){Ask("导出未完成",e.Message,null,"知道了",null);}
            }
        }
    }

    // Shows the startup sequence, then hands over to the dashboard. Any failure falls back to the plain window.
    internal sealed class Launch:ApplicationContext {
        internal Launch(){
            Desktop desktop;
            Splash splash=null;
            bool cinematic=!Gfx.Mono&&!SystemInformation.TerminalServerSession;
            try{desktop=new Desktop(cinematic);}
            catch(Exception){desktop=new Desktop(false);cinematic=false;}
            // Desktop() reads the system animation setting, so this check follows it.
            if(cinematic&&!Gfx.Calm){
                try{
                    // The window's outer bounds include invisible resize borders on the left, right and bottom.
                    var bounds=desktop.Bounds;int edge=Math.Max(0,(bounds.Width-desktop.ClientSize.Width)/2-(int)Math.Ceiling(Gfx.S));
                    var sheet=new Rectangle(edge,0,bounds.Width-edge*2,bounds.Height-edge);
                    splash=new Splash(Desktop.SystemDark()?Theme.Night():Theme.Light(),bounds,sheet);
                    splash.Begin(()=>{Show(desktop);desktop.Entered();var slot=desktop.LogoScreenRect();splash.Owner=desktop;return slot;},desktop.Landed);
                    return;
                }catch(Exception){if(splash!=null)splash.Dispose();}
            }
            desktop.Landed();desktop.Entered();Show(desktop);
        }
        void Show(Desktop desktop){
            if(MainForm==desktop)return;
            MainForm=desktop;desktop.Show();desktop.Activate();
        }
    }

    internal static class Entry {
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [STAThread]static int Main(){
            try{
                try{SetProcessDPIAware();}catch(Exception){/* the manifest already declares DPI awareness */}
                ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault;ServicePointManager.DefaultConnectionLimit=16;
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Launch());return 0;
            }catch(Exception e){MessageBox.Show(e.Message,"NetScope · 启动失败",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
        }
    }
}
