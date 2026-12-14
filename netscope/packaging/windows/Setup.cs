using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NetScopeSetup {
    internal static class Installer {
        const string Dll = "msi.dll";
        internal const string Product = "{AE5F979A-0CBF-4C21-9E05-F1643B5247AB}";
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiOpenDatabaseW(string file, IntPtr mode, out uint db);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiDatabaseImportW(uint db, string directory, string table);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiGetSummaryInformationW(uint db, string path, uint updates, out uint info);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiSummaryInfoSetPropertyW(uint info, uint id, uint type, int number, IntPtr date, string text);
        [DllImport(Dll)] static extern uint MsiSummaryInfoPersist(uint info);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiDatabaseOpenViewW(uint db, string sql, out uint view);
        [DllImport(Dll)] static extern uint MsiCreateRecord(uint count);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiRecordSetStringW(uint record, uint field, string value);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiRecordSetStreamW(uint record, uint field, string path);
        [DllImport(Dll)] static extern uint MsiViewExecute(uint view, uint record);
        [DllImport(Dll)] static extern uint MsiViewClose(uint view);
        [DllImport(Dll)] static extern uint MsiDatabaseCommit(uint db);
        [DllImport(Dll)] static extern uint MsiCloseHandle(uint handle);
        [DllImport(Dll)] static extern uint MsiSetInternalUI(uint level, IntPtr owner);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint MsiInstallProductW(string package, string properties);
        [DllImport(Dll, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern int MsiQueryProductStateW(string product);
        static void Check(uint result, string action) {
            if (result != 0) throw new IOException(action + " · Windows Installer " + result + " · " + new Win32Exception((int)result).Message);
        }
        static void SetSummary(uint db, string packageCode) {
            uint info;
            Check(MsiGetSummaryInformationW(db, null, 10, out info), "创建安装摘要");
            try {
                Check(MsiSummaryInfoSetPropertyW(info,1,2,1252,IntPtr.Zero,null),"设置字符集");
                foreach (var entry in new Dictionary<uint,string>{{2,"Installation Database"},{3,"NetScope"},{4,"NetScope"},{7,"Intel;1033"},{9,packageCode}})
                    Check(MsiSummaryInfoSetPropertyW(info,entry.Key,30,0,IntPtr.Zero,entry.Value),"设置安装属性");
                Check(MsiSummaryInfoSetPropertyW(info,14,3,500,IntPtr.Zero,null),"设置系统安装引擎版本");
                Check(MsiSummaryInfoSetPropertyW(info,15,3,10,IntPtr.Zero,null),"设置当前用户安装模式");
                Check(MsiSummaryInfoPersist(info),"保存安装摘要");
            } finally { MsiCloseHandle(info); }
        }
        static void AddCabinet(uint db, string path) {
            uint view;
            Check(MsiDatabaseOpenViewW(db,"INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)",out view),"打开程序文件表");
            uint record = MsiCreateRecord(2);
            try {
                Check(MsiRecordSetStringW(record,1,"payload.cab"),"命名程序文件");
                Check(MsiRecordSetStreamW(record,2,path),"读取程序文件");
                Check(MsiViewExecute(view,record),"写入程序文件");
            } finally { MsiCloseHandle(record); MsiViewClose(view); MsiCloseHandle(view); }
        }
        static void Prepare(string directory, string database) {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("installer.zip"))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read)) {
                foreach (var file in zip.Entries) {
                    if (file.FullName != file.Name || file.Name.Length == 0 || file.Name=="." || file.Name==".." ||
                        Path.IsPathRooted(file.Name) || file.Name.IndexOfAny(new[]{'/', '\\', ':'}) >= 0) throw new InvalidDataException("无效的安装包文件名");
                    using (var src = file.Open())
                    using (var dst = new FileStream(Path.Combine(directory,file.Name),FileMode.CreateNew,FileAccess.Write,FileShare.None)) src.CopyTo(dst);
                }
            }
            uint db;
            Check(MsiOpenDatabaseW(database,new IntPtr(3),out db),"创建安装数据库");
            try {
                foreach (var table in Directory.GetFiles(directory,"*.idt"))
                    Check(MsiDatabaseImportW(db,directory,Path.GetFileName(table)),"读取 "+Path.GetFileNameWithoutExtension(table)+" 表");
                SetSummary(db,File.ReadAllText(Path.Combine(directory,"package-code.txt")).Trim());
                AddCabinet(db,Path.Combine(directory,"payload.cab"));
                Check(MsiDatabaseCommit(db),"保存安装包");
            } finally { MsiCloseHandle(db); }
        }
        internal static int Install() {
            string directory=Path.Combine(Path.GetTempPath(),"NetScope-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try {
                string database = Path.Combine(directory,"NetScope.msi");
                Prepare(directory,database);
                bool repair = MsiQueryProductStateW(Product) == 5;
                uint oldUi = MsiSetInternalUI(2,IntPtr.Zero);
                try {
                    uint code=MsiInstallProductW(database,repair ? "REINSTALL=ALL REINSTALLMODE=vomus" : null);
                    if (code!=3010) Check(code,"安装 NetScope");
                    return (int)code;
                } finally { MsiSetInternalUI(oldUi,IntPtr.Zero); }
            } finally {
                try { Directory.Delete(directory,true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }
    }
    internal sealed class SetupForm:Form {
        readonly Label title = new Label {Text="正在安装 NetScope", Font=new Font("Microsoft YaHei UI",17,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,6,0,11)};
        readonly Label note = new Label {Text="正在为当前用户安装客户端并创建桌面快捷方式。",AutoSize=true,MaximumSize=new Size(432,0),Margin=new Padding(0,0,0,12)};
        readonly ProgressBar progress = new ProgressBar {Style=ProgressBarStyle.Marquee,Width=425,Height=8,Margin=new Padding(0,2,0,12)};
        readonly Button launch = new Button {Text="打开 NetScope",AutoSize=true,Enabled=false};
        readonly Button finish = new Button {Text="完成",AutoSize=true,Enabled=false};
        bool done;
        internal SetupForm() {
            Text="NetScope 安装程序"; StartPosition=FormStartPosition.CenterScreen; FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false; Font=new Font("Microsoft YaHei UI",10); AutoScaleMode=AutoScaleMode.Dpi; ClientSize=new Size(488,235);
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var layout=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(24,16,18,12)};
            var actions=new FlowLayoutPanel {AutoSize=true,Margin=new Padding(0)};
            actions.Controls.AddRange(new Control[]{launch,finish});layout.Controls.AddRange(new Control[]{title,note,progress,actions});Controls.Add(layout);
            string app=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","NetScope","NetScope.exe");
            finish.Click+=(s,e)=>Close();
            launch.Click+=(s,e)=>{try{Process.Start(new ProcessStartInfo(app){UseShellExecute=true});Close();}catch(Exception ex){note.Text=ex.Message;}};
            FormClosing+=(s,e)=>{if(!done)e.Cancel=true;};
            Shown+=async(s,e)=>{
                try {
                    Entry.Result=await Task.Run(()=>Installer.Install());
                    title.Text="NetScope 已安装";note.Text=Entry.Result==3010?"Windows 提示重启后完成更新。":"可从桌面或开始菜单打开 NetScope。";launch.Enabled=File.Exists(app);
                } catch(Exception ex) { Entry.Result=1;title.Text="安装未完成";note.Text=ex.Message; }
                done=true;finish.Enabled=true;progress.Style=ProgressBarStyle.Continuous;progress.Value=Entry.Result==1?0:100;AcceptButton=launch.Enabled?launch:finish;
            };
        }
    }
    internal static class Entry {
        internal static int Result=1;
        [STAThread] static int Main(string[] args) {
            if(args.Length==1 && args[0]=="--quiet"){try{return Installer.Install();}catch{return 1;}}
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new SetupForm());return Result;
        }
    }
}
