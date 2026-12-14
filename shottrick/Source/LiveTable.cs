using System;
using System.Diagnostics;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace ShotTrick {
 // This component targets only the verified local Win64 release of Steam app 4150720.
 // There is no arbitrary process selector, no write handle, and no game-side plugin.
 internal sealed class LiveTable : IDisposable {
  internal const string ProcessName="PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping";
  internal const string Fingerprint="AAE6CB98BA6A8CC109CA9708174995A997B34C9E2D7AD2C29D2068F2975AE1B7";
  const int QueryAndRead=0x1000 | 0x0010;
  [DllImport("kernel32.dll",SetLastError=true)]
  static extern SafeProcessHandle OpenProcess(int access,bool inherit,int id);
  [DllImport("kernel32.dll",SetLastError=true)]
  static extern bool ReadProcessMemory(SafeProcessHandle process,IntPtr p,[Out] byte[] buf,IntPtr count,out IntPtr got);
  SafeProcessHandle handle;
  Process live;
  Board board;
  DateTime nextFind;
  string standby="等待遊戲啟動";
  internal int Pid{get{return live==null?0:live.Id;}}
  static bool NameMatches(Process p){
   return String.Equals(p.ProcessName,ProcessName,StringComparison.OrdinalIgnoreCase);
  }
  internal static bool Supported(string gamePath){
   if(!String.Equals(Path.GetFileName(gamePath),ProcessName+".exe",StringComparison.OrdinalIgnoreCase))return false;
   using(var s=File.Open(gamePath,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
    if(s.Length!=151385088)return false;
    using(var hash=SHA256.Create())
     return BitConverter.ToString(hash.ComputeHash(s)).Replace("-","")==Fingerprint;
   }
  }
  bool ReadTable(long p,byte[] dest,int n){
   if(handle==null||handle.IsClosed||handle.IsInvalid||n<=0||n>dest.Length||p<65536||p>0x0000800000000000L-n)return false;
   IntPtr size;
   return ReadProcessMemory(handle,new IntPtr(p),dest,new IntPtr(n),out size)&&size.ToInt64()==n;
  }
  bool Connect(){
   if(DateTime.UtcNow<nextFind)return false;
   nextFind=DateTime.UtcNow.AddSeconds(1.5);
   standby="等待遊戲啟動";
   var matches=Process.GetProcessesByName(ProcessName);
   try{
    if(matches.Length==0)return false;
    if(matches.Length>1){standby="請只保留一個遊戲視窗";return false;}
    var game=matches[0];
    if(game.HasExited||!NameMatches(game))return false;
    var mod=game.MainModule;
    if(mod==null||!Supported(mod.FileName)){
     standby="此遊戲版本尚未適配，請使用 Steam 1.0.1.3088";
     nextFind=DateTime.UtcNow.AddSeconds(10);return false;
    }
    if(game.HasExited)return false;
    handle=OpenProcess(QueryAndRead,false,game.Id);
    if(handle==null||handle.IsInvalid){Dispose();standby="無法讀取遊戲，請以相同使用者身分啟動";return false;}
    long baseAddr=mod.BaseAddress.ToInt64();
    var header=new byte[1024];
    bool valid=ReadTable(baseAddr,header,header.Length);
    int pe=BitConverter.ToInt32(header,60);
    if(!valid||pe<64||pe>header.Length-84||BitConverter.ToInt32(header,pe)!=0x4550||
       BitConverter.ToUInt32(header,pe+8)!=0xE5534AB5U||BitConverter.ToInt32(header,pe+80)!=0x093E0000||game.HasExited){
     Dispose();standby="正在等待已適配的遊戲版本";return false;
    }
    board=new Board(baseAddr,ReadTable); live=game;
    return true;
   }finally{foreach(var p in matches)if(!Object.ReferenceEquals(p,live))p.Dispose();}
  }
  internal TableFrame Next(Func<bool> cancelled){
   try{
    if(live!=null&&live.HasExited){Dispose();standby="遊戲已結束";nextFind=DateTime.MinValue;}
    if(live==null&&!Connect())return new TableFrame(standby);
    if(cancelled())return new TableFrame("透視已關閉");
    var frame=board.Read(cancelled);
    if(live.HasExited){Dispose();return new TableFrame("遊戲已結束");}
    return frame;
   }catch(Win32Exception e){
    Dispose();standby=e.NativeErrorCode==5?"讀取受限，請確認遊戲與修改器在同一帳號執行":"等待遊戲完成啟動";
    return new TableFrame(standby);
   }catch(Exception){Dispose();standby="酒桌資料暫時無法讀取，正在重新連線";return new TableFrame(standby);}
  }
  public void Dispose(){
   board=null;
   if(handle!=null){handle.Dispose();handle=null;}
   if(live!=null){live.Dispose();live=null;}
  }
 }
}
