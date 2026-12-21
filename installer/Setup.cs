using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using Microsoft.Win32;

namespace Shixi.Setup {
    static class Installer {
        const string RegistryKeyName=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Shixi";
        static readonly string[] Files={"Shixi.exe","Shixi.exe.config","Microsoft.Web.WebView2.Core.dll","Microsoft.Web.WebView2.WinForms.dll","WebView2Loader.dll","LICENSE.txt"};
        static readonly string VersionName=Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
#if INSTALL_TEST
        static readonly string Root=Path.Combine(Path.GetFullPath("build"),"install-test-"+Guid.NewGuid().ToString("N"),"Shixi");
#else
        static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Shixi");
#endif
        static readonly string MainFile=Path.Combine(Root,"Shixi.exe");
        static readonly string Uninstaller=Path.Combine(Root,"Uninstall.exe");
        static readonly string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"时隙.lnk");
        static bool Installed(){return File.Exists(MainFile);}
        static bool HasRuntime(){
            const string path=@"\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            foreach(var key in new[]{@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node",@"HKEY_CURRENT_USER\Software"}){
                Version v;
                if(Version.TryParse(Registry.GetValue(key+path,"pv",null) as string,out v)&&v.Major>0)return true;
            }
            return false;
        }
        static void CheckFolder(){
            if(Directory.Exists(Root)&&(File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("安装目录为链接，无法继续。");
            if(!File.Exists(Uninstaller)&&Directory.Exists(Root)&&Directory.EnumerateFileSystemEntries(Root).Any())
                throw new IOException("安装目录已有其他文件，请先检查 "+Root);
        }
        static void VerifyClosed(){
            Mutex other;
            if(Mutex.TryOpenExisting(@"Local\Shixi.Planner.1.0",out other)){
                other.Dispose();
                throw new InvalidOperationException("时隙正在运行，请关闭程序后重试。如已收到系统托盘，请右击图标选择退出。");
            }
        }
        static void Register(){
#if !INSTALL_TEST
            Directory.CreateDirectory(Path.GetDirectoryName(Shortcut));
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(Shortcut);
            if(File.Exists(Shortcut)&&!String.Equals((string)link.TargetPath,MainFile,StringComparison.OrdinalIgnoreCase))
                throw new IOException("开始菜单已有同名快捷方式。");
            link.TargetPath=MainFile;link.WorkingDirectory=Root;link.IconLocation=MainFile+",0";link.Save();
            using(var k=Registry.CurrentUser.CreateSubKey(RegistryKeyName)){
                k.SetValue("DisplayName","时隙");k.SetValue("DisplayVersion",VersionName);
                k.SetValue("DisplayIcon",MainFile+",0");k.SetValue("InstallLocation",Root);
                k.SetValue("NoModify",1,RegistryValueKind.DWord);k.SetValue("NoRepair",1,RegistryValueKind.DWord);
                k.SetValue("UninstallString","\""+Uninstaller+"\" /uninstall");
            }
#endif
        }
        static void Install(bool simulateFailure=false){
            VerifyClosed();CheckFolder();
            if(Installed()&&AssemblyName.GetAssemblyName(MainFile).Version>Assembly.GetExecutingAssembly().GetName().Version)
                throw new InvalidOperationException("已安装的版本较新，不能覆盖为旧版本。");
            Directory.CreateDirectory(Root);
            string stage=Path.Combine(Root,".stage-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            var all=Files.Concat(new[]{"Uninstall.exe"}).ToArray();
            var replaced=new Stack<string>();
            bool committed=false;
            try{
                using(Stream s=Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip"))
                using(var zip=new ZipArchive(s,ZipArchiveMode.Read)){
                    foreach(string name in Files){
                        var item=zip.GetEntry(name);
                        if(item==null||item.Length==0)throw new InvalidDataException("安装包不完整。");
                        using(var src=item.Open())
                        using(var dst=File.Create(Path.Combine(stage,name)))src.CopyTo(dst);
                    }
                }
                File.Copy(Application.ExecutablePath,Path.Combine(stage,"Uninstall.exe"));
                foreach(string name in all){
                    var to=Path.Combine(Root,name);
                    if(File.Exists(to)){
                        if((File.GetAttributes(to)&FileAttributes.ReparsePoint)!=0)throw new IOException("目标文件为链接。");
                        File.Replace(Path.Combine(stage,name),to,Path.Combine(stage,name+".old"));
                    }else File.Move(Path.Combine(stage,name),to);
                    replaced.Push(name);
                    if(simulateFailure&&replaced.Count==3)throw new IOException("simulated");
                }
                Register();committed=true;
            } finally {
                if(!committed)while(replaced.Count>0){
                    string name=replaced.Pop(),old=Path.Combine(stage,name+".old"),to=Path.Combine(Root,name);
                    if(File.Exists(old))File.Replace(old,to,null);
                    else File.Delete(to);
                }
                foreach(string name in all){
                    File.Delete(Path.Combine(stage,name));File.Delete(Path.Combine(stage,name+".old"));
                }
                Directory.Delete(stage,false);
            }
        }
        static void Uninstall(){
            VerifyClosed();CheckFolder();
            if(!File.Exists(Uninstaller))return;
            foreach(string name in Files)File.Delete(Path.Combine(Root,name));
            File.Delete(Uninstaller);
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
        static DialogResult Ask(string text,MessageBoxButtons b=MessageBoxButtons.OK){
            return MessageBox.Show(text,"时隙  "+VersionName, b,MessageBoxIcon.Information);
        }
        [STAThread] static int Main(string[] args){
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#if INSTALL_TEST
            Install();if(!Installed())throw new Exception();
            string sample=Path.Combine(Path.GetDirectoryName(Root),"planner.sqlite3");
            File.WriteAllText(sample,"calendar");
            File.WriteAllText(Path.Combine(Root,"LICENSE.txt"),"before");
            try{Install(true);throw new Exception("Expected rollback");}catch(IOException e){if(e.Message!="simulated")throw;}
            if(!Installed()||File.ReadAllText(Path.Combine(Root,"LICENSE.txt"))!="before")throw new Exception("Rollback");
            Install();
            if(!Installed()||File.ReadAllText(Path.Combine(Root,"LICENSE.txt"))=="before")throw new Exception("Update");
            Uninstall();
            if(Directory.Exists(Root)||File.ReadAllText(sample)!="calendar")throw new Exception("Uninstall");
            Console.WriteLine("PASS local install, rollback, reinstall, uninstall without registry changes");
            return 0;
#else
            try{
                if(args.Length==1&&args[0]=="/uninstall"){
                    VerifyClosed();CheckFolder();
                    string tmp=Path.Combine(Path.GetTempPath(),"Shixi-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                    File.Copy(Application.ExecutablePath,tmp);
                    Process.Start(new ProcessStartInfo(tmp,"/remove"){UseShellExecute=false});
                    return 0;
                }
                if(args.Length==1&&args[0]=="/remove"){
                    if(!Path.GetFileName(Application.ExecutablePath).StartsWith("Shixi-Uninstall-")||!File.Exists(Uninstaller))return 1;
                    Thread.Sleep(850);
                    if(Ask("卸载时隙？本机日程和备份将保留在 %LOCALAPPDATA%\\Shixi。",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 0;
                    Uninstall();Ask("已卸载时隙。本机日程已保留。");return 0;
                }
                if(!HasRuntime()){
                    if(Ask("请先安装 Microsoft Edge WebView2 运行时，再重新打开安装包。现在打开微软官方下载页吗？",MessageBoxButtons.YesNo)==DialogResult.Yes)
                        Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/#download");
                    return 1;
                }
                string action=Installed()?"更新":"安装";
                using(var form=new Form()){
                    form.ClientSize=new Size(504,285);form.AutoScaleMode=AutoScaleMode.Dpi;
                    form.AutoScaleDimensions=new SizeF(96,96);
                    form.FormBorderStyle=FormBorderStyle.FixedDialog;form.MaximizeBox=false;form.MinimizeBox=false;
                    form.StartPosition=FormStartPosition.CenterScreen;form.Text=action+"时隙";
                    form.BackColor=Color.White;form.Font=new Font("Microsoft YaHei UI",10F);
                    form.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    var image=new PictureBox{Left=28,Top=25,Width=52,Height=52,Image=new Icon(form.Icon,48,48).ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom};
                    var heading=new Label{Left=95,Top=29,Width=380,Height=45,Font=new Font(form.Font.FontFamily,18,FontStyle.Bold),Text="时隙    "+VersionName};
                    var details=new Label{Left=30,Top=93,Width=443,Height=118,ForeColor=Color.FromArgb(52,65,91),Text="仅为当前 Windows 用户"+action+"，可从开始菜单打开。\r\n日程保存在本机，更新会保留原有数据。\r\n\r\n"+Root};
                    var go=new Button{Left=334,Top=222,Width=139,Height=40,Text=action+"并打开",BackColor=Color.FromArgb(36,76,230),ForeColor=Color.White,FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.OK};
                    var cancel=new Button{Left=225,Top=222,Width=93,Height=40,Text="取消",FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.Cancel};
                    cancel.FlatAppearance.BorderColor=Color.LightGray;
                    form.Controls.AddRange(new Control[]{image,heading,details,cancel,go});
                    form.AcceptButton=go;form.CancelButton=cancel;
                    if(form.ShowDialog()!=DialogResult.OK)return 0;
                }
                Install();
                Process.Start(new ProcessStartInfo(MainFile){UseShellExecute=false,WorkingDirectory=Root});
                return 0;
            }catch(Exception e){
                MessageBox.Show(e.Message,"时隙 · 操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
#endif
        }
    }
}
