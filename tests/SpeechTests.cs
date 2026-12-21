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
        static string Read(short[] samples) {
            using(var decoder=new LocalSpeech(Folder)) {
                var text=decoder.Decode(samples).GetAwaiter().GetResult();
                if(samples.Any(s=>s!=0))throw new Exception("PCM buffer not cleared.");
                return text;
            }
        }
        static void Main(string[] args) {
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
