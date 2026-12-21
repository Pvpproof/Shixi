using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace Shixi
{
    // One row is one committed day. All times are wall-clock minutes of the local day.
    internal sealed class PlannerStore : IDisposable
    {
        private const int MiB = 1024 * 1024;
        private const int DayLimit = MiB / 4;
        private const int CalendarLimit = 12 * MiB;
        private const int ArchiveLimit = 48 * MiB;
        private const int BackupLimit = 128 * MiB;
        private const string StampFormat = "yyyy-MM-dd HH:mm:ss";
        private const string Format = "shixi.backup";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly IntPtr Transient = new IntPtr(-1);
        private static readonly HashSet<string> Kinds = new HashSet<string>
            { "list", "pen", "book", "meet", "phone", "mail", "slides", "folder", "cup", "weight", "package" };
        private readonly JavaScriptSerializer json = new JavaScriptSerializer
            { MaxJsonLength = BackupLimit, RecursionLimit = 16 };
        private readonly object gate = new object();
        private readonly string directory;
        private enum OpenMode { CreateOrOpen, Current, ReadOnly }
        private readonly bool readOnly;
        private FileStream sourceLock;
        private IntPtr db;

        internal static PlannerStore OpenReadOnly(string dataDirectory)
        {
            return new PlannerStore(dataDirectory, OpenMode.ReadOnly);
        }

        internal static PlannerStore OpenCurrent(string dataDirectory)
        {
            return new PlannerStore(dataDirectory, OpenMode.Current);
        }

        public PlannerStore(string dataDirectory) : this(dataDirectory, OpenMode.CreateOrOpen) { }

        private PlannerStore(string dataDirectory, OpenMode mode)
        {
            readOnly = mode == OpenMode.ReadOnly;
            try
            {
                directory = LocalPath(dataDirectory);
                string path = Path.Combine(directory, "planner.sqlite3");
                bool create = mode == OpenMode.CreateOrOpen;
                if (create) Directory.CreateDirectory(directory);
                else CheckPhysicalPath(path);
                if (readOnly)
                {
                    OpenExisting(path);
                    return;
                }
                if (!create)
                {
                    Require(new FileInfo(path).Length > 0, "已有日程文件为空，未重新初始化。请保留原文件并检查备份。");
                    CheckSidecars(path, true);
                }
                // READWRITE | FULLMUTEX | PRIVATECACHE. CREATE only on the first-run path.
                Check(Native.sqlite3_open_v2(Utf8.GetBytes(path + "\0"), out db, create ? 0x50006 : 0x50002, IntPtr.Zero));
                Check(Native.sqlite3_busy_timeout(db, 3000));
                Exec("PRAGMA trusted_schema=OFF");
                Exec("PRAGMA synchronous=FULL");
                Exec("PRAGMA secure_delete=ON");
                if (!create)
                {
                    Require(Native.sqlite3_db_readonly(db, Utf8.GetBytes("main\0")) == 0,
                        "已有日程文件不可写，请检查文件和目录权限。");
                    // Let SQLite recover its own journal before reading the version.
                    ValidateSchema();
                    return;
                }
                Transaction(delegate
                {
                    string version = Scalar("PRAGMA user_version");
                    if (version == "1") return;
                    Require(version == "0", "本机日程数据库属于更新版本，请先更新时汐。");
                    Exec("CREATE TABLE days (day TEXT PRIMARY KEY NOT NULL, bytes INTEGER NOT NULL, items TEXT NOT NULL)");
                    Exec("CREATE TABLE changes (seq INTEGER PRIMARY KEY, day TEXT NOT NULL, at TEXT NOT NULL, " +
                         "bytes INTEGER NOT NULL, items TEXT NOT NULL)");
                    Exec("CREATE INDEX by_day ON changes(day,seq DESC)");
                    Exec("PRAGMA user_version=1");
                });
            }
            catch (StoreException) { Dispose(); throw; }
            catch
            {
                Dispose();
                throw new StoreException(readOnly ? "无法打开旧日程，请检查文件和读取权限。" :
                    "无法打开本机日程，请检查存储目录权限与磁盘空间。");
            }
        }

        private void CheckPhysicalPath(string path)
        {
            const string links = "日程目录或文件是链接，无法安全读取。";
            for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
                Require((File.GetAttributes(dir.FullName) & FileAttributes.ReparsePoint) == 0, links);
            Require((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0, links);
        }

        private const string JournalWarning = "旧日程存在未处理的数据库日志，请先用原版时汐正常打开并退出，再重试。";

        private static void CheckSidecars(string path, bool allowRecovery)
        {
            foreach (string suffix in new[] { "-journal", "-wal", "-shm" })
            {
                FileAttributes attr;
                try { attr = File.GetAttributes(path + suffix); }
                catch (FileNotFoundException) { continue; }
                Require(allowRecovery, JournalWarning);
                Require((attr & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0, "日程数据库日志文件异常。");
            }
        }

        // A read-only SQLite handle alone can still need WAL side files. Pin the
        // existing rollback-mode file against writes and replacement until Dispose.
        private void OpenExisting(string path)
        {
            try { sourceLock = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (IOException) { throw new StoreException("无法安全读取旧日程，请先退出其他版本的时汐再试。"); }
            CheckSidecars(path, false);
            var header = new byte[20];
            Require(sourceLock.Length >= 100 && sourceLock.Read(header, 0, header.Length) == header.Length &&
                Encoding.ASCII.GetString(header, 0, 16) == "SQLite format 3\0", "旧日程数据库格式无效。");
            Require(header[18] == 1 && header[19] == 1, JournalWarning);
            // READONLY | FULLMUTEX | PRIVATECACHE. Never initialize or recover the source.
            Check(Native.sqlite3_open_v2(Utf8.GetBytes(path + "\0"), out db, 0x50001, IntPtr.Zero));
            Exec("PRAGMA trusted_schema=OFF");
            Exec("PRAGMA query_only=ON");
            Exec("PRAGMA temp_store=MEMORY");
            Require(Scalar("PRAGMA query_only") == "1", "无法以只读模式打开旧日程。");
            ValidateSchema();
        }

        private void ValidateSchema()
        {
            Require(Scalar("PRAGMA user_version") == "1" &&
                Scalar("SELECT count(*) FROM sqlite_master WHERE type='table' AND rootpage>0 AND name IN ('days','changes')") == "2" &&
                Columns("days") == "day TEXT,bytes INTEGER,items TEXT" &&
                Columns("changes") == "seq INTEGER,day TEXT,at TEXT,bytes INTEGER,items TEXT",
                "日程数据库版本或结构不受支持，请保留原文件。");
        }

        private string Columns(string table)
        {
            var fields = new List<string>();
            Rows("PRAGMA table_info(" + table + ")", delegate(IntPtr row)
            {
                Require(Text(row, 5) == (fields.Count == 0 ? "1" : "0"), "日程数据库主键不符合预期。");
                fields.Add(Text(row, 1) + " " + Text(row, 2).ToUpperInvariant());
            });
            return String.Join(",", fields);
        }

        internal bool HasRecords()
        {
            return Guard("无法检查日程和修改记录。", delegate
            {
                return Scalar("SELECT 1 FROM days NOT INDEXED LIMIT 1") != null ||
                    Scalar("SELECT 1 FROM changes NOT INDEXED LIMIT 1") != null;
            });
        }

        internal void CopyIntoEmpty(PlannerStore source)
        {
            Require(!readOnly && source != null && source.readOnly, "请以只读方式打开需要复制的旧日程。");
            Guard("未能复制旧日程，原有数据已保留。", delegate
            {
                Transaction(delegate
                {
                    // This test must be inside BEGIN IMMEDIATE, even if the UI already checked.
                    Require(!HasRecords(), "当前日程或修改记录已存在，不能覆盖。");
                    source.Guard("旧日程读取失败，未复制任何数据。", delegate
                    {
                        Require(source.Scalar("PRAGMA integrity_check(1)") == "ok", "旧日程数据库不完整，未复制任何数据。");
                        source.CopyRows(this, false);
                        source.CopyRows(this, true);
                        return true;
                    });
                });
                return true;
            });
        }

        // Stream validated records directly into the destination transaction.
        // History includes removed days. Preserve its original sequence and timestamps.
        private void CopyRows(PlannerStore target, bool history)
        {
            long total = 0;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            string sql = history ? "SELECT day,bytes,items,seq,at FROM changes NOT INDEXED ORDER BY seq" :
                "SELECT day,bytes,items FROM days NOT INDEXED";
            Rows(sql, delegate(IntPtr row)
            {
                // Check storage classes before sqlite3_column_text implicitly converts values.
                const int IntegerValue = 1, TextValue = 3;
                Require(Native.sqlite3_column_type(row, 0) == TextValue &&
                    Native.sqlite3_column_type(row, 1) == IntegerValue && Native.sqlite3_column_type(row, 2) == TextValue &&
                    (!history || (Native.sqlite3_column_type(row, 3) == IntegerValue &&
                                  Native.sqlite3_column_type(row, 4) == TextValue)), "旧日程记录类型不正确。");
                string date = DateKey(Text(row, 0));
                string raw = Text(row, 2);
                Require(Text(row, 1) == Size(raw), "旧日程记录长度不正确。");
                string items = ValidatedJson(raw);
                total += Utf8.GetByteCount(items);
                Require(items != "[]" && total <= (history ? ArchiveLimit : CalendarLimit),
                    "旧日程含空白记录或超出容量上限。");
                if (!history)
                {
                    target.Exec("INSERT INTO days (day,bytes,items) VALUES (?,?,?)", date, Size(items), items);
                    return;
                }
                int count;
                counts.TryGetValue(date, out count);
                string seq = Text(row, 3);
                long id;
                Require(count < 20 && Int64.TryParse(seq, NumberStyles.None, Inv, out id) && id > 0,
                    "旧日程修改记录超出上限或顺序无效。");
                counts[date] = count + 1;
                target.Exec("INSERT INTO changes (seq,day,at,bytes,items) VALUES (?,?,?,?,?)",
                    seq, date, Stamp(Text(row, 4)), Size(items), items);
            });
        }

        public string ReadAll()
        {
            return Guard("无法读取本机日程，请保留原数据并检查本地数据库。", delegate
            {
                var result = new StringBuilder("{");
                Rows("SELECT day,items FROM days ORDER BY day", delegate(IntPtr stmt)
                {
                    if (result.Length > 1) result.Append(',');
                    result.Append('"').Append(DateKey(Text(stmt, 0))).Append("\":")
                          .Append(ValidatedJson(Text(stmt, 1)));
                });
                return result.Append('}').ToString();
            });
        }

        public void SaveDay(string date, string itemsJson)
        {
            Save(delegate(string at) { ReplaceDay(date, itemsJson, at); });
        }

        public void SavePair(string firstDate, string firstItemsJson, string secondDate, string secondItemsJson)
        {
            Save(delegate(string at)
            {
                Require(firstDate != secondDate, "跨天移动需要两个不同的日期。");
                ReplaceDay(firstDate, firstItemsJson, at);
                ReplaceDay(secondDate, secondItemsJson, at);
            });
        }

        private void Save(Action<string> change)
        {
            Guard("日程未保存，请检查输入和本地存储空间。", delegate
            {
                Transaction(delegate
                {
                    change(Now());
                    // A move may write its destination before clearing its source.
                    // Check the committed total, not the temporarily duplicated items.
                    Require(TotalBytes("days") <= CalendarLimit, "本机日程已达到容量上限，请先导出备份再整理旧日程。");
                    while (TotalBytes("changes") > ArchiveLimit)
                        Exec("DELETE FROM changes WHERE seq IN (SELECT seq FROM changes ORDER BY seq LIMIT 32)");
                });
                return true;
            });
        }

        private void ReplaceDay(string date, string itemsJson, string at)
        {
            DateKey(date);
            string content = ValidatedJson(itemsJson);
            string old = Scalar("SELECT items FROM days WHERE day=?", date);
            if (content == (old ?? "[]")) return;
            if (old != null)
            {
                Exec("INSERT INTO changes (day,at,bytes,items) SELECT day,?,bytes,items FROM days WHERE day=?", at, date);
                Exec("DELETE FROM changes WHERE seq IN (SELECT seq FROM changes WHERE day=? " +
                     "ORDER BY seq DESC LIMIT -1 OFFSET 20)", date);
            }
            if (content == "[]") Exec("DELETE FROM days WHERE day=?", date);
            else Upsert(date, content);
        }

        public string History(string date)
        {
            return Guard("无法读取这一天的修改记录。", delegate
            {
                var entries = new StringBuilder("[");
                Rows("SELECT at,items FROM changes WHERE day=? ORDER BY seq DESC LIMIT 20", delegate(IntPtr stmt)
                {
                    if (entries.Length > 1) entries.Append(',');
                    entries.Append("{\"at\":\"").Append(Stamp(Text(stmt, 0)))
                           .Append("\",\"items\":").Append(ValidatedJson(Text(stmt, 1))).Append('}');
                }, DateKey(date));
                return entries.Append(']').ToString();
            });
        }

        public void Export(string filePath)
        {
            Guard("未能导出备份，请检查存储位置和可用空间。", delegate
            {
                string path = BackupPath(filePath);
                Transaction(delegate { WriteBackup(path); });
                return true;
            });
        }

        public int Import(string filePath)
        {
            return Guard("导入失败。请检查文件格式、读取权限和本机空间。", delegate
            {
                var calendar = new SortedDictionary<string, string>(StringComparer.Ordinal);
                var history = new List<Revision>();
                ValidateBackup(BackupPath(filePath), calendar, history);
                // The rollback copy must include all writes completed before the replacement begins.
                Transaction(delegate
                {
                    if (HasRecords())
                    {
                        string folder = Path.Combine(directory, "backups");
                        Directory.CreateDirectory(folder);
                        string name = "before-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-", Inv) +
                                      Guid.NewGuid().ToString("N").Substring(0, 8) + ".json";
                        WriteBackup(Path.Combine(folder, name));
                    }
                    Exec("DELETE FROM days");
                    Exec("DELETE FROM changes");
                    foreach (var day in calendar) Upsert(day.Key, day.Value);
                    foreach (var h in history)
                        Exec("INSERT INTO changes (day,at,bytes,items) VALUES (?,?,?,?)",
                            h.Day, h.Time, Size(h.Items), h.Items);
                });
                return calendar.Count;
            });
        }

        private sealed class Revision
        {
            public string Day, Time, Items;
        }

        // The archive is ordinary UTF-8 JSON. Write a sibling temporary file and publish it only after flush.
        private void WriteBackup(string path)
        {
            string temp = Path.Combine(Path.GetDirectoryName(path), "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, Utf8))
                {
                    writer.Write("{\"format\":\"" + Format + "\",\"version\":1,\"exportedAt\":\"" + Now() + "\",\n\"days\":");
                    writer.Write(ReadAll());
                    writer.Write(",\n\"history\":[");
                    bool first = true;
                    Rows("SELECT day,at,items FROM changes ORDER BY seq", delegate(IntPtr stmt)
                    {
                        if (!first) writer.Write(',');
                        first = false;
                        writer.Write("\n{\"date\":\"" + DateKey(Text(stmt, 0)) + "\",\"at\":\"" +
                            Stamp(Text(stmt, 1)) + "\",\"items\":" + ValidatedJson(Text(stmt, 2)) + "}");
                    });
                    writer.Write("]}\n");
                    writer.Flush();
                    Require(stream.Length <= BackupLimit, "备份超过 128 MiB，未覆盖原文件。");
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) { try { File.Delete(temp); } catch (IOException) { } }
            }
        }

        private void ValidateBackup(string path, SortedDictionary<string, string> days, List<Revision> changes)
        {
            Map doc;
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Require(f.Length > 0 && f.Length <= BackupLimit, "备份为空或超过 128 MiB。");
                using (var reader = new StreamReader(f, Utf8, false))
                {
                    string text = reader.ReadToEnd().TrimStart('\uFEFF');
                    doc = json.DeserializeObject(text) as Map;
                    Require(doc != null && FieldCount(doc) == MemberSeparators(text), "备份中有重复字段或无效内容。");
                }
            }
            Require(doc != null && Field(doc, "format") as string == Format &&
                Field(doc, "version") is int && (int)doc["version"] == 1, "请选择受支持的时汐 JSON 备份。");
            Stamp(Field(doc, "exportedAt") as string);
            var source = Field(doc, "days") as Map;
            var archive = Field(doc, "history") as object[];
            Require(source != null && archive != null && doc.Count == 5, "日程备份内容不完整。");
            long bytes = 0;
            foreach (var entry in source)
            {
                string items = Normalize(entry.Value);
                bytes += Utf8.GetByteCount(items);
                Require(items != "[]" && bytes <= CalendarLimit, "备份中有空白日程或日程总量超出上限。");
                days.Add(DateKey(entry.Key), items);
            }
            bytes = 0;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (object value in archive)
            {
                var row = value as Map;
                Require(row != null && row.Count == 3, "备份中的修改记录格式不正确。");
                string date = DateKey(Field(row, "date") as string);
                string at = Stamp(Field(row, "at") as string);
                string items = Normalize(Field(row, "items"));
                bytes += Utf8.GetByteCount(items);
                int n;
                counts.TryGetValue(date, out n);
                Require(items != "[]" && n < 20 && bytes <= ArchiveLimit, "备份中的修改记录为空或超出上限。");
                counts[date] = n + 1;
                changes.Add(new Revision { Day = date, Time = at, Items = items });
            }
        }

        // JavaScriptSerializer accepts duplicate object keys and silently discards the
        // earlier values. A repeated date must never cause data loss during restore.
        private static int FieldCount(object node)
        {
            int count = 0;
            var fields = node as Map;
            if (fields != null)
            {
                count = fields.Count;
                foreach (object value in fields.Values) count += FieldCount(value);
            }
            var array = node as object[];
            if (array != null) foreach (object element in array) count += FieldCount(element);
            return count;
        }
        private static int MemberSeparators(string text)
        {
            int count = 0;
            bool insideString = false;
            for (int i = 0; i < text.Length; ++i)
            {
                char ch = text[i];
                if (insideString && ch == '\\') { i++; continue; }
                if (ch == '"') insideString = !insideString;
                if (insideString) continue;
                if (ch == ':') count++;
                Require(ch != '\'', "请使用标准 JSON 格式的日程备份。");
            }
            return count;
        }
        private static object Field(Map obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value)) throw new StoreException("缺少必要的日程字段。");
            return value;
        }

        private static int Integer(Map obj, string name, int min, int max)
        {
            object n = Field(obj, name);
            Require(n is int && (int)n >= min && (int)n <= max, "日程中的数字超出允许范围。");
            return (int)n;
        }

        private static void TimeSpanFields(Map obj)
        {
            int start = Integer(obj, "start", 0, 1439);
            int mins = Integer(obj, "mins", 1, 1440);
            Require(start + mins <= 1440, "原计划和实际时段不能跨过午夜。");
        }

        private string ValidatedJson(string payload)
        {
            Require(!String.IsNullOrWhiteSpace(payload) && Utf8.GetByteCount(payload) <= DayLimit * 2,
                "当天日程为空或内容过大。");
            object parsed = json.DeserializeObject(payload);
            Require(FieldCount(parsed) == MemberSeparators(payload), "日程中有重复字段或无效内容。");
            return Normalize(parsed);
        }

        private static void ValidateTitle(Map item)
        {
            var title = Field(item, "title") as string;
            Require(!String.IsNullOrWhiteSpace(title) && title.Length <= 120, "请输入 1 到 120 个字符的事项名称。");
        }

        private static void ValidateSubtasks(object value)
        {
            var children = value as object[];
            Require(children != null && children.Length <= 64, "子事项格式有误，或数量超过 64 个。");
            var ids = new HashSet<int>();
            foreach (object raw in children)
            {
                var child = raw as Map;
                Require(child != null && child.Count == 3, "子事项只能包含编号、名称和完成状态。");
                Require(ids.Add(Integer(child, "id", 1, Int32.MaxValue)), "同一事项下的子事项编号不能重复。");
                ValidateTitle(child);
                Require(Field(child, "done") is bool, "子事项完成状态无效。");
            }
        }

        private string Normalize(object value)
        {
            var tasks = value as object[];
            Require(tasks != null && tasks.Length <= 1024, "当天日程格式有误，或事项超过 1024 个。");
            var ids = new HashSet<int>();
            var occupied = new bool[1440];
            foreach (object raw in tasks)
            {
                var task = raw as Map;
                Require(task != null, "日程中包含无效事项。");
                Require(ids.Add(Integer(task, "id", 1, Int32.MaxValue)), "同一天不能包含重复的事项编号。");
                ValidateTitle(task);
                int duration = Integer(task, "mins", 1, 1440);
                if (Field(task, "start") != null)
                {
                    int start = Integer(task, "start", 0, 1439);
                    Require(start + duration <= 1440, "单项安排不能跨过午夜。");
                    for (int t = start; t < start + duration; ++t)
                    {
                        Require(!occupied[t], "安排存在时间冲突，请换一个空档。");
                        occupied[t] = true;
                    }
                }
                if (!task.ContainsKey("kind")) task["kind"] = "list";
                if (!task.ContainsKey("tint")) task["tint"] = 1;
                if (!task.ContainsKey("done")) task["done"] = false;
                Require(Kinds.Contains(task["kind"] as string) && task["done"] is bool, "事项类型或完成状态无效。");
                Integer(task, "tint", 1, 3);
                int fields = 7;
                if (task.ContainsKey("subtasks"))
                {
                    ValidateSubtasks(task["subtasks"]);
                    fields++;
                }
                foreach (string key in new[] { "actual", "original" })
                {
                    if (!task.ContainsKey(key)) continue;
                    var time = task[key] as Map;
                    Require(time != null && time.Count == 2, "实际或原计划时段格式有误。");
                    TimeSpanFields(time);
                    fields++;
                }
                Require(task.Count == fields, "事项含有当前版本无法识别的字段。");
            }
            string result = json.Serialize(tasks);
            Require(Utf8.GetByteCount(result) <= DayLimit, "当天日程内容过大，请减少事项数量。");
            return result;
        }

        private static string DateKey(string date)
        {
            DateTime dt;
            Require(DateTime.TryParseExact(date, "yyyy-MM-dd", Inv, DateTimeStyles.None, out dt)
                && dt.Year >= 1000 && dt.ToString("yyyy-MM-dd", Inv) == date, "日程日期不正确。");
            return date;
        }
        private static string Stamp(string at)
        {
            DateTime dt;
            Require(DateTime.TryParseExact(at, StampFormat, Inv, DateTimeStyles.None, out dt)
                && dt.ToString(StampFormat, Inv) == at, "修改记录时间不正确。");
            return at;
        }
        private static string Now() { return DateTime.Now.ToString(StampFormat, Inv); }
        private static string Size(string s) { return Utf8.GetByteCount(s).ToString(Inv); }
        private static string LocalPath(string path)
        {
            string full = Path.GetFullPath(path);
            Require(!full.StartsWith(@"\\", StringComparison.Ordinal) &&
                new DriveInfo(Path.GetPathRoot(full)).DriveType != DriveType.Network, "请选择本机磁盘。");
            return full;
        }
        private static string BackupPath(string path)
        {
            string full = LocalPath(path);
            Require(String.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase),
                "请使用 .json 备份文件。");
            return full;
        }
        private void Upsert(string date, string items)
        {
            Exec("INSERT OR REPLACE INTO days(day,bytes,items) VALUES (?,?,?)", date, Size(items), items);
        }
        private long TotalBytes(string table)
        {
            return Int64.Parse(Scalar("SELECT coalesce(sum(bytes),0) FROM " + table), Inv);
        }
        private sealed class StoreException : Exception
        {
            public StoreException(string message) : base(message) { }
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new StoreException(message);
        }
        private T Guard<T>(string message, Func<T> action)
        {
            lock (gate)
            {
                Require(db != IntPtr.Zero, "本机日程库已关闭。");
                try { return action(); }
                catch (StoreException) { throw; }
                catch { throw new StoreException(message); }
            }
        }
        private void Transaction(Action body)
        {
            Require(!readOnly, "旧日程仅供读取，不能修改。");
            Exec("BEGIN IMMEDIATE");
            try { body(); Exec("COMMIT"); }
            catch
            {
                try { Exec("ROLLBACK"); } catch (StoreException) { }
                throw;
            }
        }
        private static void Check(int rc)
        {
            switch (rc & 255)
            {
                case 0: return;
                case 5: case 6: throw new StoreException("本机日程库正忙，请稍后重试。");
                case 8: case 14: throw new StoreException("无法访问本机日程库，请检查目录权限。");
                case 11: case 26: throw new StoreException("本机日程库损坏，请保留原文件并使用备份恢复。");
                case 13: throw new StoreException("本机磁盘空间不足，未能保存修改。");
                default: throw new StoreException("本机日程库操作失败，错误码 " + rc.ToString(Inv) + "。");
            }
        }
        private static string Text(IntPtr stmt, int column)
        {
            IntPtr p = Native.sqlite3_column_text(stmt, column);
            int count = Native.sqlite3_column_bytes(stmt, column);
            Require(p != IntPtr.Zero && count <= DayLimit, "本机日程库存在异常数据。");
            var bytes = new byte[count];
            Marshal.Copy(p, bytes, 0, count);
            return Utf8.GetString(bytes);
        }
        private void Exec(string sql, params string[] args) { Rows(sql, null, args); }
        private string Scalar(string sql, params string[] args)
        {
            string result = null;
            Rows(sql, delegate(IntPtr stmt) { result = Text(stmt, 0); }, args);
            return result;
        }
        private void Rows(string sql, Action<IntPtr> row, params string[] args)
        {
            IntPtr stmt = IntPtr.Zero;
            try
            {
                Check(Native.sqlite3_prepare_v2(db, Utf8.GetBytes(sql + "\0"), -1, out stmt, IntPtr.Zero));
                for (int i = 0; i < args.Length; i++)
                {
                    byte[] value = Utf8.GetBytes(args[i] + "\0");
                    Check(Native.sqlite3_bind_text(stmt, i + 1, value, value.Length - 1, Transient));
                }
                int rc;
                while ((rc = Native.sqlite3_step(stmt)) == 100) if (row != null) row(stmt);
                if (rc != 101) Check(rc);
            }
            finally { if (stmt != IntPtr.Zero) Native.sqlite3_finalize(stmt); }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (db != IntPtr.Zero) Native.sqlite3_close_v2(db);
                db = IntPtr.Zero;
                if (sourceLock != null) { sourceLock.Dispose(); sourceLock = null; }
            }
            GC.SuppressFinalize(this);
        }
        ~PlannerStore() { if (db != IntPtr.Zero) Native.sqlite3_close_v2(db); }

        private static class Native
        {
            private const string Dll = "winsqlite3.dll";
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_db_readonly(IntPtr db, byte[] name);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_close_v2(IntPtr db);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_busy_timeout(IntPtr db, int ms);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr stmt, IntPtr tail);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] text, int bytes, IntPtr lifetime);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_step(IntPtr stmt);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_column_type(IntPtr stmt, int column);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern IntPtr sqlite3_column_text(IntPtr stmt, int column);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_column_bytes(IntPtr stmt, int column);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_finalize(IntPtr stmt);
        }
    }
}
