using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Security.Cryptography;
using ShotTrick;
class Tests {
 static void Assert(bool ok,string what){if(!ok)throw new Exception(what);Console.WriteLine("PASS "+what);}
 static void Reject(Action fn,string what){
  try{fn();}catch(Exception e){Console.WriteLine("PASS blocked "+what+" ("+e.GetType().Name+")");return;}
  throw new Exception("not blocked "+what);
 }
 static void Render(Editor e,int n,string dir,int w=1014,int h=700,string tag="") {
  e.Navigate(n);
  e.root.Measure(new Size(w,h));e.root.Arrange(new Rect(0,0,w,h));e.root.UpdateLayout();
  var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);image.Render(e.root);
  var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
  using(var s=File.Create(Path.Combine(dir,"view"+n+tag+".png")))encoder.Save(s);
  var scroll=e.Find<ScrollViewer>("Scroll");
  Console.WriteLine("View "+n+tag+" extra height "+scroll.ScrollableHeight+" / width "+scroll.ExtentWidth);
 }
 static void CheckHud(){
  var args=new System.Windows.Interop.HwndSourceParameters("ShotTrick test surface",1366,768);
  args.WindowStyle=unchecked((int)0x80000000);
  args.SetPosition(-10000,-10000);
  using(var source=new System.Windows.Interop.HwndSource(args)){
   var overlay=new TableOverlay();
   try{
    var ui=new Editor(true);
    ui.Navigate(5);
    foreach(bool expected in new[]{true,false}){
     var key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,source,0,System.Windows.Input.Key.F8);
     key.RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent;ui.RaiseEvent(key);
     Assert(key.Handled&&ui.Find<TextBlock>("Notice").Text.Contains("已開啟")==expected,"F8 in editor " + (expected?"on":"off"));
    }
    ui.Close();
    overlay.PositionOn(source.Handle,new TableFrame("等待發杯"),false,0,100);
    overlay.UpdateLayout();
    Assert(overlay.IsVisible&&!overlay.IsHitTestVisible&&!overlay.ShowActivated,"HUD idle, non-interactive");
    double old=overlay.Height;
    overlay.PositionOn(source.Handle,new TableFrame("已讀取 3 杯",Editor.Example()),true,2,125);
    overlay.UpdateLayout();
    Assert(overlay.Height>old&&overlay.IsVisible,"HUD active, reversed, resized");
    overlay.PositionOn(IntPtr.Zero,new TableFrame("等待發杯"),true,2,125);
    Assert(!overlay.IsVisible,"hide HUD with no target");
   }finally{overlay.Close();}
  }
 }
 [STAThread] static int Main(string[] args) {
  try {
   var app=new Application();
   app.ShutdownMode=ShutdownMode.OnExplicitShutdown;BoardTests.Run();CheckHud();
   string path=args.Length>0?Path.GetFullPath(args[0]):SaveStore.DefaultPath;
   if(args.Length>1)Assert(LiveTable.Supported(args[1]),"local 1.0.1.3088 image verified");
   Assert(!LiveTable.Supported(path),"reject unrelated file");
   var bytes=File.ReadAllBytes(path);
   var dir=Path.Combine(Environment.CurrentDirectory,"test-"+Guid.NewGuid().ToString("N").Substring(0,9));
   Directory.CreateDirectory(dir); Console.WriteLine("TEST_FOLDER "+dir);
   string sample=Path.Combine(dir,"Demo.sav");
   File.WriteAllBytes(sample,bytes);
   var st=new SaveStore(sample,dir);
   HandTests.Run(bytes);ModSetupTests.Run(dir);DealChannelTests.Run(dir);
   Assert(CardCatalog.Bonus(90)==4&&CardCatalog.Bonus(120)==0&&CardCatalog.Bonus(91)==-1&&
    Enumerable.Range(1,12).Select(i=>CardCatalog.Bonus(i*10)).SequenceEqual(new[]{0,0,0,0,8,5,9,6,4,10,7,0}),"12 drink to trick mappings");
   if(args.Length>1)Assert(String.Equals(Path.GetDirectoryName(args[1]),ModSetup.Locate(),StringComparison.OrdinalIgnoreCase),"automatic Steam game directory");
   if(st.Data.CanFillHand){
    var chosen=new Draft(st.Data);chosen.FillToEight(4);chosen.FillHand(9);
    var oldFile=st.Commit(chosen.Changes());
    Assert(st.Data.HandCount==8 && st.Data.Lists["CurrentSkillItemIDs"].All(v=>v=="9"),"fill and save 8 chosen cards");
    st.Restore(oldFile);
    Assert(File.ReadAllBytes(sample).SequenceEqual(bytes),"hand expansion restore byte-exact");
   }
   var d=new Draft(st.Data);
   Console.WriteLine("Save format "+d.Read("SaveDataVersion")+"; parsed "+st.Data.Values.Count+" values / "+d.Order.Count+" draft inputs");
   Assert(d.Count==0 && d.Error=="" && st.Data.Apply(d.Changes()).SequenceEqual(bytes),"zero-edit roundtrip");
   Reject(()=>SaveData.Parse(bytes.Take(bytes.Length-1).ToArray()),"truncated data");
   var wrong=(byte[])bytes.Clone();wrong[0]=0;Reject(()=>SaveData.Parse(wrong),"bad format");
   Reject(()=>st.Data.Apply(new Dictionary<string,int>{{"SaveDataVersion",1}}),"protected property");
   Reject(()=>new SaveStore(path,dir),"game file as dummy");
   var e=new Editor(true);
   e.Navigate(5);
   Assert(e.Find<Button>("CommitBtn").Visibility==Visibility.Collapsed,"overlay available without a save");
   e.Attach(st,"");
   Render(e,7,dir);
   Render(e,7,dir,916,589,"-mini");Render(e,6,dir);
   if(e.draft.Original.CanFillHand)e.draft.FillToEight(9);
   e.draft.Set(SaveData.HandKey(0),4);
   Render(e,6,dir,1014,700,"-new");
   Render(e,6,dir,916,589,"-mini");
   e.draft.ResetHand();
   Assert(e.draft.Count==0,"hand-only undo");
   Render(e,5,dir);
   ((Button)e.Find<StackPanel>("PageActions").Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   e.PushFrame(new TableFrame("已讀取 3 杯",Editor.Example()),42);
   Render(e,5,dir,1014,700,"-cups");
   Render(e,5,dir,916,589,"-small");
   Assert(e.Find<TextBlock>("Notice").Text.Contains("已開啟"),"live controls on");
   var strip=new GlassStrip(true);strip.Present(Editor.Example(),"",false);
   strip.Measure(new Size(364,88));strip.Arrange(new Rect(0,0,364,88));strip.UpdateLayout();
   var snap=new RenderTargetBitmap(364,88,96,96,PixelFormats.Pbgra32);snap.Render(strip);
   var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(snap));
   using(var file=File.Create(Path.Combine(dir,"strip.png")))png.Save(file);
   e.PushFrame(new TableFrame("洗牌中"),42);e.ToggleLive();
   Assert(e.Find<TextBlock>("Notice").Text.Contains("按 F8")&&e.draft.Count==0&&File.ReadAllBytes(sample).SequenceEqual(bytes),"live off and save untouched");
   Render(e,0,dir);
   Render(e,1,dir);
   Render(e,2,dir);
   Render(e,3,dir);
   Render(e,4,dir);
   e.Navigate(0);
   var buttons=e.Find<StackPanel>("PageActions").Children;
   ((Button)buttons[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Assert(e.draft.Number(Draft.Money)==999 && e.draft.Number(Draft.Level)==20 && e.draft.Number(Draft.Xp)>=1934 && e.draft.Number(Draft.Cap)>=99 && e.draft.Error=="","quick boost UI action");
   var dialog=e.ReviewWindow(e.draft.Changes());
   var panel=(FrameworkElement)dialog.Content;
   int pw=(int)dialog.Width-16,ph=(int)dialog.Height-39;
   panel.Measure(new Size(pw,ph));panel.Arrange(new Rect(0,0,pw,ph));panel.UpdateLayout();
   var preview=new RenderTargetBitmap(pw,ph,96,96,PixelFormats.Pbgra32);preview.Render(panel);
   var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(preview));
   using(var file=File.Create(Path.Combine(dir,"view-confirm.png")))enc.Save(file);
   dialog.Close();
   e.Find<Button>("UndoBtn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Assert(e.draft.Count==0&&File.ReadAllBytes(sample).SequenceEqual(bytes),"undo draft leaves file untouched");
   d=e.draft;
   d.Set(Draft.Money,"1000");Assert(d.Error!="","coin max guard");
   d.Set(Draft.Money,"");Assert(d.Error!="","empty input");
   d.Set(Draft.Money,"00040");Assert(d.Number(Draft.Money)==40,"numeric input");
   int priorLevel=d.Number(Draft.Level);
   d.TopUp();d.Set(Draft.Cap,99);d.Set(Draft.Level,20);
   if(d.Link)Assert(d.Number(Draft.Cap)==119-priorLevel&&d.Number(Draft.Bonus)==85-priorLevel,"linked level and persistent bonus");
   d.Set(Draft.Cap,99);
   d.Set(Draft.Xp,1934);
   if(d.Active&&d.Has(Draft.Limit)&&d.Has(Draft.Left)){
    d.FillSearch(99);d.Set(Draft.Left,100);Assert(d.Error!="","search limit");
    d.Set(Draft.Left,99);
   }
   d.MaxSkills();d.Set(Draft.Money,d.Read(Draft.Money)==999?998:999);var changes=d.Changes();
   Assert(changes.Count>0,"pending edits");
   Render(e,0,dir,1014,700,"-changed");
   Render(e,0,dir,916,589,"-mini");
   string backup=st.Commit(changes);
   Assert(File.ReadAllBytes(backup).SequenceEqual(bytes),"backup exact");
   Assert(changes.All(c=>st.Data.Values[c.Key]==c.Value),"committed all changes");
   var altered=File.ReadAllBytes(sample);
   var parsed=SaveData.Parse(altered);
   Assert(parsed.Values.Where(f=>!changes.ContainsKey(f.Key)).All(x=>x.Value==d.Original.Values[x.Key]),"untouched properties");
   Assert(altered.Length==bytes.Length && parsed.Apply(changes.ToDictionary(c=>c.Key,c=>d.Original.Values[c.Key])).SequenceEqual(bytes),"only requested byte ranges changed");
   string before=st.Restore(backup);
   Assert(File.ReadAllBytes(before).SequenceEqual(altered)&&File.ReadAllBytes(sample).SequenceEqual(bytes),"backup before restore + byte-exact restore");
   e.Attach(st,"");Render(e,4,dir,1014,700,"-backups");
   File.WriteAllBytes(sample,altered); File.SetLastWriteTimeUtc(sample,st.LastWrite.ToUniversalTime());
   Reject(()=>st.Commit(changes),"stale input with same timestamp");
   Assert(File.ReadAllBytes(sample).SequenceEqual(altered),"stale data preserved");
   st.Reload();Reject(()=>st.Restore(sample),"non-history file");
   Assert(Directory.GetFiles(dir,"*.old").Length==0&&Directory.GetFiles(dir,"*.tmp").Length==0,"atomic staging cleanup");
   Assert(File.ReadAllBytes(path).SequenceEqual(bytes),"source unchanged");
   Console.WriteLine("DONE");return 0;
  }catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
 }
}



