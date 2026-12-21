using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Shixi {
    // Install a verified launcher before touching any previous one. The reader only
    // returns targets of plain shortcuts (no custom command-line arguments).
    sealed class LauncherLinks {
        internal const string IconName="Shixi.Prism.ico";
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
            return new LauncherLinks(folder,target,ReadPlainShortcut,location);
        }

        // WScript.Shell can lose characters outside the ANSI code page when
        // opening an existing .lnk. Use Unicode for both the filename and fields.
        [ComImport,Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink {}
        [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW {
            [PreserveSig] int GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int size,IntPtr data,uint flags);
            void GetIDList(out IntPtr id);
            void SetIDList(IntPtr id);
            void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir,int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            [PreserveSig] int GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out ushort key);
            void SetHotkey(ushort key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            [PreserveSig] int GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder icon,int size,out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon,int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
            void Resolve(IntPtr window,uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
        static string PlainTarget(IShellLinkW link){
            var buffer=new StringBuilder(32768);
            if(link.GetArguments(buffer,buffer.Capacity)!=0||buffer.Length!=0)return null;
            const uint SLGP_RAWPATH=4;
            return link.GetPath(buffer,buffer.Capacity,IntPtr.Zero,SLGP_RAWPATH)==0?buffer.ToString():null;
        }
        static string ReadPlainShortcut(string path){
            var link=(IShellLinkW)new ShellLink();
            try{
                ((IPersistFile)link).Load(path,0); // STGM_READ, never Resolve or launch.
                return PlainTarget(link);
            }finally{Marshal.FinalReleaseComObject(link);}
        }
        [DllImport("shell32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern void SHChangeNotify(int change,uint flags,string path,IntPtr unused);

        // Upgrade only the former default (Shixi.exe,0). Load and save the
        // original ShellLink so hotkeys, working directory and metadata survive.
        void RefreshDefaultIcon(string path,string icon){
            var before=new FileInfo(path);
            if(!before.Exists||(before.Attributes&FileAttributes.ReparsePoint)!=0)return;
            string temp=Path.Combine(directory,".Shixi-"+Guid.NewGuid().ToString("N")+".lnk");
            try{
                var link=(IShellLinkW)new ShellLink();
                try{
                    var file=(IPersistFile)link;
                    file.Load(path,0);
                    if(!String.Equals(PlainTarget(link),mainFile,StringComparison.OrdinalIgnoreCase))return;
                    int index;
                    var source=new StringBuilder(32768);
                    if(link.GetIconLocation(source,source.Capacity,out index)!=0||index!=0||
                       (source.Length>0&&!String.Equals(source.ToString(),mainFile,StringComparison.OrdinalIgnoreCase)))return;
                    link.SetIconLocation(icon,0);
                    file.Save(temp,false);
                }finally{Marshal.FinalReleaseComObject(link);}
                var after=new FileInfo(path);
                if(after.Exists&&after.Length==before.Length&&after.LastWriteTimeUtc==before.LastWriteTimeUtc&&
                   Owned(temp)&&Owned(path))File.Replace(temp,path,null);
            }finally{File.Delete(temp);}
        }
        internal string Install(Action register){
            string icon=Path.Combine(Path.GetDirectoryName(mainFile),IconName);
            if(!File.Exists(icon))icon=mainFile;
            string name=Install(path=>{
                var link=(IShellLinkW)new ShellLink();
                try{
                    link.SetPath(mainFile);
                    link.SetWorkingDirectory(Path.GetDirectoryName(mainFile));
                    link.SetIconLocation(icon,0);
                    link.SetDescription("打开时汐");
                    ((IPersistFile)link).Save(path,true);
                }finally{Marshal.FinalReleaseComObject(link);}
            },register);
            // Registration is committed. A locked existing link should keep
            // working even when we cannot refresh its artwork this time.
            string installed=Path.Combine(directory,name+".lnk");
            try{
                if(icon!=mainFile)RefreshDefaultIcon(installed,icon);
                SHChangeNotify(0x2000,5,installed,IntPtr.Zero); // UPDATEITEM, PATHW. Never flush the global icon cache.
            }catch(Exception ex){if(!IsShellFailure(ex))throw;}
            return name;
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
