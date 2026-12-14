using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows.Media;

namespace ShotTrick {
 internal partial class Editor {
  void Preview(){
   RefreshState(); if(!commit.IsEnabled||demo)return;
   var changes=draft.Changes();
   var proposed=SaveData.Parse(store.Data.Apply(changes));
   foreach(var item in changes) if(proposed.Values[item.Key]!=item.Value)
    throw new InvalidDataException("寫入預覽驗證失敗，請重新讀取。");
   if(!Review(changes))return;
   busy=true;
   try{
    store.Commit(changes);
    Attach(store,"已寫入 "+changes.Count+" 項並驗證，原存檔已備份");
   }finally{busy=false;RefreshState();}
  }
  bool Review(Dictionary<string,int> changes) {
   var wnd=ReviewWindow(changes);
   wnd.Owner=this;
   return wnd.ShowDialog()==true;
  }
  internal Window ReviewWindow(Dictionary<string,int> changes) {
   var wnd=new Window{WindowStartupLocation=WindowStartupLocation.CenterOwner,
    Title="確認修改",Width=520,Height=Math.Min(demo?674:ActualHeight-22,365+changes.Count*39),
    Background=B("#1B1C26"),Foreground=B(White),FontFamily=root.GetValue(TextBlock.FontFamilyProperty) as FontFamily,
    ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize};
   var wrap=new DockPanel{Margin=new Thickness(24,22,24,21),Background=B("#1B1C26")};
   wrap.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=root.FindResource(typeof(System.Windows.Controls.Primitives.ScrollBar));
   wnd.Content=wrap;
   var intro=new StackPanel();DockPanel.SetDock(intro,Dock.Top);
   Place(intro,Txt("確認寫入 "+changes.Count+" 項修改",21,White,true));
   var source=Txt(store.FilePath,12,Muted);source.Margin=new Thickness(0,9,0,16);source.MaxHeight=53;source.ToolTip=store.FilePath;
   Place(intro,source);Place(wrap,intro);
   var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);
   string tip="請確認遊戲已退出且 Steam 同步完成。寫入前會自動備份目前進度。";
   if(changes.ContainsKey(Draft.Level)||changes.ContainsKey(Draft.Xp))tip+=" 等級和經驗各自儲存，遊戲可能在讀檔時重新計算。";
   if(changes.ContainsKey(SaveData.HandLength))tip+=" 本次會補到 8 張。";
   else if(changes.Keys.Any(SaveData.IsHandKey))tip+=" 本次替換手牌會保留原有張數。";
   var foot=Txt(tip,13,Gold);foot.Margin=new Thickness(0,12,0,15);foot.LineHeight=21;Place(footer,foot);
   var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
   var cancel=ButtonOf("返回修改",()=>wnd.DialogResult=false,"Flat");cancel.IsCancel=true;cancel.Margin=new Thickness(0,0,10,0);
   Place(buttons,cancel);Place(buttons,ButtonOf("備份並寫入",()=>wnd.DialogResult=true,"Primary"));Place(footer,buttons);
   Place(wrap,footer);
   var list=new StackPanel();
   foreach(var c in changes){
    bool hand=SaveData.IsHandKey(c.Key);
    var line=hand?Columns(-1,136,30,136):Columns(-1,75,38,80);line.Height=changes.Count>9?29:38;
    Place(line,Txt(draft.Labels[c.Key],14,White,true));
    int from=draft.Read(c.Key);
    string oldText=hand?(from==0?"空位":"#"+from+"  "+HandCaption(from)):from.ToString();
    string newText=hand?"#"+c.Value+"  "+HandCaption(c.Value):c.Value.ToString();
    Place(line,HandText(oldText,hand?14:15,Muted),1);Place(line,Txt("→",17,Muted),2);
    Place(line,HandText(newText,hand?14:16,Gold,true),3);
    line.ToolTip=oldText+" → "+newText;
    Place(list,line);
   }
   Place(wrap,new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
   return wnd;
  }
  int historyLimit=20;
  void HistoryPage(){
   Label("Subtitle").Text="每次寫入與還原前都會備份原檔。此處只顯示目前路徑的備份。";
   ActionButton("備份資料夾",()=>{if(!demo){Directory.CreateDirectory(store.BackupDir);Process.Start(new ProcessStartInfo(store.BackupDir){UseShellExecute=true});}});
   ActionButton("立即備份",()=>{
    if(demo)return;
    store.Backup();info="已備份磁碟上的存檔";Navigate(4);
   },"備份目前磁碟上的檔案，草稿會繼續保留。");
   var current=Record("目前存檔","v"+draft.Read("SaveDataVersion"),store.FilePath,Green);
   Place(body,current);
   string[] files;
   try{files=store.Backups();}catch(Exception e){Note(e.Message,Rose);return;}
   Section("備份紀錄    /    "+files.Length);
   if(files.Length==0){Note("還沒有備份。第一次寫入時會自動建立，也可以按「立即備份」保留目前進度。");return;}
   foreach(var f in files.Take(historyLimit)) {
    string path=f;
    try{
     var file=new FileInfo(path);if(file.Length>16*1024*1024 ||(file.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
     var data=SaveData.Parse(File.ReadAllBytes(path));
     var v=data.Values;
     var when=file.LastWriteTime.ToString("yyyy.MM.dd   HH:mm:ss");
     string brief="LV. "+v[Draft.Level]+"     /     硬幣 "+v[Draft.Money]+"     /     醉度上限 "+v[Draft.Cap];
     if(data.HandCount>0){
      string hand=String.Join("、",Enumerable.Range(0,Math.Min(8,data.HandCount)).Select(i=>HandCaption(v[SaveData.HandKey(i)])));
      brief+="\n手牌    "+hand+(data.HandCount>8?" 等 "+data.HandCount+" 張":"");
     }
     var line=Columns(-1,0);var labels=new StackPanel();
     Place(labels,Txt(when,15,White,true));var desc=Txt(brief,12,Muted);desc.Margin=new Thickness(0,4,0,0);Place(labels,desc);
     Place(line,labels);var b=ButtonOf("還原此份",()=>Restore(path,when,brief),"Small");
     Place(line,b,1);line.ToolTip=path;Place(body,Card(line,15));
    }catch{Place(body,Record("無法驗證這份備份","略過",Path.GetFileName(path),Rose));}
   }
   if(files.Length>historyLimit)Place(body,ButtonOf("顯示更多",()=>{historyLimit+=20;Navigate(4);}));
  }
  void Restore(string path,string stamp,string summary){
   if(demo)return;
   RefreshState();
   if(stale||game){Alert("請先關閉遊戲，等待同步完成，再按「重新讀取」。");return;}
   if(!Ask("要還原 "+stamp+" 的存檔嗎？\n\n"+summary+"\n\n目前存檔會先自動備份。"+(draft.Count>0?"尚未寫入的草稿會捨棄。":""),"還原存檔"))return;
   store.Restore(path);Attach(store,"已還原備份，還原前的進度也已備份");
  }
 }
}
