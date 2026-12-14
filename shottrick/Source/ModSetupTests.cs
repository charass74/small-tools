using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;

namespace ShotTrick {
 internal static class ModSetupTests {
  internal static void Run(string dir){
   var sandbox=Directory.CreateDirectory(Path.Combine(dir,"mock-install-"+Guid.NewGuid().ToString("N")));
   ModSetup.TestSuite(sandbox.FullName);
   Directory.Delete(sandbox.FullName,false);
   Console.WriteLine("PASS mod setup: archive validation, clean rollback, existing/shared runtime and custom files");
  }
 }
 internal static partial class ModSetup {
  static void CheckSetup(bool ok){if(!ok)throw new Exception("Mod setup test failed");}
  static void FailSetup(Action action){
   try{action();}catch(IOException){return;}catch(InvalidDataException){return;}
   throw new Exception("Expected setup operation to fail");
  }
  static byte[] SampleZip(){
   using(var stream=new MemoryStream()){
    using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)){
     foreach(var name in new[]{Entry,Core,@"ue4ss\UE4SS-settings.ini",Mods+@"\mods.txt",
                             Mods+@"\shared\helper.lua",Mods+@"\Example\enabled.txt",Mod+@"\Scripts\main.lua"}){
      var part=zip.CreateEntry(name.Replace('\\','/'));
      using(var output=part.Open())output.WriteByte(42);
     }
    }
    return stream.ToArray();
   }
  }
  internal static void TestSuite(string bin){
   var script=Encoding.UTF8.GetBytes("-- fixture");
   // Offline test only. No HTTP request is sent.
   var req=NewRequest(AssetUrl);
   CheckSetup(req.Accept=="application/octet-stream"&&req.Timeout==90000&&req.ReadWriteTimeout==90000);
   var urls=new List<string>();
   try{
    DownloadVerified(delegate(string address){
     urls.Add(address);
     if(address==Url)throw new WebException("test",WebExceptionStatus.SecureChannelFailure);
     return new byte[Size];
    });
    throw new Exception("Accepted incorrect digest");
   }catch(IOException e){CheckSetup(e.Message.Contains("TLS")&&e.Message.Contains("SHA-256"));}
   CheckSetup(urls.SequenceEqual(new[]{Url,AssetUrl}));
   string second=Directory.CreateDirectory(Path.Combine(bin,"mockDownloads")).FullName;
   string firstPath=Path.Combine(bin,OfficialName),secondPath=Path.Combine(second,OfficialName);
   string duplicate=Path.Combine(second,"UE4SS_v4.0.0 (1).zip");
   var dirs=new[]{bin,second};
   File.WriteAllBytes(firstPath,new byte[script.Length]);
   File.WriteAllBytes(secondPath,new byte[1]);
   CheckSetup(FindVerified(dirs,script.Length,Hash(script))==null);
   File.WriteAllBytes(duplicate,script);
   CheckSetup(FindVerified(dirs,script.Length,Hash(script))==duplicate);
   File.WriteAllBytes(secondPath,script);
   CheckSetup(FindVerified(dirs,script.Length,Hash(script))==secondPath);
   File.WriteAllBytes(firstPath,script);
   CheckSetup(FindVerified(dirs,script.Length,Hash(script))==firstPath);
   FailSetup(()=>Official(firstPath));
   File.Delete(firstPath);File.Delete(secondPath);File.Delete(duplicate);Directory.Delete(second,false);
   Console.WriteLine("PASS verified local ZIP priority, duplicate download name, hash and size guards, two GitHub routes and diagnostics");
   string marker=Path.Combine(bin,Entry),lua=Path.Combine(bin,Lua),core=Path.Combine(bin,Core);
   string mods=Path.Combine(bin,Mods),root=Path.Combine(bin,"ue4ss");
   FailSetup(()=>Target(bin,@"ue4ss\..\bad"));
   FailSetup(()=>Target(bin,@"ue4ss\foo:bar"));
   FailSetup(()=>Target(bin,@"C:\elsewhere"));
   FailSetup(()=>ReadLimited(new MemoryStream(script),script.Length-1));
   FailSetup(()=>ReadLimited(new MemoryStream(script),script.Length+1));
   string invalid=Path.Combine(bin,"bad.zip");
   File.WriteAllBytes(invalid,new byte[Size]);
   FailSetup(()=>Official(invalid));File.Delete(invalid);
   var archive=SampleZip();
   var files=Runtime(archive);
   CheckSetup(files.Count==5&&files[Mods+@"\mods.txt"].Length==0&&!files.ContainsKey(Lua));
   Deploy(bin,files,script);
   CheckSetup(Installed(bin)&&HasRuntime(bin)&&File.ReadAllBytes(lua).SequenceEqual(script));
   CheckSetup(File.Exists(marker)&&File.Exists(Path.Combine(bin,Enable)));
   FailSetup(()=>Deploy(bin,Runtime(archive),script));
   Uninstall(bin);
   CheckSetup(!Directory.EnumerateFileSystemEntries(bin).Any());
   // Parent file collides with mod directory. Verify files staged before the failure are gone.
   Directory.CreateDirectory(root);
   File.WriteAllText(mods,"owned by user");
   FailSetup(()=>Deploy(bin,Runtime(archive),script));
   CheckSetup(File.ReadAllText(mods)=="owned by user"&&!Installed(bin)&&!HasRuntime(bin)&&!File.Exists(marker));
   File.Delete(mods);
   // Pre-existing UE4SS files and a customized script both survive removal.
   File.WriteAllText(core,"original");
   Deploy(bin,new Dictionary<string,byte[]>(CI),script);
   File.WriteAllText(lua,"custom");
   Uninstall(bin);
   CheckSetup(File.ReadAllText(core)=="original"&&File.ReadAllText(lua)=="custom"&&!Installed(bin));
   File.Delete(lua);Empty(Path.GetDirectoryName(lua));Empty(Path.Combine(bin,Mod));Empty(mods);
   File.Delete(core);Empty(root);
   // Additional mods now rely on this runtime. Keep it.
   Deploy(bin,Runtime(archive),script);
   string other=Path.Combine(mods,"OtherMod");
   Directory.CreateDirectory(other);
   Uninstall(bin);
   CheckSetup(HasRuntime(bin)&&File.Exists(marker)&&Directory.Exists(other)&&!File.Exists(lua));
   Directory.Delete(other,false);
   foreach(string rel in Runtime(archive).Keys)File.Delete(Target(bin,rel));
   Directory.Delete(Path.Combine(mods,"shared"),false);
   Directory.Delete(mods,false);Directory.Delete(root,false);
  }
 }
}
