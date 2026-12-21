// Compile with native/WindowChrome.cs and native/windows.manifest for accurate OS versioning.
// The disposable forms are never shown. No global theme or accessibility settings are changed.
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shixi {
    internal sealed class ChromeTests : Form {
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        static void Check(bool ok, string why) {
            if (!ok) throw new InvalidOperationException(why);
        }

        void CheckLight(string change) {
            int dark;
            Check(DwmGetWindowAttribute(Handle, 20, out dark, 4) == 0 && dark == 0, change);
        }

        void SimulateDark() {
            int dark = 1;
            Check(DwmSetWindowAttribute(Handle, 20, ref dark, 4) == 0, "Cannot simulate a dark frame.");
            Check(DwmGetWindowAttribute(Handle, 20, out dark, 4) == 0 && dark == 1, "Dark frame not set.");
        }

        void Exercise() {
            WindowChrome.Attach(this);
            Check(!IsHandleCreated, "Attach eagerly created the form.");
            IntPtr first = Handle;
            bool supported = Environment.OSVersion.Version.Build >= 22000;
            if (!supported || SystemInformation.HighContrast) {
                RecreateHandle();
                MaximizeBox = false;
                Check(IsHandleCreated, "Caption fallback lost the form.");
                Console.WriteLine("PASS native frame fallback (no palette assertion)");
                return;
            }
            CheckLight("Initial window");
            // Caption and text are write-only DWM attributes; check both HRESULTs.
            Check(WindowChrome.Apply(Handle, true), "Could not restore the system palette.");
            Check(WindowChrome.Apply(Handle, false), "Could not apply a white caption and graphite text.");
            SimulateDark();
            SendMessage(Handle, 0x031A, IntPtr.Zero, IntPtr.Zero); // WM_THEMECHANGED
            CheckLight("Theme change");
            SimulateDark();
            MaximizeBox = false;
            CheckLight("Compact mode");
            MaximizeBox = true;
            CheckLight("Full mode");
            RecreateHandle();
            SimulateDark();
            SendMessage(Handle, 0x0320, IntPtr.Zero, IntPtr.Zero); // WM_DWMCOLORIZATIONCOLORCHANGED
            CheckLight("Handle recreation");
            Check(ControlBox && MaximizeBox && MinimizeBox && FormBorderStyle == FormBorderStyle.Sizable,
                "A native window control changed.");
            Console.WriteLine("PASS white DWM caption, high contrast reset, theme, compact mode and handle recreation");
        }

        [STAThread]
        static void Main() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var test = new ChromeTests()) test.Exercise();
            using (var dialog = new ChromeTests()) {
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MaximizeBox = dialog.MinimizeBox = false;
                IntPtr before = dialog.Handle;
                WindowChrome.Attach(dialog);
                Check(before == dialog.Handle && dialog.FormBorderStyle == FormBorderStyle.FixedDialog,
                    "Existing installer window changed.");
            }
        }
    }
}
