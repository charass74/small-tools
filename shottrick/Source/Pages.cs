using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Diagnostics;

namespace ShotTrick {
 internal partial class Editor {
  static Border Card(UIElement child,int pad=16,string color="#20212D") {
   return new Border{Child=child,Padding=new Thickness(pad),Background=B(color),BorderBrush=B("#323340"),
     BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(11),Margin=new Thickness(0,0,0,10)};
  }
  static Grid Columns(params double[] sizes) {
   var g=new Grid();foreach(double n in sizes)g.ColumnDefinitions.Add(new ColumnDefinition{Width=n==0?GridLength.Auto:n<0?new GridLength(-n,GridUnitType.Star):new GridLength(n)});return g;
  }
  void Note(string s,string color=Muted){
   var t=Txt(s,13,color);t.Margin=new Thickness(2,4,4,12);t.LineHeight=21;Place(body,t);
  }
  void Section(string s){
   var t=Txt(s,15,White,true);t.Margin=new Thickness(1,8,0,11);Place(body,t);
  }
  void Pair(FrameworkElement a,FrameworkElement b) {
   var g=Columns(-1,13,-1); Place(g,a);Place(g,b,2);Place(body,g);
  }
  void ActionButton(string label,Action cb,string help=null) {
   var b=ButtonOf(label,cb);b.Margin=new Thickness(7,0,0,0);b.ToolTip=help;Place(actions,b);
  }
  void Change(Action a){info="";a();UpdateFields(null);}
  internal TextBox Box(string k,bool big=false) {
   var x=new TextBox{Style=Look("Num"),Text=draft.Raw[k],MaxLength=10,Width=big?116:100,FontSize=big?23:17,Height=big?44:36};
   x.ToolTip=draft.Labels[k]+"   /   "+k+"   /   "+draft.Low[k]+" 至 "+draft.High[k];
   System.Windows.Automation.AutomationProperties.SetName(x,draft.Labels[k]);
   InputMethod.SetIsInputMethodEnabled(x,false);
   x.GotKeyboardFocus+=delegate{x.SelectAll();};
   x.TextChanged+=delegate{if(!sync){info="";draft.Set(k,x.Text);UpdateFields(k);}};
   x.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
    if(e.Key==Key.Up||e.Key==Key.Down){
     int delta=e.Key==Key.Up?1:-1;
     if((Keyboard.Modifiers & ModifierKeys.Shift)!=0)delta*=10;
     Step(k,delta);e.Handled=true;
    }else if(e.Key==Key.Escape){Change(()=>draft.Set(k,draft.Read(k)));e.Handled=true;}
   };
   boxes[k]=x;return x;
  }
  void Step(string k,int count){
   int n=(int)Math.Max(draft.Low[k],Math.Min(draft.High[k],(long)draft.Number(k)+count));
   Change(()=>draft.Set(k,n));
  }
  StackPanel Stepper(string k,bool big=false) {
   var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   var minus=ButtonOf("−",()=>Step(k,-1),"Flat");var plus=ButtonOf("+",()=>Step(k,1),"Flat");
   foreach(var b in new[]{minus,plus}) {b.Width=big?34:31;b.Padding=new Thickness(0);b.FontSize=19;b.Height=35;}
   Place(p,minus);Place(p,Box(k,big));Place(p,plus);return p;
  }
  TextBlock Tip(string k){var t=Txt("",12,Muted);tips[k]=t;return t;}
  FrameworkElement Hero(string k,string symbol,string color,string fast,Action shortcut){
   if(!draft.Has(k))return Card(Txt("此存檔沒有對應紀錄",13,Muted));
   var s=new StackPanel();
   var top=Columns(30,-1,0);
   Place(top,Glyph(symbol,color,20));Place(top,Txt(draft.Labels[k],16,White,true),1);Place(top,Tip(k),2);Place(s,top);
   var lower=Columns(0,-1,0);lower.Margin=new Thickness(-9,16,0,0);
   Place(lower,Stepper(k,true));Place(lower,ButtonOf(fast,()=>Change(shortcut),"Small"),2);Place(s,lower);
   var b=Card(s,18);b.Padding=new Thickness(19,19,17,18);
   var gradient=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(color==Gold?"#302B28":"#2D252F"),(Color)ColorConverter.ConvertFromString("#20212D"),15);
   b.Background=gradient;
   return b;
  }
  FrameworkElement Row(string k,string desc,string fast,Action shortcut){
   if(!draft.Has(k))return Card(Txt("存檔暫無此項目",13,Muted));
   var g=Columns(-1,85,168,103);
   var p=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
   Place(p,Txt(draft.Labels[k],15,White,true));
   var help=Txt(desc,12,Muted);help.Margin=new Thickness(0,3,8,0);Place(p,help);Place(g,p);
   var range=Tip(k);range.HorizontalAlignment=HorizontalAlignment.Center;Place(g,range,1);
   Place(g,Stepper(k),2);
   var quick=ButtonOf(fast,()=>Change(shortcut),"Small");quick.HorizontalAlignment=HorizontalAlignment.Right;
   Place(g,quick,3);var row=Card(g,14);row.Padding=new Thickness(18,12,17,12);return row;
  }
  FrameworkElement Record(string title,string value,string detail="",string color=White){
   var g=Columns(-1,0);var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
   Place(labels,Txt(title,14,White,true));
   if(detail!=""){var d=Txt(detail,12,Muted);d.Margin=new Thickness(0,4,10,0);Place(labels,d);}
   Place(g,labels);var v=Txt(value,14,color,true);v.MaxWidth=275;v.TextAlignment=TextAlignment.Right;Place(g,v,1);
   return Card(g,14);
  }
  void ResourcesPage(){
   Label("Subtitle").Text="輸入數字或按 ＋／− 微調。金色數字代表尚未寫入的修改。";
   ActionButton("一鍵補給",()=>Change(draft.TopUp),"硬幣設為 999。若正在探索，同時補滿剩餘次數並將該時段醉度歸零。");
   ActionButton("一鍵強化",()=>{draft.Boost();info="";Navigate(0);},"在草稿中設定 999 硬幣、20 級、經驗至少 1934、醉度上限至少 99，已有技能升至 3 階。若正在探索，同時醒酒並補到至少 99 次。");
   Pair(Hero(Draft.Money,"\uE8C7",Gold,"補到 999",()=>draft.Set(Draft.Money,999)),
        Hero(Draft.Cap,"\uE9CA",Rose,"調至 99",()=>draft.Set(Draft.Cap,99)));
   Section("成長與加成");
   Place(body,Row(Draft.Level,"玩家等級與劇情關卡分開儲存。","設為 20",()=>draft.Set(Draft.Level,20)));
   Place(body,Row(Draft.Xp,"累積經驗獨立調整，請留意等級。","增加 100",()=>Step(Draft.Xp,100)));
   if(draft.Has(Draft.Bonus)){
    Place(body,Row(Draft.Bonus,"此數值可為負，歸零可消除扣減。","歸零",()=>draft.Set(Draft.Bonus,0)));
    var g=Columns(0,-1);
    var link=ButtonOf(draft.Link?"✓  已連動":"啟用連動",delegate{
     if(!draft.Link&&draft.Error!=""){Alert(draft.Error);return;}
     draft.Link=!draft.Link;
     if(draft.Link){draft.Set(Draft.Cap,draft.Number(Draft.Cap));}
     Navigate(0);
    },draft.Link?"Small":"Btn");
    link.ToolTip="切換醉度上限、等級及持續加成之間的連動。重新啟用時以目前上限為準。";
    Place(g,link);
    var desc=Txt(draft.Link?"醉度上限 = "+draft.BaseTerm+" ＋ 玩家等級 ＋ 持續加成。更改上限會同步調整加成。":"目前分開編輯。遊戲讀檔時可能會依等級和加成重算醉度上限。",12,Muted);
    desc.Margin=new Thickness(12,0,0,0);Place(g,desc,1);g.Margin=new Thickness(0,3,0,0);Place(body,g);
   }
  }
  string[] Items(string key) {string[] a;return store.Data.Lists.TryGetValue(key,out a)?a:new string[0];}
  string SavedName(string key){string v;return store.Data.Names.TryGetValue(key,out v)?v:"—";}
  string Spot(string n) {
   switch(n){
    case "RabbitUnderFamTable":return "法姆的桌下";
    case "RabbitBox":return "箱子裡";
    case "RabbitFamRoomChair":return "法姆房間的椅子";
    default:return n;
   }
  }
  bool reveal=false;
  void SearchPage(){
   Label("Subtitle").Text=draft.Active?"修改目前的探索階段。進入下一階段後，遊戲可能重新計算次數。":"目前沒有進行中的探索，開始探索並存檔後即可編輯。";
   if(draft.Active){
    if(draft.Has(Draft.Limit)&&draft.Has(Draft.Left))ActionButton("探索 99 次",()=>Change(()=>draft.FillSearch(99)),"同時將剩餘次數與上限設為 99。");
    Pair(Hero(Draft.Drunk,"\uE9CA",Rose,"醒酒",()=>draft.Set(Draft.Drunk,0)),
         Hero(Draft.Left,"\uE721",Gold,"補滿",()=>draft.Set(Draft.Left,draft.Number(Draft.Limit))));
    if(draft.Has(Draft.Limit)) Place(body,Row(Draft.Limit,"剩餘次數需在上限之內。","同步補滿",()=>draft.FillSearch(draft.Number(Draft.Limit))));
   }
   Section("兔子與筆記");
   var clues=store.Data.Names.Keys.Where(x=>x.StartsWith("SearchState.RabbitAssignments[")&&x.EndsWith(".SpotName")).OrderBy(x=>x).ToArray();
   if(clues.Length==0){Note("這份存檔沒有兔子位置紀錄。");return;}
   int found=clues.Count(k=>draft.Read(k.Replace(".SpotName",".bFound"))!=0);
   var head=Columns(-1,0);Place(head,Txt("已找到 "+found+" / "+clues.Length+" 隻兔子   ·   顯示位置會揭露探索解答。",13,Muted));
   Place(head,ButtonOf(reveal?"收起線索":"顯示位置",()=>{reveal=!reveal;Navigate(1);},"Small"),1);
   head.Margin=new Thickness(0,2,0,12);Place(body,head);
   if(reveal)foreach(string k in clues) {
    bool done=draft.Read(k.Replace(".SpotName",".bFound"))!=0;
    Place(body,Record(Spot(SavedName(k)),done?"已找到":"待尋找",SavedName(k.Replace(".SpotName",".MemoID"))+"    ·    "+SavedName(k),done?Green:Gold));
   }
  }
  void SkillsPage(){
   var keys=draft.Order.Where(x=>x.StartsWith(Draft.Skills,StringComparison.Ordinal)).ToArray();
   var held=Enumerable.Range(0,draft.HandCount).Select(i=>draft.Number(SaveData.HandKey(i)).ToString()).ToArray();
   Label("Subtitle").Text="編輯已有升階紀錄的卡牌。0 是基礎階，3 是最高階，出牌仍會受到醉度影響。";
   if(keys.Length==0){Note("目前尚無可修改的升階紀錄。先在遊戲中升級一張卡，再重新讀取。");return;}
   ActionButton("全部升至 3",()=>Change(draft.MaxSkills),"只調整清單內的卡牌，保留持有和已讀紀錄。");
   foreach(var k in keys){
    var key=k;string id=k.Substring(Draft.Skills.Length);
    bool current=held.Contains(id);
    Place(body,Row(key,(current?"目前持有   ·   ":"")+"存檔階級 "+draft.Read(k)+"   /   3","最高階",()=>draft.Set(key,3)));
   }
   Note("手牌 ID（含草稿）    "+Join(held));
  }
  string Join(string[] a){return a.Length==0?"尚無紀錄":String.Join("、",a);}
  string Soul(string id){
   string stem=id.Substring(id.LastIndexOf('_')+1);
   string code=stem.TrimEnd('0','1','2','3','4','5','6','7','8','9');
   string rank=stem.Substring(code.Length).TrimStart('0');
   var titles=new Dictionary<string,string>{{"GREED","貪婪"},{"DAREKA","迷途"},{"SLOTH","怠惰"},{"WRATH","憤怒"},{"ENVY","嫉妒"},{"GLUTTONY","暴食"},{"SILVER","銀色"},{"GOLD","金色"},{"CHARITY","慈愛"},{"HOPE","希望"},{"BLESSED","祝福"},{"DRUNKARD","酒鬼"},{"REJECTION","拒絕"},{"ICE","冰"},{"PRIDE","傲慢"},{"LUST","色慾"}};
   string title;return titles.TryGetValue(code,out title)?title+"之魂 "+rank:stem;
  }
  void CollectionPage(){
   Label("Subtitle").Text="以下是存檔的收集紀錄，只供查看。取得次數與目前生效的效果分開記錄。";
   Pair(Record("解鎖酒款",Items("UnlockedDrinkIDs").Length+" 種","ID   "+Join(Items("UnlockedDrinkIDs")),Gold),
        Record("取得筆記",Items("AcquiredTipIDs").Length+" 份","已讀 "+Items("ReadTipIDs").Length+" 份",Gold));
   var next=Items("PendingNextRoundSoulIDs");
   Place(body,Record("下回合靈魂",Join(next.Select(Soul).ToArray()),"待生效的紀錄",Green));
   var souls=store.Data.Values.Where(k=>k.Key.StartsWith("AcquiredSoulCounts:")).ToArray();
   Section("取得過的靈魂    /    "+souls.Length);
   for(int i=0;i<souls.Length;i+=2){
    Func<int,FrameworkElement> one=j=>{
     if(j>=souls.Length)return new Border();
     var item=souls[j];string name=item.Key.Split(':')[1];var entry=Record(Soul(name),"× "+item.Value,name.Replace("SOULS_",""),Gold);entry.ToolTip=name;return entry;
    };
    Pair(one(i),one(i+1));
   }
  }
 }
}
