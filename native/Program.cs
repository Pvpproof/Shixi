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
        internal const string Instance=@"Local\Shixi.Planner.1.0";
        internal static string Version { get {return Assembly.GetExecutingAssembly().GetName().Version.ToString(3);} }
        internal static string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Shixi");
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
            bool first;
            using(var gate=new Mutex(true,Instance,out first))
            using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,Instance+".Show")){
                if(!first){wake.Set();return 0;}
                try {
                    Directory.CreateDirectory(Home);
                    using(var db=new PlannerStore(Home))
                    using(var window=new PlannerWindow(db)){
                        var watcher = ThreadPool.RegisterWaitForSingleObject(wake,delegate{
                            try{window.BeginInvoke(new Action(window.RestoreWindow));}catch(InvalidOperationException){}
                        },null,-1,false);
                        try{Application.Run(window);}finally{watcher.Unregister(null);}
                    }
                    return 0;
                } catch (Exception e) {
                    MessageBox.Show("无法启动时隙，请确认本机数据目录可读写，并已安装 Microsoft Edge WebView2 运行时。\n\n"+e.Message,"时隙",MessageBoxButtons.OK,MessageBoxIcon.Error);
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
        public Preferences(){SideDay=true;}
        internal static bool ValidSideSplit(int value){return value==0||(value>=20&&value<=80);}
        public int[] WideBounds {get;set;}
        public int[] SlimBounds {get;set;}
        public string Feed {get;set;}
        private static string FileName { get{return Path.Combine(Program.Home,"preferences.json");} }
        internal bool ReadFailed {get;private set;}
        internal const string ReadWarning="无法读取 preferences.json，已保留原文件。本次使用默认设置，设置修改不会保存。请检查文件后重新打开时隙。";
        public static Preferences Read(){
            try{
                var parsed=Program.Json.Deserialize<Preferences>(File.ReadAllText(FileName));
                if(parsed!=null)return parsed;
            }catch(FileNotFoundException){return new Preferences();}
            catch(DirectoryNotFoundException){return new Preferences();}
            catch(Exception){} // Keep the schedule accessible even if settings are locked or unreadable.
            return new Preferences{ReadFailed=true};
        }
        internal void SaveOptions(string feed,bool pin,bool tray){
            string oldFeed=Feed;
            bool oldPin=Pin,oldTray=Tray;
            Feed=feed;Pin=pin;Tray=tray;
            try{Save();}
            catch{Feed=oldFeed;Pin=oldPin;Tray=oldTray;throw;}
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
