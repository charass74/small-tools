using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ShotTrick {
 internal partial class Editor {
  const int DealPageIndex=7;
  readonly DealChannel deal=new DealChannel(DealChannel.DefaultDir);
  readonly DispatcherTimer pulse=new DispatcherTimer();
  string gameBin="",dealInfo="",modePick="once";
  int cardPick=1,writeErrors;
  bool setupBusy,dealError,enabledMod;
  TextBlock dealStatus;
  Button stopDeal,armDeal;
  void BeginDeals(){
   if(demo)return;
   pulse.Interval=TimeSpan.FromMilliseconds(850);
   pulse.Tick+=delegate{
    if(!deal.Active)return;
    try{
     deal.Tick(DealChannel.Now());writeErrors=0;
    }catch(Exception ex){
     if(ex is IOException && ++writeErrors<3)return;
     deal.Stop();dealError=true;dealInfo="已暫停發牌。"+ex.Message;
    }
    if(page==DealPageIndex)RefreshDeal();
    DealFlag();
   };
   pulse.Start();
   Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){
    if(setupBusy){e.Cancel=true;Alert("正在處理模組檔案，請等操作完成再關閉。");}
   };
   Closed+=delegate{pulse.Stop();deal.Dispose();};
  }
  void DealFlag(){
   if(navButtons.Count<=DealPageIndex)return;
   var panel=navButtons[DealPageIndex].Content as StackPanel;
   if(panel==null)return;
   if(panel.Children.Count==2){var dot=Txt("●",12,Green,true);dot.Margin=new Thickness(29,0,0,0);Place(panel,dot);}
   panel.Children[2].Visibility=deal.Active?Visibility.Visible:Visibility.Collapsed;
  }
  string DealState(){
   switch(deal.State){
    case "connecting":return "等待遊戲回報";
    case "offline":return "尚未收到模組回報。請確認安裝後已重新啟動遊戲。";
    case "wait":return "模組已連線，等待進入對局";
    case "ready":return "模組已連線，等待發牌";
    case "hit":return "本回合已發牌，等待下一回合";
    case "done":return "已收到「"+CardCatalog.Name(deal.Id)+"」  ·  單次指定已結束";
    case "settle":return "等待手牌穩定";
    case "nocard":return "找不到指定卡牌的資料，請確認酒詭卡已開放。";
    case "declined":return "本次未確認換牌，等待下一次發牌";
    case "missing":return "遊戲未提供換牌功能，請檢查版本。";
    case "error":return "讀取手牌失敗，正在重試";
   }
   return enabledMod?"選好卡牌和模式，按「套用發牌」開始。":"先安裝發牌模組，再從 Steam 啟動遊戲。";
  }
  void RefreshDeal(){
   if(page!=DealPageIndex||dealStatus==null)return;
   bool marked=deal.Active;
   string who=(deal.Mode=="each"?"每回合":"下一張")+"  ·  "+CardCatalog.Name(deal.Id);
   string what=dealInfo.Length>0?dealInfo:DealState();
   dealStatus.Text=what;
   dealStatus.Foreground=B(dealError||deal.State=="error"||deal.State=="missing"?Rose:marked||deal.State=="done"?Green:Muted);
   stopDeal.IsEnabled=marked&&!setupBusy;
   armDeal.IsEnabled=!setupBusy&&(!enabledMod||!marked||deal.Id!=cardPick||modePick!=deal.Mode);
   var notice=Label("Notice");
   notice.Text=marked?who+"   /   已確認 "+deal.Hits+" 次":setupBusy?"請稍候":enabledMod?"發牌控制已關閉":"發牌模組尚未安裝";
   notice.Foreground=B(marked?Green:Gold);notice.ToolTip=notice.Text;
   Label("Hint").Text=marked?"修改器可最小化。按「停止」或關閉程式後，恢復遊戲原本的發牌方式。":"此頁控制遊戲中的新牌。替換存檔裡已有的牌，請到「自訂手牌」。";
   DealFlag();
  }
  void ChooseGame(){
   var dialog=new OpenFileDialog{Filter="遊戲主程式|"+LiveTable.ProcessName+".exe",Title="選擇遊戲 Binaries\\Win64 資料夾中的主程式"};
   if(!String.IsNullOrWhiteSpace(gameBin))dialog.InitialDirectory=gameBin;
   if(dialog.ShowDialog(this)!=true)return;
   if(!LiveTable.Supported(dialog.FileName))throw new IOException("請選擇遊戲 1.0.1.3088 的 Win64 主程式。");
   gameBin=System.IO.Path.GetDirectoryName(dialog.FileName);dealInfo="";dealError=false;
   Navigate(DealPageIndex);
  }
  void StopDeals(){
   deal.Stop();dealInfo="已停止指定，接下來由遊戲正常發牌。";dealError=false;
   RefreshDeal();
  }
  async void ApplyDeal(){
   if(demo||setupBusy)return;
   if(!enabledMod){ManageMod(false,false);return;}
   setupBusy=true;dealInfo="正在核對遊戲版本…";dealError=false;RefreshDeal();
   try{
    string target=System.IO.Path.Combine(gameBin,LiveTable.ProcessName+".exe");
    if(!await Task.Run(()=>LiveTable.Supported(target)))throw new IOException("遊戲版本有變動，請先移除舊模組。");
    if(!ModSetup.HasRuntime(gameBin)||!File.Exists(System.IO.Path.Combine(gameBin,@"ue4ss\Mods\ShotTrickDeal\Scripts\main.lua")))
     throw new IOException("缺少模組檔案，請先移除再安裝。");
    deal.Begin(modePick,cardPick,DealChannel.Now());writeErrors=0;dealInfo="";
   }catch(Exception e){deal.Stop();dealError=true;dealInfo=e.Message;}
   finally{setupBusy=false;DealFlag();if(page==DealPageIndex)Navigate(page);}
  }
  async void ManageMod(bool remove,bool offline){
   if(demo||setupBusy||deal.Active)return;
   try{
    if(String.IsNullOrEmpty(gameBin)){ChooseGame();if(String.IsNullOrEmpty(gameBin))return;}
    if(SaveStore.IsGameRunning())throw new IOException("請完整退出遊戲後再安裝或移除模組。");
    string archive=null;
    bool has=ModSetup.HasRuntime(gameBin);
    if(!remove&&!has&&offline){
     var dialog=new OpenFileDialog{Filter="UE4SS v4.0.0|*.zip",Title="選擇官方 UE4SS_v4.0.0.zip"};
     if(dialog.ShowDialog(this)!=true)return;
     archive=dialog.FileName;
    }else if(!remove&&!has){
     archive=ModSetup.FindOffline();
    }
    string source=archive==null?"從 GitHub 下載官方 UE4SS 4.0.0 並核對 SHA-256，":
      "使用以下本機壓縮檔，核對 SHA-256 後離線安裝。\n"+archive+"\n\n";
    string note=remove?"移除這次安裝的發牌模組，保留共用元件和已變更的檔案。":
     (has?"沿用現有 UE4SS，新增 ShotTrickDeal 模組。":source+"安裝 UE4SS 與 ShotTrickDeal 模組。")+
     "\n\n安裝前會備份現有進度。第三方模組會隨遊戲載入，若遇啟動異常可回到這裡移除。";
    if(!Ask(note+"\n\n"+gameBin+"\n\n是否繼續？",remove?"移除發牌模組":"安裝發牌模組"))return;
    setupBusy=true;dealError=false;dealInfo=remove?"正在移除模組…":"正在檢查檔案並安裝模組…";
    string path=gameBin;
    Navigate(DealPageIndex);
    await Task.Run(delegate{
     if(remove){ModSetup.Remove(path);return;}
     if(File.Exists(SaveStore.DefaultPath))new SaveStore(SaveStore.DefaultPath).Backup();
     ModSetup.Install(path,archive);
    });
    dealInfo=remove?"發牌模組已移除。":"安裝完成。按「套用發牌」後從 Steam 啟動遊戲。";
   }catch(Exception ex){dealError=true;dealInfo=ex.Message;}
   finally{setupBusy=false;if(page==DealPageIndex)Navigate(page);}
  }
  void DealPage(){
   if(!demo&&gameBin.Length==0)gameBin=ModSetup.Locate();
   enabledMod=!demo&&ModSetup.Installed(gameBin);
   Label("Subtitle").Text="選擇要收到的酒詭卡，指定下一張或每回合的第一張普通牌。";
   stopDeal=ButtonOf("停止",StopDeals,"Flat");stopDeal.Margin=new Thickness(0,0,8,0);Place(actions,stopDeal);
   armDeal=ButtonOf(enabledMod?"套用發牌":"安裝發牌模組",ApplyDeal,"Primary");Place(actions,armDeal);
   var row=Columns(-1,12,-1);
   for(int i=0;i<2;i++){
    string mode=i==0?"once":"each";bool active=modePick==mode;
    var b=ButtonOf("",()=>{modePick=mode;Navigate(DealPageIndex);});
    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Height=76;b.IsEnabled=!setupBusy;b.Tag="mode-"+mode;
    b.Background=B(active?"#383027":"#20212D");b.BorderBrush=B(active?"#EFC27E":"#3A3B4A");
    var inner=new StackPanel();var title=Columns(-1,0);
    Place(title,Txt(i==0?"只改下一張":"每回合固定",16,active?Gold:White,true));
    Place(title,Txt(active?"●":"○",15,active?Gold:Muted),1);Place(inner,title);
    var text=Txt(i==0?"確認取得指定卡後自動停止":"每回合一次，保留其他獎勵牌",12,active?"#E2CCAD":Muted);
    text.Margin=new Thickness(0,5,0,0);Place(inner,text);b.Content=inner;Place(row,b,i*2);
   }
   Place(body,row);
   var caption=Columns(-1,0);caption.Margin=new Thickness(0,16,0,6);
   Place(caption,Txt("指定酒詭卡",15,White,true));Place(caption,Txt("已選  "+CardCatalog.Name(cardPick),13,Green,true),1);
   Place(body,caption);
   var cards=new UniformGrid{Rows=2,Columns=5,Margin=new Thickness(-4,0,-4,11)};
   for(int i=1;i<=10;i++){
    int id=i;bool active=id==cardPick;
    var b=ButtonOf("",()=>{cardPick=id;Navigate(DealPageIndex);});b.Tag="deal-"+i;
    b.Height=46;b.Margin=new Thickness(4);b.Padding=new Thickness(6,0,6,0);b.IsEnabled=!setupBusy;
    b.Background=B(active?"#1E3937":"#22232F");b.BorderBrush=B(active?Green:"#383947");
    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
    var g=Columns(22,-1);Place(g,Txt(i.ToString("00"),12,active?Green:Muted,true));
    var label=Txt(CardCatalog.Name(i),14,active?Green:White,true);label.TextAlignment=TextAlignment.Center;
    Place(g,label,1);b.Content=g;b.ToolTip=CardCatalog.Tooltip(i);Place(cards,b);
   }
   Place(body,cards);
   var infoBox=new StackPanel();var line=Columns(-1,0,0);
   var titleStatus=Txt(enabledMod?"發牌模組已安裝":"發牌模組   /   UE4SS",14,White,true);
   titleStatus.ToolTip=gameBin;Place(line,titleStatus);
   var pathBtn=ButtonOf("選擇遊戲",ChooseGame,"Flat");pathBtn.IsEnabled=!setupBusy&&!deal.Active;
   pathBtn.ToolTip=gameBin;Place(line,pathBtn,1);
   if(enabledMod||!ModSetup.HasRuntime(gameBin)){
    bool installed=enabledMod;
    var setup=ButtonOf(installed?"移除模組":"離線安裝",()=>ManageMod(installed,!installed),"Small");
    setup.IsEnabled=!deal.Active&&!setupBusy;Place(line,setup,2);
   }
   Place(infoBox,line);dealStatus=Txt("",13,Muted);dealStatus.Margin=new Thickness(0,6,0,0);Place(infoBox,dealStatus);
   Place(body,Card(infoBox,14));
   Note(enabledMod?"僅限單機。請保持修改器開啟，發牌結果以遊戲回報為準。":"請先退出遊戲。安裝時優先讀取修改器旁或下載資料夾內的官方 UE4SS 壓縮檔，找不到時才從 GitHub 下載。");
   RefreshDeal();
  }
 }
}

