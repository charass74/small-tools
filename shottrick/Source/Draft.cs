using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace ShotTrick {
 internal class Draft {
  public const string Cap="AlcoholMax", Bonus="PersistentAlcoholMaxBonus", Level="PlayerLevel", Xp="TotalXP",
    Money="Coins", Drunk="SearchState.PlayerAlcohol", Left="SearchState.RemainingSearchCount",
    Limit="SearchState.MaxSearchCount", Skills="SkillItemRanks:";
  public readonly SaveData Original;
  public Dictionary<string,string> Raw = new Dictionary<string,string>();
  public Dictionary<string,string> Labels=new Dictionary<string,string>();
  public Dictionary<string,int> Low=new Dictionary<string,int>(), High=new Dictionary<string,int>();
  public readonly List<string> Order=new List<string>();
  public readonly bool Active;
  public bool Link;
  public readonly long BaseTerm;
  public Draft(SaveData save) {
   Original=save;
   Active=Read("SearchState.bInProgress")==1;
   Add(Money,"硬幣",0,999);
   Add(Cap,"醉度上限",1,999);
   Add(Level,"玩家等級",1,20);
   Add(Xp,"累積經驗",0,999999);
   Add(Bonus,"持續醉度加成",-999,999);
   BaseTerm=(long)Read(Cap)-Read(Bonus)-Read(Level);
   Link=Has(Bonus)&&BaseTerm==14;
   if(Active) {
    Add(Drunk,"探索時醉度",0,999);
    Add(Left,"剩餘探索次數",0,999);
    Add(Limit,"探索次數上限",1,999);
   }
   foreach(var k in save.Values.Keys.Where(k=>k.StartsWith(Skills,StringComparison.Ordinal)).OrderBy(x=>x.Length).ThenBy(x=>x)) {
    if(save.Values[k]>=0&&save.Values[k]<=3) {
     int id;string code=k.Substring(Skills.Length);
     string label=Int32.TryParse(code,out id)&&CardCatalog.Valid(id)?CardCatalog.Name(id)+"   ·   階級":"技能卡 #"+code;
     Add(k,label,0,3);
    }
   }
   for(int i=0;i<save.HandCount;i++){
    string slot=SaveData.HandKey(i);
    if(CardCatalog.Valid(Read(slot)))Add(slot,"手牌 "+(i+1).ToString("00"),1,10);
   }
  }
  public int Read(string k){int v;return Original.Values.TryGetValue(k,out v)?v:0;}
  internal int HandCount {get{return Has(SaveData.HandLength)?SaveData.FullHand:Original.HandCount;}}
  public bool Has(string k){return Raw.ContainsKey(k);}
  void Add(string k,string label,int min,int max) {
   if(!Original.Values.ContainsKey(k))return;
   CreateInput(k,label,min,max,Read(k));
  }
  void CreateInput(string k,string label,int min,int max,int initial) {
   Raw[k]=initial.ToString(CultureInfo.InvariantCulture); Labels[k]=label;
   Low[k]=min; High[k]=max; Order.Add(k);
  }
  public bool Try(string k,out int val) {
   val=0;
   return Has(k)&&Int32.TryParse(Raw[k],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out val)
      && (val==Read(k)||(val>=Low[k]&&val<=High[k]))
      && (k!=SaveData.HandLength||val==SaveData.FullHand)
      && (!SaveData.IsHandKey(k)||CardCatalog.Valid(val));
  }
  public int Number(string k) {int v;return Try(k,out v)?v:Read(k);}
  public bool Changed(string k){int v;return !Try(k,out v)||v!=Read(k);}
  public int Count {get{return Order.Count(Changed);}}
  public string Error {
   get {
    foreach(string k in Order) {
     int v;
     if(!Try(k,out v))return Labels[k]+" 請填 "+Low[k]+" 至 "+High[k]+" 的整數";
    }
    if(Has(Left)&&Has(Limit)&&(Changed(Left)||Changed(Limit))&&Number(Left)>Number(Limit))
      return "剩餘探索次數超過上限，請先調高上限。";
    return "";
   }
  }
  public void Set(string key,int value) { Set(key,value.ToString(CultureInfo.InvariantCulture)); }
  public void Set(string key,string text) {
   if(!Has(key))return;
   Raw[key]=text;
   int a,b;
   if(!Link||!Try(key,out a)) return;
   if(key==Cap&&Try(Level,out b)) Raw[Bonus]=((long)a-b-BaseTerm).ToString(CultureInfo.InvariantCulture);
   else if((key==Level||key==Bonus)&&Try(Bonus,out a)&&Try(Level,out b))
     Raw[Cap]=(BaseTerm+a+b).ToString(CultureInfo.InvariantCulture);
  }
  public void TopUp() {
   Set(Money,999);
   if(Has(Left)&&Has(Limit))Set(Left,Number(Limit));
   if(Has(Drunk))Set(Drunk,0);
  }
  public void Boost() {
   TopUp();
   Set(Level,20);
   Set(Xp,Math.Max(1934,Number(Xp)));
   if(Has(Bonus)&&BaseTerm==14)Link=true;
   Set(Cap,Math.Max(99,Number(Cap)));
   MaxSkills();
   if(Has(Limit)&&Has(Left))FillSearch(Math.Max(99,Number(Limit)));
  }
  public void FillSearch(int n) {
   if(!Has(Limit)||!Has(Left))return;
   Set(Limit,n);Set(Left,n);
  }
  public void MaxSkills(){foreach(var k in Order.Where(k=>k.StartsWith(Skills,StringComparison.Ordinal)))Set(k,3);}
  internal void FillHand(int id){
   if(!CardCatalog.Valid(id))throw new ArgumentOutOfRangeException("id");
   foreach(var key in Order.Where(SaveData.IsHandKey))Set(key,id);
  }
  internal void FillToEight(int id){
   if(!CardCatalog.Valid(id))throw new ArgumentOutOfRangeException("id");
   if(!Original.CanFillHand||Has(SaveData.HandLength))return;
   CreateInput(SaveData.HandLength,"手牌張數",SaveData.FullHand,SaveData.FullHand,SaveData.FullHand);
   for(int i=Original.HandCount;i<SaveData.FullHand;i++)
    CreateInput(SaveData.HandKey(i),"手牌 "+(i+1).ToString("00"),1,10,id);
  }
  internal void ResetHand(){
   if(Has(SaveData.HandLength)){
    int boundary=Order.IndexOf(SaveData.HandLength);
    foreach(var k in Order.Skip(boundary).Where(k=>k==SaveData.HandLength||SaveData.IsHandKey(k)).ToArray()){
     Order.Remove(k);Raw.Remove(k);Labels.Remove(k);Low.Remove(k);High.Remove(k);
    }
   }
   foreach(var key in Order.Where(SaveData.IsHandKey))Set(key,Read(key));
  }
  public Dictionary<string,int> Changes() {
   if(Error!="")throw new InvalidOperationException(Error);
   return Order.Where(Changed).ToDictionary(k=>k,k=>Number(k));
  }
 }
}
