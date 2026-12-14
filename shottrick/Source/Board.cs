using System;
using System.Collections.Generic;
using System.Linq;

namespace ShotTrick {
 internal sealed class Cup {
  internal int Alcohol,DrinkId;
  internal bool Focused,Opened;
  internal double Position;
  internal long Glass,Drink;
  internal double Side,LocalX,LocalY,WorldX;
 }
 internal sealed class TableFrame {
  internal readonly string Message;
  internal readonly Cup[] Cups;
  internal TableFrame(string status,params Cup[] cups){Message=status;Cups=cups??new Cup[0];}
 }
 // Steam 4150720, 1.0.1.3088 only. Field layout checked against the installed
 // game's UE reflection data. Object identity is rechecked after every scene swap.
 internal sealed class Board {
  internal const int TableRva=0x0891DB00, GlassType=0x08B004C0, RackType=0x08AFFCE0,
   DrinkType=0x08AFEDD0, MainType=0x08AFFFC8, RackVptr=0x07908798, CupVptr=0x07907F90;
  const int Slots=65536, ItemBytes=24;
  readonly long image;
  readonly Func<long,byte[],int,bool> get;
  readonly byte[] scratch=new byte[128];
  readonly byte[] entries=new byte[ItemBytes*4096];
  readonly Dictionary<long,bool> rackClasses=new Dictionary<long,bool>();
  long table,rackClass,cupClass,drinkClass,mainClass,rack,main;
  int count,rackIndex,mainIndex;
  DateTime searchAfter;
  Cup[] previous;
  static bool Ptr(long p){return p>=65536 && p<0x0000800000000000L && (p&7)==0;}
  static long L(byte[] b,int at){return BitConverter.ToInt64(b,at);}
  static int I(byte[] b,int at){return BitConverter.ToInt32(b,at);}
  bool Fetch(long p,int length){return p>65535&&p<0x0000800000000000L-length&&get(p,scratch,length);}
  long Q(long p){return Fetch(p,8)?L(scratch,0):0;}
  internal Board(long baseAddress,Func<long,byte[],int,bool> readTable){
   image=baseAddress;get=readTable;
  }
  bool Inherits(long cls,long desired) {
   if(!Ptr(desired))return false;
   for(int i=0;i<12&&Ptr(cls);i++){
    if(cls==desired)return true;
    cls=Q(cls+0x40);
   }
   return false;
  }
  static bool Live(byte[] b,int i) {
   // Disregard archetypes, default instances and objects being destroyed.
   return (I(b,8)&0x18030)==0 && I(b,12)==i && Ptr(L(b,16));
  }
  bool ReadRegistry(){
   if(!Fetch(image+TableRva,12))return false;
   table=L(scratch,0);count=I(scratch,8);
   if(!Ptr(table)||count<1||count>2000000)return false;
   rackClass=Q(image+RackType);cupClass=Q(image+GlassType);
   mainClass=Q(image+MainType);drinkClass=Q(image+DrinkType);
   return Ptr(cupClass)&&Ptr(rackClass);
  }
  long At(int index){
   if(index<0||index>=count)return 0;
   var chunk=Q(table+8L*(index/Slots));
   if(!Ptr(chunk)||!Fetch(chunk+(index%Slots)*ItemBytes,16)||(I(scratch,4)&0x10200000)!=0)return 0;
   return L(scratch,8);
  }
  bool IsRack(long p,out int slot) {
   slot=-1;
   if(!Ptr(p)||!Fetch(p,24))return false;
   slot=I(scratch,12); long cls=L(scratch,16),vt=L(scratch,0);
   return Live(scratch,slot)&&(vt==image+RackVptr||Inherits(cls,rackClass))&&At(slot)==p;
  }
  bool IsMain(){
   return Ptr(main)&&At(mainIndex)==main&&Fetch(main,24)&&Live(scratch,mainIndex)&&L(scratch,16)==mainClass;
  }
  bool Locate(Func<bool> cancelled){
   if(IsMain()){
    long p=Q(main+0x1E8);int n;
    if(IsRack(p,out n)){rack=p;rackIndex=n;return true;}
    rack=0;return false;
   }
   main=0;
   if(rack!=0&&At(rackIndex)==rack&&IsRack(rack,out rackIndex))return true;
   rack=0;
   long fallback=0;int fallbackSlot=-1;
   if(DateTime.UtcNow<searchAfter)return false;
   searchAfter=DateTime.UtcNow.AddSeconds(3);
   rackClasses.Clear();
   // Check the current world's recent actors first. Once located, read only the
   // placement handler's current table, never the deck or off-table actors.
   for(int c=(count-1)/Slots;c>=0;c--){
    long chunk=Q(table+8L*c); if(!Ptr(chunk))continue;
    int end=Math.Min(Slots,count-c*Slots);
    while(end>0){
     if(cancelled())return false;
     int start=Math.Max(0,end-4096);
     if(get(chunk+start*ItemBytes,entries,(end-start)*ItemBytes)){
      for(int j=end-1;j>=start;j--){
       if((j&511)==0&&cancelled())return false;
       int offset=(j-start)*ItemBytes;
       if((I(entries,offset+4)&0x10200000)!=0)continue;
       long actor=L(entries,offset+8);
       int slot=c*Slots+j;
       if(!Ptr(actor)||!Fetch(actor,24)||!Live(scratch,slot))continue;
       long cls=L(scratch,16),vt=L(scratch,0);
       if(cls==mainClass){
        main=actor;mainIndex=slot;
        if(!IsMain()){main=0;continue;}
        long p=Q(main+0x1E8);int n;
        if(IsRack(p,out n)){rack=p;rackIndex=n;return true;}
        return false;
       }
       if(fallback!=0)continue;
       bool matches=vt==image+RackVptr;
       if(!matches&&!rackClasses.TryGetValue(cls,out matches)){
        matches=Inherits(cls,rackClass);
        if(rackClasses.Count<32768)rackClasses.Add(cls,matches);
       }
       if(matches&&IsRack(actor,out fallbackSlot)){
        if(!Ptr(mainClass)){rack=actor;rackIndex=fallbackSlot;return true;}
        fallback=actor;
       }
      }
     }
     end=start;
    }
   }
   if(fallback!=0&&IsRack(fallback,out rackIndex)){rack=fallback;return true;}
   return false;
  }
  bool IsActor(long p,long cls,long vt) {
   if(!Ptr(p)||!Fetch(p,24))return false;
   int idx=I(scratch,12);long objClass=L(scratch,16),tag=L(scratch,0);
   return Live(scratch,idx)&&((vt!=0&&tag==vt)||Inherits(objClass,cls))&&At(idx)==p;
  }
  static double Coord(byte[] b,int offset) {
   double v=BitConverter.ToDouble(b,offset);
   return (Double.IsNaN(v)||Math.Abs(v)>10000000.0)?Double.NaN:v;
  }
  Cup ReadCup(long obj) {
   if(!IsActor(obj,cupClass,image+CupVptr))return null;
   long root=Q(obj+0x1B8);
   if(!Ptr(root)||!Fetch(obj+0x2E0,16))return null;
   long drink=L(scratch,0);
   var cup=new Cup{Glass=obj,Drink=drink,Focused=scratch[12]==1,Opened=scratch[13]==1};
   if(!IsActor(drink,drinkClass,0)||!Fetch(drink+0x34,28))return null;
   cup.DrinkId=I(scratch,0);
   cup.Alcohol=I(scratch,24);
   if(cup.DrinkId<0||cup.DrinkId>99999||cup.Alcohol< -999||cup.Alcohol>99999)return null;
   if(!Fetch(root+0x108,80))return null;
   cup.WorldX=Coord(scratch,0);cup.Side=Coord(scratch,8);
   cup.LocalX=Coord(scratch,64);cup.LocalY=Coord(scratch,72);
   if(Q(obj+0x2E0)!=drink)return null;
   return cup;
  }
  static bool Order(Cup[] list){
   if(list.Length==1){list[0].Position=0;return true;}
   // The board's lateral axis takes priority. For a different scene layout
   // use another transform axis only if it clearly separates all the glasses.
   Func<Cup,double>[] axes={x=>x.Side,x=>x.LocalX,x=>x.LocalY,x=>x.WorldX};
   foreach(var axis in axes){
    var coords=list.Select(axis).OrderBy(x=>x).ToArray();
    if(coords.Any(Double.IsNaN)||coords.Last()-coords[0]>4096)continue;
    bool ok=true;
    for(int i=1;i<coords.Length;i++)if(coords[i]-coords[i-1]<0.4)ok=false;
    if(!ok)continue;
    foreach(var cup in list)cup.Position=axis(cup);
    Array.Sort(list,(a,b)=>a.Position.CompareTo(b.Position));
    return true;
   }
   return false;
  }
  TableFrame Wait(string s){previous=null;return new TableFrame(s);}
  internal TableFrame Read(Func<bool> cancelled){
   if(!ReadRegistry()){rack=main=0;return Wait("正在等待遊戲初始化");}
   if(!Locate(cancelled))return Wait("等待牌局開始");
   if(!Fetch(rack+0x310,16)){rack=0;return Wait("正在連接酒桌");}
   long seq=L(scratch,0);int n=I(scratch,8),capacity=I(scratch,12);
   if(n==0){
    if(main==0&&DateTime.UtcNow>=searchAfter){rack=0;searchAfter=DateTime.MinValue;}
    return Wait("等待發杯");
   }
   if(n<1||n>6||capacity<n||capacity>256||!Ptr(seq)){rack=0;return Wait("等待酒桌資料");}
   var list=new Cup[n];var addresses=new long[n];
   if(!Fetch(seq,n*8))return Wait("酒杯更新中");
   for(int i=0;i<n;i++)addresses[i]=L(scratch,i*8);
   if(addresses.Distinct().Count()!=n)return Wait("洗牌中");
   for(int i=0;i<n;i++){
    if(cancelled())return Wait("已暫停");
    list[i]=ReadCup(addresses[i]);if(list[i]==null)return Wait("等待酒杯就位");
   }
   if(!Fetch(rack+0x310,12)||L(scratch,0)!=seq||I(scratch,8)!=n||!Fetch(seq,n*8))return Wait("換杯中");
   for(int i=0;i<n;i++)if(L(scratch,8*i)!=addresses[i])return Wait("換杯中");
   if(main!=0&&(!IsMain()||Q(main+0x1E8)!=rack))return Wait("牌局更新中");
   if(!Order(list))return Wait("等待杯位分開");
   var last=previous;previous=list;
   if(last==null||last.Length!=n)return new TableFrame("確認杯位中");
   for(int i=0;i<n;i++)
    if(list[i].Glass!=last[i].Glass||list[i].Drink!=last[i].Drink||list[i].Alcohol!=last[i].Alcohol||
       Math.Abs(list[i].Position-last[i].Position)>0.7)return new TableFrame("杯位更新中");
   return new TableFrame("已讀取 "+n+" 杯",list);
  }
 }
}
