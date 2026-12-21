#if SYNTH
using System.Runtime.InteropServices;

// Affects only the optional test process. Keep non-zero failure codes for the runner.
internal static class SpeechTestGuard {
    [DllImport("kernel32.dll")]
    static extern uint GetErrorMode();
    [DllImport("kernel32.dll")]
    static extern uint SetErrorMode(uint flags);
    internal static void NonInteractive() {
        const uint FailCriticalErrors=1, NoFaultDialog=2, NoOpenFileDialog=0x8000;
        SetErrorMode(GetErrorMode() | FailCriticalErrors | NoFaultDialog | NoOpenFileDialog);
    }
}
#endif
