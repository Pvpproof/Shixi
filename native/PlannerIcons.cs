using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shixi {
    internal sealed partial class PlannerWindow {
        // Shell lookups by executable path may return the pre-rebrand clock.
        // Keep both HICONs alive for as long as the form and tray use them.
        const string PrismResource="Shixi.Prism.ico";
        readonly byte[] prism=Program.Resource(PrismResource);
        Icon largePrism,smallPrism;
        int iconDpi;

        [DllImport("user32.dll",EntryPoint="SendMessageW",ExactSpelling=true)]
        static extern IntPtr SendIconMessage(IntPtr window,uint message,IntPtr size,IntPtr icon);

        Icon LoadPrism(int pixels){
            using(var stream=new MemoryStream(prism,false))return new Icon(stream,pixels,pixels);
        }
        void ApplyPrism(){
            if(!IsHandleCreated||Disposing||IsDisposed)return;
            Icon previousLarge=null,previousSmall=null;
            if(largePrism==null||iconDpi!=DeviceDpi){
                previousLarge=largePrism;previousSmall=smallPrism;
                largePrism=LoadPrism(Units(32));
                smallPrism=LoadPrism(Units(16));
                iconDpi=DeviceDpi;
                Icon=largePrism;
                tray.Icon=smallPrism;
            }
            // WinForms otherwise derives the small icon from a single large frame.
            const uint WM_SETICON=0x0080;
            SendIconMessage(Handle,WM_SETICON,IntPtr.Zero,smallPrism.Handle);
            SendIconMessage(Handle,WM_SETICON,new IntPtr(1),largePrism.Handle);
            if(previousSmall!=null)previousSmall.Dispose();
            if(previousLarge!=null)previousLarge.Dispose();
        }
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            ApplyPrism();
        }
        protected override void OnDpiChanged(DpiChangedEventArgs e){
            base.OnDpiChanged(e);
            ApplyPrism();
        }
        void DisposePrism(){
            if(smallPrism!=null){smallPrism.Dispose();smallPrism=null;}
            if(largePrism!=null){largePrism.Dispose();largePrism=null;}
        }
    }
}
