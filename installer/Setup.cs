using System;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.IO;
#if !REMOVE_ONLY
using System.IO.Compression;
#endif
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using Microsoft.Win32;

namespace Shixi.Setup {
    static partial class Installer {
        const string RegistryKeyName=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Shixi";
        const string RemoveName="Uninstall.exe", RemoveEntry="Shixi.Remove.exe";
        // Allowlist shared by setup and the small, separately compiled uninstaller.
        static readonly string[] Files={
            "Shixi.exe","Shixi.exe.config","Microsoft.Web.WebView2.Core.dll",
            "Microsoft.Web.WebView2.WinForms.dll","WebView2Loader.dll","LICENSE.txt",
            "Shixi.Speech.exe","sherpa-onnx.dll","sherpa-onnx-c-api.dll","onnxruntime.dll",
            "model.int8.onnx","tokens.txt","VoiceNotices.txt",RemoveName
        };
        static readonly Version BuildVersion=Assembly.GetExecutingAssembly().GetName().Version;
#if INSTALL_TEST
        static readonly string Fixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"it-"+Guid.NewGuid().ToString("N").Substring(0,12));
        static readonly string Root=Path.Combine(Fixture,"Shixi");
        static readonly string Instance=@"Local\Shixi.Test."+Guid.NewGuid().ToString("N");
#else
        static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Shixi");
        const string Instance=@"Local\Shixi.Planner.1.0";
        static readonly string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"时隙.lnk");
#endif
        static readonly string MainFile=Path.Combine(Root,"Shixi.exe");
        static readonly string Uninstaller=Path.Combine(Root,RemoveName);

        static void CheckFolder(){
            if(Directory.Exists(Root)&&(File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("安装目录为链接，无法继续。");
            if(!File.Exists(Uninstaller)&&Directory.Exists(Root)&&Directory.EnumerateFileSystemEntries(Root).Any())
                throw new IOException("安装目录已有其他文件，请先检查 "+Root);
        }

        // Hold the same single-instance name as Shixi through extraction, replacement
        // and rollback. The app must not reopen halfway through a model update.
        static Mutex Reserve(){
            bool first;
            var gate=new Mutex(false,Instance,out first);
            if(first)return gate;
            gate.Dispose();
            throw new InvalidOperationException("请先退出时隙，再重试。如果时隙在系统托盘中，请右击图标选择退出。");
        }

#if !INSTALL_TEST
        static DialogResult Ask(string text,MessageBoxButtons buttons=MessageBoxButtons.OK){
            return MessageBox.Show(text,"时隙  "+BuildVersion.ToString(3),buttons,MessageBoxIcon.Information,
                buttons==MessageBoxButtons.YesNo?MessageBoxDefaultButton.Button2:MessageBoxDefaultButton.Button1);
        }
#endif

#if !REMOVE_ONLY
        static void Extract(string stage,string[] names,Action<int> report,CancellationToken cancel){
            using(var package=Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip"))
            using(var zip=new ZipArchive(package,ZipArchiveMode.Read)){
                var entries=names.Select(name=>zip.GetEntry(name==RemoveName?RemoveEntry:name)).ToArray();
                if(entries.Length!=zip.Entries.Count||entries.Any(item=>item==null||item.Length<=0))throw new InvalidDataException("安装文件不完整，请重新下载安装包。");
                long total=entries.Sum(item=>item.Length),done=0;
                int shown=0;
                byte[] buffer=new byte[128*1024];
                for(int i=0;i<names.Length;i++){
                    var item=entries[i];
                    using(var src=item.Open())
                    using(var dst=new FileStream(Path.Combine(stage,names[i]),FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        int n;
                        while((n=src.Read(buffer,0,buffer.Length))>0){
                            cancel.ThrowIfCancellationRequested();
                            dst.Write(buffer,0,n);done+=n;
                            int percent=(int)(done*94/total);
                            if(percent>shown){shown=percent;report(percent);}
                        }
                        if(dst.Length!=item.Length)throw new InvalidDataException("安装文件损坏，请重新下载安装包。");
                    }
                }
            }
        }

        static void Install(Action<int> report,Func<string,bool> approve=null,Action<string> phase=null,
                            CancellationToken cancel=default(CancellationToken)){
            using(Reserve()){
                CheckFolder();
                if(File.Exists(MainFile)&&AssemblyName.GetAssemblyName(MainFile).Version>BuildVersion)
                    throw new InvalidOperationException("已安装较新的时隙，无法覆盖为旧版本。");
                report(0);
                string[] embedded=Files,replace=Files;
                int start=0;
#if INCREMENTAL
                if(phase!=null)phase("正在核对本机组件");
                using(var plan=new ComponentPlan(Root,Files,cancel)){
                    embedded=plan.Embedded;
                    replace=plan.Replaced;
                    report(12);
                    start=12;
                    if(plan.RepairPrompt!=null){
                        cancel.ThrowIfCancellationRequested();
                        if(approve==null||!approve(plan.RepairPrompt))throw new OperationCanceledException();
                        start=78;
                    }
#endif
                cancel.ThrowIfCancellationRequested();
                string stage=Path.Combine(Root,".stage-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                var replaced=new Stack<string>();
                bool committed=false;
                try{
#if INCREMENTAL
                    if(plan.RepairPrompt!=null){
                        if(phase!=null)phase("正在补齐并校验组件");
                        plan.Repair(stage,cancel,report);
                    }
                    if(phase!=null)phase("正在解压应用文件");
#endif
                    Extract(stage,embedded,n=>report(start+(94-start)*n/94),cancel);
                    // Once replacements begin, finish the transaction or restore the old files.
                    cancel.ThrowIfCancellationRequested();
                    report(95);
                    foreach(string name in replace){
                        string to=Path.Combine(Root,name),fresh=Path.Combine(stage,name);
                        if(File.Exists(to)){
                            if((File.GetAttributes(to)&FileAttributes.ReparsePoint)!=0)throw new IOException("目标文件为链接。");
                            File.Replace(fresh,to,Path.Combine(stage,name+".old"));
                        }else File.Move(fresh,to);
                        replaced.Push(name);
                    }
                    report(99);
#if !INSTALL_TEST
                    Register();
#endif
                    committed=true;
                }finally{
                    if(!committed)while(replaced.Count>0){
                        string name=replaced.Pop(),old=Path.Combine(stage,name+".old"),to=Path.Combine(Root,name);
                        if(File.Exists(old))File.Replace(old,to,null);
                        else File.Delete(to);
                    }
                    foreach(string name in Files){
                        File.Delete(Path.Combine(stage,name));File.Delete(Path.Combine(stage,name+".old"));
                    }
                    Directory.Delete(stage,false);
                }
                report(100);
#if INCREMENTAL
                }
#endif
            }
        }

#if !INSTALL_TEST
        static bool HasRuntime(){
            const string path=@"\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            foreach(var key in new[]{@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node",@"HKEY_CURRENT_USER\Software"}){
                Version v;
                if(Version.TryParse(Registry.GetValue(key+path,"pv",null) as string,out v)&&v.Major>0)return true;
            }
            return false;
        }
        static void Register(){
            Directory.CreateDirectory(Path.GetDirectoryName(Shortcut));
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(Shortcut);
            if(File.Exists(Shortcut)&&!String.Equals((string)link.TargetPath,MainFile,StringComparison.OrdinalIgnoreCase))
                throw new IOException("开始菜单已有同名快捷方式。");
            link.TargetPath=MainFile;link.WorkingDirectory=Root;link.IconLocation=MainFile+",0";link.Save();
            using(var k=Registry.CurrentUser.CreateSubKey(RegistryKeyName)){
                k.SetValue("DisplayName","时隙");k.SetValue("DisplayVersion",BuildVersion.ToString(3));
                k.SetValue("DisplayIcon",MainFile+",0");k.SetValue("InstallLocation",Root);
                k.SetValue("NoModify",1,RegistryValueKind.DWord);k.SetValue("NoRepair",1,RegistryValueKind.DWord);
                k.SetValue("UninstallString","\""+Uninstaller+"\" /uninstall");
            }
        }

        // Keep the UI responsive even on slower disks. The shell shortcut uses COM.
        static Task RunInstall(Action<int> report,Func<string,bool> approve,Action<string> phase,CancellationToken cancel){
            var finished=new TaskCompletionSource<bool>();
            var thread=new Thread(()=>{
                try{Install(report,approve,phase,cancel);finished.SetResult(true);}
                catch(Exception ex){finished.SetException(ex);}
            });
            thread.IsBackground=true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return finished.Task;
        }

        static bool ShowInstall(){
            bool update=File.Exists(MainFile);
            string action=update?"更新":"安装";
            bool busy=false;
            bool contrast=SystemInformation.HighContrast;
            var accent=contrast?SystemColors.Highlight:Color.FromArgb(51,100,232);
            var ink=contrast?SystemColors.WindowText:Color.FromArgb(32,37,49);
            var muted=contrast?ink:Color.FromArgb(98,106,123);
            using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using(var mark=new Icon(icon,64,64))
            using(var bitmap=mark.ToBitmap())
            using(var font=new Font("Microsoft YaHei UI",10F))
            using(var title=new Font(font.FontFamily,17F,FontStyle.Bold))
            using(var meta=new Font(font.FontFamily,9F))
            using(var form=new Form()){
                form.SuspendLayout();
                form.AutoScaleDimensions=new SizeF(96,96);form.AutoScaleMode=AutoScaleMode.Dpi;
                form.ClientSize=new Size(476,252);form.Font=font;
                form.FormBorderStyle=FormBorderStyle.FixedDialog;form.MaximizeBox=false;form.MinimizeBox=false;
                form.StartPosition=FormStartPosition.CenterScreen;form.Text=action+"时隙";
                form.Icon=icon;form.ShowIcon=false;form.ForeColor=ink;
                form.BackColor=contrast?SystemColors.Window:Color.White;
                Shixi.WindowChrome.Attach(form);
                var image=new PictureBox{Left=27,Top=24,Width=52,Height=52,Image=bitmap,SizeMode=PictureBoxSizeMode.Zoom};
                var heading=new Label{Left=92,Top=20,Width=345,Height=34,Font=title,Text="时隙"};
                var version=new Label{Left=94,Top=55,Width=350,Height=22,ForeColor=muted,Font=meta,Text=BuildVersion.ToString(3)+"    ·    Windows x64"};
#if INCREMENTAL
                string detail=update?"保留本机已有的完整组件，日程和设置不变。":"首次安装需下载离线语音等组件，下载前会请你确认。";
#else
                string detail=update?"内置离线语音。更新后，日程和设置都会保留。":"内置离线语音，日程保存在本机。仅为当前用户安装。";
#endif
                var status=new Label{Left=26,Top=98,Width=424,Height=24,Text=detail};
                var path=new Label{Left=26,Top=126,Width=424,Height=23,Font=meta,ForeColor=muted,AutoEllipsis=true,UseMnemonic=false,Text=Root};
                var track=new Panel{Left=28,Top=160,Width=420,Height=5,Visible=false,
                    AccessibleRole=AccessibleRole.ProgressBar,AccessibleName=action+"进度",BackColor=contrast?SystemColors.Control:Color.FromArgb(232,236,245)};
                var filled=new Panel{Left=0,Top=0,Width=0,Height=5,BackColor=accent};
                track.Controls.Add(filled);
                var go=new Button{Left=321,Top=189,Width=127,Height=38,Text=action+"并打开",BackColor=accent,
                    ForeColor=contrast?SystemColors.HighlightText:Color.White,FlatStyle=FlatStyle.Flat,TabIndex=0};
                var cancel=new Button{Left=225,Top=189,Width=84,Height=38,Text="取消",FlatStyle=FlatStyle.Flat,TabIndex=1,DialogResult=DialogResult.Cancel};
                go.FlatAppearance.BorderSize=0;
                cancel.FlatAppearance.BorderColor=contrast?ink:Color.FromArgb(223,227,235);
                form.Controls.AddRange(new Control[]{image,heading,version,status,path,track,cancel,go});
                form.AcceptButton=go;form.CancelButton=cancel;
                form.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy)e.Cancel=true;};
                CancellationTokenSource stop=null;
                cancel.Click+=delegate{
                    if(stop==null||!cancel.Enabled)return;
                    cancel.Enabled=false;
                    stop.Cancel();
                    status.Text="正在取消…";
                };
                go.Click+=async delegate{
                    if(busy)return;
                    var pending=new CancellationTokenSource();
                    stop=pending;
                    busy=true;go.Enabled=false;
                    cancel.DialogResult=DialogResult.None;
                    filled.Width=0;track.Visible=true;
                    string label="正在解压应用和离线语音模型";
                    go.Text=action+"中…";status.Text="正在准备安装文件…";
                    IProgress<string> phase=new Progress<string>(text=>{
                        if(stop!=pending||form.IsDisposed||pending.IsCancellationRequested)return;
                        label=text;status.Text=label+"…";
                    });
                    IProgress<int> progress=new Progress<int>(n=>{
                        if(stop!=pending||form.IsDisposed)return;
                        filled.Width=track.Width*n/100;
                        track.AccessibleDescription=n+"%";
                        if(n>=95)cancel.Enabled=false;
                        if(!pending.IsCancellationRequested||n>=95)
                            status.Text=(n<95?label:"正在"+action+"时隙")+"    "+n+"%";
                    });
                    Func<string,bool> approve=text=>(bool)form.Invoke(new Func<bool>(()=>
                        !pending.IsCancellationRequested&&MessageBox.Show(form,text,"时隙 · 下载所需组件",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes));
                    try{
                        await RunInstall(progress.Report,approve,phase.Report,pending.Token);
                        busy=false;form.DialogResult=DialogResult.OK;
                    }catch(OperationCanceledException){
                        status.Text="已取消，原有文件保持不变。";
                    }catch(Exception ex){
                        status.Text=detail;
                        MessageBox.Show(form,ex.Message,"时隙 · "+action+"未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }finally{
                        busy=false;stop=null;pending.Dispose();
                        if(!form.IsDisposed&&form.DialogResult!=DialogResult.OK){
                            track.Visible=false;go.Enabled=cancel.Enabled=true;
                            cancel.DialogResult=DialogResult.Cancel;go.Text="重试";
                        }
                    }
                };
                form.ResumeLayout();
                return form.ShowDialog()==DialogResult.OK;
            }
        }
#endif
#endif

#if REMOVE_ONLY || INSTALL_TEST
        static void Uninstall(){
            using(Reserve()){
                CheckFolder();
                if(!File.Exists(Uninstaller))return;
#if !INSTALL_TEST
                if(AssemblyName.GetAssemblyName(Uninstaller).Version!=BuildVersion)
                    throw new InvalidOperationException("时隙版本已改变，请从 Windows 设置重新卸载。");
#endif
                foreach(string name in Files)File.Delete(Path.Combine(Root,name));
#if !INSTALL_TEST
                if(File.Exists(Shortcut)){
                    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    dynamic link=shell.CreateShortcut(Shortcut);
                    if(String.Equals((string)link.TargetPath,MainFile,StringComparison.OrdinalIgnoreCase))File.Delete(Shortcut);
                }
                Registry.CurrentUser.DeleteSubKey(RegistryKeyName,false);
#endif
                if(!Directory.EnumerateFileSystemEntries(Root).Any())Directory.Delete(Root,false);
            }
        }

        static bool SamePath(string a,string b){
            return String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
        }
        static bool CanRemove(string exe,string command){
            if(!File.Exists(Uninstaller))return false;
            if(command=="/uninstall")return SamePath(exe,Uninstaller);
            const string prefix="Shixi-Uninstall-";
            string name=Path.GetFileNameWithoutExtension(exe);
            Guid id;
            return command=="/remove"&&name.StartsWith(prefix,StringComparison.Ordinal)&&
                Guid.TryParseExact(name.Substring(prefix.Length),"N",out id)&&
                SamePath(exe,Path.Combine(Path.GetTempPath(),name+".exe"));
        }
#endif

#if INSTALL_TEST
        static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
#if !INCREMENTAL
        static void CheckInstalled(){
            using(var package=Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip"))
            using(var zip=new ZipArchive(package,ZipArchiveMode.Read)){
                foreach(string name in Files){
                    var entry=zip.GetEntry(name==RemoveName?RemoveEntry:name);
                    Require(new FileInfo(Path.Combine(Root,name)).Length==entry.Length,"Payload mismatch: "+name);
                }
            }
            Require(!File.Exists(Path.Combine(Root,RemoveEntry)),"Duplicate uninstaller.");
            Require(!CanRemove(Path.Combine(Root,RemoveEntry),"/uninstall")&&!CanRemove(Uninstaller,"")&&
                CanRemove(Uninstaller,"/uninstall"),"Portable executable guard.");
        }
        static int Exercise(string[] args){
            int previous=-1;
            Install(n=>{Require(n>=previous&&n<=100,"Progress order.");previous=n;});
            Require(previous==100,"Missing progress.");
            CheckInstalled();
            using(Reserve()){
                try{Install(delegate{});throw new Exception("Concurrent setup.");}catch(InvalidOperationException){}
            }

            // Simulate the old six-file install and an optional real previous-version
            // assembly. Fail after *all* replacements, including the uninstaller.
            foreach(var name in Files.Skip(6).Where(n=>n!=RemoveName))File.Delete(Path.Combine(Root,name));
            if(args.Length>1){
                File.Copy(args[1],MainFile,true);
                try{Install(delegate{});throw new Exception("Downgrade accepted.");}catch(InvalidOperationException){}
                Require(AssemblyName.GetAssemblyName(MainFile).Version>BuildVersion,"Newer app replaced.");
            }
            if(args.Length>0)File.Copy(args[0],MainFile,true);
            var oldVersion=AssemblyName.GetAssemblyName(MainFile).Version;
            string data=Path.Combine(Fixture,"planner.sqlite3"),prefs=Path.Combine(Fixture,"preferences.json");
            string userFile=Path.Combine(Root,"keep.txt");
            File.WriteAllText(data,"calendar");File.WriteAllText(prefs,"settings");File.WriteAllText(userFile,"personal");
            string license=Path.Combine(Root,"LICENSE.txt");
            File.WriteAllText(license,"before");File.WriteAllText(Uninstaller,"legacy");
            // A sharing violation half way through should also restore the app.
            using(File.Open(license,FileMode.Open,FileAccess.Read,FileShare.None)){
                try{Install(delegate{});throw new Exception("Locked file was replaced.");}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
            Require(AssemblyName.GetAssemblyName(MainFile).Version==oldVersion,"Partial rollback failed.");
            try{
                Install(n=>{if(n==99)throw new IOException("simulated");});
                throw new Exception("Expected rollback.");
            }catch(IOException e){if(e.Message!="simulated")throw;}
            Require(File.ReadAllText(license)=="before"&&File.ReadAllText(Uninstaller)=="legacy"&&
                AssemblyName.GetAssemblyName(MainFile).Version==oldVersion,"Old files were not restored.");
            Require(Files.Skip(6).Where(n=>n!=RemoveName).All(n=>!File.Exists(Path.Combine(Root,n))),"New file not rolled back.");
            Require(!Directory.EnumerateDirectories(Root).Any(),"Staging directory left behind.");

            Install(delegate{});
            CheckInstalled();
            Require(File.ReadAllText(license)!="before"&&AssemblyName.GetAssemblyName(MainFile).Version==BuildVersion,"Upgrade failed.");
            Uninstall();
            Require(File.ReadAllText(data)=="calendar"&&File.ReadAllText(prefs)=="settings"&&
                File.ReadAllText(userFile)=="personal"&&Directory.EnumerateFileSystemEntries(Root).Count()==1,"Data changed.");
            File.Delete(userFile);Directory.Delete(Root,false);File.Delete(data);File.Delete(prefs);Directory.Delete(Fixture,false);
            Console.WriteLine("PASS isolated install, progress, rollback, upgrade, portable guard and removal with data preserved");
            return 0;
        }
#endif
#endif

        [STAThread] static int Main(string[] args){
#if INSTALL_TEST
            try{return Exercise(args);}
            catch(Exception test){Console.Error.WriteLine(test.GetType().Name+"  "+test.Message);return 1;}
#else
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{
#if REMOVE_ONLY
                string command=args.Length==1?args[0]:"";
                if(!CanRemove(Application.ExecutablePath,command)){
                    Ask("如需卸载时隙，请打开 Windows 设置中的「应用」。");
                    return 0;
                }
                if(command=="/uninstall"){
                    CheckFolder();
                    string tmp=Path.Combine(Path.GetTempPath(),"Shixi-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                    File.Copy(Uninstaller,tmp);
                    Process.Start(new ProcessStartInfo(tmp,"/remove"){UseShellExecute=false});
                    return 0;
                }
                if(Ask("卸载时隙？日程和备份会保留在本机。",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 0;
                Uninstall();
                Ask("时隙已卸载。本机日程已保留。");
#else
                if(!HasRuntime()){
                    if(Ask("时隙需要 Microsoft Edge WebView2 运行时。现在打开微软官方下载页吗？",MessageBoxButtons.YesNo)==DialogResult.Yes)
                        Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/#download");
                    return 1;
                }
                if(ShowInstall())Process.Start(new ProcessStartInfo(MainFile){UseShellExecute=false,WorkingDirectory=Root});
#endif
                return 0;
            }catch(Exception e){
                MessageBox.Show(e.Message,"时隙 · 操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
#endif
        }
    }
}
