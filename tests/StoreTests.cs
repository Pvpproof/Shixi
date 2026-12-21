using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace Shixi
{
    internal static class StoreTests
    {
        private const string Date = "2026-12-21";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static int checks;

        private static void Assert(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }

        private static void Reject(Action action, string message)
        {
            try { action(); }
            catch (Exception ex)
            {
                Assert(!ex.Message.Contains("私人日程"), "User data leaked in an error.");
                Assert(ex.Message.Length != 0, "Empty error message.");
                return;
            }
            throw new Exception(message);
        }

        private static string Item(string title, int? start, int mins, int id)
        {
            return Json.Serialize(new { id = id, title = title, start = start, mins = mins,
                kind = "list", tint = 2, done = false });
        }
        private static string Items(params string[] parts) { return "[" + String.Join(",", parts) + "]"; }
        private static object[] Latest(PlannerStore store)
        {
            return (object[])Json.DeserializeObject(store.History(Date));
        }
        private static string FirstTitle(object[] tasks)
        {
            return (string)((Map)tasks[0])["title"];
        }
        private static void Exercise(string folder)
        {
            string backup = Path.Combine(folder, "导出.json");
            string bad = Path.Combine(folder, "无效备份.json");
            string title = "私人日程 👍 <打电话> 🌙 & \\ ' \" 18:30 : yes";
            string original = Items(Item(title, 945, 30, 1), Item("邮件", 975, 20, 2), Item("修改毕设 PPT", null, 45, 3));
            string edited = Items(Item("方案二", 995, 45, 3), Item("邮件", 975, 20, 2));
            string expected, snapshots;
            using (var store = new PlannerStore(folder))
            {
                Assert(store.ReadAll() == "{}" && store.History(Date) == "[]", "Database not empty.");
                store.SaveDay(Date, original);
                Assert(FirstTitle((object[])((Map)Json.DeserializeObject(store.ReadAll()))[Date]) == title, "Unicode lost.");
                store.SaveDay(Date, original);
                Assert(Latest(store).Length == 0, "Identical saves should not create a revision.");
                var before = store.ReadAll();
                string[] invalid = { "null", "[null]", "{", "{}", "[{}]", Items(Item("  ", 10, 10, 1)),
                    Items(Item("私人日程", -1, 15, 1)), Items(Item("私人日程", 1440, 1, 1)), Items(Item("私人日程", 0, 0, 1)),
                    Items(Item("私人日程", 1430, 11, 1)), Items(Item(new String('x',121), null, 30, 1)),
                    Items(Item("重复", 0, 5, 1), Item("重复", null, 10, 1)), Items(Item("重叠", 10, 21, 1), Item("重叠", 30, 1, 2)),
                    "[{\"id\":1,\"mins\":20,\"start\":0,\"title\":\"私人日程\",\"actual\":{\"start\":1439,\"mins\":5}}]",
                    "[{\"id\":1,\"mins\":20,\"start\":0,\"title\":\"私人日程\",\"kind\":\"invalid\"}]" };
                foreach (string value in invalid)
                    Reject(delegate { store.SaveDay(Date, value); }, "Invalid task accepted.");
                foreach (string date in new[] { "2026-02-29", "2026-2-05", "2026-03-01 ", "0999-12-31", "12:20", null })
                    Reject(delegate { store.SaveDay(date, original); }, "Invalid date accepted.");
                Assert(store.ReadAll() == before && Latest(store).Length == 0, "Invalid saves changed data.");
                store.SaveDay(Date, edited);
                Assert(FirstTitle((object[])((Map)Latest(store)[0])["items"]) == title, "Previous revision lost.");
                store.SaveDay("2028-02-29", Items(Item("全天", 0, 1440, 1)));
                store.SaveDay("2026-12-22", "[{\"id\":1,\"mins\":1,\"start\":1439,\"title\":\"读书\",\"done\":true," +
                    "\"original\":{\"start\":1200,\"mins\":30},\"actual\":{\"start\":1310,\"mins\":33}}]");
                store.Export(backup);
                for (int i=0; i<25; i++) store.SaveDay(Date, Items(Item("第" + i + "次", null, 30, 1)));
                object[] history = Latest(store);
                Assert(history.Length == 20, "Per-day history is unbounded.");
                Assert(FirstTitle((object[])((Map)history[0])["items"]) == "第23次", "Newest revision incorrect.");
                Assert(FirstTitle((object[])((Map)history[19])["items"]) == "第4次", "Oldest revision incorrect.");
                store.SaveDay(Date, "[]");
                Assert(!((Map)Json.DeserializeObject(store.ReadAll())).ContainsKey(Date), "Clear did not remove day.");
                Assert(FirstTitle((object[])((Map)Latest(store)[0])["items"]) == "第24次", "Deleted day not in history.");
                store.SaveDay(Date, edited);
                expected = store.ReadAll();
                snapshots = store.History(Date);
                store.Export(backup);
                Reject(delegate { store.Export(Path.Combine(folder, "planner.sqlite3")); }, "Could overwrite SQLite.");
            }

            using (var store = new PlannerStore(folder))
            {
                Assert(store.ReadAll() == expected && store.History(Date) == snapshots, "Restart lost data.");
                string encoded = File.ReadAllText(backup);
                foreach (string content in new[] { "not json", "{}", "{\"version\":1}", encoded.Substring(0,encoded.Length/2),
                    encoded.Replace("\"version\":1","\"version\":2"), encoded.Replace("2028-02-29","2027-02-29"),
                    encoded.Replace("\"version\":1","\"version\":2,\"version\":1"),
                    encoded.Replace("\"2026-12-21\":[","\"2026-12-21\":[],\"2026-12-21\":["),
                    encoded.Replace("\"mins\":1440","\"mins\":1500"), encoded.Replace("第23次","") })
                {
                    File.WriteAllText(bad, content);
                    Reject(delegate { store.Import(bad); }, "Invalid backup accepted.");
                    Assert(store.ReadAll() == expected && store.History(Date) == snapshots, "Invalid import changed data.");
                }
                Assert(!Directory.Exists(Path.Combine(folder, "backups")), "Invalid import left a rollback file.");
                store.SaveDay(Date, original);
                string prior = store.ReadAll();
                int count = store.Import(backup);
                Assert(count == 3 && store.ReadAll() == expected && store.History(Date) == snapshots, "Restored data mismatch.");
                string[] copies = Directory.GetFiles(Path.Combine(folder, "backups"), "before-import-*.json");
                Assert(copies.Length == 1, "Missing automatic rollback copy.");
                store.Import(copies[0]);
                Assert(store.ReadAll() == prior, "Rollback copy was incomplete.");
            }
            string blocked = Path.Combine(folder, "rollback-test");
            using (var other = new PlannerStore(blocked))
            {
                other.SaveDay(Date, original);
                string prior = other.ReadAll();
                File.WriteAllText(Path.Combine(blocked, "backups"), "Blocks creating a same-name directory.");
                Reject(delegate { other.Import(backup); }, "Imported without a rollback copy.");
                Assert(other.ReadAll() == prior, "Failed rollback copy damaged database.");
            }
            // More than 1,000 days exercises the JSON parser's collection limits.
            using (var large = new PlannerStore(Path.Combine(folder, "years")))
            {
                string many = Path.Combine(folder, "years.json");
                large.Export(many);
                var entries = new StringBuilder();
                for (int i=0; i<1100; i++)
                {
                    if (i > 0) entries.Append(',');
                    entries.Append('"').Append(new DateTime(2023,1,1).AddDays(i)
                        .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\":").Append(original);
                }
                File.WriteAllText(many, File.ReadAllText(many).Replace("\"days\":{}", "\"days\":{" + entries + "}"));
                Assert(large.Import(many) == 1100, "Long-term backup import failed.");
                large.Export(many);
                Assert(large.Import(many) == 1100, "Long-term backup reimport failed.");
            }
        }

        private static string WithSubtasks(string parent, string children)
        {
            return parent.Substring(0, parent.Length - 1) + ",\"subtasks\":" + children + "}";
        }

        private static string Child(int id, string title, bool done)
        {
            return Json.Serialize(new { id = id, title = title, done = done });
        }

        private static void ExerciseSubtasks(string folder)
        {
            string legacy = Path.Combine(folder, "legacy.json"), backup = Path.Combine(folder, "subtasks.json");
            string parent = Item("私人日程", null, 45, 1), old = Items(parent);
            string child = Child(1, "校对 \"正文\" 18:30 👍", false);
            string another = Child(Int32.MaxValue, new string('乙', 120), true);
            string original = Items(WithSubtasks(parent, Items(child, another)));
            string edited = Items(WithSubtasks(parent, Items(another, Child(1, "校对完成", true))));
            using (var store = new PlannerStore(folder))
            {
                store.SaveDay(Date, old);
                store.Export(legacy);
                store.SaveDay(Date, original);
                store.SaveDay(Date, edited);
                object[] history = Latest(store);
                Assert(history.Length == 2 && Json.Serialize(((Map)history[0])["items"]) == original &&
                    Json.Serialize(((Map)history[1])["items"]) == old, "Subtask edits changed previous snapshots.");
                store.Export(backup);
            }
            using (var store = new PlannerStore(folder))
            {
                string expected = store.ReadAll(), revisions = store.History(Date);
                Assert(expected == "{\"" + Date + "\":" + edited + "}", "Reopen changed subtask order or state.");
                Assert(store.Import(legacy) == 1 && !store.ReadAll().Contains("subtasks"), "Old backup changed shape.");
                Assert(store.Import(backup) == 1 && store.ReadAll() == expected && store.History(Date) == revisions,
                    "Subtask backup or history changed after restore.");
                string bad = Path.Combine(folder, "invalid.json");
                string encoded = File.ReadAllText(backup);
                foreach (string broken in new[] { encoded.Replace("校对完成", ""), encoded.Replace(child, "{}") })
                {
                    File.WriteAllText(bad, broken);
                    Reject(delegate { store.Import(bad); }, "Invalid subtask in current or historical data accepted.");
                }
                var all = new string[65];
                for (int i=0; i<all.Length; ++i) all[i] = Child(i+1, new string('甲', 120), i%2==0);
                foreach (string invalid in new[] { "null", "{}", "false", "[null]", "[{}]", Items(all),
                    Items(child, child), Items(Child(0, "a", false)), Items(Child(2, "  ", true)),
                    Items(Child(3, new string('x',121), false)), Items(WithSubtasks(child, "[]")),
                    "[{\"id\":1,\"title\":\"a\"}]", "[{\"id\":1,\"title\":\"a\",\"done\":1}]",
                    "[{\"id\":1.5,\"title\":\"a\",\"done\":true}]",
                    "[{\"id\":1,\"title\":\"a\",\"done\":false,\"done\":true}]",
                    "[{\"id\":2147483648,\"title\":\"a\",\"done\":true}]" })
                {
                    Reject(delegate { store.SaveDay(Date, Items(WithSubtasks(parent, invalid))); }, "Invalid subtask accepted.");
                }
                Array.Resize(ref all, 64);
                string[] oversized = new string[11];
                for (int i=0; i<oversized.Length; ++i)
                    oversized[i] = WithSubtasks(Item("父项", null, 15, i+1), Items(all));
                Reject(delegate { store.SaveDay(Date, Items(oversized)); }, "Subtasks bypassed the per-day size limit.");
                Assert(store.ReadAll() == expected && store.History(Date) == revisions, "Rejected subtask changed stored data.");
                store.SaveDay(Date, Json.Serialize(((Map)Latest(store)[0])["items"]));
                Assert(store.ReadAll() == "{\"" + Date + "\":" + original + "}", "Single day subtask undo failed.");
                store.SaveDay(Date, Items(oversized[0], WithSubtasks(Item("空", null, 15, 2), "[]")));
                Assert(store.ReadAll().Contains(Items(all)) && store.ReadAll().Contains("\"subtasks\":[]"),
                    "Empty or full subtask list lost.");
            }
        }

        private static void ExerciseConcurrentSubtasks(string folder)
        {
            const string next = "2026-12-22";
            string parent = Item("父项", null, 20, 1);
            string a = Items(WithSubtasks(parent, Items(Child(1, "甲", true))));
            string b = Items(WithSubtasks(parent, Items(Child(1, "乙", false))));
            using (var first = new PlannerStore(folder))
            using (var second = new PlannerStore(folder))
            {
                System.Threading.Tasks.Parallel.Invoke(
                    delegate { first.SavePair(Date, a, next, b); },
                    delegate { second.SavePair(next, a, Date, b); });
                var current = (Map)Json.DeserializeObject(first.ReadAll());
                string previous = Json.Serialize(((Map)Latest(first)[0])["items"]);
                string previousNext = Json.Serialize(((Map)((object[])Json.DeserializeObject(second.History(next)))[0])["items"]);
                Assert(((previous == a && previousNext == b) || (previous == b && previousNext == a)) &&
                    Json.Serialize(current[Date]) == previousNext && Json.Serialize(current[next]) == previous,
                    "Concurrent saves mixed subtask revisions.");
            }
        }

        private static void ExercisePair(string folder)
        {
            const string next = "2026-12-22";
            string moving = WithSubtasks(Item("私人日程", 900, 45, 1), Items(Child(1, "草稿", false)));
            string fixedTask = WithSubtasks(Item("通话", 945, 30, 2), Items(Child(1, "准备", true)));
            string source = Items(moving), destination = Items(fixedTask);
            string both = Items(moving, fixedTask);
            string backup = Path.Combine(folder, "跨日.json");
            using (var store = new PlannerStore(folder))
            {
                store.SaveDay(Date, source);
                store.SaveDay(next, destination);
                string before = store.ReadAll();
                Reject(delegate { store.SavePair(Date, "[]", Date, both); }, "Accepted identical dates.");
                Reject(delegate { store.SavePair(Date, "[]", "2026-02-29", both); }, "Accepted invalid date.");
                Reject(delegate { store.SavePair(Date, "[]", next, Items(moving, Item("冲突", 920, 30, 2))); },
                    "Accepted overlap on the second day.");
                Reject(delegate { store.SavePair(Date, "[]", next, Items(WithSubtasks(Item("无效", null, 5, 1), "[{}]"))); },
                    "Invalid subtask on destination accepted.");
                Assert(store.ReadAll() == before && store.History(Date) == "[]" && store.History(next) == "[]",
                    "Failed pair modified the calendar or history.");

                store.SavePair(Date, "[]", next, both);
                string moved = store.ReadAll();
                var calendar = (Map)Json.DeserializeObject(moved);
                Assert(!calendar.ContainsKey(Date) && Json.Serialize(calendar[next]) == both,
                    "Moving the only item did not clear the source and keep the destination.");
                string oldFirst = store.History(Date), oldSecond = store.History(next);
                var a = (Map)Latest(store)[0];
                var b = (Map)((object[])Json.DeserializeObject(oldSecond))[0];
                Assert(Json.Serialize(a["items"]) == source && Json.Serialize(b["items"]) == destination &&
                    (string)a["at"] == (string)b["at"], "Missing paired revisions.");
                store.SavePair(next, both, Date, "[]");
                Assert(store.History(Date) == oldFirst && store.History(next) == oldSecond, "Pair no-op added history.");
                store.Export(backup);

                store.SavePair(Date, Json.Serialize(a["items"]), next, Json.Serialize(b["items"]));
                Assert(store.ReadAll() == before && store.History(Date) == oldFirst &&
                    ((object[])Json.DeserializeObject(store.History(next))).Length == 2, "Paired undo lost history.");
                Assert(store.Import(backup) == 1 && store.ReadAll() == moved &&
                    store.History(Date) == oldFirst && store.History(next) == oldSecond, "Pair backup mismatch.");
                Reject(delegate { store.SavePair(next, destination, Date, "[{}]"); }, "Accepted invalid second payload.");
                Assert(store.ReadAll() == moved && store.History(Date) == oldFirst && store.History(next) == oldSecond,
                    "Pair failure changed existing revisions.");
            }
        }

        private static void ExercisePairLimit(string folder)
        {
            // Fill to less than one day's headroom, then move a day in destination-first order.
            string[] parts = new string[500];
            string name = new String('甲', 120);
            for (int i=0; i<parts.Length; ++i) parts[i] = Item(name, null, 30, i+1);
            string fullDay = Items(parts);
            int count = (12 * 1024 * 1024) / Encoding.UTF8.GetByteCount(fullDay);
            const string source = "2024-01-01", destination = "2025-01-01";
            using (var store = new PlannerStore(folder))
            {
                for (int i=0; i<count; ++i)
                    store.SaveDay(new DateTime(2024,1,1).AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), fullDay);
                store.SavePair(destination, fullDay, source, "[]");
                string old = store.History(source);
                Assert(old != "[]" && store.History(destination) == "[]", "Reordered move failed at capacity.");
                Reject(delegate { store.SavePair(destination, fullDay.Replace('甲','乙'), source, fullDay); },
                    "Combined size exceeded the calendar limit.");
                Assert(store.History(source) == old && store.History(destination) == "[]", "Capacity failure lost history.");
                store.SavePair(source, fullDay, destination, "[]");
                Assert(!store.History(destination).Contains("乙"), "Capacity failure retained the first write.");
            }
        }

        // Only synthetic stores in this test's private directory are modified.
        private static void FixtureSql(string directory, string sql)
        {
            using (var store = new PlannerStore(directory))
                typeof(PlannerStore).GetMethod("Exec", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(store, new object[] { sql, new string[0] });
        }

        private static void ExerciseOpenCurrent(string folder)
        {
            string path = Path.Combine(folder, "planner.sqlite3");
            string original = Items(Item("保留", 800, 10, 1));
            string updated = Items(Item("更新", 810, 20, 1));
            Reject(delegate { PlannerStore.OpenCurrent(folder).Dispose(); }, "Recreated missing directory.");
            Assert(!Directory.Exists(folder), "Missing directory was created.");
            using (var created = new PlannerStore(folder)) created.SaveDay(Date, original);
            byte[] clean = File.ReadAllBytes(path);
            File.Delete(path);
            Reject(delegate { PlannerStore.OpenCurrent(folder).Dispose(); }, "Recreated vanished database.");
            Assert(!File.Exists(path), "Vanished database replaced with empty file.");
            foreach (byte[] invalid in new[] { new byte[0], Encoding.ASCII.GetBytes("not a database") })
            {
                File.WriteAllBytes(path, invalid);
                Reject(delegate { PlannerStore.OpenCurrent(folder).Dispose(); }, "Initialized empty or unknown file.");
                Assert(Convert.ToBase64String(invalid) == Convert.ToBase64String(File.ReadAllBytes(path)),
                    "Invalid current file changed.");
            }
            foreach (string sql in new[] { "PRAGMA user_version=0", "PRAGMA user_version=2", "DROP TABLE changes" })
            {
                File.WriteAllBytes(path, clean);
                FixtureSql(folder, sql);
                string before = Convert.ToBase64String(File.ReadAllBytes(path));
                Reject(delegate { PlannerStore.OpenCurrent(folder).Dispose(); }, "Accepted unversioned or incompatible database.");
                Assert(Convert.ToBase64String(File.ReadAllBytes(path)) == before, "Incompatible schema rewritten.");
            }
            File.WriteAllBytes(path, clean);
            File.WriteAllBytes(path + "-journal", new byte[0]);
            using (var current = PlannerStore.OpenCurrent(folder))
            {
                Assert(current.ReadAll().Contains("保留"), "Lost data with a leftover journal.");
                current.SaveDay(Date, updated);
            }
            using (var current = PlannerStore.OpenCurrent(folder))
                Assert(current.ReadAll().Contains("更新") && current.History(Date).Contains("保留"),
                    "Existing database did not reopen read-write.");
        }

        private static void ExerciseReadOnlyCopy(string folder)
        {
            const string next = "2026-12-22";
            string old = Path.Combine(folder, "旧数据");
            string path = Path.Combine(old, "planner.sqlite3");
            string backup = Path.Combine(folder, "legacy.json");
            string first = Items(Item("私人日程", 900, 45, 1));
            string second = Items(WithSubtasks(Item("第二版", null, 40, 1), Items(Child(1, "准备", true))));
            string destination = Path.Combine(folder, "destination");
            Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Created missing source folder.");
            Assert(!Directory.Exists(old), "Read-only source directory was created.");
            Directory.CreateDirectory(old);
            Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Created missing source file.");
            Assert(!File.Exists(path), "Read-only source file was created.");
            using (var live = new PlannerStore(old))
            {
                Assert(!live.HasRecords(), "Fresh source has data.");
                live.SaveDay(Date, first);
                live.SavePair(Date, second, next, first);
                live.SavePair(Date, first, next, "[]");
                live.Export(backup);
                Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Accepted a live writer.");
            }
            FixtureSql(old, "UPDATE changes SET at='2025-03-02 01:02:03' WHERE seq=1");
            string before = Convert.ToBase64String(File.ReadAllBytes(path));
            DateTime modified = File.GetLastWriteTimeUtc(path);
            foreach (string suffix in new[] { "-journal", "-wal", "-shm" })
            {
                File.WriteAllText(path + suffix, "busy");
                Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Accepted journal " + suffix);
                Assert(File.ReadAllText(path + suffix) == "busy", "Changed a sidecar.");
                File.Delete(path + suffix);
            }

            string calendar, history, deleted;
            using (var source = PlannerStore.OpenReadOnly(old))
            using (var target = new PlannerStore(destination))
            {
                Assert(source.HasRecords() && !target.HasRecords(), "Record detection.");
                Reject(delegate { File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose(); },
                    "Source file was not pinned against writers.");
                calendar = source.ReadAll(); history = source.History(Date); deleted = source.History(next);
                Assert(history.Contains("2025-03-02 01:02:03") && history.Contains("subtasks") && deleted != "[]",
                    "Fixture lacks expected history.");
                Reject(delegate { source.SaveDay(Date, second); }, "Source day changed.");
                Reject(delegate { source.SavePair(Date, second, next, first); }, "Source pair changed.");
                Reject(delegate { source.Import(backup); }, "Source import allowed.");
                Reject(delegate { source.Export(Path.Combine(old, "not-created.json")); }, "Source export allowed.");
                Reject(delegate { source.CopyIntoEmpty(source); }, "Read-only destination accepted.");
                Reject(delegate { target.CopyIntoEmpty(target); }, "Read-write source accepted.");
                Reject(delegate { target.CopyIntoEmpty(null); }, "Null source accepted.");
                target.CopyIntoEmpty(source);
                Assert(target.ReadAll() == calendar && target.History(Date) == history && target.History(next) == deleted,
                    "Copy lost dates, revision ordering, times or subtasks.");
                Reject(delegate { target.CopyIntoEmpty(source); }, "Replaced target after first copy.");
                target.SaveDay(Date, second);
                Assert(source.ReadAll() == calendar && source.History(Date) == history, "Linked target writes to source.");
                using (var historyOnly = new PlannerStore(Path.Combine(folder, "history")))
                {
                    Assert(!historyOnly.HasRecords(), "Unexpected target data.");
                    using (var other = new PlannerStore(Path.Combine(folder, "history")))
                    {
                        other.SaveDay(Date, first);
                        other.SaveDay(Date, "[]");
                    }
                    string existing = historyOnly.History(Date);
                    Assert(historyOnly.HasRecords() && historyOnly.ReadAll() == "{}", "Missed history-only target.");
                    Reject(delegate { historyOnly.CopyIntoEmpty(source); }, "Overwrote history-only target.");
                    Assert(historyOnly.ReadAll() == "{}" && historyOnly.History(Date) == existing, "Existing history changed.");
                }
            }
            Assert(Convert.ToBase64String(File.ReadAllBytes(path)) == before && File.GetLastWriteTimeUtc(path) == modified &&
                Directory.GetFileSystemEntries(old).Length == 1, "Source file or directory changed.");
            using (var prior = PlannerStore.OpenReadOnly(Path.Combine(folder, "history")))
            using (var target = new PlannerStore(Path.Combine(folder, "history-copy")))
            {
                target.CopyIntoEmpty(prior);
                Assert(target.ReadAll() == "{}" && target.HasRecords() && target.History(Date) == prior.History(Date),
                    "Deleted days not copied.");
            }

            // A bad late revision must roll back even the already copied current days.
            FixtureSql(old, "UPDATE changes SET at='invalid' WHERE seq=(SELECT max(seq) FROM changes)");
            using (var broken = PlannerStore.OpenReadOnly(old))
            using (var target = new PlannerStore(Path.Combine(folder, "rollback")))
            {
                Reject(delegate { target.CopyIntoEmpty(broken); }, "Copied malformed history.");
                Assert(!target.HasRecords(), "Partial copy survived failed validation.");
                target.SaveDay(Date, second);
                Assert(target.HasRecords(), "Destination transaction left locked.");
            }
            foreach (string sql in new[] { "UPDATE days SET bytes=1", "UPDATE days SET items=CAST(items AS BLOB)",
                "UPDATE days SET items='[]',bytes=2", "UPDATE changes SET day='2000-02-30'" })
            {
                File.WriteAllBytes(path, Convert.FromBase64String(before));
                FixtureSql(old, sql);
                using (var broken = PlannerStore.OpenReadOnly(old))
                using (var target = new PlannerStore(Path.Combine(folder, "invalid-target")))
                {
                    Reject(delegate { target.CopyIntoEmpty(broken); }, "Accepted invalid row.");
                    Assert(!target.HasRecords(), "Malformed row left partial records.");
                }
            }
            File.WriteAllBytes(path, Convert.FromBase64String(before));
            FixtureSql(old, "PRAGMA user_version=2");
            Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Accepted future schema.");
            File.WriteAllBytes(path, Convert.FromBase64String(before));
            FixtureSql(old, "ALTER TABLE days ADD COLUMN unexpected TEXT");
            Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Accepted modified schema.");
            byte[] bytes = Convert.FromBase64String(before);
            bytes[18] = bytes[19] = 2;
            File.WriteAllBytes(path, bytes);
            Reject(delegate { PlannerStore.OpenReadOnly(old).Dispose(); }, "Accepted a WAL header.");
            Assert(Directory.GetFileSystemEntries(old).Length == 1, "Source side file created.");
        }

        public static int Main()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "storage-check-本地-" + Guid.NewGuid().ToString("N"));
            try
            {
                ExerciseOpenCurrent(Path.Combine(dir, "current"));
                ExerciseReadOnlyCopy(Path.Combine(dir, "readonly"));
                Exercise(dir);
                ExerciseSubtasks(Path.Combine(dir, "subtasks"));
                ExerciseConcurrentSubtasks(Path.Combine(dir, "concurrent"));
                ExercisePair(Path.Combine(dir, "pair"));
                ExercisePairLimit(Path.Combine(dir, "capacity"));
                Console.WriteLine("SQLite storage: {0} checks passed.", checks);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
