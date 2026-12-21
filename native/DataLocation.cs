using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Shixi {
    // A desktop child can inherit AppData redirection even without a package
    // identity. Check where Windows actually creates a disposable file as well.
    internal static class DataLocation {
        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern int GetCurrentPackageFullName(ref uint count, IntPtr name);
        [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder name, uint count, uint flags);

        static string Normalize(string path) {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path=path.Substring(4);
            return Path.GetFullPath(path).TrimEnd('\\');
        }
        internal static bool Matches(string expected, string actual) {
            if (String.IsNullOrWhiteSpace(expected) || String.IsNullOrWhiteSpace(actual)) return false;
            string name=Normalize(actual);
            return name.IndexOf(@"\LocalCache\Local\",StringComparison.OrdinalIgnoreCase)<0 &&
                String.Equals(Normalize(expected),name,StringComparison.OrdinalIgnoreCase);
        }
        static bool Matches(string path, FileStream file) {
            var resolved=new StringBuilder(32768);
            uint n=GetFinalPathNameByHandleW(file.SafeFileHandle,resolved,(uint)resolved.Capacity,0);
            return n>0 && n<resolved.Capacity && Matches(path,resolved.ToString());
        }
        internal static bool Probe(string directory) {
            if (String.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory)) return false;
            string name=Path.Combine(directory,".shixi-probe-"+Guid.NewGuid().ToString("N")+".tmp");
            using (var test=new FileStream(name,FileMode.CreateNew,FileAccess.ReadWrite,
                    FileShare.None,4096,FileOptions.DeleteOnClose)) return Matches(name,test);
        }
        internal static bool IsPackagedHost() {
            try {
                const int NoPackage=15700;
                uint n=0;
                if (GetCurrentPackageFullName(ref n,IntPtr.Zero)!=NoPackage) return true;
                return !Probe(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            } catch (Exception) { return true; }
        }
        // Only missing paths count as absent. Denied access must not be treated as a new install.
        internal static bool Exists(string path) {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }
        internal static void CheckFile(string path) {
            if (!Exists(path)) return;
            if ((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
                throw new IOException("本机日程或设置文件是链接或目录，已停止打开。");
            using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                if (!Matches(path,file)) throw new IOException("日程位置被重定向，请从桌面或开始菜单重新打开时汐。");
        }
    }
}
