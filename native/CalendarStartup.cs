using System;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace Shixi {
    internal enum CalendarNotice { Copy, Conflict, Unavailable }

    internal static class CalendarStartup {
        const string Database="planner.sqlite3";
        const string Receipt=".calendar-source-v1";
        internal static string LegacyDirectory(string home) {
            // Only this app's data in the known legacy location, never a package scan.
            return Path.Combine(Path.GetDirectoryName(home),@"Packages\OpenAI.Codex_2p2nqsd0c76g0\LocalCache\Local\Shixi");
        }
        static bool HasTraces(string home) {
            foreach (string name in new[]{"preferences.json","preferences.json.new","backups",Receipt,
                    Database+"-wal",Database+"-shm",Database+"-journal"})
                if (DataLocation.Exists(Path.Combine(home,name))) return true;
            return false;
        }
        static string SourceId(string file) {
            // OpenReadOnly holds a deny-write handle for the whole decision.
            using (var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            using (var hash=SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(stream));
        }
        static bool Acknowledged(string file,string id) {
            if (!DataLocation.Exists(file)) return false;
            DataLocation.CheckFile(file);
            return new FileInfo(file).Length==id.Length && File.ReadAllText(file)==id;
        }
        static void Remember(string file,string id) {
            // This hint never grants consent. Losing it simply repeats the question.
            try {
                DataLocation.CheckFile(file);
                File.WriteAllText(file,id,new System.Text.UTF8Encoding(false));
            } catch (IOException) { }
              catch (UnauthorizedAccessException) { }
        }
        internal static PlannerStore Open(string home,Func<CalendarNotice,bool> confirm) {
            if (!Path.IsPathRooted(home)) throw new IOException("未找到本机日程目录。");
            Directory.CreateDirectory(home);
            if (!DataLocation.Probe(home))
                throw new IOException("Windows 改变了日程保存位置，请退出托盘中的时汐，从桌面或开始菜单重新打开。");
            string current=Path.Combine(home,Database), receipt=Path.Combine(home,Receipt);
            foreach (string name in new[]{Database,Database+"-wal",Database+"-shm",Database+"-journal",
                    "preferences.json","preferences.json.new"})
                DataLocation.CheckFile(Path.Combine(home,name));
            bool existing=DataLocation.Exists(current);
            if (!existing && HasTraces(home))
                throw new IOException("找到了以往的设置、备份或数据库日志，但本机日程文件缺失。请先保留原目录，检查日程文件与备份。没有创建空日程。");
            PlannerStore target=null, source=null;
            try {
                if (existing) target=PlannerStore.OpenCurrent(home);
                bool occupied=target!=null && target.HasRecords();
                string legacy=LegacyDirectory(home), old=Path.Combine(legacy,Database);
                string id=null;
                try {
                    if (DataLocation.Exists(old)) {
                        source=PlannerStore.OpenReadOnly(legacy);
                        if (source.HasRecords()) id=SourceId(old);
                    } else if (HasTraces(legacy)) {
                        throw new IOException("旧目录中有使用记录，但缺少旧日程文件。");
                    }
                } catch (Exception e) {
                    if (!occupied) throw new IOException("无法核对另一份本机日程。请退出其他版本的时汐，保留原文件并检查读取权限后重试。\n"+e.Message,e);
                    if (!confirm(CalendarNotice.Unavailable)) return null;
                    id=null;
                }
                if (id!=null && !(occupied && Acknowledged(receipt,id))) {
                    if (!confirm(occupied?CalendarNotice.Conflict:CalendarNotice.Copy)) return null;
                    if (!occupied) {
                        if (target==null) target=new PlannerStore(home);
                        target.CopyIntoEmpty(source);
                    }
                    Remember(receipt,id);
                }
                if (target==null) target=new PlannerStore(home);
                var result=target;
                target=null;
                return result;
            } finally {
                if (source!=null) source.Dispose();
                if (target!=null) target.Dispose();
            }
        }

        internal static bool Confirm(CalendarNotice notice) {
            bool copy=notice==CalendarNotice.Copy;
            string heading=copy?"发现一份以前的日程":notice==CalendarNotice.Conflict?
                "两个位置都有日程记录":"暂时无法核对旧日程";
            string body=copy?
                "当前日程为空。以前从 Codex 打开时汐时，Windows 把日程保存在了另一个位置。\n\n要将那里的日程和修改记录复制到这里吗？原文件会保留，设置不会改变。":
                notice==CalendarNotice.Conflict?
                "当前日程和 Codex 隔离目录中的旧日程都有记录。时汐不会自动合并或覆盖任何一份。\n\n继续后将打开当前日程。请保留旧文件，核对前不要用备份替换日程。":
                "当前日程可以正常打开。另一个位置的旧日程可能正被占用，暂时无法检查。\n\n可以继续使用当前日程，或退出其他版本的时汐后再试。旧文件会保留。";
            using (var font=new Font("Microsoft YaHei UI",9.5f))
            using (var title=new Font(font.FontFamily,13,FontStyle.Bold))
            using (var form=new Form {Text="时汐 · 本机日程",Font=font,BackColor=SystemColors.Window,
                    ForeColor=SystemColors.WindowText,FormBorderStyle=FormBorderStyle.FixedDialog,
                    StartPosition=FormStartPosition.CenterScreen,MinimizeBox=false,MaximizeBox=false,
                    AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),ClientSize=new Size(484,265)}) {
                WindowChrome.Attach(form);
                form.Controls.Add(new Label {Text=heading,Font=title,Bounds=new Rectangle(25,23,435,36)});
                form.Controls.Add(new Label {Text=body,Bounds=new Rectangle(26,70,430,126)});
                var no=new Button {Text=copy?"暂不复制并退出":"退出",DialogResult=DialogResult.Cancel,
                    Bounds=new Rectangle(164,207,139,36),UseVisualStyleBackColor=true,TabIndex=0};
                var yes=new Button {Text=copy?"复制日程":"使用当前日程",DialogResult=DialogResult.OK,
                    Bounds=new Rectangle(314,207,144,36),UseVisualStyleBackColor=true,TabIndex=1};
                form.Controls.Add(no);form.Controls.Add(yes);
                form.AcceptButton=no;form.CancelButton=no;
                return form.ShowDialog()==DialogResult.OK;
            }
        }
    }
}
