using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Shixi {
    // Requests are isolated from the WebView thread. The small process exits after one
    // result so a broken model can't take the calendar down or occupy RAM when idle.
    internal sealed class LocalSpeech : IDisposable {
        readonly Process child;
        readonly string home;
        bool closed;
        internal LocalSpeech() : this(AppDomain.CurrentDomain.BaseDirectory) { }
        internal LocalSpeech(string folder) {
            home = folder;
            string exe = Path.Combine(home, "Shixi.Speech.exe");
            foreach(string part in new[]{"Shixi.Speech.exe","sherpa-onnx.dll","sherpa-onnx-c-api.dll",
                         "onnxruntime.dll","model.int8.onnx","tokens.txt"}) {
                if (!File.Exists(Path.Combine(home,part))) throw new FileNotFoundException("缺少离线语音组件，请重新安装时汐。");
            }
            child = Process.Start(new ProcessStartInfo(exe) {
                WorkingDirectory=home, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false,true)
            });
            child.BeginErrorReadLine(); // Drain native diagnostic output without recording it.
        }
        internal async Task<string> Decode(short[] samples) {
            if (samples == null || !Speech.VoicePacket.ValidLength(samples.Length)) {
                if (samples != null) Array.Clear(samples,0,samples.Length);
                throw new ArgumentException("没有听清，请再试一次。");
            }
            byte[] bytes = new byte[4 + samples.Length*2];
            try {
                Buffer.BlockCopy(BitConverter.GetBytes(samples.Length),0,bytes,0,4);
                Buffer.BlockCopy(samples,0,bytes,4,samples.Length*2);
                Array.Clear(samples,0,samples.Length);
                Task<string> result=Send(bytes);
                if (await Task.WhenAny(result,Task.Delay(18000)).ConfigureAwait(false)!=result) {
                    Terminate();
                    // Closing the pipe releases a pending write, even on cancellation.
                    try { await result.ConfigureAwait(false); } catch(Exception) { }
                    throw new TimeoutException("本机识别超时，请再试一次。");
                }
                return await result.ConfigureAwait(false);
            } finally { Array.Clear(bytes,0,bytes.Length); }
        }
        async Task<string> Send(byte[] buffer) {
            var output=child.StandardOutput.ReadToEndAsync();
            var input=child.StandardInput.BaseStream;
            await input.WriteAsync(buffer,0,buffer.Length).ConfigureAwait(false);
            child.StandardInput.Close();
            string text=(await output.ConfigureAwait(false)).Trim();
            if (!child.WaitForExit(3000)) throw new IOException("识别进程没有退出。");
            if (child.ExitCode == 3) return "";
            if (child.ExitCode != 0 || text.Length > 600) throw new IOException("识别失败。");
            return text;
        }
        void Terminate() {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        public void Dispose() {
            if (closed) return;
            closed=true;
            Terminate();
            child.Dispose();
        }
    }
}
