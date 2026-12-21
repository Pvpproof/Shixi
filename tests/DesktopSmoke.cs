// Compiled only for -Smoke. It runs the real view against a disposable local calendar.
using System;
using System.Windows.Forms;
using System.IO;
using System.Threading.Tasks;
using System.Linq;
#if SYNTH
using System.Speech.Synthesis;
using System.Speech.AudioFormat;
#endif
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
namespace Shixi {
    // Only compiled with SMOKE. Every simulated microphone request is routed
    // here. PCM is synthesized into memory; no input/output device is opened.
    internal sealed class TestInput : IVoiceInput {
#if SYNTH
        int index;
        short[] data;
        public void Open(){
            using(var synth=new SpeechSynthesizer())
            using(var audio=new MemoryStream()){
                synth.SetOutputToNull();
                var cn=synth.GetInstalledVoices().First(x=>x.Enabled && x.VoiceInfo.Culture.Name=="zh-CN");
                synth.SelectVoice(cn.VoiceInfo.Name);
                synth.SetOutputToAudioStream(audio,new SpeechAudioFormatInfo(VoicePhrase.Rate,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                synth.Speak("明天下午三点半和老师通话四十五分钟");
                synth.SetOutputToNull();
                byte[] pcm=audio.ToArray();
                // Feed through the longest endpoint even when no wall-clock time elapses.
                data=new short[pcm.Length/2+(VoicePhrase.LongPause+1)*VoicePhrase.Rate];
                Buffer.BlockCopy(pcm,0,data,0,pcm.Length);
            }
        }
        public int Read(short[] frame) {
            int n=Math.Min(frame.Length,data.Length-index);
            Array.Copy(data,index,frame,0,n);
            index+=n;return n;
        }
        public void Dispose(){if(data!=null)Array.Clear(data,0,data.Length);}
#else
        public void Open(){throw new InvalidOperationException("No input device in desktop smoke tests.");}
        public int Read(short[] frame){throw new InvalidOperationException("Test input is disabled.");}
        public void Dispose(){}
#endif
        public void Begin(){}
        public void Finish(){}
    }
    internal sealed partial class PlannerWindow {
        internal void VerifyPrism(){
            const uint WM_GETICON=0x007F;
            if(largePrism==null||smallPrism==null||Icon!=largePrism||tray.Icon!=smallPrism||
               SendIconMessage(Handle,WM_GETICON,IntPtr.Zero,IntPtr.Zero)!=smallPrism.Handle||
               SendIconMessage(Handle,WM_GETICON,new IntPtr(1),IntPtr.Zero)!=largePrism.Handle)
                throw new InvalidDataException("Window or tray lost the embedded icon.");
            if(!File.ReadAllBytes(Path.Combine("build","Shixi.ico")).SequenceEqual(prism))
                throw new InvalidDataException("Window artwork differs from the release icon.");
            Console.WriteLine("PASS embedded Prism window, caption and tray icons ({0}/{1}px)",largePrism.Width,smallPrism.Width);
        }
    }
    internal static class DesktopSmoke {
        static int status=1;
        static readonly string date=DateTime.Now.ToString("yyyy-MM-dd");
        static readonly string yesterday=DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
        static readonly string tomorrow=DateTime.Now.AddDays(1).ToString("yyyy-MM-dd");
        static bool dictated=false;
        internal static void Fail(string message){Console.Error.WriteLine(message);status=1;}
        internal static int Run(){
#if SYNTH
            SpeechTestGuard.NonInteractive();
#endif
            var legacy=Program.Json.Deserialize<Preferences>("{\"TimelineZoom\":130,\"Overview\":true}");
            if(!legacy.SideDay||legacy.SideSplit!=42||!legacy.Overview||legacy.TimelineZoom!=130)
                throw new InvalidDataException("Legacy view defaults failed");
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
            var prefs=Preferences.Read();
            if(prefs.Feed!=Preferences.OfficialFeed)throw new InvalidDataException("Official update source not restored");
            if(!prefs.Overview||prefs.TimelineZoom!=110||prefs.SideDay||prefs.SideSplit!=58)
                throw new InvalidDataException("View preferences were not persisted");
            using (var verify=new PlannerStore(Program.Home)){
                if(!verify.ReadAll().Contains("周报草稿")||!verify.ReadAll().Contains("本机专用"))throw new InvalidDataException("Reopen failed");
                if(!verify.History(date).Contains("周报草稿"))throw new InvalidDataException("Missing history");
                if(!verify.ReadAll().Contains("准备席卡")||!verify.ReadAll().Contains("准备材料"))
                    throw new InvalidDataException("Checklist missing on reopen");
                if(dictated&&!verify.ReadAll().Contains("和老师通话"))throw new InvalidDataException("Missing dictated entry");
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
        static async Task Recall(WebView2 v){
            await v.ExecuteScriptAsync("document.querySelector('[data-action=new]').click()");
            await Until(v,"document.querySelector('#editor .sub-add')");
            await v.ExecuteScriptAsync(@"(()=>{
                const f=document.querySelector('#editor');
                f.elements.title.value='准备开会内容';f.elements.start.value='10:00';
                f.elements.date.value='"+yesterday+@"';
                for(const title of ['准备席卡','准备材料']){
                    f.querySelector('.sub-add').click();
                    const box=f.querySelector('.sub-input');
                    box.value=title;box.dispatchEvent(new Event('input',{bubbles:true}));
                    f.querySelector('.sub-apply').click();
                }
                f.querySelector('.sub-check').click();f.querySelector('.save').click();
            })()");
            await Until(v,"document.documentElement.dataset.dateKey==='"+yesterday+"' && document.querySelector('#sideDay .with-progress')?.textContent.trim()==='1/2'");
            await v.ExecuteScriptAsync("document.querySelector('#toolbar [data-action=today]').click();document.querySelector('#toolbar [data-action=recall]').click()");
            await Until(v,"document.querySelector('#rc-query') && getComputedStyle(document.querySelector('.rc-panel')).display==='flex'");
            await v.ExecuteScriptAsync("(()=>{const q=document.getElementById('rc-query');q.value='席卡';q.dispatchEvent(new Event('input'))})()");
            await Until(v,"document.querySelector('.rc-hit mark')?.textContent==='席卡' && document.querySelector('.rc-title')?.textContent==='准备开会内容'");
            await v.ExecuteScriptAsync("document.querySelector('.rc-item').click()");
            await Until(v,"document.getElementById('editDay')?.value==='"+yesterday+"' && document.querySelectorAll('#editor .sub-check').length===2");
            await v.ExecuteScriptAsync("document.querySelector('[data-action=from-recall]').click()");
            await Until(v,"document.documentElement.dataset.dateKey==='"+date+"' && document.querySelector('#rc-query')?.value==='席卡'");
            await v.ExecuteScriptAsync("document.querySelector('[data-rc=close]').click()");
            Console.WriteLine("PASS WebView2 subtask progress, SQLite save, historical child lookup and return to filter");
        }
        internal static async void Observe(PlannerWindow window,WebView2 v){
            try {
                await Until(v,"document.documentElement.dataset.ready==='true'");
                window.VerifyPrism();
                foreach(var name in new[]{"dawn","day","dusk","night"}){
                    await v.ExecuteScriptAsync("window.setLakeScene('"+name+"',true);window.testLake=new Image();window.testLake.src='lake-"+name+".webp'");
                    await Until(v,"window.testLake.naturalWidth===1024 && document.querySelector('.scenery').dataset.lake==='"+name+"' && getComputedStyle(document.querySelector('.lake-plane')).backgroundImage.includes('lake-"+name+".webp')");
                }
                await v.ExecuteScriptAsync("delete window.testLake;window.setLakeScene('auto',true)");
                Console.WriteLine("PASS four embedded WebP landscapes through the production WebView2 policy");
                await Add(v,"周报草稿","14:00");await Add(v,"本机专用","");
                await Recall(v);
                await v.ExecuteScriptAsync("window.shixi.settings('"+date+"')");
                await Until(v,"document.getElementById('sx-options').open && document.getElementById('sx-feed').value==='https://www.psylovecl.com/shixi/'");
                await v.ExecuteScriptAsync("document.getElementById('sx-tab-updates').click()");
                await Until(v,"!document.getElementById('sx-check').disabled && document.getElementById('sx-check').getClientRects().length>0");
                await Until(v,"document.getElementById('sx-auto-update').checked && !document.getElementById('sx-auto-update').disabled");
                await v.ExecuteScriptAsync("document.getElementById('sx-auto-update').click()");
                await Until(v,"!document.getElementById('sx-auto-update').checked && !document.getElementById('sx-auto-update').disabled");
                if(Preferences.Read().AutoUpdate)throw new InvalidDataException("Daily notice opt-out not persisted");
                await v.ExecuteScriptAsync("(()=>{const f=document.getElementById('sx-feed');f.value='';f.dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('sx-set').click()})()");
                await Until(v,"document.getElementById('sx-feedback').textContent.includes('关闭更新源') && !document.getElementById('sx-restore-feed').disabled");
                if(Preferences.Read().Feed!="")throw new InvalidDataException("Explicit feed opt-out was not persisted");
                await v.ExecuteScriptAsync("document.getElementById('sx-restore-feed').click()");
                await Until(v,"document.getElementById('sx-feed').value==='https://www.psylovecl.com/shixi/' && !document.getElementById('sx-check').disabled");
                if(Preferences.Read().Feed!=Preferences.OfficialFeed)throw new InvalidDataException("Could not restore update preferences");
                await Until(v,"!document.getElementById('sx-auto-update').checked && !document.getElementById('sx-auto-update').disabled");
                await v.ExecuteScriptAsync("document.getElementById('sx-auto-update').click()");
                await Until(v,"document.getElementById('sx-auto-update').checked && !document.getElementById('sx-auto-update').disabled");
                var daily=Preferences.Read();
                if(!daily.AutoUpdate||!String.IsNullOrEmpty(daily.LastAutoUpdateDay))throw new InvalidDataException("Daily preference unexpectedly contacted the server in smoke mode");
                Console.WriteLine("PASS WebView2 daily update switch, persistent choice across feed changes and smoke-mode silence");
                Console.WriteLine("PASS WebView2 default update directory, opt-out and one-click restore via native preferences");
                await v.ExecuteScriptAsync("document.getElementById('sx-tab-data').click();document.getElementById('sx-history').click()");
                await Until(v,"document.querySelector('#sx-versions details')");
                await v.ExecuteScriptAsync("document.getElementById('sx-close').click();window.shixi.toggleMini()");
                await Until(v,"window.innerWidth<=640 && document.querySelector('#mini .date-number')");
                window.VerifyPrism();
#if SYNTH
                using(var synth=new SpeechSynthesizer())dictated=synth.GetInstalledVoices().Any(x=>x.Enabled&&x.VoiceInfo.Culture.Name=="zh-CN");
#endif
                if(dictated){
                    await v.ExecuteScriptAsync("document.querySelector('#mini [data-action=voice]').click()");
                    await Until(v,"document.querySelector('#draft')?.innerText.includes('和老师通话')");
                    await Until(v,"window.shixi.read('"+tomorrow+"').length===0");
                    await v.ExecuteScriptAsync("document.querySelector('#capture .save').click()");
                    await Until(v,"window.shixi.read('"+tomorrow+"').some(t=>t.start===930&&t.mins===45&&t.title==='和老师通话')");
                    await v.ExecuteScriptAsync("document.querySelector('#mini [data-action=today]').click()");
                    Console.WriteLine("PASS built-in model to editable preview in mini window to tomorrow SQLite, synthetic input only");
                }
                await v.ExecuteScriptAsync("window.shixi.toggleMini()");
                await Until(v,"window.innerWidth>640 && document.querySelector('#toolbar .date-number')");
                await Until(v,"getComputedStyle(document.getElementById('sx-options')).position=='fixed'||getComputedStyle(document.getElementById('sx-options')).borderRadius=='17px'");
                await Until(v,"getComputedStyle(document.querySelector('.workspace')).display!='none'");
                await Task.Delay(400);
                using(var fs=File.Create(Path.GetFullPath(@"build\smoke.png")))await v.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,fs);
                await Until(v,"window.shixi.view.sideDay===true&&window.shixi.view.sideSplit===42&&document.querySelector('[data-action=toggle-day]')");
                await v.ExecuteScriptAsync("document.querySelector('[data-action=toggle-day]').click()");
                await Until(v,"window.shixi.view.sideDay===false");
                await v.ExecuteScriptAsync("document.querySelector('[data-action=\"zoom+\"]').click();document.querySelector('[data-action=outline]').click()");
                await Until(v,"document.body.classList.contains('in-outline')&&window.shixi.view.zoom===110&&window.shixi.view.overview&&!window.shixi.view.sideDay");
                await v.ExecuteScriptAsync("window.shixi.setView(110,true,true,0)");
                await Until(v,"window.shixi.view.sideDay&&window.shixi.view.sideSplit===0");
                await v.ExecuteScriptAsync("window.shixi.setView(110,true,false,58).then(()=>window.shixi.setView(110,true)).then(()=>window.legacyViewChecked=true)");
                await Until(v,"window.legacyViewChecked&&!window.shixi.view.sideDay&&window.shixi.view.sideSplit===58");
                status=0;window.Close();
            }catch(Exception e){Fail(e.ToString());Application.Exit();}
        }
    }
}
