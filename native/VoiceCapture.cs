using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Shixi
{
    // One click, one recording. Only the worker owns the device and native buffers.
    // Events run on that worker, so the UI should post its work with BeginInvoke.
    internal sealed class VoiceCapture : IDisposable
    {
        internal event Action Started;
        internal event Action<int, int, int> Level; // level, quietMs, elapsedMs
        internal event Action<short[], string> Completed;

        private readonly object gate = new object();
        private readonly IVoiceInput source;
        private readonly int pauseSeconds;
        private Thread worker;
        private volatile bool stop, cancelled;

        internal VoiceCapture(int pauseSeconds = VoicePhrase.DefaultPause) : this(new WinMmInput(), pauseSeconds) { }
        internal VoiceCapture(IVoiceInput input, int pauseSeconds = VoicePhrase.DefaultPause)
        {
            source = input;
            this.pauseSeconds = pauseSeconds;
        }

        internal void Start()
        {
            lock (gate)
            {
                if (cancelled || worker != null) throw new InvalidOperationException("请重新点按麦克风开始录音。");
                try
                {
                    worker = new Thread(Record) { IsBackground = true, Name = "Shixi Voice" };
                    worker.Start();
                }
                catch (Exception ex)
                {
                    worker = null;
                    throw new InvalidOperationException("无法启动录音，请稍后再试。", ex);
                }
            }
        }

        internal void Stop() { RequestEnd(false); }
        internal void Cancel() { RequestEnd(true); }

        private void RequestEnd(bool discard)
        {
            lock (gate)
            {
                if (discard) cancelled = true;
                if (worker != null) stop = true;
                Monitor.PulseAll(gate);
            }
        }

        public void Dispose()
        {
            Cancel();
            Thread t = worker;
            // Don't let a malfunctioning driver block form destruction indefinitely.
            if (t != null && t != Thread.CurrentThread) t.Join(120);
        }

        private void Record()
        {
            short[] audio = null;
            string error = null;
            try
            {
                using (var phrase = new VoicePhrase(pauseSeconds))
                {
                    using (source)
                    {
                        if (cancelled) return;
                        if (!stop) source.Open();
                        // Opening e.g. a Bluetooth headset can take time. A cancel
                        // during preparation must never turn on the mic later.
                        if (!stop)
                        {
                            source.Begin();
                            Listen(phrase);
                        }
                    }
                    if (cancelled) return;
                    audio = phrase.Slice();
                    if (audio == null) error = "没有听清，请靠近麦克风再说一次。";
                }
            }
            catch (InvalidOperationException ex) { error = ex.Message; }
            catch (Exception) { error = "录音中断，请检查麦克风并重试。"; }

            // A cancelled or abandoned result must not reach the recognizer.
            var handler = Completed;
            if (!cancelled && handler != null)
            {
                try { handler(audio, error); return; } // Successful receiver owns the short[].
                catch (Exception) { /* The window may already have been disposed. */ }
            }
            if (audio != null) Array.Clear(audio, 0, audio.Length);
        }

        private void Listen(VoicePhrase phrase)
        {
            var timer = Stopwatch.StartNew();
            long lastData = 0, nextLevel = 0;
            short[] frame = new short[VoicePhrase.Frame];
            try
            {
                var ready = Started;
                if (!stop && ready != null) ready();
                while (!stop && !phrase.Finished && timer.ElapsedMilliseconds < Speech.VoicePacket.MaxSeconds * 1000)
                {
                    int read = source.Read(frame);
                    long ms = timer.ElapsedMilliseconds;
                    if (read > 0)
                    {
                        lastData = ms;
                        phrase.Append(frame, read);
                        var meter = Level;
                        // Count recorded audio, not time spent opening the device or waiting on a driver.
                        if (!stop && meter != null && (phrase.ElapsedMs >= nextLevel || phrase.Finished))
                        {
                            nextLevel = phrase.ElapsedMs + 60;
                            meter(phrase.Level, phrase.QuietMs, phrase.ElapsedMs);
                        }
                        continue;
                    }
                    if (ms - lastData >= 2500)
                        throw new InvalidOperationException("麦克风没有返回音频，请检查输入设备和麦克风权限。");
                    lock (gate) { if (!stop) Monitor.Wait(gate, 12); }
                }

                if (!cancelled && !phrase.Finished)
                {
                    // Stop or the wall-clock cap may land partway through the last frame.
                    source.Finish();
                    int n;
                    while (!cancelled && !phrase.Finished && (n = source.Read(frame)) > 0)
                        phrase.Append(frame, n);
                }
            }
            finally { Array.Clear(frame, 0, frame.Length); }
        }
    }

    // Endpoint detection runs on short frames. PCM passed for inference is unfiltered.
    internal sealed class VoicePhrase : IDisposable
    {
        internal const int Rate = Speech.VoicePacket.SampleRate, Frame = Rate / 50; // 20 ms
        internal const int DefaultPause = 6, LongPause = 10;
        private const int QuietLimit = 12 * Rate;
        private readonly int hangover;
        private readonly short[] pcm = new short[Speech.VoicePacket.MaxSamples];
        private int size, analysed, attack, ambient, onset = -1, lastSpeech;
        private double floor = 10;
        internal bool Finished { get; private set; }
        internal int Level { get; private set; }
        internal int QuietMs { get { return onset < 0 ? 0 : (analysed - lastSpeech) * 1000 / Rate; } }
        internal int ElapsedMs { get { return analysed * 1000 / Rate; } }

        internal VoicePhrase(int pauseSeconds = DefaultPause)
        {
            hangover = (pauseSeconds == 3 || pauseSeconds == LongPause ? pauseSeconds : DefaultPause) * Rate;
        }

        internal void Append(short[] data, int count)
        {
            if (Finished) return;
            count = Math.Min(count, pcm.Length - size);
            Array.Copy(data, 0, pcm, size, count);
            size += count;
            while (analysed + Frame <= size && !Finished)
            {
                Analyse();
                analysed += Frame;
                Finished = analysed == pcm.Length ||
                    (onset < 0 ? analysed >= QuietLimit : analysed - lastSpeech >= hangover);
            }
        }

        private void Analyse()
        {
            // Remove DC for metering. Detect sustained hiss and low hum even
            // when the device starts with silence or changes gain mid-phrase.
            double sum = 0, power = 0, differences = 0;
            double previous = pcm[analysed];
            for (int i = analysed; i < analysed + Frame; ++i)
            {
                double x = pcm[i];
                sum += x;
                power += x * x;
                differences += (x - previous) * (x - previous);
                previous = x;
            }
            double variance = Math.Max(0, power / Frame - (sum / Frame) * (sum / Frame));
            double rms = Math.Sqrt(variance);
            Level = (int)Math.Round(Math.Max(0, Math.Min(100, 36 * Math.Log10(Math.Max(1, rms) / 18))));
            double roughness = variance == 0 ? 0 : differences / (Frame * variance);
            ambient = rms >= 18 && (roughness > 1.2 || roughness < 0.00075) ? ambient + 1 : 0;
            double threshold = onset < 0 ? Math.Max(32, floor * 2.5) : Math.Max(22, floor * 1.8);
            if (ambient < 3 && rms >= threshold)
            {
                if (onset < 0 && ++attack >= 4) onset = analysed - 3 * Frame;
                lastSpeech = analysed + Frame;
            }
            else
            {
                attack = 0;
                // A loud /s/ or tap should not drown out a softer first vowel.
                // Follow a quieter room quickly, and slow upward drift gradually.
                double baseLevel = Math.Min(140, rms);
                if (ambient >= 3) floor = Math.Max(floor, baseLevel);
                floor += (baseLevel - floor) * (baseLevel < floor ? 0.3 : 0.04);
            }
        }

        internal short[] Slice()
        {
            if (onset < 0) return null;
            int start = Math.Max(0, onset - Rate * 2 / 5);
            int end = Math.Min(size, lastSpeech + Rate * 2 / 5);
            var output = new short[end - start];
            Array.Copy(pcm, start, output, 0, output.Length);
            return output;
        }

        public void Dispose() { Array.Clear(pcm, 0, pcm.Length); }
    }

    // Tests provide an in-memory source and never open the system microphone.
    internal interface IVoiceInput : IDisposable
    {
        void Open();
        void Begin();
        int Read(short[] frame);
        void Finish();
    }

    // WinMM does the input-format conversion. Polling WHDR_DONE on the capture
    // worker avoids driver callbacks into managed code during shutdown.
    internal sealed class WinMmInput : IVoiceInput
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format
        {
            public ushort Tag, Channels;
            public uint Rate, BytesPerSecond;
            public ushort Alignment, Bits, Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public IntPtr Data;
            public uint Bytes, Recorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        private const uint Mapper = 0xffffffff, Done = 1;
        private const int Bytes = VoicePhrase.Frame * 2;
        private static readonly int HeaderSize = Marshal.SizeOf(typeof(Header));
        private static readonly int FlagsOffset = (int)Marshal.OffsetOf(typeof(Header), "Flags");
        private static readonly int RecordedOffset = (int)Marshal.OffsetOf(typeof(Header), "Recorded");

        [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr device, uint id,
            ref Format format, IntPtr callback, IntPtr data, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr device, IntPtr buffer, int bytes);
        [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr device, IntPtr buffer, int bytes);
        [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr device);
        [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr device);
        [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr device, IntPtr buffer, int bytes);
        [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr device);

        private readonly IntPtr[] blocks = new IntPtr[12];
        private IntPtr device;
        private int prepared, next, drained;
        private bool ending;

        private static void Check(uint result)
        {
            switch (result)
            {
                case 0: return;
                case 2: case 6: throw new InvalidOperationException("未找到麦克风，请检查 Windows 的声音输入设备。");
                case 4: throw new InvalidOperationException("麦克风正在被其他应用占用，请稍后再试。");
                case 32: throw new InvalidOperationException("此麦克风不支持所需的录音格式，请更换默认输入设备。");
                default: throw new InvalidOperationException("无法使用麦克风，请检查设备及 Windows 允许桌面应用访问麦克风的设置。");
            }
        }

        public void Open()
        {
            var format = new Format { Tag = 1, Channels = 1, Rate = VoicePhrase.Rate,
                BytesPerSecond = VoicePhrase.Rate * 2, Alignment = 2, Bits = 16 };
            IntPtr handle;
            Check(waveInOpen(out handle, Mapper, ref format, IntPtr.Zero, IntPtr.Zero, 0));
            device = handle;
            for (int i = 0; i < blocks.Length; ++i)
            {
                IntPtr block = blocks[i] = Marshal.AllocHGlobal(HeaderSize + Bytes);
                var header = new Header { Data = IntPtr.Add(block, HeaderSize), Bytes = Bytes };
                Marshal.StructureToPtr(header, block, false);
                Check(waveInPrepareHeader(device, block, HeaderSize));
                ++prepared;
                Check(waveInAddBuffer(device, block, HeaderSize));
            }
        }

        public void Begin() { Check(waveInStart(device)); }

        public int Read(short[] frame)
        {
            if (drained == blocks.Length) return 0;
            IntPtr block = blocks[next];
            int flags = Marshal.ReadInt32(block, FlagsOffset);
            if ((flags & Done) == 0) return 0;
            int bytes = Marshal.ReadInt32(block, RecordedOffset);
            if (bytes < 0 || bytes > Bytes || bytes % 2 != 0)
                throw new InvalidOperationException("收到的录音格式异常，请重新选择输入设备。");
            Marshal.Copy(IntPtr.Add(block, HeaderSize), frame, 0, bytes / 2);
            next = (next + 1) % blocks.Length;
            if (ending) ++drained;
            else
            {
                Marshal.WriteInt32(block, RecordedOffset, 0);
                Marshal.WriteInt32(block, FlagsOffset, flags & ~(int)Done);
                Check(waveInAddBuffer(device, block, HeaderSize));
            }
            return bytes / 2;
        }

        public void Finish()
        {
            Check(waveInReset(device));
            ending = true;
        }

        public void Dispose()
        {
            if (device == IntPtr.Zero) return;
            if (!ending) waveInReset(device);
            var silence = new byte[Bytes];
            for (int i = 0; i < blocks.Length; ++i)
            {
                IntPtr block = blocks[i];
                if (block == IntPtr.Zero) continue;
                if (i < prepared)
                {
                    uint status = waveInUnprepareHeader(device, block, HeaderSize);
                    if (status != 0)
                    {
                        waveInReset(device);
                        status = waveInUnprepareHeader(device, block, HeaderSize);
                        // Never free a block the driver may still own.
                        if (status != 0) continue;
                    }
                }
                Marshal.Copy(silence, 0, IntPtr.Add(block, HeaderSize), Bytes);
                Marshal.FreeHGlobal(block);
            }
            waveInClose(device);
            device = IntPtr.Zero;
        }
    }
}
