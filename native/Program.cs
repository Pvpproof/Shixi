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
        public int[] WideBounds {get;set;}
        public int[] SlimBounds {get;set;}
        public string Feed {get;set;}
        private static string FileName { get{return Path.Combine(Program.Home,"preferences.json");} }
        public static Preferences Read(){
            try{
                if(File.Exists(FileName))return Program.Json.Deserialize<Preferences>(File.ReadAllText(FileName))??new Preferences();
            }catch(Exception){} // A damaged preferences file must not prevent opening the schedule.
            return new Preferences();
        }
        public void Save(){
            string fresh=FileName+".new";
            File.WriteAllText(fresh,Program.Json.Serialize(this),new UTF8Encoding(false));
            if(File.Exists(FileName))File.Replace(fresh,FileName,null);
            else File.Move(fresh,FileName);
        }
    }
}
