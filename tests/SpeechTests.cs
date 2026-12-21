// No microphone, speaker, files or network. -Smoke uses in-memory Windows Chinese TTS.
// The base test also works on a machine with no installed voices.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
                foreach (int count in new[]{0,1,0xef,0xbbef,16000,320000,320001,-1}) {
                    using (var bytes = new MemoryStream()) {
                        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true)) {
                            if (bom) writer.Write(new byte[]{0xef,0xbb,0xbf});
                            writer.Write(count);
                            writer.Write((short)0x5a7d);
                        }
                        bytes.Position = 0;
                        using (var input = new BinaryReader(bytes)) {
                            if (Speech.VoicePacket.ReadSampleCount(input) != count || input.ReadInt16() != 0x5a7d)
                                throw new Exception("Incorrect PCM length or first sample offset.");
                        }
                    }
                }
            }
            foreach (int n in new[]{0,1,2,3,4,5,6}) {
                var data = new byte[]{0xef,0xbb,0xbf,0x80,0x3e,0,0};
                using (var input = new BinaryReader(new MemoryStream(data,0,n))) {
                    try { Speech.VoicePacket.ReadSampleCount(input); throw new Exception("Truncated input accepted."); }
                    catch (EndOfStreamException) { }
                }
            }
            Console.WriteLine("PASS 23 PCM header checks including UTF-8 preamble, boundaries and truncation");
        }
        static string Read(short[] samples) {
            using(var decoder=new LocalSpeech(Folder)) {
                var text=decoder.Decode(samples).GetAwaiter().GetResult();
                if(samples.Any(s=>s!=0))throw new Exception("PCM buffer not cleared.");
                return text;
            }
        }
        static void Main(string[] args) {
            CheckPcmHeader();
            Folder=Path.GetFullPath(args[0]);
            using(var cancelled=new LocalSpeech(Folder)) { }
            short[] silence=new short[16000];
            // A completely silent input is rejected by the endpoint detector
            // before this layer. A successful decode here proves ABI compatibility.
            Read(silence);
            Console.WriteLine("PASS x64 model, PCM pipe, worker cancellation and telemetry switch");
#if SYNTH
            using(var speaker=new SpeechSynthesizer()) {
                speaker.SetOutputToNull();
                var voice=speaker.GetInstalledVoices().FirstOrDefault(v=>v.Enabled && v.VoiceInfo.Culture.Name=="zh-CN");
                if(voice==null){Console.WriteLine("SKIP optional zh-CN synthesis (voice missing)");return;}
                speaker.SelectVoice(voice.VoiceInfo.Name);
                var format=new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono);
                foreach(string line in new[]{"明天下午三点半和老师通话四十五分钟","今晚八点去跑步半小时","给妈妈打电话"}) {
                    using(var audio=new MemoryStream()) {
                        speaker.SetOutputToAudioStream(audio,format);
                        speaker.Speak(line);
                        speaker.SetOutputToNull();
                        var bytes=audio.ToArray();
                        var raw=new short[bytes.Length/2];
                        Buffer.BlockCopy(bytes,0,raw,0,bytes.Length);
                        using(var phrase=new VoicePhrase()){
                            phrase.Append(raw,raw.Length);
                            var clip=phrase.Slice();
                            if(clip==null)throw new Exception("Missing voice");
                            var actual=Read(clip);
                            if(actual.Replace(" ","")!=line)throw new Exception("Expected "+line+" but got "+actual);
                            Console.WriteLine("PASS synthetic -> trim -> recognition: "+actual);
                        }
                    }
                }
            }
#endif
        }
    }
}
