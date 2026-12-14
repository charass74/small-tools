using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Diagnostics;
using System.Globalization;
[assembly:AssemblyTitle("酒鬼女神的酒詭 · 修改器")]
[assembly:AssemblyDescription("Shot Trick · 酒杯透視與本機存檔編輯器")]
[assembly:AssemblyVersion("1.2.1.0")]
namespace ShotTrick {
 internal partial class Editor : Window {
  [STAThread] public static void Main() {
   try {
    var application=new Application();
    application.DispatcherUnhandledException+=delegate(object s,DispatcherUnhandledExceptionEventArgs e){
     MessageBox.Show(e.Exception.Message,"存檔修改器",MessageBoxButton.OK,MessageBoxImage.Warning);
     e.Handled=true;
    };
    var editor=new Editor();
    editor.LoadSave(SaveStore.DefaultPath);
    editor.Navigate(LivePageIndex);
    application.Run(editor);
   } catch(Exception e){ MessageBox.Show(e.GetBaseException().Message,"存檔修改器",MessageBoxButton.OK,MessageBoxImage.Error); }
  }
  internal Grid root;
  internal SaveStore store;
  internal Draft draft;
  internal int page;
  StackPanel body,actions;
  Button commit,undo;
  bool sync,busy,game,stale,demo;
  string info="",loadError="";
  DispatcherTimer timer=new DispatcherTimer();
  readonly Dictionary<string,TextBox> boxes=new Dictionary<string,TextBox>();
  readonly Dictionary<string,TextBlock> tips=new Dictionary<string,TextBlock>();
  readonly List<Button> navButtons=new List<Button>();
  static readonly string[] pages={"角色與資源","探索與線索","技能卡牌","收藏紀錄","備份與還原","酒杯透視","自訂手牌","發牌控制"};
  static readonly string[] icons={"\uE77B","\uE721","\uE8F1","\uE8B7","\uE81C","\uE7B3","\uE8A9","\uE8B1"};
  internal T Find<T>(string name) where T:FrameworkElement {return (T)root.FindName(name);}
  TextBlock Label(string n){return Find<TextBlock>(n);}
  Button Btn(string n){return Find<Button>(n);}
  Style Look(string key){return (Style)root.FindResource(key);}
  static SolidColorBrush B(string hex) {
   var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));brush.Freeze();return brush;
  }
  const string Gold="#FFD894",White="#F5F3F0",Muted="#ACAEBF",Green="#7BE3C2",Rose="#FFA9B6";
  static void Place(Panel p,UIElement e,int col=0,int row=0) {
   Grid.SetColumn(e,col);Grid.SetRow(e,row);p.Children.Add(e);
  }
  static TextBlock Txt(string s,double size=14,string color=White,bool bold=false) {
   return new TextBlock{Text=s,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
  }
  static TextBlock Glyph(string glyph,string color=Muted,int size=17){
   var t=Txt(glyph,size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;
  }
  Button ButtonOf(string label,Action callback,string style="Btn") {
   var b=new Button{Content=label,Style=Look(style)};
   b.Click+=delegate{TryDo(callback);};
   return b;
  }
  void Hook(string n,Action a){Btn(n).Click+=delegate{TryDo(a);};}
  void TryDo(Action a) {
   try {a();}catch(Exception ex) {Alert(ex.Message);}
  }
  void Alert(string text){MessageBox.Show(this,text,"存檔修改器",MessageBoxButton.OK,MessageBoxImage.Warning);}
  bool Ask(string message,string title) {
   return MessageBox.Show(this,message,title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
  }
  internal Editor(bool inTest=false) {
   demo=inTest;
   using(var input=typeof(Editor).Assembly.GetManifestResourceStream("Shell.xaml"))root=(Grid)XamlReader.Load(input);
   Title="酒鬼女神的酒詭   /   修改器 1.2.1";Background=B("#14151D");
   var work=SystemParameters.WorkArea;
   WindowStartupLocation=WindowStartupLocation.CenterScreen;
   double factor=Math.Min(1,Math.Min((work.Width-24)/945,(work.Height-53)/655));
   if(!demo&&factor<1)root.LayoutTransform=new ScaleTransform(factor,factor);
   else factor=1;
   MinWidth=930*factor;MinHeight=630*factor;
   Width=Math.Max(MinWidth,Math.Min(work.Width-20,1030*factor));
   Height=Math.Max(MinHeight,Math.Min(work.Height-14,746*factor));
   Content=root;
   body=Find<StackPanel>("Content");actions=Find<StackPanel>("PageActions");
   commit=Btn("CommitBtn");undo=Btn("UndoBtn");
   for(int i=0;i<pages.Length;i++){
    int n=i;
    var b=ButtonOf(pages[i],()=>Navigate(n),"Flat");
    b.Height=37;b.FontSize=14;b.HorizontalContentAlignment=HorizontalAlignment.Left;
    b.Padding=new Thickness(16,0,0,0);b.Margin=new Thickness(0,0,0,2);
    navButtons.Add(b);
    if(n>=LivePageIndex)Find<StackPanel>("Nav").Children.Insert(n==LivePageIndex?0:1,b);else Place(Find<StackPanel>("Nav"),b);
   }
   Hook("OpenBtn",Choose);Hook("ReloadBtn",Reload);Hook("StartBtn",Launch);
   Hook("UndoBtn",()=>{if(draft!=null){draft=new Draft(store.Data);info="已撤銷尚未寫入的修改";Navigate(page);}});
   Hook("CommitBtn",Preview);
   Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){if(!demo&&!CanDiscard())e.Cancel=true;};
   Closed+=delegate{timer.Stop();};
   PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
    if(e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control && commit.IsEnabled && page!=LivePageIndex&&page!=DealPageIndex){e.Handled=true;TryDo(Preview);}
    if(e.Key==Key.F5){e.Handled=true;TryDo(Reload);}
   };
   timer.Interval=TimeSpan.FromSeconds(2.5);
   timer.Tick+=delegate{if(!busy)RefreshState();};
   if(!demo)timer.Start();
   BeginOverlay();BeginDeals();
  }
  bool CanDiscard(){return draft==null||draft.Count==0||Ask("目前有尚未寫入的修改。要捨棄這些修改嗎？","捨棄草稿");}
  void Choose(){
   var o=new OpenFileDialog{Title="選擇遊戲的 GameData.sav",Filter="遊戲存檔 (*.sav)|*.sav",CheckFileExists=true,Multiselect=false};
   if(store!=null)o.InitialDirectory=Path.GetDirectoryName(store.FilePath);
   if(o.ShowDialog(this)==true&&CanDiscard())LoadSave(o.FileName);
  }
  void Reload(){
   if(!CanDiscard())return;
   LoadSave(store==null?SaveStore.DefaultPath:store.FilePath);
  }
  internal void LoadSave(string path) {
   try{var loaded=new SaveStore(path);Attach(loaded,"");}
   catch(Exception e){
    if(store!=null){RefreshState();Alert(e.Message);return;}
    loadError=e.Message;Navigate(0);
   }
  }
  internal void Attach(SaveStore loaded,string status) {
   store=loaded;draft=new Draft(store.Data);info=status;loadError="";stale=false;
   Label("Stage").Text="第 "+draft.Read("GameLevel")+" 關    /    LV. "+draft.Read(Draft.Level);
   Label("Summary").Text="本關獲勝 "+draft.Read("LevelWinCount")+" 次   ·   硬幣 "+draft.Read(Draft.Money);
   Label("SourceDate").Text=store.LastWrite.ToString("yyyy.MM.dd   HH:mm:ss");
   Label("FileName").Text=Path.GetFileName(store.FilePath)+"    ·    v"+draft.Read("SaveDataVersion");
   Label("FileName").ToolTip=store.FilePath;
   Navigate(page);
  }
  void RefreshState(){
   game=false;stale=false;
   try{
    if(!demo)game=SaveStore.IsGameRunning();
    if(store!=null)stale=!File.Exists(store.FilePath)||File.GetLastWriteTimeUtc(store.FilePath)!=store.LastWrite.ToUniversalTime();
   }catch{stale=true;}
   string state=store==null?"找不到存檔":stale?"存檔有更新":game?"遊戲執行中":"存檔已載入";
   var brush=B((stale||store==null)?Rose:game?Gold:Green);
   Label("State").Text=state;Label("State").Foreground=brush;Find<System.Windows.Shapes.Ellipse>("Light").Fill=brush;
   Btn("StartBtn").IsEnabled=!game&&!demo&&!setupBusy;
   UpdateFields(null);
  }
  internal void Navigate(int n) {
   page=n;boxes.Clear();tips.Clear();body.Children.Clear();actions.Children.Clear();
   Find<ScrollViewer>("Scroll").ScrollToTop();
   for(int i=0;i<pages.Length;i++) {
    var b=navButtons[i];bool on=i==n;
    b.Background=B(on?"#39312B":"#001B1C26");b.Foreground=B(on?Gold:"#BEBFCC");
    var panel=new StackPanel{Orientation=Orientation.Horizontal};
    var icon=Glyph(icons[i],on?Gold:Muted);icon.Width=33;
    Place(panel,icon);Place(panel,Txt(pages[i],14,on?Gold:"#C6C6D2",on));b.Content=panel;
    if(i==LivePageIndex){
     var flag=Txt(enabledLive?"●":"F8",12,enabledLive?Green:Gold,true);
     flag.Margin=new Thickness(29,0,0,0);Place(panel,flag);
    }
    b.IsEnabled=store!=null||i==LivePageIndex||i==DealPageIndex;
   }
   DealFlag();Label("Title").Text=pages[n];
   if(n==LivePageIndex){TablePage();RefreshState();return;}
   if(n==DealPageIndex){DealPage();RefreshState();return;}
   if(store==null){
    Label("Title").Text="開啟存檔";Label("Subtitle").Text="先進入遊戲建立進度，再按「重新讀取」，或手動選擇 GameData.sav。";
    Note(loadError,Rose);Note(SaveStore.DefaultPath);RefreshState();return;
   }
   switch(n){case 0:ResourcesPage();break;case 1:SearchPage();break;case 2:SkillsPage();break;case 3:CollectionPage();break;case 4:HistoryPage();break;case 6:HandPage();break;}
   RefreshState();
  }
  void UpdateFields(string source) {
   if(sync)return;
   sync=true;
   try{
    bool loaded=draft!=null;
    int changed=loaded?draft.Count:0;
    string err=loaded?draft.Error:"";
    foreach(var entry in boxes) {
     var k=entry.Key;var box=entry.Value;int x;
     if(k!=source&&box.Text!=draft.Raw[k])box.Text=draft.Raw[k];
     bool valid=draft.Try(k,out x),dirty=draft.Changed(k);
     box.Foreground=B(!valid?Rose:dirty?Gold:White);box.BorderBrush=B(!valid?"#BF6272":dirty?"#A88A57":"#434453");
     if(tips.ContainsKey(k)){
      tips[k].Text=dirty?"原值 "+draft.Read(k):draft.Low[k]+" – "+draft.High[k];
      tips[k].Foreground=B(dirty?Gold:Muted);
     }
    }
    bool enabled=changed>0&&!stale&&!game&&err==""&&!busy;
    commit.IsEnabled=enabled;undo.IsEnabled=changed>0;
    commit.Content=changed>0?"預覽並寫入  ("+changed+")":"預覽並寫入";
    bool onTable=page==LivePageIndex;
    commit.Visibility=undo.Visibility=(onTable||page==DealPageIndex)?Visibility.Collapsed:Visibility.Visible;
    if(page==DealPageIndex){RefreshDeal();return;}
    if(onTable){
     var note=Label("Notice");
     note.Text=hotkeyConflict?"F8 已被占用，請使用上方按鈕":enabledLive?"酒杯透視已開啟   ·   F8 可隨時關閉":"按 F8 開啟酒杯透視";
     note.Foreground=B(enabledLive?Green:Gold);note.ToolTip=note.Text;
     Label("Hint").Text="透視僅讀取本機對局。建議使用無邊框或視窗模式，切回其他程式時浮窗會隱藏。";
     return;
    }
    string main=!loaded?"等待載入存檔":stale?"遊戲或 Steam 已更新存檔，請重新讀取":err!=""?err:game?"請先退出遊戲，再寫入存檔":changed>0?"已修改 "+changed+" 項，尚未寫入":info!=""?info:"尚無修改";
    Label("Notice").Text=main;Label("Notice").ToolTip=main;
    Label("Notice").Foreground=B(!loaded||stale||err!=""?Rose:changed>0||game?Gold:info!=""?Green:White);
    Label("Hint").Text=game?"退出後請等待 Steam 同步完成。":"寫入前自動備份，可從「備份與還原」復原。";
   }finally{sync=false;}
  }
  void Launch(){
   if(demo||game)return;
   if(draft!=null&&draft.Count>0){Alert("先寫入或撤銷草稿，再啟動遊戲。");return;}
   Process.Start(new ProcessStartInfo("steam://rungameid/4150720"){UseShellExecute=true});
  }
 }
}



