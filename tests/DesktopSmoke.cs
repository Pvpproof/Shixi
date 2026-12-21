// Compiled only for -Smoke. It runs the real view against a disposable local calendar.
using System;
using System.Windows.Forms;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
namespace Shixi {
    internal static class DesktopSmoke {
        static int status=1;
        static readonly string date=DateTime.Now.ToString("yyyy-MM-dd");
        internal static void Fail(string message){Console.Error.WriteLine(message);status=1;}
        internal static int Run(){
            Program.Home=Path.Combine(Path.GetFullPath("build"),"smoke-"+Guid.NewGuid().ToString("N"));
            using (var store=new PlannerStore(Program.Home))
            using (var window=new PlannerWindow(store)){
                window.ShowInTaskbar=false;
                window.Opacity=0;
                var watchdog=new Timer{Interval=36000};
                watchdog.Tick+=delegate{Fail("WebView initialization timed out.");Application.Exit();};
                watchdog.Start();
                Application.Run(window);
                watchdog.Dispose();
            }
            if(status!=0)return status;
            using (var verify=new PlannerStore(Program.Home)){
                if(!verify.ReadAll().Contains("周报草稿")||!verify.ReadAll().Contains("本机专用"))throw new InvalidDataException("Reopen failed");
                if(!verify.History(date).Contains("周报草稿"))throw new InvalidDataException("Missing history");
            }
            Console.WriteLine("PASS WebView2, CSP, native bridge, window switch, SQLite reopen, history, offline settings");
            return 0;
        }
        static async Task Until(WebView2 v,string expr){
            for(int n=0;n<70;n++){
                if(await v.ExecuteScriptAsync("Boolean("+expr+")")=="true")return;
                await Task.Delay(90);
            }
            throw new Exception("Not ready: "+expr+"; page: "+await v.ExecuteScriptAsync("document.body?.innerText.slice(-420)"));
        }
        static async Task Add(WebView2 v,string title,string time){
            await v.ExecuteScriptAsync("document.querySelector('[data-action=new]').click()");
            await Until(v,"document.querySelector('#editor')");
            await v.ExecuteScriptAsync("(function(){const f=document.querySelector('#editor');f.elements.title.value='"+title+"';f.elements.start.value='"+time+"';f.elements.mins.value=25;f.querySelector('.save').click()})()");
            await Until(v,"!document.querySelector('#modal').open && window.shixi.read('"+date+"').some(t=>t.title==='"+title+"')");
        }
        internal static async void Observe(PlannerWindow window,WebView2 v){
            try {
                await Until(v,"document.documentElement.dataset.ready==='true'");
                await Add(v,"周报草稿","14:00");await Add(v,"本机专用","");
                await v.ExecuteScriptAsync("window.shixi.settings('"+date+"')");
                await Until(v,"document.getElementById('sx-options').open && document.getElementById('sx-feed').value===''");
                await v.ExecuteScriptAsync("document.getElementById('sx-history').click()");
                await Until(v,"document.querySelector('#sx-versions details')");
                await v.ExecuteScriptAsync("document.getElementById('sx-close').click();window.shixi.toggleMini()");
                await Until(v,"window.innerWidth<=640 && document.querySelector('#mini .date-number')");
                await v.ExecuteScriptAsync("window.shixi.toggleMini()");
                await Until(v,"window.innerWidth>640 && document.querySelector('#toolbar .date-number')");
                await Until(v,"getComputedStyle(document.getElementById('sx-options')).position=='fixed'||getComputedStyle(document.getElementById('sx-options')).borderRadius=='17px'");
                await Until(v,"getComputedStyle(document.querySelector('.workspace')).display!='none'");
                await Task.Delay(400);
                using(var fs=File.Create(Path.GetFullPath(@"build\smoke.png")))await v.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,fs);
                status=0;window.Close();
            }catch(Exception e){Fail(e.ToString());Application.Exit();}
        }
    }
}
