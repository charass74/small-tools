using System;
using System.Globalization;
using System.Text;
using System.IO;
using System.Threading;

namespace ShotTrick {
 // Short-lived, data-only requests. This channel never accepts a file path, command or script.
 internal sealed class DealChannel:IDisposable {
  internal static string DefaultDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShotTrickEditor","Deal"); } }
  readonly string folder;
  readonly string command,reply;
  internal string Token {get;private set;}
  internal string Mode {get;private set;}
  internal int Id {get;private set;}
  internal int Hits {get;private set;}
  internal string State {get;private set;}
  internal bool Active{get{return Mode=="once"||Mode=="each";}}
  internal static long Now(){return (DateTime.UtcNow.Ticks-621355968000000000L)/TimeSpan.TicksPerSecond;}
  long lastAck;
  FileStream owner;
  internal DealChannel(string dir){
   folder=dir;
   command=Path.Combine(dir,"request.txt");reply=Path.Combine(dir,"status.txt");
   Mode="off";State="idle";
  }
  void Publish(long now){
   string text=String.Join(" ","ST12",Token,now.ToString(CultureInfo.InvariantCulture),Mode,Id.ToString(CultureInfo.InvariantCulture));
   string temp=Path.Combine(folder,"new-"+Guid.NewGuid().ToString("N")+".tmp");
   try{
    using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
     var bytes=Encoding.ASCII.GetBytes(text);f.Write(bytes,0,bytes.Length);
    }
    if(File.Exists(command))File.Replace(temp,command,null);else File.Move(temp,command);
   }finally{if(File.Exists(temp))File.Delete(temp);}
  }
  internal void Begin(string mode,int id,long now){
   if((mode!="once"&&mode!="each")||!CardCatalog.Valid(id))throw new ArgumentException("請選擇有效的酒詭卡與發牌模式。");
   Directory.CreateDirectory(folder);
   if(owner==null){
    try{owner=new FileStream(Path.Combine(folder,"editor.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
    catch(IOException){throw new IOException("發牌控制正在使用中，請先關閉另一個修改器。");}
   }
   Token=Guid.NewGuid().ToString("N");Id=id;Mode=mode;Hits=0;State="connecting";lastAck=now;
   try{Publish(now);}catch{Stop();throw;}
  }
  bool Receive(long now){
   if(!File.Exists(reply))return false;
   try{
    string line;
    using(var f=File.Open(reply,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
     if(f.Length<40||f.Length>144)return false;
     using(var r=new StreamReader(f,Encoding.ASCII))line=r.ReadToEnd().Trim();
    }
    var a=line.Split(' ');int count,last;long stamp;
    if(a.Length!=6||a[0]!="ST12"||a[1]!=Token||!Int64.TryParse(a[2],out stamp)||stamp<now-4||stamp>now+2||
       !Int32.TryParse(a[4],out count)||count<Hits||count>100000||!Int32.TryParse(a[5],out last)||last!=Id)return false;
    if(Mode=="once"&&count!=0&&!(count==1&&a[3]=="done"))return false;
    switch(a[3]){
     case "done": if(count!=1||Mode!="once")return false;break;
     case "ready":case "wait":case "hit":case "nocard":case "error":case "declined":case "missing":case "settle":break;
     default:return false;
    }
    State=a[3];Hits=count;lastAck=now;
    if(Mode=="once"&&Hits==1){Stop();State="done";}
    return true;
   }catch(IOException){return false;}
  }
  internal void Tick(long now){
   if(!Active)return;
   if(!Receive(now)&&now-lastAck>5)State="offline";
   if(Active)Publish(now);
  }
  internal void Stop(){
   Mode="off";State="idle";
   if(owner!=null){
    try{Publish(Now());}catch(IOException){}catch(UnauthorizedAccessException){}
    finally{owner.Dispose();owner=null;}
   }
  }
  public void Dispose(){Stop();}
 }
}

