using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Reflection;
using System.Text;
using System.Globalization;

namespace Shixi {
    internal static class Program {
#if PREVIEW
        internal const string Instance=@"Local\Shixi.Preview.1.0";
        const string DataFolder="Shixi.Preview";
#else
        internal const string Instance=@"Local\Shixi.Planner.1.0";
        const string DataFolder="Shixi";
#endif
        internal static string Version { get {return Assembly.GetExecutingAssembly().GetName().Version.ToString(3);} }
        internal static string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),DataFolder);
        internal static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=64*1024*1024,RecursionLimit=48};
        internal static byte[] Resource(string name) {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
                if(stream==null)throw new FileNotFoundException("缺少程序资源。");
                using(var buf=new MemoryStream()){stream.CopyTo(buf);return buf.ToArray();}
            }
        }
        [STAThread]
        static int Main() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#if SMOKE
            return DesktopSmoke.Run();
#else
#if !PREVIEW
            if (DataLocation.IsPackagedHost()) {
                MessageBox.Show("当前启动方式可能让 Windows 把日程保存在另一个位置。为保护原有日程，时汐尚未打开。\n\n请退出托盘中的时汐，再从桌面或「开始」菜单打开。免安装版请从文件资源管理器打开。","时汐",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return 1;
            }
#endif
            bool first;
            using(var gate=new Mutex(true,Instance,out first))
            using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,Instance+".Show")){
                if(!first){wake.Set();return 0;}
                try {
#if PREVIEW
                    using(var db=new PlannerStore(Home)){
#else
                    using(var db=CalendarStartup.Open(Home,CalendarStartup.Confirm)){
                        if(db==null)return 0;
#endif
                    using(var window=new PlannerWindow(db)){
                        var watcher = ThreadPool.RegisterWaitForSingleObject(wake,delegate{
                            try{window.BeginInvoke(new Action(window.RestoreWindow));}catch(InvalidOperationException){}
                        },null,-1,false);
                        try{Application.Run(window);}finally{watcher.Unregister(null);}
                    }
                    }
                    return 0;
                } catch (Exception e) {
                    MessageBox.Show("无法启动时汐，请确认本机数据目录可读写，并已安装 Microsoft Edge WebView2 运行时。\n\n"+e.Message,"时汐",MessageBoxButtons.OK,MessageBoxIcon.Error);
                    return 1;
                }
            }
#endif
        }
    }

    internal sealed class Preferences {
        public bool Mini {get;set;}
        public bool Pin {get;set;}
        public bool Tray {get;set;}
        public bool Overview {get;set;}
        public int TimelineZoom {get;set;}
        public bool SideDay {get;set;}
        // Missing fields in older files keep these defaults. Zero explicitly folds the upper pane.
        private int sideSplit=42;
        public int SideSplit {
            get{return sideSplit;}
            set{sideSplit=ValidSideSplit(value)?value:42;}
        }
        private string scene="auto";
        public string Scene {
            get{return scene;}
            set{scene=ValidScene(value)?value:"auto";}
        }
        public bool Motion {get;set;}
        private int pauseSeconds=6;
        public int PauseSeconds {
            get{return pauseSeconds;}
            set{pauseSeconds=value==3||value==6||value==10?value:6;}
        }
        private static bool ValidScene(string value){
            return value=="auto"||value=="dawn"||value=="day"||value=="dusk"||value=="night";
        }
        public Preferences(){SideDay=true;Motion=true;AutoUpdate=true;}
        internal static bool ValidSideSplit(int value){return value==0||(value>=20&&value<=80);}
        public int[] WideBounds {get;set;}
        public int[] SlimBounds {get;set;}
        // Older clients wrote null when the update directory was never set.
        // An empty string is a saved opt-out. Only a missing/null value inherits the default.
        internal const string OfficialFeed="https://www.psylovecl.com/shixi/";
        public string Feed {get;set;}
        public bool AutoUpdate {get;set;}
        public string LastAutoUpdateDay {get;set;}
        private static string FileName { get{return Path.Combine(Program.Home,"preferences.json");} }
        internal bool ReadFailed {get;private set;}
        internal const string ReadWarning="无法读取 preferences.json，已保留原文件。本次使用默认设置，设置修改不会保存。请检查文件后重新打开时汐。";
        public static Preferences Read(bool canUpdate=true){
            string initialFeed=canUpdate?OfficialFeed:null;
            try{
                var fields=Program.Json.DeserializeObject(File.ReadAllText(FileName)) as Dictionary<string,object>;
                if(fields!=null){
                    // Ignore malformed values for optional controls without losing window or update preferences.
                    object value;
                    if(fields.TryGetValue("Scene",out value)&&!(value is string))fields.Remove("Scene");
                    if(fields.TryGetValue("Motion",out value)&&!(value is bool))fields.Remove("Motion");
                    if(fields.TryGetValue("PauseSeconds",out value)&&!(value is int))fields.Remove("PauseSeconds");
                    // A malformed saved opt-out must not turn on a background request.
                    if(fields.TryGetValue("AutoUpdate",out value)&&!(value is bool))fields["AutoUpdate"]=false;
                    var loaded=Program.Json.ConvertToType<Preferences>(fields);
                    if(loaded.Feed==null)loaded.Feed=initialFeed;
                    return loaded;
                }
            }catch(FileNotFoundException){return new Preferences{Feed=initialFeed};}
            catch(DirectoryNotFoundException){return new Preferences{Feed=initialFeed};}
            catch(Exception){} // Keep the schedule accessible even if settings are locked or unreadable.
            return new Preferences{ReadFailed=true};
        }
        internal void SaveOptions(string feed,bool pin,bool tray,string background=null,bool? motion=null,int? pause=null,bool? autoUpdate=null){
            if(background!=null&&!ValidScene(background))throw new ArgumentException("无效的时间背景。");
            string oldFeed=Feed,oldScene=Scene;
            bool oldPin=Pin,oldTray=Tray,oldMotion=Motion,oldAuto=AutoUpdate;
            int oldPause=PauseSeconds;
            Feed=feed;Pin=pin;Tray=tray;
            if(background!=null)Scene=background;
            if(motion.HasValue)Motion=motion.Value;
            if(pause.HasValue)PauseSeconds=pause.Value;
            if(autoUpdate.HasValue)AutoUpdate=autoUpdate.Value;
            try{Save();}
            catch{Feed=oldFeed;Pin=oldPin;Tray=oldTray;Scene=oldScene;Motion=oldMotion;PauseSeconds=oldPause;AutoUpdate=oldAuto;throw;}
        }
        public void Save(){
            if(ReadFailed)throw new InvalidOperationException(ReadWarning);
            try{
                string fresh=FileName+".new";
                File.WriteAllText(fresh,Program.Json.Serialize(this),new UTF8Encoding(false));
                if(File.Exists(FileName))File.Replace(fresh,FileName,null);
                else File.Move(fresh,FileName);
            }catch(UnauthorizedAccessException e){throw new IOException("设置未保存，请检查本机数据目录的写入权限。",e);}
            catch(IOException e){throw new IOException("设置未保存，请检查磁盘空间或文件是否被占用。",e);}
        }
    }
}
