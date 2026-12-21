using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shixi {
    // Keep the real caption and system buttons. Only this window's DWM palette changes.
    internal static class WindowChrome {
        const int ImmersiveDarkMode = 20; // DWMWA_USE_IMMERSIVE_DARK_MODE
        const int CaptionColor = 35, TextColor = 36;
        const int DefaultColor = -1; // DWMWA_COLOR_DEFAULT
        const int White = 0x00FFFFFF, Graphite = 0x00383029; // COLORREF: 0x00BBGGRR

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        struct ContrastInfo {
            internal int Size, Flags;
            internal IntPtr Scheme;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool SystemParametersInfo(int action, int size, ref ContrastInfo info, int flags);

        static bool HighContrast() {
            // Read the current flag on WM_SYSCOLORCHANGE, before WinForms refreshes its cache.
            const int GetHighContrast = 0x0042, Enabled = 1;
            var info = new ContrastInfo { Size = Marshal.SizeOf(typeof(ContrastInfo)) };
            return SystemParametersInfo(GetHighContrast, info.Size, ref info, 0)
                ? (info.Flags & Enabled) != 0 : SystemInformation.HighContrast;
        }

        static bool Set(IntPtr hwnd, int attribute, int value) {
            // Older Windows builds can reject individual attributes. Leave the native frame intact.
            return DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) >= 0;
        }

        internal static bool Apply(IntPtr hwnd, bool highContrast) {
            if (!highContrast) Set(hwnd, ImmersiveDarkMode, 0);
            if (!Set(hwnd, CaptionColor, highContrast ? DefaultColor : White)) return false;
            if (Set(hwnd, TextColor, highContrast ? DefaultColor : Graphite)) return true;
            Set(hwnd, CaptionColor, DefaultColor);
            return false;
        }

        internal static void Attach(Form form) {
            if (form == null) throw new ArgumentNullException("form");
            var caption = new Caption();
            form.HandleCreated += delegate { caption.Bind(form.Handle); };
            form.HandleDestroyed += delegate { caption.ReleaseHandle(); };
            if (form.IsHandleCreated) caption.Bind(form.Handle);
        }

        sealed class Caption : NativeWindow {
            bool applying;

            internal void Bind(IntPtr hwnd) {
                AssignHandle(hwnd);
                Refresh();
            }

            void Refresh() {
                if (applying || Handle == IntPtr.Zero) return;
                applying = true;
                try { Apply(Handle, HighContrast()); }
                finally { applying = false; }
            }

            protected override void WndProc(ref Message m) {
                base.WndProc(ref m);
                switch (m.Msg) {
                    case 0x0006: // WM_ACTIVATE
                    case 0x0015: // WM_SYSCOLORCHANGE
                    case 0x001A: // WM_SETTINGCHANGE
                    case 0x007D: // WM_STYLECHANGED (including the compact window)
                    case 0x031A: // WM_THEMECHANGED
                    case 0x031E: // WM_DWMCOMPOSITIONCHANGED
                    case 0x0320: // WM_DWMCOLORIZATIONCOLORCHANGED
                        Refresh();
                        break;
                }
            }
        }
    }
}
