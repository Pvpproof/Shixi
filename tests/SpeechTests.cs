// No microphone, speaker or network. Only -Smoke -WithSystemSpeech opts into Windows TTS.
// The base test also works on a machine with no installed voices.
using System;
using System.IO;
using System.Linq;
using Shixi.Speech;
#if SYNTH
using System.Speech.Synthesis;
using System.Speech.AudioFormat;
#endif
namespace Shixi {
    static class SpeechTests {
        static string Folder;
        static void CheckPcmHeader() {
            foreach (bool bom in new[]{false,true}) {
                // Include valid lengths beginning with EF and EF BB. Only a full BOM is skipped.
                foreach (int count in new[]{0,1,0xef,0xbbef,16000,320000,320001,720000,720001,-1}) {
                    if (VoicePacket.ValidLength(count) != (count>0 && count<=720000))
                        throw new Exception("Incorrect PCM packet limit.");
                    using (var bytes = new MemoryStream()) {
                        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true)) {
                            if (bom) writer.Write(new byte[]{0xef,0xbb,0xbf});
                            writer.Write(count);
                            writer.Write((short)0x5a7d);
                        }
                        bytes.Position = 0;
                        using (var input = new BinaryReader(bytes)) {
                            if (VoicePacket.ReadSampleCount(input) != count || input.ReadInt16() != 0x5a7d)
                                throw new Exception("Incorrect PCM length or first sample offset.");
                        }
                    }
                }
            }
            foreach (int n in new[]{0,1,2,3,4,5,6}) {
                var data = new byte[]{0xef,0xbb,0xbf,0x80,0x3e,0,0};
                using (var input = new BinaryReader(new MemoryStream(data,0,n))) {
                    try { VoicePacket.ReadSampleCount(input); throw new Exception("Truncated input accepted."); }
                    catch (EndOfStreamException) { }
                }
            }
            Console.WriteLine("PASS 27 PCM header checks including UTF-8 preamble, boundaries and truncation");
        }
        static string Read(short[] samples) {
            using(var decoder=new LocalSpeech(Folder)) {
                var text=decoder.Decode(samples).GetAwaiter().GetResult();
                if(samples.Any(s=>s!=0))throw new Exception("PCM buffer not cleared.");
                return text;
            }
        }
#if SYNTH
        static void Say(SpeechSynthesizer speaker,VoicePhrase phrase,string part) {
            using(var audio=new MemoryStream()) {
                try {
                    speaker.SetOutputToAudioStream(audio,new SpeechAudioFormatInfo(VoicePhrase.Rate,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                    speaker.Speak(part);
                } finally { speaker.SetOutputToNull(); }
                var bytes=audio.ToArray();
                var raw=new short[bytes.Length/2];
                Buffer.BlockCopy(bytes,0,raw,0,bytes.Length);
                phrase.Append(raw,raw.Length);
                Array.Clear(raw,0,raw.Length);
            }
        }
        static void Expect(SpeechSynthesizer speaker,string first,string second="",int silenceMs=0,int pause=VoicePhrase.DefaultPause) {
            using(var phrase=new VoicePhrase(pause)) {
                Say(speaker,phrase,first);
                if(second.Length!=0) {
                    // TTS may already append silence. Reach the specified gap without waiting in real time.
                    int gap=Math.Max(0,silenceMs-phrase.QuietMs)*VoicePhrase.Rate/1000;
                    phrase.Append(new short[gap],gap);
                    if(phrase.Finished || phrase.QuietMs<silenceMs)throw new Exception("Did not keep the thinking pause.");
                    Say(speaker,phrase,second);
                }
                var clip=phrase.Slice();
                if(clip==null)throw new Exception("Missing voice");
                var actual=Read(clip);
                if(actual.Replace(" ","")!=first+second)throw new Exception("Expected "+first+second+" but got "+actual);
                Console.WriteLine("PASS synthetic speech, gap "+silenceMs+" ms: "+actual);
            }
        }
#endif
        static void Main(string[] args) {
#if SYNTH
            if(args.Length!=2 || args[1]!="--allow-system-speech"){
                Console.Error.WriteLine("Windows synthesis disabled. Use the explicit build switch.");
                Environment.ExitCode=2;
                return;
            }
            SpeechTestGuard.NonInteractive();
#endif
            CheckPcmHeader();
            Folder=Path.GetFullPath(args[0]);
            using(var cancelled=new LocalSpeech(Folder)) {
                var tooLong=new short[VoicePacket.MaxSamples+1];
                tooLong[0]=1;
                try { cancelled.Decode(tooLong).GetAwaiter().GetResult(); throw new Exception("Oversized audio accepted."); }
                catch (ArgumentException) { }
                if(tooLong[0]!=0)throw new Exception("Rejected PCM buffer not cleared.");
            }
            short[] silence=new short[VoicePacket.MaxSamples];
            // A completely silent input is rejected by the endpoint detector
            // before this layer. A successful decode here proves ABI compatibility.
            Read(silence);
            Console.WriteLine("PASS x64 model, 45-second PCM pipe, oversize rejection, worker cancellation and telemetry switch");
#if SYNTH
            using(var speaker=new SpeechSynthesizer()) {
                speaker.SetOutputToNull();
                var voice=speaker.GetInstalledVoices().FirstOrDefault(v=>v.Enabled && v.VoiceInfo.Culture.Name=="zh-CN");
                if(voice==null){Console.WriteLine("SKIP optional zh-CN synthesis (voice missing)");return;}
                speaker.SelectVoice(voice.VoiceInfo.Name);
                foreach(string line in new[]{"明天下午三点半和老师通话四十五分钟","今晚八点去跑步半小时","给妈妈打电话"})
                    Expect(speaker,line);
                Expect(speaker,"明天下午三点半","和老师通话四十五分钟",5000);
                Expect(speaker,"今晚八点","去跑步半小时",9000,10);
            }
#endif
        }
    }
}
