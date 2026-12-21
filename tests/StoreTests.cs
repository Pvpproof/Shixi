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

        public static int Main()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "storage-check-本地-" + Guid.NewGuid().ToString("N"));
            try
            {
                Exercise(dir);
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
