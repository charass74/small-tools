using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32;

namespace ShotTrick {
 // Optional, user-initiated single-player mod setup. No binaries are run by this installer.
 internal static partial class ModSetup {
  const string Game="PUKEY_GODDESS_SHOT_TRICK", Image=LiveTable.ProcessName+".exe";
  const string Core=@"ue4ss\UE4SS.dll", Entry="dwmapi.dll", Mods=@"ue4ss\Mods";
  const string Mod=Mods+@"\ShotTrickDeal", Lua=Mod+@"\Scripts\main.lua", Enable=Mod+@"\enabled.txt";
  const string Receipt="ShotTrickDeal.install.txt", Header="ShotTrickDeal 1.2";
  const string Url="https://github.com/UE4SS-RE/RE-UE4SS/releases/download/v4.0.0/UE4SS_v4.0.0.zip";
  const string AssetUrl="https://api.github.com/repos/UE4SS-RE/RE-UE4SS/releases/assets/737650298";
  const string OfficialName="UE4SS_v4.0.0.zip";
  const string Digest="251ad0d1381a241750e036f5918cbf2b5d7ec58ebc608cb2dd09d459d0c81e45";
  const int Size=8758673;
  static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;

  internal static string Locate(){
   var libraries=new HashSet<string>(CI);
   var roots=new List<string>{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")};
   foreach(string key in new[]{@"HKEY_CURRENT_USER\Software\Valve\Steam",@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam",@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam"}){
    try{roots.Add(Registry.GetValue(key,key.StartsWith("HKEY_CURRENT")?"SteamPath":"InstallPath",null) as string);}catch{}
   }
   foreach(string path in roots){
    if(String.IsNullOrWhiteSpace(path))continue;
    libraries.Add(path);
    try{
     string file=Path.Combine(path,"steamapps","libraryfolders.vdf");
     if(!File.Exists(file)||new FileInfo(file).Length>1024*1024)continue;
     foreach(Match m in Regex.Matches(File.ReadAllText(file),"\"path\"\\s+\"([^\"]+)\"",RegexOptions.IgnoreCase))
      libraries.Add(m.Groups[1].Value.Replace(@"\\",@"\"));
    }catch{}
   }
   try{foreach(var drive in DriveInfo.GetDrives())if(drive.DriveType==DriveType.Fixed)
    libraries.Add(Path.Combine(drive.Name,"SteamLibrary"));}catch{}
   foreach(string path in libraries){
    try{
     if(!Regex.IsMatch(path,@"^[a-zA-Z]:[\\/]"))continue;
     string bin=Path.GetFullPath(Path.Combine(path,"steamapps","common",Game,Game,"Binaries","Win64"));
     if(File.Exists(Path.Combine(bin,Image)))return bin;
    }catch{}
   }
   return "";
  }

  internal static bool HasRuntime(string bin){
   return !String.IsNullOrEmpty(bin)&&File.Exists(Path.Combine(bin,Core));
  }
  internal static bool Installed(string bin){
   return !String.IsNullOrEmpty(bin)&&File.Exists(Path.Combine(bin,Receipt));
  }
  static string Hash(byte[] b){
   using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(b)).Replace("-","").ToLowerInvariant();
  }
  static byte[] ReadLimited(Stream stream,int size){
   byte[] b=new byte[size];int pos=0;
   while(pos<size){
    int n=stream.Read(b,pos,size-pos);
    if(n==0)break;
    pos+=n;
   }
   if(pos!=size||stream.ReadByte()!=-1)throw new InvalidDataException("檔案長度不符，請重新選擇完整的原始檔。");
   return b;
  }
  internal static string FindOffline(){
   var roots=new List<string>{AppDomain.CurrentDomain.BaseDirectory};
   try{
    var downloads=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
      "{374DE290-123F-4565-9164-39C4925E467B}",null) as string;
    if(!String.IsNullOrWhiteSpace(downloads))roots.Add(Environment.ExpandEnvironmentVariables(downloads));
   }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
   roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"));
   return FindVerified(roots,Size,Digest);
  }
  static string FindVerified(IEnumerable<string> roots,int size,string digest){
   // Only check known filenames locally. Skip partial, untrusted and wrong-version downloads.
   foreach(string root in roots.Distinct(CI)){
    if(String.IsNullOrWhiteSpace(root)||!Regex.IsMatch(root,@"^[a-zA-Z]:[\\/]"))continue;
    try{
     if(new DriveInfo(root.Substring(0,1)).DriveType==DriveType.Network)continue;
     var dir=new DirectoryInfo(root);
     if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)continue;
     foreach(string name in new[]{OfficialName}.Concat(Enumerable.Range(1,8).Select(i=>"UE4SS_v4.0.0 ("+i+").zip"))){
      var f=new FileInfo(Path.Combine(root,name));
      if(f.Exists&&f.Length==size&&(f.Attributes&FileAttributes.ReparsePoint)==0&&Same(f.FullName,digest))
       return f.FullName;
     }
    }catch(UnauthorizedAccessException){}catch(IOException){}catch(ArgumentException){}catch(NotSupportedException){}
   }
   return null;
  }
  static byte[] Verified(byte[] data){
   if(data.Length!=Size||Hash(data)!=Digest)throw new InvalidDataException("UE4SS 壓縮檔驗證失敗。請選擇官方 UE4SS_v4.0.0.zip。");
   return data;
  }
  static HttpWebRequest NewRequest(string address){
   var request=(HttpWebRequest)WebRequest.Create(address);
   request.UserAgent="ShotTrick/1.2.1";
   request.Accept="application/octet-stream";
   request.Timeout=90000;request.ReadWriteTimeout=90000;
   request.AllowAutoRedirect=true;request.MaximumAutomaticRedirections=6;
   return request;
  }
  static byte[] Fetch(string address){
   var req=NewRequest(address);
   using(var response=(HttpWebResponse)req.GetResponse()){
    if(response.ResponseUri.Scheme!=Uri.UriSchemeHttps)throw new IOException("UE4SS 下載網址須為 HTTPS。");
    if(response.StatusCode!=HttpStatusCode.OK)throw new IOException("HTTP "+(int)response.StatusCode);
    if(response.ContentLength>=0&&response.ContentLength!=Size)throw new InvalidDataException("下載大小與官方檔案不符");
    using(var f=response.GetResponseStream())return ReadLimited(f,Size);
   }
  }
  static string NetworkMessage(WebException error){
   using(var http=error.Response as HttpWebResponse){
    if(http!=null)return "HTTP "+(int)http.StatusCode;
   }
   switch(error.Status){
    case WebExceptionStatus.TrustFailure:return "伺服器憑證驗證失敗";
    case WebExceptionStatus.SecureChannelFailure:return "TLS 連線失敗";
    case WebExceptionStatus.NameResolutionFailure:return "DNS 解析失敗";
    case WebExceptionStatus.ProxyNameResolutionFailure:return "代理伺服器解析失敗";
    case WebExceptionStatus.ConnectFailure:return "無法連線至主機或代理";
    case WebExceptionStatus.Timeout:return "連線逾時";
    case WebExceptionStatus.ReceiveFailure:return "下載中斷";
    default:return error.Status.ToString();
   }
  }
  static byte[] DownloadVerified(Func<string,byte[]> fetch){
   var messages=new List<string>();
   foreach(var url in new[]{Url,AssetUrl}){
    string issue;
    try{return Verified(fetch(url));}
    catch(WebException ex){issue=NetworkMessage(ex);}
    catch(InvalidDataException){issue="壓縮檔大小或 SHA-256 不符";}
    catch(IOException){issue="讀取下載內容失敗";}
    messages.Add((url==Url?"GitHub":"GitHub API")+" "+issue);
   }
   throw new IOException("下載失敗（"+String.Join("、",messages)+"）。請按「離線安裝」選擇 "+OfficialName+"。");
  }
  static byte[] Official(string offline){
   if(!String.IsNullOrWhiteSpace(offline)){
    // Recheck the exact bytes after confirmation, even when discovery already verified this path.
    using(var f=File.OpenRead(offline))return Verified(ReadLimited(f,Size));
   }
   // Legacy .NET Framework applications can default to SSL 3 / TLS 1.0.
   // Leave the modern system protocol selection alone. No Windows settings are changed.
   var previous=ServicePointManager.SecurityProtocol;
   bool legacy=(int)previous!=0;
   try{
    if(legacy)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
    return DownloadVerified(Fetch);
   }finally{
    if(legacy)ServicePointManager.SecurityProtocol=previous;
   }
  }

  static void NoLink(string path){
   try{
    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
     throw new IOException("發現連結或重新導向的路徑，請選擇實際遊戲資料夾。");
   }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  }
  static bool IsCore(string name){
   if(CI.Equals(name,Entry))return true;
   if(!name.StartsWith(@"ue4ss\",StringComparison.OrdinalIgnoreCase))return false;
   return !name.StartsWith(Mods+@"\",StringComparison.OrdinalIgnoreCase)
       ||name.StartsWith(Mods+@"\shared\",StringComparison.OrdinalIgnoreCase)
       ||CI.Equals(name,Mods+@"\mods.txt");
  }
  static string Target(string bin,string rel){
   if(String.IsNullOrWhiteSpace(rel)||Path.IsPathRooted(rel)||rel.IndexOf('/')>=0)throw new IOException("檔案路徑無效。");
   string path=bin;
   NoLink(bin);
   foreach(string segment in rel.Split('\\')){
    if(segment.Length==0||segment.EndsWith(".")||segment.EndsWith(" ")||segment.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
     throw new IOException("模組檔名無效。");
    path=Path.Combine(path,segment);
    NoLink(path);
   }
   if(!Path.GetFullPath(path).StartsWith(bin+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
    throw new IOException("模組檔案超出遊戲目錄。");
   return path;
  }
  static Dictionary<string,byte[]> Runtime(byte[] archive){
   var files=new Dictionary<string,byte[]>(CI);
   using(var zip=new ZipArchive(new MemoryStream(archive,false),ZipArchiveMode.Read)){
    long total=0;
    foreach(var part in zip.Entries){
     string rel=part.FullName.Replace('/','\\');
     if(rel.EndsWith(@"\")||!IsCore(rel)||CI.Equals(rel,Mods+@"\mods.txt"))continue;
     if(files.Count>1024||part.Length>96000000||(total+=part.Length)>160000000)
      throw new InvalidDataException("UE4SS 壓縮檔內容異常。");
     using(var input=part.Open())files.Add(rel,ReadLimited(input,(int)part.Length));
    }
   }
   if(!files.ContainsKey(Entry)||!files.ContainsKey(Core))throw new InvalidDataException("找不到官方 UE4SS 元件。");
   files.Add(Mods+@"\mods.txt",new byte[0]); // enabled.txt opts in only our own mod.
   return files;
  }

  static void GuardClosed(){
   if(SaveStore.IsGameRunning())throw new InvalidOperationException("請先完整退出遊戲，再安裝或移除發牌模組。");
  }
  static string GameDirectory(string path,bool adding){
   if(String.IsNullOrWhiteSpace(path))throw new IOException("請選擇遊戲的 Binaries\\Win64 資料夾。");
   string bin=Path.GetFullPath(path).TrimEnd('\\','/');
   if(!bin.EndsWith(@"\"+Game+@"\Binaries\Win64",StringComparison.OrdinalIgnoreCase)||!Directory.Exists(bin))
    throw new IOException("請選擇《酒鬼女神的酒詭》的 Binaries\\Win64 資料夾。");
   for(var d=new DirectoryInfo(bin);d!=null;d=d.Parent)NoLink(d.FullName);
   GuardClosed();
   if(adding){
    string file=Target(bin,Image);
    if(!File.Exists(file)||!LiveTable.Supported(file))throw new IOException("遊戲版本不符，發牌模組僅支援 1.0.1.3088。");
   }
   return bin;
  }
  static void Exclusive(Action work){
   using(var gate=new Mutex(false,@"Local\ShotTrickDeal-Setup-v1")){
    bool enter;
    try{enter=gate.WaitOne(0);}catch(AbandonedMutexException){enter=true;}
    if(!enter)throw new IOException("另一個視窗正在管理模組，請稍後再試。");
    try{work();}finally{gate.ReleaseMutex();}
   }
  }
  static bool OtherRuntimeFiles(string bin){
   // UE4SS can leave its own log or crash report folder after a clean uninstall.
   // Keep them in place, and never merge with a partial loader or another mod.
   string folder=Target(bin,"ue4ss");
   if(!Directory.Exists(folder))return false;
   foreach(string item in Directory.EnumerateFileSystemEntries(folder)){
    NoLink(item);string name=Path.GetFileName(item);
    if(File.Exists(item)&&Regex.IsMatch(name,@"^UE4SS[^\\/]*\.log(\.\d+)?$",RegexOptions.IgnoreCase))continue;
    if(Directory.Exists(item)&&(CI.Equals(name,"logs")||CI.Equals(name,"crashes")||CI.Equals(name,"dumps")))continue;
    if(Directory.Exists(item)&&!Directory.EnumerateFileSystemEntries(item).Any())continue;
    return true;
   }
   return false;
  }
  internal static void Install(string bin,string offlineZip){
   Exclusive(delegate{
    bin=GameDirectory(bin,true);
    if(Installed(bin))throw new IOException("已安裝發牌模組。如需重裝，請先移除。");
    bool present=HasRuntime(bin);
    if(!present&&(OtherRuntimeFiles(bin)||File.Exists(Target(bin,Entry))||File.Exists(Target(bin,"UE4SS.dll"))))
     throw new IOException("遊戲內已有其他載入器或不完整的 UE4SS，為保留原檔已暫停安裝。");
    if(Directory.Exists(Target(bin,Mod)))throw new IOException("已有同名模組，已保留原本的資料夾。");
    var files=present?new Dictionary<string,byte[]>(CI):Runtime(Official(offlineZip));
    byte[] lua;
    using(var input=typeof(ModSetup).Assembly.GetManifestResourceStream("ShotTrickDeal.lua")){
     if(input==null||input.Length<1)throw new InvalidDataException("安裝包缺少發牌模組。");
     lua=ReadLimited(input,(int)input.Length);
    }
    if(present!=HasRuntime(bin))throw new IOException("遊戲目錄已變動，請重新嘗試。");
    GameDirectory(bin,true);
    Deploy(bin,files,lua);
   });
  }
  static void Deploy(string bin,Dictionary<string,byte[]> files,byte[] script){
   files.Add(Lua,script); files.Add(Enable,new byte[0]);
   var record=new StringBuilder(Header+"\r\n");
   foreach(var pair in files){
    if(!IsCore(pair.Key)&&pair.Key!=Lua&&pair.Key!=Enable)throw new IOException("模組檔名不符。");
    record.Append(Hash(pair.Value)).Append(" ").Append(pair.Key).Append("\r\n");
   }
   files.Add(Receipt,Encoding.UTF8.GetBytes(record.ToString()));
   var ordered=files.Keys.OrderBy(x=>CI.Equals(x,Entry)?3:x==Enable?2:x==Receipt?1:0).ToArray();
   foreach(string name in ordered){
    string dest=Target(bin,name);
    if(File.Exists(dest)||Directory.Exists(dest))throw new IOException("已有同名檔案，已停止安裝。"+name);
   }
   var created=new Stack<string>();var dirs=new Stack<string>();
   try{
    foreach(string name in ordered){
     string dest=Target(bin,name);
     var chain=new Stack<string>();
     for(string p=Path.GetDirectoryName(dest);!CI.Equals(p,bin)&&!Directory.Exists(p);p=Path.GetDirectoryName(p))chain.Push(p);
     foreach(string p in chain){Directory.CreateDirectory(p);dirs.Push(p);}
     byte[] data=files[name];
     using(var f=new FileStream(Target(bin,name),FileMode.CreateNew,FileAccess.Write,FileShare.None)){
      created.Push(name);f.Write(data,0,data.Length);f.Flush(true);
     }
     if(!Same(dest,Hash(data)))throw new IOException("安裝後檔案核對失敗。");
    }
   }catch{
    foreach(var name in created)try{File.Delete(Target(bin,name));}catch(IOException){}catch(UnauthorizedAccessException){}
    foreach(var dir in dirs)Empty(dir);
    throw;
   }
  }
  static bool Same(string path,string hash){
   if(!File.Exists(path)||new FileInfo(path).Length>96000000)return false;
   using(var f=File.OpenRead(path))
   using(var sha=SHA256.Create())return CI.Equals(hash,BitConverter.ToString(sha.ComputeHash(f)).Replace("-",""));
  }
  static void Empty(string dir){
   try{NoLink(dir);Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
  internal static void Remove(string bin){
   Exclusive(delegate{Uninstall(GameDirectory(bin,false));});
  }
  static void Uninstall(string bin){
   string path=Target(bin,Receipt);
   if(!File.Exists(path)||new FileInfo(path).Length>512000)throw new IOException("沒有可用的安裝紀錄，已保留既有模組。");
   string[] lines=File.ReadAllLines(path);
   if(lines.Length<3||lines[0]!=Header)throw new InvalidDataException("安裝紀錄無效。");
   var owned=new Dictionary<string,string>(CI);
   foreach(string line in lines.Skip(1)){
    if(!Regex.IsMatch(line,@"^[0-9a-f]{64} .+$"))throw new InvalidDataException("安裝紀錄損壞。");
    string name=line.Substring(65);
    if(name!=Lua&&name!=Enable&&!IsCore(name))throw new InvalidDataException("安裝紀錄出現未知的檔案。");
    Target(bin,name);owned.Add(name,line.Substring(0,64));
   }
   if(!owned.ContainsKey(Lua)||!owned.ContainsKey(Enable))throw new InvalidDataException("缺少發牌模組的安裝紀錄。");
   bool shared=!owned.ContainsKey(Core)||!owned.ContainsKey(Entry);
   string mods=Target(bin,Mods);
   if(!shared&&Directory.Exists(mods))
    shared=Directory.EnumerateFileSystemEntries(mods).Any(p=>!new[]{"shared","mods.txt","ShotTrickDeal"}.Contains(Path.GetFileName(p),CI));
   var remove=new List<string>();
   foreach(var pair in owned){
    string file=Target(bin,pair.Key);
    if(!File.Exists(file))continue;
    if(Same(file,pair.Value))remove.Add(pair.Key);
    else if(IsCore(pair.Key))shared=true;
   }
   if(shared)remove.RemoveAll(IsCore);
   var dirs=new HashSet<string>(CI);
   foreach(var name in remove.OrderBy(x=>x==Enable?0:CI.Equals(x,Entry)?1:2)){
    string file=Target(bin,name);
    if(!Same(file,owned[name]))continue;
    File.Delete(file);
    for(string p=Path.GetDirectoryName(file);!CI.Equals(p,bin);p=Path.GetDirectoryName(p)){
     if(shared&&CI.Equals(p,mods))break;
     dirs.Add(p);
    }
   }
   foreach(string p in dirs.OrderByDescending(s=>s.Length))Empty(p);
   File.Delete(path);
  }
 }
}

