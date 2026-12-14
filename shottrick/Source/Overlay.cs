using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;

namespace ShotTrick {
 internal sealed class TableOverlay:Window {
  [StructLayout(LayoutKind.Sequential)] internal struct PointXY {public int X,Y;}
  [StructLayout(LayoutKind.Sequential)] struct ClientRect {public int Left,Top,Right,Bottom;}
  [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr h,out ClientRect r);
  [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref PointXY p);
  [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
  [DllImport("user32.dll")]static extern int SetWindowLong(IntPtr h,int index,int value);
  [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int ht,uint flags);
  [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
  [DllImport("user32.dll")]internal static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint vk);
  [DllImport("user32.dll")]internal static extern bool UnregisterHotKey(IntPtr h,int id);
  internal static int OwnerId(IntPtr h) {uint pid;GetWindowThreadProcessId(h,out pid);return (int)pid;}
  readonly GlassStrip strip=new GlassStrip(true);
  readonly TextBlock idle;
  IntPtr handle;
  int oldX=Int32.MinValue,oldY=Int32.MinValue,oldW=-1,oldH=-1;
  internal TableOverlay(){
   Title="酒杯透視";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;
   ShowActivated=false;Focusable=false;IsHitTestVisible=false;AllowsTransparency=true;Topmost=true;
   Background=Brushes.Transparent;WindowStartupLocation=WindowStartupLocation.Manual;
   Width=364;Height=88;Opacity=0;
   var bg=new SolidColorBrush(Color.FromRgb(28,29,39));bg.Opacity=0.96;
   idle=new TextBlock{Foreground=new SolidColorBrush(Color.FromRgb(255,216,148)),FontSize=14,
    FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
    FontFamily=new FontFamily("Segoe UI, Microsoft JhengHei UI, Microsoft YaHei UI")};
   var idleBorder=new Border{CornerRadius=new CornerRadius(9),Background=bg,Child=idle,Width=364,Height=38};
   var both=new Grid();both.Children.Add(strip);both.Children.Add(idleBorder);strip.Width=364;
   Content=new Viewbox{Child=both,Stretch=Stretch.Uniform};
   SourceInitialized+=delegate{
    handle=new WindowInteropHelper(this).Handle;
    // Permit click-through on this window alone. Do not move focus away from the game.
    SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x20|0x08000000|0x80);
   };
  }
  internal void PositionOn(IntPtr target,TableFrame frame,bool reverse,int anchor,int zoom) {
   ClientRect rc;var corner=new PointXY();
   if(target==IntPtr.Zero||!GetClientRect(target,out rc)||!ClientToScreen(target,ref corner)||rc.Right<320||rc.Bottom<180){
    if(IsVisible)Hide();return;
   }
   bool empty=frame.Cups.Length==0;
   var badge=(Border)idle.Parent;
   badge.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
   strip.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
   if(empty){idle.Text="酒杯透視   ·   "+frame.Message+"    /    F8";strip.Present(null,frame.Message,false);}
   else strip.Present(frame.Cups,"",reverse);
   if(!IsVisible){Opacity=0;Show();oldW=-1;}
   var dpi=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
   double scale=Math.Min(Math.Max(0.78,Math.Min(1.5,rc.Right/2100.0))*zoom/100.0,(rc.Right-28)/364.0);
   int w=(int)Math.Round(364*scale),h=(int)Math.Round((empty?38:88)*scale);
   int pad=Math.Max(12,rc.Bottom/40);
   int x=corner.X+(anchor==1?pad:anchor==2?rc.Right-w-pad:(rc.Right-w)/2);
   int y=corner.Y+(anchor==3?rc.Bottom-pad-h:pad);
   if(x!=oldX||y!=oldY||w!=oldW||h!=oldH){
    Width=w/dpi.M11;Height=h/dpi.M22;
    if(SetWindowPos(handle,new IntPtr(-1),x,y,w,h,0x0010|0x0040)){oldX=x;oldY=y;oldW=w;oldH=h;}
   }
   Opacity=0.97;
  }
 }
 internal partial class Editor {
  const int LivePageIndex=5,HotkeyId=0x3259;
  readonly DispatcherTimer screenClock=new DispatcherTimer();
  readonly Stopwatch watch=Stopwatch.StartNew();
  TableOverlay hud;
  GlassStrip dashboard;
  TextBlock liveHeader,liveNote;
  Button liveToggle;
  TableFrame latest=new TableFrame("按「開啟透視」或 F8 開始讀取");
  bool enabledLive,mirror,showSample,registered,hotkeyConflict,terminated;
  int anchor,zoom=100,gameWindowPid,verifiedPid,epoch;
  long lastPidCheck=-1500,lastFrame;
  CancellationTokenSource reading;
  IntPtr mainHandle;
  internal static readonly string[] Anchors={"上方中央","左上角","右上角","下方中央"};
  internal static Cup[] Example(){
   return new[]{new Cup{Alcohol=1,DrinkId=10},new Cup{Alcohol=5,DrinkId=90,Focused=true},new Cup{Alcohol=-3,DrinkId=30,Opened=true}};
  }
  void BeginOverlay(){
   SourceInitialized+=delegate{
    mainHandle=new WindowInteropHelper(this).Handle;
    HwndSource.FromHwnd(mainHandle).AddHook(Hotkey);
   };
   PreviewKeyDown+=delegate(object s,KeyEventArgs e){
    if(e.Key==Key.F8&&(demo||Keyboard.Modifiers==ModifierKeys.None)&&!e.IsRepeat){e.Handled=true;ToggleLive();}
   };
   if(demo)return;
   screenClock.Interval=TimeSpan.FromMilliseconds(125);
   screenClock.Tick+=delegate{TickTable();};
   Closed+=delegate{terminated=true;screenClock.Stop();StopReading();DropKey();if(hud!=null)hud.Close();};
   screenClock.Start();
  }
  IntPtr Hotkey(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
   if(msg==0x312&&w.ToInt32()==HotkeyId&&gameWindowPid!=0 &&
       TableOverlay.OwnerId(TableOverlay.GetForegroundWindow())==gameWindowPid){
    ToggleLive();handled=true;
   }
   return IntPtr.Zero;
  }
  void DropKey(){
   if(registered){TableOverlay.UnregisterHotKey(mainHandle,HotkeyId);registered=false;}
  }
  void TickTable(){
   try{
    long now=watch.ElapsedMilliseconds;
    if(now-lastPidCheck>=1300){
     lastPidCheck=now;
     var games=Process.GetProcessesByName(LiveTable.ProcessName);
     try{gameWindowPid=games.Length==1?games[0].Id:0;}
     finally{foreach(var p in games)p.Dispose();}
    }
    IntPtr front=TableOverlay.GetForegroundWindow();
    bool inGame=gameWindowPid!=0 && TableOverlay.OwnerId(front)==gameWindowPid;
    if(inGame&&mainHandle!=IntPtr.Zero&&!registered){
     registered=TableOverlay.RegisterHotKey(mainHandle,HotkeyId,0x4000,0x77);
     hotkeyConflict=!registered;
    }
    if(!inGame)DropKey();
    if(enabledLive&&latest.Cups.Length>0&&now-lastFrame>950)PushFrame(new TableFrame("正在重新確認酒桌"),0);
    if(!inGame||!enabledLive||verifiedPid!=gameWindowPid){
     if(hud!=null&&hud.IsVisible)hud.Hide();
     return;
    }
    if(hud==null)hud=new TableOverlay();
    hud.PositionOn(front,latest,mirror,anchor,zoom);
   }catch(Exception){
    DropKey();if(hud!=null&&hud.IsVisible)hud.Hide();
   }
  }
  void StopReading(){
   epoch++;if(reading!=null){reading.Cancel();reading=null;}
   verifiedPid=0;if(hud!=null&&hud.IsVisible)hud.Hide();
  }
  internal void ToggleLive(){
   StopReading();enabledLive=!enabledLive;showSample=false;
   PushFrame(new TableFrame(enabledLive?"正在尋找遊戲":"透視已關閉"),0);
   if(page==LivePageIndex)Navigate(page);
   if(!enabledLive||demo)return;
   int version=epoch;
   var worker=new CancellationTokenSource();reading=worker;
   var token=worker.Token;
   Task.Run(delegate{
    using(var live=new LiveTable()){
     try{
      while(!token.IsCancellationRequested){
       var frame=live.Next(()=>token.IsCancellationRequested);int pid=live.Pid;
       if(token.IsCancellationRequested||Dispatcher.HasShutdownStarted)return;
       Dispatcher.Invoke(new Action(delegate{if(!terminated&&version==epoch)PushFrame(frame,pid);}));
       Task.Delay(pid>0?165:620,token).GetAwaiter().GetResult();
      }
     }catch(OperationCanceledException){}catch(InvalidOperationException){}
    }
   });
  }
  internal void PushFrame(TableFrame frame,int pid){
   latest=frame;lastFrame=watch.ElapsedMilliseconds;verifiedPid=pid;
   if(page==LivePageIndex)UpdateBoard();
   if(navButtons.Count>LivePageIndex){
    var b=navButtons[LivePageIndex];
    if(b.Content is Panel){
     var p=(Panel)b.Content;
     if(p.Children.Count==3){
      var flag=(TextBlock)p.Children[2];string value=enabledLive?"●":"F8";
      if(flag.Text!=value){flag.Text=value;flag.Foreground=B(enabledLive?Green:Gold);}
     }
    }
   }
  }
  void UpdateBoard(){
   if(dashboard==null)return;
   dashboard.Present(showSample?Example():latest.Cups,latest.Message,mirror);
   liveHeader.Text=showSample?"範例畫面  ·  非即時資料":enabledLive?latest.Message:"透視已關閉";
   liveHeader.Foreground=B(showSample?Gold:enabledLive?Green:Muted);
   liveNote.Text=showSample?"範例只顯示在此頁":enabledLive?"自動更新   ·   "+(mirror?"左右反轉":"正常方向"):"遊戲版本 1.0.1.3088";
   liveToggle.Content=enabledLive?"關閉透視  F8":"開啟透視  F8";
  }
  void TablePage(){
   Label("Subtitle").Text="依杯位預覽酒精點數和對應卡牌。金框標出指向的酒杯，負數代表醒酒。";
   liveToggle=ButtonOf("",ToggleLive,"Primary");Place(actions,liveToggle);
   var heading=Columns(-1,0);
   liveHeader=Txt("",14,Green,true);liveNote=Txt("",12,Muted);
   Place(heading,liveHeader);Place(heading,liveNote,1);heading.Margin=new Thickness(0,0,0,10);Place(body,heading);
   dashboard=new GlassStrip(false);Place(body,dashboard);
   var opts=Columns(-1,0,0,0);opts.Margin=new Thickness(0,13,0,13);
   Place(opts,Txt("浮窗位置",14,White,true));
   var pos=ButtonOf(Anchors[anchor]+"   ↻",()=>{anchor=(anchor+1)%4;Navigate(5);});
   pos.Width=122;pos.ToolTip="依序切換上方中央、左上、右上與下方中央";Place(opts,pos,1);
   var size=ButtonOf(zoom+"%   ↻",()=>{zoom=zoom==100?125:zoom==125?150:zoom==150?80:100;Navigate(5);});
   size.Width=93;size.Margin=new Thickness(8,0,8,0);size.ToolTip="調整遊戲浮窗大小";Place(opts,size,2);
   var rev=ButtonOf(mirror?"✓  左右反轉":"左右反轉",()=>{mirror=!mirror;Navigate(5);},mirror?"Small":"Btn");
   rev.Width=109;rev.Height=36;Place(opts,rev,3);Place(body,opts);
   var details=new StackPanel();
   Place(details,Txt("選杯時怎麼看",15,White,true));
   var instructions=Txt("「基礎隨機」會抽到查驗、雙杯雙飲或冷靜。浮窗的「＋」標出酒款專屬卡。將滑鼠移到本頁酒杯可看原始抽牌機率與繁中卡名。",13,Muted);
   instructions.Margin=new Thickness(0,6,0,0);instructions.LineHeight=21;Place(details,instructions);
   var bottom=Columns(-1,0);bottom.Margin=new Thickness(0,9,0,0);
   Place(bottom,Txt("顯示原始酒款效果。若指向左杯時右框亮起，請切換「左右反轉」。",12,Gold));
   if(!enabledLive)Place(bottom,ButtonOf(showSample?"結束預覽":"查看範例",()=>{showSample=!showSample;Navigate(5);},"Small"),1);
   Place(details,bottom);Place(body,Card(details,16));UpdateBoard();
  }
 }
}

