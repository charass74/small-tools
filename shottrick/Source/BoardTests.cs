using System;
using System.Collections.Generic;
using System.Linq;

namespace ShotTrick {
 // Entirely synthetic UE fixture. Each read is restricted to one of the
 // byte arrays below. No process, file, game asset or saved profile required.
 internal static class BoardTests {
  const long Image=0x140000000L, Index=0x45000000, Region=0x47000000,
   Rack=0x50000000, Scene=0x50100000, Glass=0x51000000, Drink=0x52000000,
   Root=0x53000000, ListBase=0x54000000, RackClass=0x55000000, CupClass=0x55001000,
   DataClass=0x55002000, SceneClass=0x55003000, Blueprint=0x55004000;
  const int First=65536;
  static long Slot(int i){return Region+24L*i;}
  static long G(int i){return Glass+i*4096L;}
  static long D(int i){return Drink+i*4096L;}
  static long R(int i){return Root+i*4096L;}

  sealed class Fixture {
   readonly Dictionary<long,byte[]> memory=new Dictionary<long,byte[]>();
   internal Board board;
   internal bool swap;
   int arrayReads;
   void Map(long p,int size){memory.Add(p,new byte[size]);}
   void Store(long p,byte[] data){
    foreach(var part in memory){
     long delta=p-part.Key;
     if(delta<0||delta+data.Length>part.Value.Length)continue;
     Buffer.BlockCopy(data,0,part.Value,(int)delta,data.Length);return;
    }
    throw new Exception("Fixture address out of bounds");
   }
   internal void Int(long p,int n){Store(p,BitConverter.GetBytes(n));}
   internal void Ptr(long p,long n){Store(p,BitConverter.GetBytes(n));}
   internal void Coord(long p,double v){Store(p,BitConverter.GetBytes(v));}
   bool Read(long p,byte[] dst,int len){
    if(swap&&p==ListBase&&++arrayReads==2)Ptr(ListBase,G(3));
    foreach(var part in memory){
     long delta=p-part.Key;
     if(delta<0||delta+len>part.Value.Length)continue;
     Buffer.BlockCopy(part.Value,(int)delta,dst,0,len);return true;
    }
    return false;
   }
   void Actor(int slot,long address,long type){
    Map(address,1024);
    Ptr(Slot(slot)+8,address);
    Int(address+12,First+slot);
    Ptr(address+16,type);
   }
   internal void Deal(params int[] ids){
    Ptr(Rack+0x310,ListBase);Int(Rack+0x318,ids.Length);Int(Rack+0x31c,6);
    for(int j=0;j<ids.Length;j++)Ptr(ListBase+8*j,G(ids[j]));
   }
   internal Fixture(){
    Map(Image+Board.TableRva,16);Ptr(Image+Board.TableRva,Index);Int(Image+Board.TableRva+8,First+16);
    Map(Index,16);Ptr(Index+8,Region);Map(Region,24*16);
    Map(Image+Board.RackType,8);Ptr(Image+Board.RackType,RackClass);
    Map(Image+Board.GlassType,8);Ptr(Image+Board.GlassType,CupClass);
    Map(Image+Board.DrinkType,8);Ptr(Image+Board.DrinkType,DataClass);
    Map(Image+Board.MainType,8);Ptr(Image+Board.MainType,SceneClass);
    Map(Blueprint,80);Ptr(Blueprint+64,CupClass);
    Actor(0,Rack,RackClass);Actor(15,Scene,SceneClass);
    Ptr(Scene+0x1e8,Rack);Map(ListBase,48);
    int[] values={5,-3,9,80},pos={26,-26,0,50};
    for(int i=0;i<4;i++){
     Actor(i+1,G(i),Blueprint);Actor(i+5,D(i),DataClass);Map(R(i),512);
     Ptr(G(i)+0x1b8,R(i));Ptr(G(i)+0x2e0,D(i));Coord(R(i)+0x110,pos[i]);
     Int(D(i)+0x34,10*(i+1));Int(D(i)+0x4c,values[i]);
     Int(D(i)+0x50,25+i);Int(D(i)+0x58,50+i);
    }
    Int(G(2)+0x2ec,1);Deal(0,1,2);
    board=new Board(Image,Read);
   }
   internal TableFrame Tick(){return board.Read(()=>false);}
  }

  static void Check(bool ok,string name){if(!ok)throw new Exception("Board test failed: "+name);}
  static void Blank(TableFrame f,string name){Check(f.Cups.Length==0,name);}
  static void Match(TableFrame f,params int[] expected){
   Check(f.Cups.Select(c=>c.Alcohol).SequenceEqual(expected),"cup order and degrees "+String.Join(",",expected));
  }
  static void Invalid(string reason,Action<Fixture> damage){
   var f=new Fixture();f.Tick();Match(f.Tick(),-3,9,5);
   damage(f);Blank(f.Tick(),reason);Blank(f.Tick(),reason+" repeated");
  }
  internal static void Run(){
   var f=new Fixture();Blank(f.Tick(),"first snapshot");
   var view=f.Tick();Match(view,-3,9,5);
   Check(view.Cups.All(x=>!x.Opened)&&view.Cups[1].Focused&&view.Cups[0].DrinkId==20,"hidden values and hover");
   f.Int(G(1)+0x2ec,256);Check(f.Tick().Cups[0].Opened,"user reveal");
   f.Coord(R(0)+0x110,0);Blank(f.Tick(),"overlap while shuffling");
   f.Coord(R(0)+0x110,-26);f.Coord(R(1)+0x110,26);
   Blank(f.Tick(),"unstable position");Match(f.Tick(),5,9,-3);
   f.Int(D(2)+0x4c,18);Blank(f.Tick(),"modified drink");Match(f.Tick(),5,18,-3);
   f.Deal(2,0);Blank(f.Tick(),"removed glass");Match(f.Tick(),5,18);
   f.Deal(1);Blank(f.Tick(),"last glass");Match(f.Tick(),-3);
   f.Deal();Blank(f.Tick(),"empty table");Blank(f.Tick(),"no stale values");
   f.Deal(0,3);Blank(f.Tick(),"redeal");Match(f.Tick(),5,80);
   Blank(f.board.Read(()=>true),"cancelled");
   f=new Fixture();
   for(int i=0;i<3;i++){f.Coord(R(i)+0x110,Double.NaN);f.Coord(R(i)+0x150,i*22);}
   f.Tick();Match(f.Tick(),5,-3,9);
   Invalid("duplicate glass",x=>x.Deal(1,1,0));
   Invalid("missing drink",x=>x.Ptr(G(0)+0x2e0,0));
   Invalid("missing transform",x=>x.Ptr(G(1)+0x1b8,0x66660000));
   Invalid("reused slot",x=>x.Ptr(Slot(1)+8,G(3)));
   Invalid("dead object",x=>x.Int(Slot(6)+4,0x10200000));
   Invalid("archetype",x=>x.Int(G(1)+8,0x10));
   Invalid("orphaned scene",x=>x.Ptr(Scene+0x1e8,0));
   f=new Fixture();f.Ptr(Scene+0x1e8,0);
   Blank(f.Tick(),"orphan on first discovery");Blank(f.Tick(),"old table withheld");
   f.Ptr(Scene+0x1e8,Rack);Blank(f.Tick(),"new scene settling");Match(f.Tick(),-3,9,5);
   f=new Fixture();f.Ptr(Slot(15)+8,0);
   Blank(f.Tick(),"standalone board settling");Match(f.Tick(),-3,9,5);
   Invalid("wrong capacity",x=>x.Int(Rack+0x31c,1));
   Invalid("bad count",x=>x.Int(Rack+0x318,7));
   Invalid("wrong data class",x=>x.Ptr(D(2)+16,CupClass));
   Invalid("mid-read update",x=>{x.swap=true;x.Ptr(ListBase+16,G(3));});
   f=new Fixture();f.swap=true;Blank(f.Tick(),"torn snapshot");Blank(f.Tick(),"torn frame discarded");Match(f.Tick(),-3,9,80);
   Console.WriteLine("PASS synthetic glass board, order, focus, shuffle, replacement, invalidation");
  }
 }
}
