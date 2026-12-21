using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Shixi {
    // Install a verified launcher before touching any previous one. The reader only
    // returns targets of plain shortcuts (no custom command-line arguments).
    sealed class LauncherLinks {
        readonly string directory,mainFile,current,alternate,legacy,location;
        readonly Func<string,string> readTarget;

        internal LauncherLinks(string directory,string mainFile,Func<string,string> readTarget,string location="开始菜单"){
            this.location=location;
            if(String.IsNullOrEmpty(directory))throw new IOException("找不到"+location+"目录。");
            this.directory=directory;
            this.mainFile=mainFile;
            this.readTarget=readTarget;
            current=Path.Combine(directory,"时汐.lnk");
            alternate=Path.Combine(directory,"时汐 (Shixi).lnk");
            legacy=Path.Combine(directory,"时隙.lnk");
        }

        // Use the Windows known folders, including desktops redirected to OneDrive.
        internal static LauncherLinks ForDesktop(string mainFile){
            return Shell(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),mainFile,"桌面");
        }
        internal static LauncherLinks ForStartMenu(string mainFile){
            return Shell(Environment.GetFolderPath(Environment.SpecialFolder.Programs),mainFile,"开始菜单");
        }
        internal static LauncherLinks Shell(string folder,string target,string location){
            return new LauncherLinks(folder,target,path=>{
                dynamic link=OpenShortcut(path);
                try{return String.IsNullOrEmpty((string)link.Arguments)?(string)link.TargetPath:null;}
                finally{Marshal.FinalReleaseComObject((object)link);}
            },location);
        }
        static object OpenShortcut(string path){
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            try{return shell.CreateShortcut(path);}
            finally{Marshal.FinalReleaseComObject((object)shell);}
        }
        internal string Install(Action register){
            return Install(path=>{
                dynamic link=OpenShortcut(path);
                try{
                    link.TargetPath=mainFile;
                    link.WorkingDirectory=Path.GetDirectoryName(mainFile);
                    link.IconLocation=mainFile+",0";
                    link.Description="打开时汐";
                    link.Save();
                }finally{Marshal.FinalReleaseComObject((object)link);}
            },register);
        }

        internal bool HasShortcut {get{return Owned(current)||Owned(alternate)||Owned(legacy);}}
        internal static bool IsShellFailure(Exception ex){
            return ex is IOException||ex is UnauthorizedAccessException||ex is COMException||
                   ex is System.Security.SecurityException||ex is System.ComponentModel.Win32Exception||
                   ex is ArgumentException||ex is PlatformNotSupportedException||ex is InvalidCastException||
                   ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
        }
        // The first upgrade from a version with no desktop option offers one.
        // Once the user has had a choice, a deleted shortcut stays deleted.
        internal static bool DefaultDesktop(bool updating,bool choiceWasOffered,bool present){
            return present||!updating||!choiceWasOffered;
        }
        internal static bool CanRestore(string program,string installFolder){
            return !String.IsNullOrEmpty(installFolder)
                && String.Equals(program,Path.Combine(installFolder,"Shixi.exe"),StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(installFolder,"Uninstall.exe"));
        }
        bool Owned(string path){
            try{
                return File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0&&
                    String.Equals(readTarget(path),mainFile,StringComparison.OrdinalIgnoreCase);
            }catch(COMException){return false;}
            catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
            catch(System.Security.SecurityException){return false;}
        }
        bool Occupied(string path){
            return Directory.Exists(path)||(File.Exists(path)&&!Owned(path));
        }
        void RemoveOwned(string path){
            // Recheck after registration. A locked or unreadable link must not
            // undo an otherwise successful upgrade or block a later uninstall.
            try{if(Owned(path))File.Delete(path);}
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(System.Security.SecurityException){}
        }

        internal string Install(Action<string> create,Action register){
            Directory.CreateDirectory(directory);
            string path=Occupied(current)?alternate:current;
            if(Occupied(path))throw new IOException(location+"中已有同名快捷方式，请先将其重命名。");
            bool added=false;
            try{
                if(!Owned(path)){
                    string temp=Path.Combine(directory,".Shixi-"+Guid.NewGuid().ToString("N")+".lnk");
                    try{
                        // Preserve the original link's icon, hotkey and other customizations.
                        string source=Owned(alternate)?alternate:Owned(legacy)?legacy:null;
                        if(source!=null)File.Copy(source,temp);
                        else create(temp);
                        if(!Owned(temp))throw new IOException("无法验证时汐的"+location+"快捷方式。");
                        File.Move(temp,path); // Never overwrite a newly arrived link.
                        added=true;
                    }finally{if(!added)File.Delete(temp);}
                }
                register();
            }catch{
                if(added)RemoveOwned(path);
                throw;
            }
            if(Owned(path)){
                RemoveOwned(legacy);
                if(path==current)RemoveOwned(alternate);
            }
            return Path.GetFileNameWithoutExtension(path);
        }

        internal void Remove(){
            RemoveOwned(current);
            RemoveOwned(alternate);
            RemoveOwned(legacy);
        }
    }
}
