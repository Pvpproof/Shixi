using System;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace Shixi {
    internal sealed partial class PlannerWindow {
        VoiceCapture recording;
        LocalSpeech speech;
        int utterance;
        bool decoding;
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        void VoiceMessage(string phase, string text = "", int level = 0, int quietMs = 0, int elapsedMs = 0) {
            Post(new {op="voice", session=utterance, phase, text, level, quietMs, elapsedMs});
        }
        void StartVoice(int session) {
            // A WebView2 child may have focus in a different process.
            if (awaitingClose || !ready || !Visible || WindowState==FormWindowState.Minimized
#if !SMOKE
                || GetForegroundWindow()!=Handle
#endif
            )
                throw new InvalidOperationException("请先切回时汐，再点麦克风。");
            if (recording!=null) throw new InvalidOperationException("上一条语音仍在处理中。");
            try {
                utterance=session;
                speech=new LocalSpeech();
#if SMOKE
                var source=recording=new VoiceCapture(new TestInput(),prefs.PauseSeconds);
#else
                var source=recording=new VoiceCapture(prefs.PauseSeconds);
#endif
                source.Started+=()=>QueueVoice(source,()=>VoiceMessage("listening"));
                source.Level+=(value,quietMs,elapsedMs)=>QueueVoice(source,()=>VoiceMessage("volume","",value,quietMs,elapsedMs));
                source.Completed+=(buffer,error)=>QueueVoice(source,()=>Recognize(buffer,error),buffer);
                source.Start();
            } catch (Exception) {
                CancelVoice();
                throw new InvalidOperationException("无法打开离线语音，请检查安装是否完整。");
            }
        }
        // A new capture can begin before an old device callback reaches the UI.
        // Never route late messages into another draft.
        void QueueVoice(VoiceCapture source,Action action,short[] pcm=null) {
            Action clear=()=>{if(pcm!=null)Array.Clear(pcm,0,pcm.Length);};
            try {
                BeginInvoke(new Action(delegate {
                    if(!IsDisposed && recording==source && !decoding) action();
                    else clear();
                }));
            } catch (InvalidOperationException) { clear(); }
        }
        async void Recognize(short[] samples,string error) {
            var current=recording;
            decoding=true;
            try {
                if(!String.IsNullOrEmpty(error)) {VoiceMessage("error",error);return;}
                VoiceMessage("decoding");
                string words=await speech.Decode(samples);
                if(current==recording) {
                    if(String.IsNullOrWhiteSpace(words)) VoiceMessage("error","没有听清，请再说一次。");
                    else VoiceMessage("result",words);
                }
            } catch(Exception) {
                if(current==recording) VoiceMessage("error","本机识别未能完成。请重试，或用键盘输入。");
            } finally {
                if(samples!=null) Array.Clear(samples,0,samples.Length);
                if(current==recording) CancelVoice();
            }
        }
        void CancelVoice(bool notify=false) {
            if (notify && recording!=null) VoiceMessage("error","已停止录音。回到时汐后，可再说一次。");
            var old=recording;
            recording=null;decoding=false;
            if(old!=null)old.Dispose();
            if(speech!=null){speech.Dispose();speech=null;}
        }
        protected override void OnDeactivate(EventArgs e) {
            if(!decoding)CancelVoice(true);
            base.OnDeactivate(e);
        }
        protected override void OnVisibleChanged(EventArgs e) {
            if (!Visible) CancelVoice(true);
            base.OnVisibleChanged(e);
        }
    }
}
