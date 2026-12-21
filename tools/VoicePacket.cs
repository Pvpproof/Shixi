using System.IO;

namespace Shixi.Speech {
    internal static class VoicePacket {
        internal const int SampleRate = 16000, MaxSeconds = 45, MaxSamples = SampleRate * MaxSeconds;
        internal static bool ValidLength(int count) { return count > 0 && count <= MaxSamples; }

        // The sender writes a little-endian int32 followed by mono PCM16.
        // Framework's redirected input writer may have already emitted a UTF-8 BOM.
        // No valid length (at most 720000) can start with EF BB BF.
        internal static int ReadSampleCount(BinaryReader input) {
            int low = input.ReadByte();
            int middle = input.ReadByte();
            int high = input.ReadByte();
            if (low == 0xef && middle == 0xbb && high == 0xbf) return input.ReadInt32();
            return low | (middle << 8) | (high << 16) | (input.ReadByte() << 24);
        }
    }
}
