using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using System.Text;
using System.Linq;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Shixi {
    internal sealed partial class PlannerWindow : Form {
        const string Origin="https://app.shixi.invalid/";
        const string Index=Origin+"index.html";
        readonly PlannerStore store;
        readonly Preferences prefs;
        readonly WebView2 view=new WebView2();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly Dictionary<string,byte[]> assets=new Dictionary<string,byte[]>();
        readonly string publicKey;
        UpdateClient updater;
        UpdateOffer offer;
        System.Threading.CancellationTokenSource download;
        int downloadId;
        bool exitAfterDownload;
        bool closeAnyway,ready,awaitingClose,changingWindow,networkBusy;
        bool? lastVisible;
        readonly Timer closeTimeout=new Timer{Interval=4500};
        readonly Timer updateTimer=new Timer();
        readonly AutomaticUpdates automatic;
        internal PlannerWindow(PlannerStore db){
            store=db;
            foreach(string name in new[]{"index.html","style.css","app.js","interpret.js","scenery.js","planner.js","bridge.js","options.css","recall.js","recall.css",
                "scenery.css","passage.js","passage.css","lake-dawn.webp","lake-day.webp","lake-dusk.webp","lake-night.webp"})
                assets[Origin+name]=Program.Resource(name);
            Text="时汐"; BackColor=Color.White; WindowChrome.Attach(this); StartPosition=FormStartPosition.Manual;
#if PREVIEW
            Text+=" · 独立试用";
            publicKey=String.Empty;
#else
            try{publicKey=Encoding.UTF8.GetString(Program.Resource("public.xml")).TrimStart('\uFEFF').Trim();}
            catch(FileNotFoundException){publicKey=String.Empty;}
#endif
            prefs=Preferences.Read(publicKey.Length>0);
            automatic=new AutomaticUpdates(prefs,publicKey);
            updateTimer.Tick+=OnUpdateTimer;
            Activated+=delegate{ScheduleAutomaticCheck();};
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode=AutoScaleMode.None;
            KeyPreview=true;
            var menu=new ContextMenuStrip();
            menu.Items.Add("打开时汐",null,delegate{RestoreWindow();});
            menu.Items.Add("切换完整窗 / 迷你窗",null,delegate{RestoreWindow();ToggleMini();});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出",null,delegate{TryExit();});
            tray.ContextMenuStrip=menu;tray.Icon=Icon;tray.Text="时汐 · 日计划";
#if PREVIEW
            tray.Text=Text;
#endif
            tray.DoubleClick+=delegate{RestoreWindow();};
            view.Dock=DockStyle.Fill;view.DefaultBackgroundColor=Color.White;
            Controls.Add(view);
            VisibleChanged+=delegate{NotifyVisibility();};
            Resize+=delegate{NotifyVisibility();};
            closeTimeout.Tick+=delegate{
                closeTimeout.Stop();awaitingClose=false;
                if(MessageBox.Show(this,"界面长时间没有回应，最近的修改可能还没有保存。仍要退出吗？","时汐",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                    closeAnyway=true;Close();
                }
            };
        }
        protected override async void OnLoad(EventArgs e){
            base.OnLoad(e);ApplyBounds();UpdateTray();
            if(prefs.ReadFailed)MessageBox.Show(this,Preferences.ReadWarning+"\n\n"+Program.Home,"时汐设置",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            try{
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Home,"WebView2"));
                if(IsDisposed)return;
                await view.EnsureCoreWebView2Async(env);
                if(IsDisposed)return;
                var core=view.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.IsStatusBarEnabled=false;
                core.Settings.IsZoomControlEnabled=false;
                core.Settings.IsBuiltInErrorPageEnabled=false;
                core.Settings.IsGeneralAutofillEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.Settings.IsWebMessageEnabled=true;
                core.Settings.AreBrowserAcceleratorKeysEnabled=false;
                core.Settings.IsSwipeNavigationEnabled=false;
                view.AllowExternalDrop=false;
                core.NewWindowRequested+=delegate(object s,CoreWebView2NewWindowRequestedEventArgs a){a.Handled=true;};
                core.PermissionRequested+=delegate(object s,CoreWebView2PermissionRequestedEventArgs a){a.State=CoreWebView2PermissionState.Deny;};
                core.DownloadStarting+=delegate(object s,CoreWebView2DownloadStartingEventArgs a){a.Cancel=true;};
                core.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs a){if(a.Uri!=Index)a.Cancel=true;};
                core.FrameNavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs a){a.Cancel=true;};
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=ServeLocal;
                core.WebMessageReceived+=OnMessage;
                core.ProcessFailed+=delegate(object s,CoreWebView2ProcessFailedEventArgs a){
                    if(a.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited){
                        CancelDownload();CancelVoice();ready=false;
                        updateTimer.Stop();automatic.Invalidate();
                        if(MessageBox.Show(this,"界面进程已停止。重新载入最近写入磁盘的日程吗？","时汐",MessageBoxButtons.YesNo)==DialogResult.Yes)core.Reload();
                    }
                };
                core.Navigate(Index);
#if SMOKE
                DesktopSmoke.Observe(this,view);
#endif
            }catch(Exception err){
#if SMOKE
                DesktopSmoke.Fail(err.ToString());closeAnyway=true;Close();
#else
                MessageBox.Show(this,"请检查 WebView2 运行时并重新打开时汐。\n"+err.Message,"时汐",MessageBoxButtons.OK,MessageBoxIcon.Error);
                closeAnyway=true;Close();
#endif
            }
        }
        void ServeLocal(object sender,CoreWebView2WebResourceRequestedEventArgs e){
            string uri=e.Request.Uri;
            byte[] bytes;
            if(e.Request.Method!="GET"||!assets.TryGetValue(uri,out bytes)){
                e.Response=view.CoreWebView2.Environment.CreateWebResourceResponse(null,403,"Forbidden","Cache-Control: no-store");
                return;
            }
            string mime=uri.EndsWith(".webp")?"image/webp":
                (uri.EndsWith(".html")?"text/html":uri.EndsWith(".css")?"text/css":"text/javascript")+"; charset=utf-8";
            const string policy="default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            e.Response=view.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(bytes,false),200,"OK",
                "Content-Type: "+mime+"\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nContent-Security-Policy: "+policy);
        }
        int Units(int x){return (int)Math.Round(x*DeviceDpi/96.0);}
        void Remember(){
            if(WindowState!=FormWindowState.Normal||changingWindow)return;
            var r=new int[]{Left,Top,Width,Height};
            if(prefs.Mini)prefs.SlimBounds=r;else prefs.WideBounds=r;
        }
        void ApplyBounds(){
            changingWindow=true;
            try{
                WindowState=FormWindowState.Normal;MinimumSize=Size.Empty;MaximumSize=Size.Empty;
                int[] saved=prefs.Mini?prefs.SlimBounds:prefs.WideBounds;
                var screen=Screen.FromControl(this);
                if(saved!=null&&saved.Length==4)screen=Screen.FromPoint(new Point(saved[0]+60,saved[1]+60));
                Rectangle area=screen.WorkingArea;
                int w=prefs.Mini?Units(402):Math.Min(Units(1350),(int)(area.Width*.91));
                int h=prefs.Mini?Units(730):Math.Min(Units(865),(int)(area.Height*.9));
                int x=prefs.Mini?area.Right-w-Units(20):area.Left+(area.Width-w)/2;
                int y=area.Top+(area.Height-h)/2;
                if(saved!=null&&saved.Length==4&&saved[2]>0&&saved[3]>0){x=saved[0];y=saved[1];w=saved[2];h=saved[3];}
                MaximizeBox=!prefs.Mini;
                MinimumSize=new Size(Math.Min(area.Width,Units(prefs.Mini?354:825)),Math.Min(area.Height,Units(482)));
                if(prefs.Mini)MaximumSize=new Size(Units(569),area.Height);
                w=Math.Min(area.Width,Math.Max(MinimumSize.Width,Math.Min(prefs.Mini?Units(569):area.Width,w)));
                h=Math.Min(area.Height,Math.Max(MinimumSize.Height,h));
                Bounds=new Rectangle(Math.Max(area.Left,Math.Min(x,area.Right-w)),Math.Max(area.Top,Math.Min(y,area.Bottom-h)),w,h);
                TopMost=prefs.Pin&&prefs.Mini;
            }finally{changingWindow=false;}
        }
        void ToggleMini(){
            Remember();prefs.Mini=!prefs.Mini;ApplyBounds();Remember();PersistSettings();
        }
        void UpdateTray(){tray.Visible=prefs.Tray;}
        internal void RestoreWindow(){
            Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            Activate();view.Focus();
        }
        void PersistSettings(){
            if(prefs.ReadFailed)return;
            try{prefs.Save();}catch(IOException e){MessageBox.Show(this,e.Message,"时汐设置");}
        }
        void TryExit(){
            if(closeAnyway||awaitingClose)return;
            if(download!=null){exitAfterDownload=true;CancelDownload();return;}
            if(networkBusy){MessageBox.Show(this,"当前操作结束后即可退出。","时汐");return;}
            if(!ready){closeAnyway=true;Close();return;}
            awaitingClose=true;closeTimeout.Start();Post(new{op="beforeExit"});
        }
        protected override void OnFormClosing(FormClosingEventArgs e){
            if(!closeAnyway&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;
                if(prefs.Tray){CancelDownload();Hide();return;}
                if(!ready){closeAnyway=true;e.Cancel=false;}
                else {TryExit();return;}
            }
            CancelDownload();Remember();PersistSettings();
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                updateTimer.Dispose();
                if(automatic!=null)automatic.Invalidate();
                CancelDownload();CancelVoice();tray.Visible=false;tray.Dispose();closeTimeout.Dispose();
            }
            base.Dispose(disposing);
        }
        void NotifyVisibility(){
            if(!ready||Disposing||IsDisposed)return;
            bool shown=Visible&&WindowState!=FormWindowState.Minimized;
            if(lastVisible==shown)return;
            lastVisible=shown;
            Post(new{op="visible",visible=shown});
            ScheduleAutomaticCheck();
        }
        void ScheduleAutomaticCheck(){
            if(Disposing||IsDisposed)return;
            if(!ready||!Visible||WindowState==FormWindowState.Minimized||!automatic.Enabled){
                updateTimer.Stop();return;
            }
            // Give the first paint priority. Restoring from the tray or sleep
            // also checks the local day, even if a timer tick was missed.
            updateTimer.Interval=2000;
            updateTimer.Start();
        }
        async void OnUpdateTimer(object sender,EventArgs e){
            updateTimer.Interval=60000;
            if(!ready||!Visible||WindowState==FormWindowState.Minimized||awaitingClose||closeAnyway||networkBusy)return;
            string version=await automatic.CheckAsync();
            if(version==null||Disposing||IsDisposed||!ready||awaitingClose||closeAnyway||networkBusy)return;
            try{Post(new{op="update-ready",version=version});}
            catch(InvalidOperationException){} // The page may be unloading.
            catch(System.Runtime.InteropServices.COMException){}
        }
        void Post(object message){
            if(!IsDisposed&&view.CoreWebView2!=null&&view.CoreWebView2.Source==Index)
                view.CoreWebView2.PostWebMessageAsJson(Program.Json.Serialize(message));
        }
        void CancelDownload(){
            if(download!=null&&!download.IsCancellationRequested)download.Cancel();
        }
        async Task<object> DownloadUpdate(int request){
            if(networkBusy||offer==null||awaitingClose)throw new InvalidOperationException("请先检查更新。");
            automatic.DeferToday();
            networkBusy=true;
            try{
                // Avoid a nested modal loop inside the WebView2 message callback.
                await Task.Yield();
                if(IsDisposed||!Visible||!ready)return null;
                var version=offer;
                var client=updater;
                string size=version.Size<1048576?String.Format("{0:F1} KiB",version.Size/1024.0):String.Format("{0:F1} MiB",version.Size/1048576.0);
                string prompt=String.Format("下载并安装时汐 {0}（{1}）？\n验证成功后将退出应用并打开安装向导。",version.Version,size);
                if(MessageBox.Show(this,prompt,"时汐更新",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return null;
                if(IsDisposed||!Visible||!ready)return null;
                using(var stop=new System.Threading.CancellationTokenSource()){
                    download=stop;downloadId=request;
                    try{
                        IProgress<int> progress=new Progress<int>(bytes=>{
                            if(ready&&!IsDisposed&&download==stop&&!stop.IsCancellationRequested)
                                Post(new{op="update-progress",id=request,received=bytes,total=version.Size});
                        });
                        string file=await Task.Run(()=>client.Download(version,Path.Combine(Program.Home,"Updates"),stop.Token,progress.Report));
                        offer=null;
                        // A cancel or close can arrive after the final rename, before this continuation.
                        if(stop.IsCancellationRequested||IsDisposed||!ready||!Visible){
                            try{File.Delete(file);Directory.Delete(Path.GetDirectoryName(file),false);}
                            catch(IOException){}catch(UnauthorizedAccessException){}
                            return new{cancelled=true,recheck=true};
                        }
                        Process.Start(new ProcessStartInfo{FileName=file,WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false});
                        closeAnyway=true;Close();return null;
                    }catch(OperationCanceledException){
                        if(!stop.IsCancellationRequested)throw;
                        return new{cancelled=true,recheck=false};
                    }finally{download=null;downloadId=0;}
                }
            }finally{
                networkBusy=false;
                if(exitAfterDownload&&!IsDisposed){
                    exitAfterDownload=false;
                    BeginInvoke(new Action(TryExit));
                }
            }
        }
        bool CanUpdate {get{return publicKey.Length>0&&!prefs.ReadFailed;}}
        static bool CanCreateShortcut(){
#if PREVIEW || SMOKE
            return false;
#else
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return local.Length>0&&LauncherLinks.CanRestore(Application.ExecutablePath,Path.Combine(local,"Programs","Shixi"));
#endif
        }
        object GetPrefs(){
            return new {mini=prefs.Mini,pin=prefs.Pin,tray=prefs.Tray,feed=prefs.Feed??"",version=Program.Version,
                canCreateShortcut=CanCreateShortcut(),
                officialFeed=CanUpdate?Preferences.OfficialFeed:"",
                autoUpdate=prefs.AutoUpdate,
                overview=prefs.Overview,zoom=prefs.TimelineZoom>=60&&prefs.TimelineZoom<=250?prefs.TimelineZoom:100,
                sideDay=prefs.SideDay,sideSplit=prefs.SideSplit,scene=prefs.Scene,motion=prefs.Motion,pauseSeconds=prefs.PauseSeconds,
                path=Program.Home,canUpdate=CanUpdate};
        }
        void SetView(Dictionary<string,object> req){
            int zoom=(int)req["zoom"];
            if(zoom<60||zoom>250||zoom%10!=0)throw new ArgumentException("无效的时间轴比例。");
            bool overview=(bool)req["overview"];
            // An older client sends only zoom and overview. Validate all supplied fields before applying any.
            object day,split;
            bool hasDay=req.TryGetValue("sideDay",out day),hasSplit=req.TryGetValue("sideSplit",out split);
            if(hasDay&&!(day is bool))throw new ArgumentException("无效的全天栏状态。");
            if(hasSplit&&(!(split is int)||!Preferences.ValidSideSplit((int)split)))
                throw new ArgumentException("无效的侧栏比例。");
            // Persist with window bounds on close. Gestures do not write to disk.
            prefs.Overview=overview;prefs.TimelineZoom=zoom;
            if(hasDay)prefs.SideDay=(bool)day;
            if(hasSplit)prefs.SideSplit=(int)split;
        }
        static string Field(Dictionary<string,object> req,string key){
            object val;
            return req.TryGetValue(key,out val)&&val is string?(string)val:"";
        }
        async void OnMessage(object sender,CoreWebView2WebMessageReceivedEventArgs e){
            if(e.Source!=Index||view.CoreWebView2.Source!=Index)return;
            int id=0;
            try{
                var req=Program.Json.Deserialize<Dictionary<string,object>>(e.WebMessageAsJson);
                id=(int)req["id"];
                object result=null;
                switch(Field(req,"op")){
                    case "init":
                        result=new{days=store.ReadAll(),prefs=GetPrefs()};ready=true;
                        automatic.Invalidate();
                        lastVisible=null;NotifyVisibility();break;
                    case "save":
                        store.SaveDay(Field(req,"date"),Field(req,"items"));break;
                    case "pair":
                        store.SavePair(Field(req,"date"),Field(req,"items"),Field(req,"other"),Field(req,"more"));break;
                    case "history":
                        result=store.History(Field(req,"date"));break;
                    case "voice-start":StartVoice((int)req["session"]);break;
                    case "voice-stop":if(recording!=null&&utterance==(int)req["session"])recording.Stop();break;
                    case "voice-cancel":if(utterance==(int)req["session"])CancelVoice();break;
                    case "mini":ToggleMini();result=GetPrefs();break;
                    case "view":SetView(req);break;
                    case "prefs":
                        if(networkBusy)throw new InvalidOperationException("请等待当前更新操作完成。");
                        string feed=prefs.Feed;
                        object requestedFeed;
                        if(CanUpdate&&req.TryGetValue("feed",out requestedFeed)){
                            if(!(requestedFeed is string))throw new ArgumentException("无效的更新地址。");
                            feed=((string)requestedFeed).Trim();
                            if(feed.Length>0)feed=UpdateClient.ValidateBaseUrl(feed).AbsoluteUri;
                        }
                        object motion,pause,automaticValue;
                        if(req.TryGetValue("autoUpdate",out automaticValue)&&!(automaticValue is bool))
                            throw new ArgumentException("无效的自动检查更新设置。");
                        bool autoUpdate=automaticValue==null?prefs.AutoUpdate:(bool)automaticValue;
                        bool changed=autoUpdate!=prefs.AutoUpdate||feed!=prefs.Feed;
                        int seconds=req.TryGetValue("pauseSeconds",out pause)?(pause is int?(int)pause:6):prefs.PauseSeconds;
                        if(req.TryGetValue("motion",out motion)&&!(motion is bool))throw new ArgumentException("无效的动态效果设置。");
                        prefs.SaveOptions(feed,(bool)req["pin"],(bool)req["tray"],
                            req.ContainsKey("scene")?Field(req,"scene"):prefs.Scene,motion==null?prefs.Motion:(bool)motion,seconds,autoUpdate);
                        if(changed){automatic.DeferToday();ScheduleAutomaticCheck();}
                        UpdateTray();TopMost=prefs.Pin&&prefs.Mini;offer=null;result=GetPrefs();break;
                    case "export":
                        using(var dlg=new SaveFileDialog{Title="导出本机日程",Filter="时汐备份 (*.json)|*.json",FileName="时汐备份-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".json",AddExtension=true,OverwritePrompt=true}){
                            if(dlg.ShowDialog(this)==DialogResult.OK){store.Export(dlg.FileName);result=true;}
                        }
                        break;
                    case "import":
                        using(var dlg=new OpenFileDialog{Title="选择本机日程备份",Filter="时汐备份 (*.json)|*.json",CheckFileExists=true}){
                            if(dlg.ShowDialog(this)==DialogResult.OK&&MessageBox.Show(this,"用这份备份替换全部日程？恢复前会自动备份原数据。","恢复日程",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                                int count=store.Import(dlg.FileName);result=new{count=count,days=store.ReadAll()};
                            }
                        }
                        break;
                    case "desktop-shortcut":
                        if(!CanCreateShortcut())throw new InvalidOperationException("请从正式安装的时汐创建桌面快捷方式。");
                        try{
                            result=LauncherLinks.ForDesktop(Application.ExecutablePath).Install(delegate{});
                        }catch(Exception ex){
                            if(!LauncherLinks.IsShellFailure(ex))throw;
                            throw new InvalidOperationException("无法创建桌面图标。请检查同名文件或桌面写入权限，也可以从开始菜单打开时汐。");
                        }
                        break;
                    case "folder":
                        Process.Start(new ProcessStartInfo{FileName=Program.Home,UseShellExecute=true});break;
                    case "check":
                        if(networkBusy)throw new InvalidOperationException("更新操作正在进行中。");
                        if(!CanUpdate||String.IsNullOrWhiteSpace(prefs.Feed))throw new InvalidOperationException("尚未配置更新源。");
                        automatic.DeferToday();
                        networkBusy=true;offer=null;
                        try{
                            updater=new UpdateClient(prefs.Feed,publicKey,Program.Version);
                            offer=await Task.Run(()=>updater.Check());
                            if(offer!=null)result=new{version=offer.Version,notes=offer.Notes,size=offer.Size};
                        }finally{networkBusy=false;}
                        break;
                    case "download":
                        result=await DownloadUpdate(id);
                        if(IsDisposed||!ready)return;
                        break;
                    case "download-cancel":
                        if(download!=null&&(int)req["download"]==downloadId)CancelDownload();
                        break;
                    case "closing":
                        if(!awaitingClose)return;
                        closeTimeout.Stop();awaitingClose=false;
                        if(!(bool)req["saved"]){RestoreWindow();return;}
                        if((bool)req["editing"]&&MessageBox.Show(this,"有尚未保存的事项或小待办。放弃修改并退出吗？","时汐",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                        closeAnyway=true;Close();
                        return;
                    default:throw new ArgumentException("不支持此请求。");
                }
                Post(new{id=id,ok=true,result=result});
            }catch(Exception ex){
                Post(new{id=id,ok=false,error=ex.Message});
            }
        }
    }
}
