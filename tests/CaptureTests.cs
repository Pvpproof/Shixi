// Offline audio fixtures only. The native WinMM class is never instantiated here.
using System;
using System.Threading;

namespace Shixi
{
    internal static class CaptureTests
    {
        private const int F = VoicePhrase.Frame;

        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
        }

        private static short[] Tone(int frames, int amplitude)
        {
            var data = new short[frames * F];
            for (int i = 0; i < data.Length; ++i)
            {
                double gain = 0.72 + 0.28 * Math.Sin(i * Math.PI / 3000);
                data[i] = (short)(amplitude * gain * Math.Sin(i * Math.PI / 32));
            }
            return data;
        }

        private static short[] Noise(int frames, int offset, int amplitude)
        {
            var rnd = new Random(32);
            var data = new short[frames * F];
            for (int i = 0; i < data.Length; ++i)
                data[i] = (short)(offset + rnd.Next(-amplitude, amplitude + 1));
            return data;
        }

        private static void Same(short[] actual, int start, short[] expected)
        {
            Check(actual != null && actual.Length >= start + expected.Length, "audio truncated");
            for (int i = 0; i < expected.Length; ++i)
                Check(actual[start + i] == expected[i], "PCM changed");
        }

        private static void TestFrames()
        {
            using (var p = new VoicePhrase())
            {
                var noise = Noise(599, 3000, 100);
                p.Append(noise, noise.Length);
                Check(!p.Finished && p.QuietMs == 0 && p.ElapsedMs == 11980, "early timeout");
                p.Append(noise, F);
                Check(p.Finished && p.QuietMs == 0 && p.ElapsedMs == 12000 && p.Slice() == null, "12-second initial wait");
            }
            using (var p = new VoicePhrase())
            {
                // The first frames can be zero while a Bluetooth input warms up.
                p.Append(new short[50 * F], 50 * F);
                var fan = Noise(90, 50, 200);
                p.Append(fan, fan.Length);
                Check(p.Slice() == null, "delayed background noise");
                var utterance = Tone(60, 1700);
                p.Append(utterance, utterance.Length);
                var louderFan = Noise(310, 0, 620);
                p.Append(louderFan, louderFan.Length);
                Check(p.Finished, "background gain change");
                Same(p.Slice(), 20 * F, utterance);
            }
            using (var p = new VoicePhrase())
            {
                // A loud fricative immediately before a softer voiced syllable
                // must not raise the noise estimate beyond the entire utterance.
                var hiss = Noise(5, 0, 22000);
                var speech = Tone(18, 1100);
                p.Append(new short[50 * F], 50 * F);
                p.Append(hiss, hiss.Length);
                p.Append(speech, speech.Length);
                Check(p.Slice() != null, "voice after a loud consonant");
            }
            using (var p = new VoicePhrase())
            {
                var hum = new short[600 * F];
                for (int i = 0; i < hum.Length; ++i)
                    hum[i] = (short)(850 * Math.Sin(2 * Math.PI * i * 50 / VoicePhrase.Rate));
                p.Append(hum, hum.Length);
                Check(p.Finished && p.Slice() == null, "mains hum");
            }
            using (var p = new VoicePhrase())
            {
                var tap = Tone(3, 28000);
                p.Append(tap, tap.Length);
                p.Append(new short[600 * F], 600 * F);
                Check(p.Finished && p.Slice() == null, "single click");
            }
            using (var p = new VoicePhrase())
            {
                var pause = new short[300 * F];
                var quiet = Tone(30, 130);
                var speech = Tone(45, 26000);
                p.Append(pause, 100 * F);
                p.Append(quiet, quiet.Length);
                int low = p.Level;
                p.Append(pause, 250 * F);
                Check(!p.Finished && p.Level == 0 && p.QuietMs == 5000, "5-second pause kept");
                p.Append(speech, speech.Length);
                Check(p.Level > low && low > 0 && p.Level <= 100 && p.QuietMs == 0, "resumed speech");
                p.Append(pause, 299 * F);
                Check(!p.Finished && p.QuietMs == 5980, "early endpoint");
                p.Append(pause, F);
                Check(p.Finished && p.QuietMs == 6000, "default endpoint");
                var result = p.Slice();
                Check(result.Length == (20 + 30 + 250 + 45 + 20) * F, "padding");
                Same(result, 20 * F, quiet);
                Same(result, (20 + 30 + 250) * F, speech);
            }
            using (var p = new VoicePhrase())
            {
                var speech = Tone(2252, 3000);
                p.Append(speech, speech.Length);
                p.Append(speech, F);
                Check(p.Finished && p.ElapsedMs == 45000 && p.Slice().Length == 45 * VoicePhrase.Rate, "hard duration cap");
            }
            foreach (int seconds in new[] { 3, 6, 10, 0, 7, Int32.MaxValue })
            using (var p = new VoicePhrase(seconds))
            {
                int expected = seconds == 3 || seconds == 10 ? seconds : 6;
                p.Append(Tone(10, 2000), 10 * F);
                var silence = new short[expected * VoicePhrase.Rate];
                p.Append(silence, silence.Length - F);
                Check(!p.Finished && p.QuietMs == expected * 1000 - 20, "early configurable endpoint");
                p.Append(silence, F);
                Check(p.Finished && p.QuietMs == expected * 1000, "configurable endpoint");
            }
            using (var p = new VoicePhrase())
            {
                var speech = Tone(31, 600);
                for (int i = 0; i < speech.Length; i += 257)
                {
                    var piece = new short[Math.Min(257, speech.Length - i)];
                    Array.Copy(speech, i, piece, 0, piece.Length);
                    p.Append(piece, piece.Length);
                }
                Same(p.Slice(), 0, speech);
            }
        }

        private sealed class Fixture : IVoiceInput
        {
            internal short[] Pcm = Tone(20, 3500);
            internal readonly short[] Tail = new short[109];
            internal readonly ManualResetEvent Awaiting = new ManualResetEvent(false);
            internal readonly ManualResetEvent Resume = new ManualResetEvent(false);
            internal bool Delay, Fail, BeginCalled, Ended, Closed;
            private int offset;

            internal Fixture() { for (int i = 0; i < Tail.Length; ++i) Tail[i] = (short)(100 + i); }
            public void Open()
            {
                if (Fail) throw new InvalidOperationException("模拟设备异常");
                if (Delay) { Awaiting.Set(); Wait(Resume); }
            }
            public void Begin() { BeginCalled = true; }
            public int Read(short[] frame)
            {
                if (offset < Pcm.Length)
                {
                    Array.Copy(Pcm, offset, frame, 0, F);
                    offset += F;
                    return F;
                }
                Awaiting.Set();
                if (Ended && offset == Pcm.Length)
                {
                    Array.Copy(Tail, frame, Tail.Length);
                    offset += Tail.Length;
                    return Tail.Length;
                }
                return 0;
            }
            public void Finish() { Ended = true; }
            public void Dispose() { Closed = true; }
        }

        private static void Wait(WaitHandle handle)
        {
            Check(handle.WaitOne(5000), "recording worker timeout");
        }

        private static void TestWorker()
        {
            foreach (bool silent in new[] { false, true })
            {
                var input = new Fixture();
                if (silent) input.Pcm = new short[600 * F];
                else Array.Resize(ref input.Pcm, 320 * F);
                using (var done = new ManualResetEvent(false))
                using (var capture = new VoiceCapture(input))
                {
                    bool accepted = false;
                    int quietMs = -1, elapsedMs = -1;
                    capture.Level += (level, quiet, elapsed) => { quietMs = quiet; elapsedMs = elapsed; };
                    capture.Completed += delegate(short[] pcm, string error)
                    {
                        accepted = silent ? pcm == null && !string.IsNullOrEmpty(error)
                            : pcm != null && pcm.Length == 40 * F && error == null;
                        capture.Dispose(); // terminal event is already on the worker
                        done.Set();
                    };
                    capture.Start();
                    Wait(done);
                    Check(accepted && input.Closed && !input.Ended, "automatic stop");
                    Check(quietMs == (silent ? 0 : 6000) && elapsedMs == (silent ? 12000 : 6400), "volume timing");
                }
            }
            // Stop during a long pause should trim immediately and keep the first part.
            var thinking = new Fixture();
            Array.Resize(ref thinking.Pcm, 470 * F);
            using (var done = new ManualResetEvent(false))
            using (var capture = new VoiceCapture(thinking, 10))
            {
                bool accepted = false;
                capture.Completed += (pcm, error) =>
                {
                    accepted = pcm != null && pcm.Length == 40 * F && error == null;
                    done.Set();
                };
                capture.Start();
                Wait(thinking.Awaiting);
                capture.Stop();
                Wait(done);
                Check(accepted && thinking.Ended && thinking.Closed, "manual stop after 9-second pause");
            }
            var fixture = new Fixture();
            int completed = 0, meters = 0;
            bool started = false, released = false;
            short[] data = null;
            using (var done = new ManualResetEvent(false))
            using (var capture = new VoiceCapture(fixture))
            {
                capture.Started += delegate { started = fixture.BeginCalled; };
                capture.Level += (n, quiet, elapsed) => { if (started && n > 0 && n <= 100 && quiet == 0 && elapsed > 0) ++meters; };
                capture.Completed += delegate(short[] pcm, string error)
                {
                    ++completed;
                    released = fixture.Closed;
                    data = error == null ? pcm : null;
                    done.Set();
                };
                capture.Start();
                Wait(fixture.Awaiting);
                bool blocked = false;
                try { capture.Start(); }
                catch (InvalidOperationException) { blocked = true; }
                Check(blocked, "second start");
                capture.Stop();
                capture.Stop();
                Wait(done);
            }
            Check(meters > 0 && released && fixture.Ended && completed == 1, "capture lifecycle");
            Same(data, 0, fixture.Pcm);
            Same(data, fixture.Pcm.Length, fixture.Tail);
            Check(data.Length == fixture.Pcm.Length + fixture.Tail.Length, "last partial frame");

            foreach (bool delay in new[] { true, false })
            {
                var input = new Fixture { Delay = delay };
                using (var capture = new VoiceCapture(input))
                {
                    capture.Completed += delegate { ++completed; };
                    capture.Start();
                    Wait(input.Awaiting);
                    capture.Cancel();
                    input.Resume.Set();
                }
                Check(completed == 1 && input.Closed && input.BeginCalled != delay, "cancel and release");
            }

            foreach (bool fail in new[] { true, false })
            {
                var input = new Fixture { Fail = fail };
                using (var done = new ManualResetEvent(false))
                using (var capture = new VoiceCapture(input))
                {
                    string failure = "";
                    capture.Completed += delegate(short[] pcm, string error)
                    {
                        failure = pcm == null ? error : null;
                        done.Set();
                    };
                    capture.Start();
                    Wait(done);
                    Check(input.Closed && !string.IsNullOrEmpty(failure), "source unavailable");
                    Check(fail ? !input.BeginCalled : input.BeginCalled, "open failure vs disconnect");
                }
            }
        }

        public static int Main()
        {
            try
            {
                TestFrames();
                TestWorker();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
            Console.WriteLine("PASS synthetic PCM, speech boundaries, timeout, stop/cancel and device errors (no microphone)");
            return 0;
        }
    }
}
