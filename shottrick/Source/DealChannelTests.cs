using System;
using System.IO;
using System.Globalization;
using System.Text;

namespace ShotTrick {
 internal static class DealChannelTests {
  static void Check(bool ok,string reason){if(!ok)throw new Exception("DealChannel: "+reason);}
  static void Rejected<T>(Action action,string reason) where T:Exception {
   try{action();}catch(T){return;}
   throw new Exception("DealChannel accepted "+reason);
  }
  static string Number(long value){return value.ToString(CultureInfo.InvariantCulture);}
  static void Reply(string folder,string token,long stamp,string state,int count,int id){
   File.WriteAllText(Path.Combine(folder,"status.txt"),
    String.Join(" ","ST12",token,Number(stamp),state,Number(count),Number(id)),Encoding.ASCII);
  }
  static void Request(string folder,string token,string mode,int id,long timestamp){
   string[] words=File.ReadAllText(Path.Combine(folder,"request.txt"),Encoding.ASCII).Split(' ');
   Check(words.Length==5&&words[0]=="ST12"&&words[1]==token&&token.Length==32&&
         (timestamp==0||words[2]==Number(timestamp))&&words[3]==mode&&words[4]==Number(id),
         "invalid published "+mode+" request");
  }
  internal static void Run(string dir){
   string sandbox=Directory.CreateDirectory(Path.Combine(dir,"mock-deal-"+Guid.NewGuid().ToString("N"))).FullName;
   const long at=1800000000L;
   string status=Path.Combine(sandbox,"status.txt"),cmd=Path.Combine(sandbox,"request.txt");
   string oldToken,active;
   using(var a=new DealChannel(sandbox))
   using(var b=new DealChannel(sandbox)){
    Check(!a.Active&&a.Mode=="off","initial state");
    a.Tick(at);
    foreach(int id in new[]{-1,0,11,101,Int32.MaxValue}){
     int bad=id;
     Rejected<ArgumentException>(()=>a.Begin("each",bad,at),"invalid ID");
    }
    Rejected<ArgumentException>(()=>a.Begin("invalid",1,at),"invalid mode");
    Check(!File.Exists(cmd)&&!a.Active,"inactive writer emitted a command");
    a.Begin("once",10,at);oldToken=a.Token;
    Check(a.Active&&a.Mode=="once"&&a.Hits==0,"arm once");
    Request(sandbox,oldToken,"once",10,at);
    Rejected<IOException>(()=>b.Begin("each",1,at),"concurrent writer");
    b.Stop();Request(sandbox,oldToken,"once",10,at);
    Reply(sandbox,Guid.NewGuid().ToString("N"),at,"done",1,10);a.Tick(at);
    Reply(sandbox,oldToken,at,"done",1,1);a.Tick(at);
    Reply(sandbox,oldToken,at-5,"done",1,10);a.Tick(at);
    Reply(sandbox,oldToken,at+3,"done",1,10);a.Tick(at);
    Reply(sandbox,oldToken,at,"done",2,10);a.Tick(at);
    Reply(sandbox,oldToken,at,"unknown",1,10);a.Tick(at);
    Reply(sandbox,oldToken,at,"error",1,10);a.Tick(at);
    File.WriteAllText(status,new string('x',145));a.Tick(at);
    File.WriteAllText(status,"ST12");a.Tick(at);
    Check(a.Active&&a.Hits==0&&a.State=="connecting","invalid acknowledgement affected request");
    Reply(sandbox,oldToken,at+1,"ready",0,10);a.Tick(at+1);
    Check(a.State=="ready"&&a.Active,"ready");
    Reply(sandbox,oldToken,at+2,"done",1,10);a.Tick(at+2);
    Check(a.State=="done"&&!a.Active&&a.Hits==1,"once did not stop after one hit");
    Request(sandbox,oldToken,"off",10,0);
    // A second instance can now acquire the channel. The completed request stays disarmed.
    b.Begin("each",10,at+2);active=b.Token;
    Check(active!=oldToken&&b.Hits==0,"token reuse");
    a.Tick(at+2);a.Stop();b.Tick(at+2);
    Request(sandbox,active,"each",10,at+2);
    Check(b.Active&&b.Hits==0,"previous token replay");
    Reply(sandbox,active,at+3,"done",1,10);b.Tick(at+3);
    Check(b.Active&&b.Hits==0,"once response accepted by each");
    Reply(sandbox,active,at+3,"hit",1,10);b.Tick(at+3);b.Tick(at+3);
    Check(b.Active&&b.Hits==1,"double count");
    Reply(sandbox,active,at+4,"hit",2,10);b.Tick(at+4);
    Reply(sandbox,active,at+5,"hit",1,10);b.Tick(at+5);
    Reply(sandbox,active,at+5,"hit",100001,10);b.Tick(at+5);
    Check(b.Active&&b.Hits==2,"counter rollback or overflow");
    b.Tick(at+12);
    Check(b.Active&&b.State=="offline","heartbeat timeout");
    Request(sandbox,active,"each",10,at+12);
    Reply(sandbox,active,at+13,"ready",2,10);b.Tick(at+13);
    Check(b.Active&&b.State=="ready"&&b.Hits==2,"heartbeat recovery");
    b.Begin("once",1,at+14);
    Check(active!=b.Token&&b.Hits==0,"new request reused counters");
    active=b.Token;
   }
   Request(sandbox,active,"off",1,0);
   using(var fresh=new DealChannel(sandbox)){
    fresh.Begin("each",1,at+15);fresh.Stop();fresh.Stop();
    Request(sandbox,fresh.Token,"off",1,0);
   }
   Check(Directory.GetFiles(sandbox,"*.tmp").Length==0,"staged files retained");
   foreach(string file in new[]{cmd,status,Path.Combine(sandbox,"editor.lock")})File.Delete(file);
   Directory.Delete(sandbox,false);
   Console.WriteLine("PASS deal channel: once, repeat, replay, stale replies, invalid IDs, recovery, shutdown, exclusive writer");
  }
 }
}

