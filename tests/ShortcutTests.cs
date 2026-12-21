using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Shixi.Setup {
    // Both text fixtures and real Windows shortcuts stay under the test binary.
    // Never use the actual desktop, Start menu, uninstall key or installed app.
    static class ShortcutTests {
        const string App=@"C:\Fixture\Programs\Shixi\Shixi.exe";
        const string Other=@"C:\Elsewhere\Shixi.exe";
        const string Previous=@"C:\Fixture\Programs\SHIXI\shixi.EXE"+"\ncustom icon and hotkey";
        static void Require(bool ok,string message){
            if(!ok)throw new Exception(message);
        }
        static void Reject(Action action){
            try{action();throw new Exception("Expected an installation failure.");}
            catch(IOException){}
        }
        static string Read(string path){
            string target=File.ReadAllLines(path)[0];
            if(target=="invalid")throw new COMException();
            if(target=="locked")throw new UnauthorizedAccessException();
            return target;
        }
        static void Write(string path){File.WriteAllText(path,App);}
        static void Fail(){throw new IOException("Simulated registration failure.");}
        static void Unexpected(){throw new Exception("Unexpected registration.");}

        static void Exercise(string folder){
            var links=new LauncherLinks(folder,App,Read);
            string old=Path.Combine(folder,"时隙.lnk"),current=Path.Combine(folder,"时汐.lnk");
            string alternate=Path.Combine(folder,"时汐 (Shixi).lnk");
            links.Install(Write,delegate{});
            Require(File.ReadAllText(current)==App,"Fresh install.");
            links.Install(path=>{throw new Exception("Rewrote an existing link.");},delegate{});
            links.Remove();
            Require(!File.Exists(current),"Uninstall.");

            File.WriteAllText(old,Previous);
            Reject(()=>links.Install(Write,Fail));
            Require(!File.Exists(current)&&File.ReadAllText(old)==Previous,"Failed migration lost previous link.");
            links.Install(Write,()=>Require(File.Exists(old)&&File.Exists(current),"Premature removal."));
            Require(!File.Exists(old)&&File.ReadAllText(current)==Previous,"Migration lost custom settings.");
            File.WriteAllText(old,App);
            Reject(()=>links.Install(Write,Fail));
            Require(File.Exists(old)&&File.ReadAllText(current)==Previous,"Rollback removed pre-existing links.");
            links.Install(Write,delegate{});
            Require(!File.Exists(old)&&File.ReadAllText(current)==Previous,"Duplicate cleanup.");
            links.Remove();

            foreach(string unrelated in new[]{Other,"Shixi.exe",App+".bak","invalid","locked"}){
                File.WriteAllText(old,unrelated);
                File.WriteAllText(current,unrelated);
                links.Install(Write,delegate{});
                Require(File.ReadAllText(alternate)==App,"Alternate launcher missing.");
                links.Remove();
                Require(!File.Exists(alternate)&&File.ReadAllText(old)==unrelated&&
                    File.ReadAllText(current)==unrelated,"Modified another launcher.");
            }
            File.WriteAllText(old,Previous);
            File.WriteAllText(alternate,Other);
            Reject(()=>links.Install(Write,Unexpected));
            Require(File.ReadAllText(old)==Previous&&File.ReadAllText(alternate)==Other,"Both names occupied.");
            File.Delete(alternate);
            Reject(()=>links.Install(Write,Fail));
            Require(File.ReadAllText(old)==Previous&&!File.Exists(alternate),"Failed alternate migration.");
            links.Install(Write,delegate{});
            Require(File.ReadAllText(alternate)==Previous&&!File.Exists(old),"Alternate migration.");
            File.Delete(current);
            links.Install(Write,delegate{});
            Require(File.ReadAllText(current)==Previous&&!File.Exists(alternate),"Return to primary name.");
            links.Remove();

            Reject(()=>links.Install(path=>{Write(path);throw new IOException();},Unexpected));
            Reject(()=>links.Install(path=>File.WriteAllText(path,Other),Unexpected));
            Require(Directory.GetFiles(folder).Length==0,"Failed creation left an orphan.");
            Reject(()=>links.Install(path=>{Write(path);File.WriteAllText(current,Other);},Unexpected));
            Require(File.ReadAllText(current)==Other,"Overwrote a newly arrived link.");
            File.Delete(current);
            File.WriteAllText(old,Previous);
            Reject(()=>links.Install(Write,()=>{File.WriteAllText(current,Other);Fail();}));
            Require(File.ReadAllText(current)==Other&&File.ReadAllText(old)==Previous,"Rollback deleted another link.");
            File.Delete(current);
            links.Install(Write,()=>File.WriteAllText(current,Other));
            Require(File.ReadAllText(old)==Previous,"Lost previous launcher after replacement during registration.");
            links.Remove();
            Require(!File.Exists(old)&&File.ReadAllText(current)==Other,"Legacy uninstall.");
            File.Delete(current);
            File.WriteAllText(old,App);
            links.Install(Write,()=>File.WriteAllText(old,Other));
            Require(File.ReadAllText(old)==Other,"Did not recheck ownership after registration.");
            File.WriteAllText(old,App);
            File.WriteAllText(alternate,App);
            links.Remove();
            Require(Directory.GetFiles(folder).Length==0,"Leftover launchers or staging files.");
        }

        static void DesktopDefaults(string folder){
            Require(LauncherLinks.DefaultDesktop(false,false,false),"First install should offer a desktop link.");
            Require(LauncherLinks.DefaultDesktop(true,false,false),"First upgrade from an older installer.");
            Require(!LauncherLinks.DefaultDesktop(true,true,false),"Respect a previously declined desktop link.");
            Require(LauncherLinks.DefaultDesktop(true,true,true),"Keep an existing desktop link selected.");

            string target=Path.Combine(folder,"Shixi.exe"),marker=Path.Combine(folder,"Uninstall.exe");
            // These inert files are never launched. A portable copy lacks the installer marker.
            File.WriteAllText(target,"fixture");
            Require(!LauncherLinks.CanRestore(target,folder),"Portable app offered installer repair.");
            File.WriteAllText(marker,"marker");
            Require(LauncherLinks.CanRestore(target,folder)&&LauncherLinks.CanRestore(target.ToUpperInvariant(),folder),
                "Installed app cannot restore its shortcut.");
            Require(!LauncherLinks.CanRestore(target,null)&&!LauncherLinks.CanRestore(target,"")&&
                !LauncherLinks.CanRestore(Path.Combine(folder,"ShixiPreview.exe"),folder)&&
                !LauncherLinks.CanRestore(Path.Combine(folder,"other","Shixi.exe"),folder),"Unrelated app can restore.");
            File.Delete(marker);
            Require(!LauncherLinks.CanRestore(target,folder),"Stale install marker.");
        }

        // Inspect the saved link independently of LauncherLinks. Only edit the
        // fixture when testing custom arguments, never invoke a shortcut.
        static void InspectLink(string path,string target,bool customize=false){
            // Windows Script Host may read filenames through the ANSI code page.
            // Inspect a disposable ASCII-named copy, leaving the real name to
            // the production Unicode reader. Only copy a deliberate edit back.
            string copy=Path.Combine(Path.GetDirectoryName(target),"inspect-"+Guid.NewGuid().ToString("N")+".lnk");
            File.Copy(path,copy);
            try{
                InspectCopy(copy,target,customize);
                if(customize)File.Copy(copy,path,true);
            }finally{File.Delete(copy);}
        }
        static void InspectCopy(string path,string target,bool customize){
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            try{
                dynamic link=shell.CreateShortcut(path);
                try{
                    string actual=(string)link.TargetPath;
                    Require(!String.IsNullOrEmpty(actual),"Shell returned an empty target. ANSI code page "+System.Text.Encoding.Default.CodePage);
                    Require(String.Equals(actual,target,StringComparison.OrdinalIgnoreCase),"Unexpected desktop target.");
                    Require(String.Equals((string)link.WorkingDirectory,Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase),
                        "Unexpected desktop working directory.");
                    Require(String.IsNullOrEmpty((string)link.Arguments),"New desktop shortcut has arguments.");
                    string icon=(string)link.IconLocation;
                    int comma=icon.LastIndexOf(',');
                    Require(comma>0&&String.Equals(icon.Substring(0,comma),target,StringComparison.OrdinalIgnoreCase)&&
                        icon.Substring(comma+1).Trim()=="0","Shortcut uses an unexpected icon.");
                    if(customize){link.Arguments="--custom";link.Save();}
                }finally{Marshal.FinalReleaseComObject((object)link);}
            }finally{Marshal.FinalReleaseComObject((object)shell);}
        }
        static string Snapshot(string path){return Convert.ToBase64String(File.ReadAllBytes(path));}

        static string CheckIcon(string path,string expected,int index=0,string setIcon=null,string setKey=null,string key=null){
            string copy=Path.Combine(Path.GetDirectoryName(path),"icon-"+Guid.NewGuid().ToString("N")+".lnk");
            string hotkey;
            File.Copy(path,copy);
            try{
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
                try{
                    dynamic link=shell.CreateShortcut(copy);
                    try{
                        string icon=(string)link.IconLocation;
                        int comma=icon.LastIndexOf(',');
                        Require(comma>0&&String.Equals(icon.Substring(0,comma),expected,StringComparison.OrdinalIgnoreCase)&&
                            icon.Substring(comma+1).Trim()==index.ToString(),"Wrong icon source: "+icon);
                        if(key!=null)Require(String.Equals((string)link.Hotkey,key,StringComparison.OrdinalIgnoreCase),"Lost hotkey.");
                        if(setIcon!=null)link.IconLocation=setIcon;
                        if(setKey!=null)link.Hotkey=setKey;
                        if(setIcon!=null||setKey!=null)link.Save();
                        hotkey=(string)link.Hotkey;
                    }finally{Marshal.FinalReleaseComObject((object)link);}
                }finally{Marshal.FinalReleaseComObject((object)shell);}
                if(setIcon!=null||setKey!=null)File.Copy(copy,path,true);
                return hotkey;
            }finally{File.Delete(copy);}
        }

        static void ExerciseIcons(string folder){
            string target=Path.Combine(folder,"Shixi.exe"),current=Path.Combine(folder,"时汐.lnk");
            string legacy=Path.Combine(folder,"时隙.lnk"),alternate=Path.Combine(folder,"时汐 (Shixi).lnk");
            string icon=Path.Combine(folder,"Shixi.Prism.ico"),custom=Path.Combine(folder,"user.ico");
            var links=LauncherLinks.Shell(folder,target,"桌面");
            // No icon file yet: reproduce the previous release's executable icon.
            links.Install(delegate{});
            string key=CheckIcon(current,target,setKey:"CTRL+ALT+F7");
            Require(!String.IsNullOrEmpty(key),"Hotkey fixture was not saved.");
            string before=Snapshot(current);
            File.WriteAllText(icon,"fixture");
            Reject(()=>links.Install(Fail));
            Require(Snapshot(current)==before,"Failed registration rewrote an existing shortcut.");
            links.Install(delegate{});
            CheckIcon(current,icon,key:key);
            before=Snapshot(current);
            links.Install(delegate{});
            Require(Snapshot(current)==before,"Second icon repair rewrote an existing shortcut.");

            // The same target with another icon path or index is a user choice.
            File.WriteAllText(custom,"custom");
            CheckIcon(current,icon,setIcon:custom+",0");
            before=Snapshot(current);
            links.Install(delegate{});
            Require(Snapshot(current)==before,"Replaced a custom icon.");
            CheckIcon(current,custom,setIcon:target+",1");
            before=Snapshot(current);
            links.Install(delegate{});
            Require(Snapshot(current)==before,"Replaced a custom icon index.");
            CheckIcon(current,target,1,target+",0");
            File.Move(current,legacy);
            links.Install(delegate{});
            Require(!File.Exists(legacy),"Old brand shortcut survived migration.");
            CheckIcon(current,icon,key:key);
            links.Remove();

            links.Install(delegate{});
            CheckIcon(current,icon);
            CheckIcon(current,icon,setIcon:target+",0");
            InspectLink(current,target,true);
            before=Snapshot(current);
            links.Install(delegate{});
            CheckIcon(alternate,icon);
            links.Remove();
            Require(Snapshot(current)==before&&!File.Exists(alternate),"Edited a shortcut with arguments.");
            File.Delete(current);
            File.Delete(icon);
            File.Delete(custom);
            Require(Directory.GetFiles(folder,"*.lnk").Length==0,"Icon staging left a shortcut behind.");
        }

        static void ExerciseShell(string folder){
            string target=Path.Combine(folder,"Shixi.exe"),current=Path.Combine(folder,"时汐.lnk");
            string legacy=Path.Combine(folder,"时隙.lnk"),alternate=Path.Combine(folder,"时汐 (Shixi).lnk");
            var links=LauncherLinks.Shell(folder,target,"桌面");
            Require(!links.HasShortcut,"Fresh desktop fixture already has an owned link.");
            string created=links.Install(delegate{});
            Require(created=="时汐","A fresh desktop unexpectedly needed the alternate name.");
            Require(File.Exists(current),"Desktop shortcut was not saved under the Chinese filename.");
            // A shell link can pass staging and still fail to reopen under its final name.
            InspectLink(current,target);
            Require(links.HasShortcut,"Could not recognize the saved desktop shortcut.");
            string first=Snapshot(current);
            Require(links.Install(delegate{})=="时汐"&&Directory.GetFiles(folder,"*.lnk").Length==1&&
                Snapshot(current)==first,"Recreated a desktop link.");
            File.Delete(current);
            Require(!links.HasShortcut&&!LauncherLinks.DefaultDesktop(true,true,links.HasShortcut),
                "Update would recreate a manually deleted link.");
            links.Install(delegate{}); // User explicitly restores the link.
            File.Move(current,legacy);
            Require(links.HasShortcut,"Old desktop name was not recognized.");
            Reject(()=>links.Install(Fail));
            Require(File.Exists(legacy)&&!File.Exists(current),"Desktop rollback.");
            links.Install(delegate{});
            Require(!File.Exists(legacy)&&links.HasShortcut,"Desktop migration.");

            InspectLink(current,target,true);
            File.Copy(current,legacy);
            string custom=Snapshot(current);
            Require(!links.HasShortcut,"Custom arguments treated as an owned launcher.");
            Require(links.Install(delegate{})=="时汐 (Shixi)"&&links.HasShortcut,"Desktop fallback.");
            Require(links.Install(delegate{})=="时汐 (Shixi)"&&Directory.GetFiles(folder,"*.lnk").Length==3,
                "Repeated fallback created another link.");
            links.Remove();
            Require(!links.HasShortcut&&!File.Exists(alternate)&&Snapshot(current)==custom&&Snapshot(legacy)==custom,
                "Removed or changed a link with arguments.");
            File.Delete(current);
            File.Delete(legacy);

            string other=Path.Combine(folder,"Other.exe");
            File.WriteAllText(other,"other fixture");
            var unrelated=LauncherLinks.Shell(folder,other,"桌面");
            unrelated.Install(delegate{});
            string original=Snapshot(current);
            Require(!links.HasShortcut&&links.Install(delegate{})=="时汐 (Shixi)","Same name, different target.");
            links.Remove();
            Require(unrelated.HasShortcut&&Snapshot(current)==original&&!File.Exists(alternate),"Foreign link lost.");
            using(File.Open(current,FileMode.Open,FileAccess.Read,FileShare.None)){
                Require(links.Install(delegate{})=="时汐 (Shixi)","Locked foreign link blocked fallback.");
                links.Remove();
            }
            Require(Snapshot(current)==original&&!File.Exists(alternate),"Locked foreign shortcut lost.");
            unrelated.Remove();

            File.WriteAllText(current,"ordinary file");
            Require(!links.HasShortcut&&links.Install(delegate{})=="时汐 (Shixi)","Invalid link blocked fallback.");
            links.Remove();
            Require(File.ReadAllText(current)=="ordinary file"&&!File.Exists(alternate),"Clobbered ordinary file.");
            File.Delete(current);
            links.Install(delegate{});
            first=Snapshot(current);
            using(File.Open(current,FileMode.Open,FileAccess.Read,FileShare.None)){
                links.Remove();
                Require(File.Exists(current),"Removed a locked launcher.");
            }
            Require(links.HasShortcut&&Snapshot(current)==first,"Locked link changed.");
            links.Remove();
            Require(Directory.GetFiles(folder,"*.lnk").Length==0&&File.ReadAllText(target)=="fixture"&&
                File.ReadAllText(other)=="other fixture","Cleanup modified a target or left a link.");
        }

        // Include characters outside common single- and double-byte code pages,
        // even on a Chinese machine where the product name alone round-trips.
        static void ExerciseUnicode(string folder){
            string unicode=Path.Combine(folder,"潮汐-\U0001F30A");
            string current=Path.Combine(unicode,"时汐.lnk"),legacy=Path.Combine(unicode,"时隙.lnk");
            string target=Path.Combine(folder,"Shixi.exe"),nested=Path.Combine(unicode,"Shixi.exe");
            Directory.CreateDirectory(unicode);
            try{
                var links=LauncherLinks.Shell(unicode,target,"桌面");
                Require(links.Install(delegate{})=="时汐"&&links.HasShortcut,"Unicode link directory.");
                InspectLink(current,target,true);
                string custom=Snapshot(current);
                Require(!links.HasShortcut,"Unicode link with arguments treated as owned.");
                Require(links.Install(delegate{})=="时汐 (Shixi)"&&links.HasShortcut,"Unicode fallback.");
                links.Remove();
                Require(Snapshot(current)==custom,"Changed a customized Unicode shortcut.");
                File.Delete(current);

                File.WriteAllText(nested,"fixture");
                links=LauncherLinks.Shell(unicode,nested,"桌面");
                Require(links.Install(delegate{})=="时汐"&&links.HasShortcut,"Unicode target.");
                File.Move(current,legacy);
                string original=Snapshot(legacy);
                Require(links.HasShortcut&&links.Install(delegate{})=="时汐"&&
                    !File.Exists(legacy)&&Snapshot(current)==original,"Unicode migration changed link.");
                links.Remove();
                Require(!File.Exists(current)&&File.ReadAllText(nested)=="fixture","Unicode uninstall.");
            }finally{
                foreach(string file in Directory.GetFiles(unicode))File.Delete(file);
                Directory.Delete(unicode,false);
            }
        }

        [STAThread]
        static int Main(){
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"links-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try{
                Exercise(folder);
                DesktopDefaults(folder);
                ExerciseShell(folder);
                ExerciseUnicode(folder);
                ExerciseIcons(folder);
                Console.WriteLine("PASS isolated menu and desktop defaults, prism icon upgrade, custom icons and hotkeys, real .lnk, Unicode, collisions, rollback and uninstall");
                return 0;
            }catch(Exception e){
                Console.Error.WriteLine("FAIL shortcut tests: "+e.GetType().Name+" "+e.Message);
                return 1;
            }finally{
                foreach(string file in Directory.GetFiles(folder))File.Delete(file);
                Directory.Delete(folder,false);
            }
        }
    }
}
