using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Shixi.Setup {
    // Only UTF-8 text fixtures under the test binary. INSTALL_TEST excludes all
    // shell and registry operations, and this entry point never invokes Installer.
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
            var links=new StartMenuLinks(folder,App,Read);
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

        static int Main(){
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"links-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try{
                Exercise(folder);
                Console.WriteLine("PASS isolated launcher creation, rename, collisions, rollback and uninstall");
                return 0;
            }finally{
                foreach(string file in Directory.GetFiles(folder))File.Delete(file);
                Directory.Delete(folder,false);
            }
        }
    }
}
