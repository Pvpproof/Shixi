// One utterance per process. A private pipe transports 16 kHz mono PCM.
// There is no audio file, persistent listening service or network fallback.
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace Shixi.Speech {
    internal static class Worker {
        static int Main() {
            if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
            try {
                // Load while the user speaks. Use relative filenames, even when
                // the installation directory contains non-ASCII characters.
                Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory;
                using (var privacy = new PrivateRuntime()) return Decode();
            } catch (Exception) {
                // Deliberately don't log either speech or recognition text.
                return 1;
            }
        }
        static int Decode() {
            var config = new OfflineRecognizerConfig();
            config.ModelConfig.NumThreads = Math.Min(3, Math.Max(1, Environment.ProcessorCount - 1));
            config.ModelConfig.Provider = "cpu";
            config.ModelConfig.ModelType = "paraformer";
            config.ModelConfig.Paraformer.Model = "model.int8.onnx";
            config.ModelConfig.Tokens = "tokens.txt";
            using (var model = new OfflineRecognizer(config))
            using (var input = new BinaryReader(Console.OpenStandardInput())) {
                int count = VoicePacket.ReadSampleCount(input);
                if (!VoicePacket.ValidLength(count)) return 2;
                var pcm = new float[count];
                try {
                    for (int i = 0; i < count; i++) pcm[i] = input.ReadInt16() / 32768f;
                    using (var stream = model.CreateStream()) {
                        stream.AcceptWaveform(VoicePacket.SampleRate, pcm);
                        model.Decode(stream);
                        string words = stream.Result.Text.Trim();
                        if (words.Length == 0 || words.Length > 600) return 3;
                        byte[] utf8 = Encoding.UTF8.GetBytes(words);
                        using (var output = Console.OpenStandardOutput()) {
                            output.Write(utf8, 0, utf8.Length);
                        }
                        return 0;
                    }
                } finally { Array.Clear(pcm, 0, count); }
            }
        }
    }

    // The ONNX Runtime C ABI is append-only. Bind the required entries from
    // onnxruntime_c_api.h before sherpa creates a session. CreateEnv returns the
    // same process environment to all subsequent callers. Fail closed if this
    // runtime can't turn off telemetry. No audio or model is loaded beforehand.
    internal sealed class PrivateRuntime : IDisposable {
        [DllImport("onnxruntime.dll",ExactSpelling=true)]
        static extern IntPtr OrtGetApiBase();
        delegate IntPtr GetApi(uint version);
        delegate IntPtr CreateEnv(int severity, string name, out IntPtr result);
        delegate IntPtr DisableTelemetryEvents(IntPtr env);
        delegate void Release(IntPtr value);
        static T Slot<T>(IntPtr table,int slot) {
            var address=Marshal.ReadIntPtr(table,slot*IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
        }
        readonly IntPtr api;
        IntPtr env;
        void Check(IntPtr status) {
            if(status==IntPtr.Zero)return;
            Slot<Release>(api,93)(status);
            throw new InvalidOperationException();
        }
        internal PrivateRuntime() {
            api=Slot<GetApi>(OrtGetApiBase(),0)(1);
            if(api==IntPtr.Zero)throw new InvalidOperationException();
            Check(Slot<CreateEnv>(api,3)(3,"shixi",out env));
            try { Check(Slot<DisableTelemetryEvents>(api,6)(env)); }
            catch { Dispose();throw; }
        }
        public void Dispose() {
            if(env!=IntPtr.Zero)Slot<Release>(api,92)(env);
            env=IntPtr.Zero;
        }
    }
}
