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
        // The icon is a managed setup resource, not another ZIP entry or
        // repair download. Stage and roll it back with the payload.
        static readonly string[] InstalledFiles=Files.Concat(new[]{LauncherLinks.IconName}).ToArray();
        static readonly Version BuildVersion=Assembly.GetExecutingAssembly().GetName().Version;
#if INSTALL_TEST
        static readonly string Fixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"it-"+Guid.NewGuid().ToString("N").Substring(0,12));
        static readonly string Root=Path.Combine(Fixture,"Shixi");
        static readonly string Instance=@"Local\Shixi.Test."+Guid.NewGuid().ToString("N");
#else
        static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Shixi");
        const string Instance=@"Local\Shixi.Planner.1.0";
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
            throw new InvalidOperationException("时汐还在运行。请先保存手上的内容，右击任务栏右下角的时汐图标，选择「退出」，再点「重试」。如果没看到图标，请先点右下角的向上箭头。");
        }

#if !INSTALL_TEST
        static LauncherLinks Menu(){return LauncherLinks.ForStartMenu(MainFile);}
        static LauncherLinks Desktop(){return LauncherLinks.ForDesktop(MainFile);}

        static DialogResult Ask(string text,MessageBoxButtons buttons=MessageBoxButtons.OK){
            return MessageBox.Show(text,"时汐  "+BuildVersion.ToString(3),buttons,MessageBoxIcon.Information,
                buttons==MessageBoxButtons.YesNo?MessageBoxDefaultButton.Button2:MessageBoxDefaultButton.Button1);
        }
#endif

#if !REMOVE_ONLY
        // Setup may finish in a host whose child processes see a different
        // AppData directory. Never start a second calendar there.
        static void FinishInstall(bool manualLaunch,string shortcutNotice,Action<string> inform,Action launch){
            if(manualLaunch){
                inform((shortcutNotice??"时汐已安装。")+
                    "\n\n为避免打开另一份日程，本次未自动启动。"+
                    "\n如果右下角托盘里还有时汐，请右击图标，选择「退出」。"+
                    "\n然后按 Windows 键，在开始菜单中搜索并打开「时汐」。");
                return;
            }
            if(shortcutNotice!=null)inform(shortcutNotice);
            launch();
        }

        static Stream OpenIcon(){
            var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(LauncherLinks.IconName);
            if(stream==null)throw new InvalidDataException("安装图标缺失，请重新下载安装包。");
            return stream;
        }

        // Microsoft WebView2 Evergreen, 64-bit Windows. Either scope can supply the runtime.
        // https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution
        static bool HasRuntime(Func<string,string> readVersion){
            const string path=@"\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            foreach(var key in new[]{@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node",@"HKEY_CURRENT_USER\Software"}){
                try{
                    Version v;
                    if(Version.TryParse(readVersion(key+path),out v)&&v>new Version(0,0,0,0))return true;
                }catch(UnauthorizedAccessException){}
                catch(System.Security.SecurityException){}
                catch(IOException){}
            }
            return false;
        }

        static bool ExistingInstall(){return File.Exists(MainFile)||File.Exists(Uninstaller);}
        static bool SameRelease(){
            if(!File.Exists(MainFile)||!File.Exists(Uninstaller))return false;
            try{return AssemblyName.GetAssemblyName(MainFile).Version==BuildVersion&&
                       AssemblyName.GetAssemblyName(Uninstaller).Version==BuildVersion;}
            catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
            catch(BadImageFormatException){return false;}
        }

        // A fresh setup can consent to the complete download in one step. Neither a
        // URL nor an installation path is accepted from the launcher. ComponentPlan
        // independently validates the same immutable resource before any transfer.
        sealed class InstallOffer {
            internal readonly bool Update;
            internal readonly bool AutoStart=false;
            internal readonly bool AlreadyInstalled;
            internal bool CreateDesktop=true;
#if !INSTALL_TEST
            internal readonly bool DesktopPresent;
            internal string ShortcutNotice;
#endif
            internal readonly string Detail,Source=null;
            internal const string Marker="SHIXI_SETUP_CONFIRMED";
            internal const string DesktopMarker="SHIXI_SETUP_DESKTOP";

            internal InstallOffer(string[] args){
                string marker=Environment.GetEnvironmentVariable(Marker);
                string desktop=Environment.GetEnvironmentVariable(DesktopMarker);
                if(marker!=null)Environment.SetEnvironmentVariable(Marker,null);
                if(desktop!=null)Environment.SetEnvironmentVariable(DesktopMarker,null);
                bool requested=args.Length==1&&args[0]=="/setup-confirmed";
                if(args.Length!=0&&!requested)throw new ArgumentException("安装参数无效，请直接打开安装程序。");
                Update=ExistingInstall();
                AlreadyInstalled=Update&&SameRelease();
#if !INSTALL_TEST
                // A failure to resolve a redirected desktop must not block installation.
                bool asked=false;
                try{
                    using(var k=Registry.CurrentUser.OpenSubKey(RegistryKeyName))
                        asked=k!=null&&k.GetValue("DesktopShortcut") is int;
                    DesktopPresent=Desktop().HasShortcut;
                }catch(Exception ex){if(!LauncherLinks.IsShellFailure(ex))throw;}
                CreateDesktop=LauncherLinks.DefaultDesktop(Update,asked,DesktopPresent);
#endif
#if INCREMENTAL
                if(Update){
                    Detail="已装好的语音模型会保留。需要补下载时会先询问你。";
                    return;
                }
                using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("reuse.json")){
                    if(data==null||data.Length>32768)throw new InvalidDataException("请重新下载安装包。");
                    using(var reader=new StreamReader(data,new System.Text.UTF8Encoding(false,true))){
                        var json=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=32768,RecursionLimit=6};
                        var index=json.Deserialize<ComponentPlan.Index>(reader.ReadToEnd());
                        if(index==null||index.files==null||index.files.Length==0||
                           index.files.Any(b=>b==null||b.compressed<=0))throw new InvalidDataException("下载信息不完整，请重新下载安装包。");
                        Source=Shixi.UpdateClient.ValidateBaseUrl(index.baseUrl).Authority;
                        long size=index.files.Sum(b=>(long)b.compressed);
                        Detail=String.Format("将在线下载约 {0:0.#} MiB，含离线语音模型。",size/1048576.0);
                    }
                }
#if !PREVIEW
                AutoStart=requested&&marker=="1"&&(desktop=="0"||desktop=="1");
                if(AutoStart)CreateDesktop=desktop=="1";
#endif
#else
                Detail=Update?"已包含本次更新所需的全部应用组件。":"已包含离线语音模型，无需下载应用组件。";
#endif
            }
        }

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
                            CancellationToken cancel=default(CancellationToken),InstallOffer offer=null){
            using(Reserve()){
                CheckFolder();
                if(offer!=null&&offer.Update!=ExistingInstall())
                    throw new InvalidOperationException("本机安装状态已变化，请重新打开安装程序。");
                if(File.Exists(MainFile)&&AssemblyName.GetAssemblyName(MainFile).Version>BuildVersion)
                    throw new InvalidOperationException("已安装较新的时汐，无法覆盖为旧版本。");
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
                        // Only the initially empty directory is covered by the primary button.
                        // An existing installation always needs separate repair approval.
                        bool fresh=offer!=null&&!offer.Update&&offer.Source!=null;
                        if(!fresh&&(approve==null||!approve(plan.RepairPrompt)))throw new OperationCanceledException();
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
                        if(phase!=null)phase(offer!=null&&!offer.Update?"正在下载并校验组件":"正在补齐并校验组件");
                        plan.Repair(stage,cancel,report);
                    }
                    if(phase!=null)phase("正在解压应用文件");
#endif
                    Extract(stage,embedded,n=>report(start+(94-start)*n/94),cancel);
                    using(var icon=OpenIcon())
                    using(var output=new FileStream(Path.Combine(stage,LauncherLinks.IconName),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        icon.CopyTo(output);
                    // Once replacements begin, finish the transaction or restore the old files.
                    cancel.ThrowIfCancellationRequested();
                    report(95);
                    foreach(string name in replace.Concat(new[]{LauncherLinks.IconName})){
                        string to=Path.Combine(Root,name),fresh=Path.Combine(stage,name);
                        if(File.Exists(to)){
                            if((File.GetAttributes(to)&FileAttributes.ReparsePoint)!=0)throw new IOException("目标文件为链接。");
                            File.Replace(fresh,to,Path.Combine(stage,name+".old"));
                        }else File.Move(fresh,to);
                        replaced.Push(name);
                    }
                    report(99);
#if !INSTALL_TEST
                    Register(offer);
#endif
                    committed=true;
                }finally{
                    if(!committed)while(replaced.Count>0){
                        string name=replaced.Pop(),old=Path.Combine(stage,name+".old"),to=Path.Combine(Root,name);
                        if(File.Exists(old))File.Replace(old,to,null);
                        else File.Delete(to);
                    }
                    foreach(string name in InstalledFiles){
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
        static void Register(InstallOffer offer){
            Menu().Install(()=>RegisterUninstall(offer.CreateDesktop));
            // The desktop may be unavailable or entirely managed by the user's organization.
            // A working Start menu link is enough to finish setup in that case.
            if(!offer.CreateDesktop)return;
            try{
                string name=Desktop().Install(delegate{});
                if(name!="时汐")offer.ShortcutNotice="桌面上已有同名图标。下次双击「"+name+"」即可打开时汐。";
            }catch(Exception ex){
                if(!LauncherLinks.IsShellFailure(ex))throw;
                offer.ShortcutNotice="时汐已装好，桌面图标未能创建。\n\n下次按 Windows 键，输入「时汐」就能打开。在「设置 → 通用」里可以重新创建桌面图标。";
            }
        }

        static void RegisterUninstall(bool desktop){
            using(var k=Registry.CurrentUser.CreateSubKey(RegistryKeyName)){
                k.SetValue("DisplayIcon",Path.Combine(Root,LauncherLinks.IconName)+",0");k.SetValue("InstallLocation",Root);
                k.SetValue("NoModify",1,RegistryValueKind.DWord);k.SetValue("NoRepair",1,RegistryValueKind.DWord);
                k.SetValue("UninstallString","\""+Uninstaller+"\" /uninstall");
                k.SetValue("DisplayVersion",BuildVersion.ToString(3));
                k.SetValue("DesktopShortcut",desktop?1:0,RegistryValueKind.DWord);
                k.SetValue("DisplayName","时汐");
            }
        }

        // Keep the UI responsive even on slower disks. The shell shortcut uses COM.
        static Task RunInstall(InstallOffer offer,Action<int> report,Func<string,bool> approve,Action<string> phase,CancellationToken cancel){
            var finished=new TaskCompletionSource<bool>();
            var thread=new Thread(()=>{
                try{Install(report,approve,phase,cancel,offer);finished.SetResult(true);}
                catch(Exception ex){finished.SetException(ex);}
            });
            thread.IsBackground=true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return finished.Task;
        }

        static bool ShowInstall(InstallOffer offer,bool manualLaunch){
            bool update=offer.Update;
            bool reopen=offer.AlreadyInstalled;
            string action=reopen?"修复":update?"更新":"安装";
            bool busy=false;
            bool contrast=SystemInformation.HighContrast;
            var accent=contrast?SystemColors.Highlight:Color.FromArgb(51,100,232);
            var ink=contrast?SystemColors.WindowText:Color.FromArgb(32,37,49);
            var muted=contrast?ink:Color.FromArgb(98,106,123);
            using(var stream=OpenIcon())
            using(var icon=new Icon(stream,64,64))
            using(var bitmap=icon.ToBitmap())
            using(var font=new Font("Microsoft YaHei UI",10F))
            using(var title=new Font(font.FontFamily,17F,FontStyle.Bold))
            using(var meta=new Font(font.FontFamily,9F))
            using(var form=new Form()){
                form.SuspendLayout();
                form.AutoScaleDimensions=new SizeF(96,96);form.AutoScaleMode=AutoScaleMode.Dpi;
                const int width=498,margin=28,body=width-2*margin;
                form.Font=font;
                form.FormBorderStyle=FormBorderStyle.FixedDialog;form.MaximizeBox=false;form.MinimizeBox=false;
                form.StartPosition=FormStartPosition.CenterScreen;form.Text=reopen?"时汐已安装":action+"时汐";
                form.Icon=icon;form.ShowIcon=true;form.ForeColor=ink;
                form.BackColor=contrast?SystemColors.Window:Color.White;
                Shixi.WindowChrome.Attach(form);
                var image=new PictureBox{Left=margin,Top=24,Width=52,Height=52,Image=bitmap,SizeMode=PictureBoxSizeMode.Zoom};
                var heading=new Label{Left=92,Top=20,Width=345,Height=34,Font=title,Text="时汐"};
                var version=new Label{Left=94,Top=55,Width=350,Height=22,ForeColor=muted,Font=meta,Text=BuildVersion.ToString(3)+"    ·    Windows x64"};
                var detail=new Label{Left=margin,Top=96,Width=body,Height=26,Text=!reopen?offer.Detail:
                    manualLaunch?"已安装当前版本。请从 Windows 开始菜单打开「时汐」。":"这台电脑已安装当前版本。直接打开就可以了。"};
                int next=detail.Bottom;
                if(offer.Source!=null){
                    var source=new Label{Left=margin,Top=next,Width=body,ForeColor=muted,Font=meta,
                        UseMnemonic=false,Text="下载来源    "+offer.Source};
                    source.Height=Math.Max(23,source.GetPreferredSize(new Size(body,0)).Height+4);
                    form.Controls.Add(source);
                    next=source.Bottom;
                }
                var scope=new Label{Left=margin,Top=next,Width=body,Height=23,Font=meta,ForeColor=muted,
                    Text=reopen?"如果打不开或缺少文件，请选「修复安装」。":
                        manualLaunch?"完成后，请从 Windows 开始菜单打开「时汐」。":
                        update?"保留日程与设置。完成后自动打开时汐。":"安装好就会自动打开。下次也能从开始菜单找到「时汐」。"};
                var daily=new Label{Left=margin,Top=scope.Bottom,Width=body,Height=23,Font=meta,ForeColor=muted,
                    Text="默认每天检查一次官网，只提示新版本。可在「软件更新」中关闭。",Visible=!reopen};
                var shortcut=new CheckBox{Left=margin,Top=daily.Bottom+6,Width=body,Height=27,
                    Text=offer.DesktopPresent?"桌面已有时汐快捷方式":"在桌面创建快捷方式",UseVisualStyleBackColor=true,
                    Checked=offer.DesktopPresent||offer.CreateDesktop,Enabled=!offer.DesktopPresent,Visible=!reopen,TabIndex=2};
                var status=new Label{Left=margin,Top=shortcut.Top,Width=body,Height=27,Font=meta,Visible=false,
                    ForeColor=ink,AccessibleRole=AccessibleRole.StatusBar};
                var track=new Panel{Left=margin,Top=status.Bottom+3,Width=body,Height=5,Visible=false,
                    AccessibleRole=AccessibleRole.ProgressBar,AccessibleName=action+"进度",BackColor=contrast?SystemColors.Control:Color.FromArgb(232,236,245)};
                var filled=new Panel{Left=0,Top=0,Width=0,Height=5,BackColor=accent};
                track.Controls.Add(filled);
                var go=new Button{Left=width-margin-128,Top=track.Bottom+17,Width=128,Height=38,BackColor=accent,
                    Text=manualLaunch?(reopen?"如何打开":action+"时汐"):(reopen?"打开时汐":action+"并打开"),
                    ForeColor=contrast?SystemColors.HighlightText:Color.White,FlatStyle=FlatStyle.Flat,TabIndex=0};
                var cancel=new Button{Left=go.Left-96,Top=go.Top,Width=84,Height=38,Text="取消",FlatStyle=FlatStyle.Flat,TabIndex=1,DialogResult=DialogResult.Cancel};
                var repair=new Button{Left=margin,Top=go.Top,Width=107,Height=38,Text="修复安装",Visible=reopen,
                    FlatStyle=FlatStyle.Flat,TabIndex=3,ForeColor=contrast?ink:accent};
                repair.FlatAppearance.BorderSize=0;
                repair.Click+=delegate{
                    reopen=false;repair.Visible=false;
                    form.Text="修复时汐";go.Text=manualLaunch?"修复时汐":"修复并打开";
                    detail.Text=offer.Detail;scope.Text="修复应用文件，保留你的日程与设置。";
                    daily.Visible=shortcut.Visible=true;
                    go.Focus();
                };
                go.FlatAppearance.BorderSize=0;
                cancel.FlatAppearance.BorderColor=contrast?ink:Color.FromArgb(223,227,235);
                form.ClientSize=new Size(width,go.Bottom+25);
                form.Controls.AddRange(new Control[]{image,heading,version,detail,scope,daily,shortcut,status,track,repair,cancel,go});
                form.AcceptButton=go;form.CancelButton=cancel;
                CancellationTokenSource stop=null;
                bool closeOnCancel=false;
                Action requestCancel=()=>{
                    if(stop==null||!cancel.Enabled)return;
                    cancel.Enabled=false;
                    stop.Cancel();
                    status.Text="正在取消…";
                };
                cancel.Click+=delegate{requestCancel();};
                form.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                    if(!busy)return;
                    e.Cancel=true;
                    if(e.CloseReason==CloseReason.UserClosing){
                        closeOnCancel=true;
                        requestCancel();
                    }
                };
                go.Click+=async delegate{
                    if(busy)return;
                    if(reopen){form.DialogResult=DialogResult.OK;return;}
                    detail.Text=offer.Detail;
                    offer.CreateDesktop=shortcut.Checked;
                    var pending=new CancellationTokenSource();
                    stop=pending;closeOnCancel=false;
                    busy=true;go.Enabled=false;
                    cancel.DialogResult=DialogResult.None;
                    filled.Width=0;track.Visible=status.Visible=true;shortcut.Visible=false;
                    string label="正在解压应用和离线语音模型";
                    go.Text=action+"中…";status.Text="正在准备文件…";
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
                            status.Text=(n<95?label:"正在"+action+"时汐")+"    "+n+"%";
                    });
                    Func<string,bool> approve=text=>(bool)form.Invoke(new Func<bool>(()=>
                        !pending.IsCancellationRequested&&MessageBox.Show(form,text,"时汐 · 下载所需组件",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes));
                    try{
                        await RunInstall(offer,progress.Report,approve,phase.Report,pending.Token);
                        busy=false;form.DialogResult=DialogResult.OK;
                    }catch(OperationCanceledException){
                        detail.Text="已取消。原有文件没有改动，可点「重试」继续。";
                        if(closeOnCancel){busy=false;form.DialogResult=DialogResult.Cancel;}
                    }catch(Exception ex){
                        string reason=ex.Message;
                        if(ex is UnauthorizedAccessException)
                            reason="无法写入安装位置。请检查当前账户能否在此电脑上安装应用，然后点「重试」。";
                        else if(ex is IOException&&((ex.HResult&65535)==112||(ex.HResult&65535)==39))
                            reason="磁盘空间不够。请先清理一些空间，再点「重试」。";
                        else if(ex is TimeoutException||ex.InnerException is System.Net.WebException)
                            reason="下载中断。请确认电脑已连上网络，再点「重试」。";
                        MessageBox.Show(form,reason,"时汐 · "+action+"未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }finally{
                        busy=false;stop=null;pending.Dispose();
                        if(!form.IsDisposed&&form.DialogResult==DialogResult.None){
                            track.Visible=status.Visible=false;shortcut.Visible=true;go.Enabled=cancel.Enabled=true;
                            cancel.DialogResult=DialogResult.Cancel;go.Text="重试";
                        }
                    }
                };
                if(offer.AutoStart)form.Shown+=delegate{go.PerformClick();};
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
                    throw new InvalidOperationException("时汐版本已改变，请从 Windows 设置重新卸载。");
#endif
                foreach(string name in InstalledFiles)File.Delete(Path.Combine(Root,name));
#if !INSTALL_TEST
                Menu().Remove();
                try{Desktop().Remove();}
                catch(Exception ex){if(!LauncherLinks.IsShellFailure(ex))throw;}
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
        static void CheckLaunchPolicy(){
            int launches=0;
            var messages=new List<string>();
            Action launch=()=>launches++;
            FinishInstall(false,null,messages.Add,launch);
            Require(launches==1&&messages.Count==0,"Normal setup did not launch once.");
            FinishInstall(false,"notice",messages.Add,launch);
            Require(launches==2&&messages.Single()=="notice","Normal shortcut notice changed.");
            foreach(string notice in new string[]{null,"notice"}){
                messages.Clear();
                FinishInstall(true,notice,messages.Add,launch);
                Require(launches==2&&messages.Count==1&&messages[0].Contains("退出")&&
                    messages[0].Contains("开始菜单")&&(notice==null||messages[0].Contains(notice)),
                    "Isolated setup must show the manual launch instructions without starting the app.");
            }
        }
#if !INCREMENTAL
        static void CheckInstalled(){
            using(var icon=OpenIcon())
            using(var copy=new MemoryStream()){
                icon.CopyTo(copy);
                Require(copy.Length>0&&File.ReadAllBytes(Path.Combine(Root,LauncherLinks.IconName)).SequenceEqual(copy.ToArray()),
                    "Installed icon differs from the setup resource.");
            }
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
            string icon=Path.Combine(Root,LauncherLinks.IconName);
            File.WriteAllText(icon,"previous icon");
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
            Require(File.ReadAllText(icon)=="previous icon"&&File.ReadAllText(license)=="before"&&File.ReadAllText(Uninstaller)=="legacy"&&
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
            try{CheckLaunchPolicy();return Exercise(args);}
            catch(Exception test){Console.Error.WriteLine(test.GetType().Name+"  "+test.Message);return 1;}
#else
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{
#if REMOVE_ONLY
                string command=args.Length==1?args[0]:"";
                if(!CanRemove(Application.ExecutablePath,command)){
                    Ask("如需卸载时汐，请打开 Windows 设置中的「应用」。");
                    return 0;
                }
                if(command=="/uninstall"){
                    CheckFolder();
                    string tmp=Path.Combine(Path.GetTempPath(),"Shixi-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                    File.Copy(Uninstaller,tmp);
                    Process.Start(new ProcessStartInfo(tmp,"/remove"){UseShellExecute=false});
                    return 0;
                }
                if(Ask("卸载时汐？日程和备份会保留在本机。",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 0;
                Uninstall();
                Ask("时汐已卸载。本机日程已保留。");
#else
                var offer=new InstallOffer(args);
                if(!HasRuntime(key=>Registry.GetValue(key,"pv",null) as string)){
                    if(Ask("时汐需要 Microsoft Edge WebView2 运行时。现在打开微软官方下载页吗？",MessageBoxButtons.YesNo)==DialogResult.Yes)
                        Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/#download");
                    return 1;
                }
                bool manualLaunch=Shixi.DataLocation.IsPackagedHost();
                if(ShowInstall(offer,manualLaunch)){
                    try{
                        FinishInstall(manualLaunch,offer.ShortcutNotice,message=>Ask(message),
                            ()=>Process.Start(new ProcessStartInfo(MainFile){UseShellExecute=false,WorkingDirectory=Root}));
                    }
                    catch(Exception ex){
                        if(!(ex is IOException||ex is UnauthorizedAccessException||ex is System.ComponentModel.Win32Exception))throw;
                        Ask("没能打开时汐。请重新打开这份安装包，选择「修复安装」。修复不会清除你的日程。");
                        return 1;
                    }
                }
#endif
                return 0;
            }catch(Exception e){
                MessageBox.Show(e.Message,"时汐 · 操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
#endif
        }
    }
}
