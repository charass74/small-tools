using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ShotTrick {
 internal partial class Editor {
  int selectedHandId=1;
  static string HandCaption(int id) {
   return CardCatalog.Valid(id)?CardCatalog.Name(id):"特殊牌 #"+id;
  }
  static TextBlock HandText(string title,int size,string color,bool bold=false){
   var text=Txt(title,size,color,bold);
   text.TextWrapping=TextWrapping.NoWrap;
   text.TextTrimming=TextTrimming.CharacterEllipsis;
   return text;
  }
  internal void HandPage(){
   Label("Subtitle").Text="先選一張酒詭卡，再點下方的牌位替換。右鍵點牌位可恢復原牌。";
   int count=draft.HandCount;
   if(count==0){
    Place(body,Record("存檔裡還沒有手牌","0 張","在遊戲取得手牌並存檔後，退出遊戲再重新讀取。",Muted));
    return;
   }
   int editable=draft.Order.Count(SaveData.IsHandKey);
   int offset=0;
   var palette=new UniformGrid{Rows=2,Columns=5,Margin=new Thickness(-4,4,-4,11)};
   var cards=new UniformGrid{Rows=2,Columns=4,Margin=new Thickness(-4,6,-4,8)};
   var picks=new Dictionary<int,Button>();
   var selected=HandText("",13,Green,true);
   var changed=HandText("",13,Gold,true);
   Action refresh=null;
   var restore=ButtonOf("復原手牌",delegate{Change(draft.ResetHand);Navigate(page);});
   restore.ToolTip="恢復存檔的手牌，保留其他頁的修改。";
   Place(actions,restore);
   var all=ButtonOf("全部換成此牌",delegate{Change(()=>draft.FillHand(selectedHandId));refresh();},"Small");
   all.Height=32;all.FontSize=13;all.Margin=new Thickness(14,0,0,0);
   var first=Columns(-1,0,0,0);
   Place(first,Txt("選擇酒詭卡",15,White,true));
   Place(first,selected,1);
   if(draft.Original.CanFillHand&&count<SaveData.FullHand){
    var fill=ButtonOf("補到 8 張",delegate{Change(()=>draft.FillToEight(selectedHandId));Navigate(page);},"Small");
    fill.Height=32;fill.FontSize=13;fill.Margin=new Thickness(14,0,0,0);
    fill.ToolTip="保留原有手牌，在末尾追加 "+(SaveData.FullHand-count)+" 張選擇的酒詭卡。";
    fill.Tag="hand-extend";Place(first,fill,2);
   }
   all.Tag="hand-fill";Place(first,all,3);Place(body,first);
   for(int i=1;i<=10;i++){
    int id=i;
    if(!CardCatalog.Valid(id))continue;
    var pick=ButtonOf("",delegate{selectedHandId=id;refresh();});
    pick.Tag="hand-choice-"+id;
    pick.HorizontalContentAlignment=HorizontalAlignment.Stretch;
    pick.Margin=new Thickness(4);pick.Height=46;pick.Padding=new Thickness(8,0,8,0);
    pick.ToolTip=CardCatalog.Tooltip(id);
    System.Windows.Automation.AutomationProperties.SetName(pick,pick.ToolTip.ToString());
    Place(palette,pick);picks.Add(id,pick);
   }
   Place(body,palette);
   var second=Columns(-1,0,0,0);
   var heading=Txt("",15,White,true);
   Place(second,heading);Place(second,changed,1);
   var prev=ButtonOf("上一頁",delegate{offset=Math.Max(0,offset-8);refresh();},"Small");
   var next=ButtonOf("下一頁",delegate{if(offset+8<count)offset+=8;refresh();},"Small");
   if(count>8){
    prev.Margin=next.Margin=new Thickness(8,0,0,0);
    Place(second,prev,2);Place(second,next,3);
   }
   Place(body,second);Place(body,cards);
   if(editable<count)Note((count-editable)+" 張特殊牌已鎖定，整手替換時會保留。",Gold);
   Note(draft.Original.CanFillHand?"「補到 8 張」會將所選卡加在手牌末尾。「全部換成此牌」只替換目前的牌位。":"手牌會隨遊戲發牌而改變。替換手牌時會保留技能階級。");
   refresh=delegate{
    selected.Text="已選  "+HandCaption(selectedHandId);
    foreach(var item in picks) {
     int id=item.Key;var pick=item.Value;bool active=id==selectedHandId;
     var row=Columns(23,-1);
     Place(row,HandText(id.ToString("00"),12,active?Green:Muted,true));
     var name=HandText(HandCaption(id),14,active?Green:White,true);
     name.TextAlignment=TextAlignment.Center;
     Place(row,name,1);pick.Content=row;
     pick.BorderBrush=B(active?"#67CDB0":"#383947");
     pick.Background=B(active?"#1E3937":"#22232F");
    }
    var slots=draft.Order.Where(SaveData.IsHandKey).ToArray();
    int dirty=slots.Count(draft.Changed);
    restore.IsEnabled=dirty>0;
    all.IsEnabled=slots.Any(k=>draft.Number(k)!=selectedHandId);
    all.Content=editable==count?"全部換成此牌":"替換 "+editable+" 張普通牌";
    all.ToolTip="將 "+editable+" 個可編輯牌位設為「"+HandCaption(selectedHandId)+"」。";
    changed.Text=dirty==0?"":"已修改 "+dirty+" 張";
    prev.IsEnabled=offset>0;next.IsEnabled=offset+8<count;
    heading.Text="存檔手牌    /    "+(count>8?(offset+1)+" – "+Math.Min(count,offset+8)+"  ·  共 ":"")+count+" 張";
    cards.Children.Clear();cards.Rows=Math.Min(2,(count+3)/4);
    for(int j=offset;j<Math.Min(count,offset+8);j++){
     var key=SaveData.HandKey(j);
     bool locked=!draft.Has(key),modified=!locked&&draft.Changed(key);
     int id=draft.Number(key),original=draft.Read(key);
     var tile=ButtonOf("",delegate{Change(()=>draft.Set(key,selectedHandId));refresh();});
     tile.Tag="hand-slot-"+(j+1);
     tile.Margin=new Thickness(4);tile.Height=83;
     tile.HorizontalContentAlignment=HorizontalAlignment.Stretch;
     tile.Padding=new Thickness(12,0,12,0);tile.IsEnabled=!locked;
     tile.BorderBrush=B(modified?"#A5844E":"#383947");
     tile.Background=B(modified?"#352E28":"#20212D");
     var labels=new StackPanel();
     var top=Columns(-1,0);Place(top,HandText("牌位 "+(j+1).ToString("00"),12,modified?Gold:Muted));
     Place(top,HandText(locked?"鎖定":"#"+id,12,modified?Gold:Muted,true),1);
     Place(labels,top);
     var main=HandText(HandCaption(id),17,modified?Gold:White,true);
     main.Margin=new Thickness(0,4,0,3);Place(labels,main);
     bool added=j>=draft.Original.HandCount;
     Place(labels,HandText(locked?"保留原牌":added?"新增手牌":modified?"原牌  "+HandCaption(original):"與存檔相同",12,Muted));
     tile.Content=labels;
     tile.ToolTip=locked?"保留特殊牌":draft.Labels[key]+"   ·   "+HandCaption(id)+" → "+HandCaption(selectedHandId);
     System.Windows.Automation.AutomationProperties.SetName(tile,tile.ToolTip.ToString());
     Action revert=delegate{Change(()=>draft.Set(key,original));refresh();};
     tile.PreviewMouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){if(modified&&!added){e.Handled=true;revert();}};
     tile.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(modified&&!added&&e.Key==Key.Escape){e.Handled=true;revert();}};
     Place(cards,tile);
    }
   };
   refresh();
  }
 }
}

