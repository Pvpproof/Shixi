using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Shixi;

// All paths are synthetic and below the test executable, never a known
// folder or an actual package. No production UI or live preferences.
internal static class LocationTests
{
    const string Day = "2026-12-21";
    const string Database = "planner.sqlite3";
    static int checks;

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        checks++;
    }

    static string Legacy(string home)
    {
        string root = Path.GetDirectoryName(home) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(CalendarStartup.LegacyDirectory(home));
        Require(path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
            !path.Equals(home, StringComparison.OrdinalIgnoreCase), "Legacy path escaped the isolated fixture.");
        return path;
    }

    static void WriteDay(string home, string title)
    {
        using (var db = new PlannerStore(home))
            db.SaveDay(Day, "[{\"id\":1,\"title\":\"" + title + "\",\"mins\":30,\"start\":600}]");
    }

    static string State(PlannerStore db)
    {
        return db.ReadAll() + "\n" + db.History(Day);
    }

    static string Snapshot(string home)
    {
        using (var db = PlannerStore.OpenReadOnly(home)) return State(db);
    }

    static string Open(string home, CalendarNotice? expected = null, bool accept = true)
    {
        var notices = new List<CalendarNotice>();
        using (var db = CalendarStartup.Open(home, notice => {
            notices.Add(notice);
            return notice == expected && accept;
        }))
        {
            Require(expected == null ? notices.Count == 0 : notices.Count == 1 && notices[0] == expected,
                "Wrong prompt for " + Path.GetFileName(Path.GetDirectoryName(home)) + ", expected " +
                (expected.HasValue ? expected.ToString() : "none") + ", got " + String.Join(",", notices));
            Require((db != null) == accept, "Incorrect result after answering the startup prompt.");
            return db == null ? null : State(db);
        }
    }

    static void Blocked(string home)
    {
        bool failed = false;
        try { using (CalendarStartup.Open(home, notice => true)) { } }
        catch (Exception) { failed = true; }
        Require(failed, "Unsafe startup accepted: " + Path.GetFileName(Path.GetDirectoryName(home)));
    }

    static void CheckPaths(string root)
    {
        string file = Path.Combine(root, "Shixi", Database);
        string other = Path.Combine(root, "Packages", "Example_12345", "LocalCache", "Local", "Shixi", Database);
        Require(DataLocation.Matches(file, file), "Identical paths rejected.");
        Require(DataLocation.Matches(file, @"\\?\" + file.ToUpperInvariant()), "Extended/case-only paths rejected.");
        Require(!DataLocation.Matches(file, file + ".old"), "Filename mismatch accepted.");
        Require(!DataLocation.Matches(file, other), "Redirected database accepted.");
        Require(!DataLocation.Matches(other, @"\\?\" + other), "A package cache cannot become the primary data location.");
    }

    static void CheckFirstRun(string root)
    {
        string home = Path.Combine(root, "fresh", "Shixi");
        Require(Open(home) == "{}\n[]" && File.Exists(Path.Combine(home, Database)), "First run did not initialize.");
        Require(Open(home) == "{}\n[]", "Empty first-run database could not reopen.");

        foreach (string marker in new[] { "preferences.json", "backups" })
        {
            home = Path.Combine(root, "missing-" + marker, "Shixi");
            Directory.CreateDirectory(home);
            string path = Path.Combine(home, marker);
            if (marker == "backups") Directory.CreateDirectory(path);
            else File.WriteAllText(path, "{\"AutoUpdate\":false}");
            Blocked(home);
            Require(!File.Exists(Path.Combine(home, Database)), "Missing primary was silently replaced.");
            Require(marker == "backups" ? Directory.Exists(path) : File.ReadAllText(path) == "{\"AutoUpdate\":false}",
                "Startup changed the remaining user files.");
        }
    }

    static void CheckCopy(string root)
    {
        string home = Path.Combine(root, "copy", "Shixi"), old = Legacy(home);
        string source = Path.Combine(old, Database);
        WriteDay(old, "Original");
        WriteDay(old, "Edited");
        string original = Snapshot(old);
        byte[] before = File.ReadAllBytes(source);
        Open(home, CalendarNotice.Copy, false);
        Require(!File.Exists(Path.Combine(home, Database)), "Declining a copy created an empty database.");
        Require(Open(home, CalendarNotice.Copy) == original, "Copy lost the current day or its history.");
        Require(Open(home) == original, "Restart repeated a copy prompt or changed the copied calendar.");
        Require(before.SequenceEqual(File.ReadAllBytes(source)), "Copy modified the original database.");
        WriteDay(old, "Later");
        File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(source).AddSeconds(5));
        Require(Open(home, CalendarNotice.Conflict) == original, "A changed source replaced the copied data.");
        Require(Open(home) == original, "Changed-source decision was not remembered.");
    }

    static void CheckConflict(string root)
    {
        string home = Path.Combine(root, "conflict", "Shixi"), old = Legacy(home);
        WriteDay(home, "Keep");
        WriteDay(old, "Separate");
        string current = Snapshot(home), previous = Snapshot(old);
        Open(home, CalendarNotice.Conflict, false);
        Require(Snapshot(home) == current && Snapshot(old) == previous, "Cancellation changed a calendar.");
        Require(Open(home, CalendarNotice.Conflict) == current && Open(home) == current, "Conflict decision lost.");
        Require(Snapshot(old) == previous, "Choosing the current calendar changed the older one.");
        WriteDay(old, "Source changed");
        string path = Path.Combine(old, Database);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(5));
        Require(Open(home, CalendarNotice.Conflict) == current, "A newer source was merged without permission.");
    }

    static void CheckDamage(string root)
    {
        foreach (string value in new[] { "", "not a database" })
        {
            string name = value.Length == 0 ? "empty" : "corrupt";
            string home = Path.Combine(root, name, "Shixi");
            Directory.CreateDirectory(home);
            string path = Path.Combine(home, Database);
            File.WriteAllText(path, value);
            Blocked(home);
            Require(File.ReadAllText(path) == value, "Damaged primary modified.");
            home = Path.Combine(root, "old-" + name, "Shixi");
            string old = Legacy(home);
            Directory.CreateDirectory(old);
            path = Path.Combine(old, Database);
            File.WriteAllText(path, value);
            Blocked(home);
            Require(!File.Exists(Path.Combine(home, Database)) && File.ReadAllText(path) == value,
                "Unusable legacy data replaced or mistaken for a first run.");
        }

        string active = Path.Combine(root, "unavailable", "Shixi"), source = Legacy(active);
        WriteDay(active, "Keep");
        WriteDay(source, "Busy");
        string original = Snapshot(active);
        using (File.Open(Path.Combine(source, Database), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Open(active, CalendarNotice.Unavailable, false);
            Require(Open(active, CalendarNotice.Unavailable) == original, "An unavailable source changed current data.");
        }
    }

    static int Main()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "location-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            CheckPaths(root);
            CheckFirstRun(root);
            CheckCopy(root);
            CheckConflict(root);
            CheckDamage(root);
            Console.WriteLine("PASS isolated calendar startup, path checks, consent, restart and damaged files ({0} checks)", checks);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL isolated calendar startup: " + ex.GetType().Name + " " + ex.Message);
            return 1;
        }
        finally { Directory.Delete(root, true); }
    }
}
