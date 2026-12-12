// Synthetic tests. Everything lives in a throw-away sandbox folder; live Claude data is never opened.
// Usage: Tests.exe <empty work folder, short path> <folder with Setup.exe and ClaudeSidebarSync.exe> [V3 Setup.exe] [V4 Setup.exe] (for the upgrade tests)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using SidebarSync;
using SidebarSync.App;
using SidebarSync.Core;

sealed class Box
{
    static int _n;
    public readonly string Dir; public readonly Env Env; public readonly string Root;
    public string A, B, C;
    public bool Running { set { if (value) File.WriteAllText(Path.Combine(Dir, "DESKTOP_RUNNING"), ""); else File.Delete(Path.Combine(Dir, "DESKTOP_RUNNING")); } }

    public Box(bool oldLayout = false, string home = null)
    {
        Dir = Path.Combine(T.Work, "t" + (++_n)); Env = Env.ForSandbox(Dir);
        Root = oldLayout ? Path.Combine(Env.RoamingAppData, "Claude", "claude-code-sessions") : Path.Combine(Env.LocalAppData, "Claude-Data", "claude_test", "claude-code-sessions");
        if (home != null) Root = Path.Combine(Dir, home, "claude-code-sessions");
        A = Acc(); B = Acc(); C = null;
        Directory.CreateDirectory(Env.ProjectsDir);
    }
    public static string Id() { return Guid.NewGuid().ToString(); }
    public string Acc()
    {
        string d = Path.Combine(Root, Id(), Id()); Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "scheduled-tasks.json"), "{}"); Directory.CreateDirectory(Path.Combine(d, "waiting-input"));
        return d;
    }
    // Project folders are real: "D:\\name" in a test means <sandbox>\\name.
    public string Real(string cwd) { if (cwd.StartsWith(@"D:\", StringComparison.Ordinal)) { cwd = Path.Combine(Dir, cwd.Substring(3)); Directory.CreateDirectory(Files.Long(cwd)); } return cwd; }
    public string Transcript(string cli, string cwd)
    {
        cwd = Real(cwd);
        string d = Path.Combine(Env.ProjectsDir, "p-" + Math.Abs(cwd.GetHashCode())); Directory.CreateDirectory(d);
        string f = Path.Combine(d, cli + ".jsonl");
        File.WriteAllText(f, "{\"type\":\"queue-operation\",\"sessionId\":\"" + cli + "\"}\n{\"type\":\"user\",\"sessionId\":\"" + cli + "\",\"cwd\":" + Json.Quote(cwd) + ",\"message\":\"سلام\"}\n");
        return f;
    }
    // Where Claude itself keeps the text of a chat of this project.
    public string HomeDir(string cwd) { return Path.Combine(Env.ProjectsDir, System.Text.RegularExpressions.Regex.Replace(cwd, "[^A-Za-z0-9]", "-")); }
    public void Home(string cli, string cwd, string text) { File.Delete(Text(cli)); File.WriteAllText(Path.Combine(Directory.CreateDirectory(HomeDir(cwd)).FullName, cli + ".jsonl"), text); }
    public string Chat(string acc, string title, string cwd = @"D:\پروژه", string sid = null, string cli = null, long last = 1000, bool archived = false, string[] prior = null, string extra = "")
    {
        sid = sid ?? Id(); cli = cli ?? Id(); cwd = Real(cwd);
        Transcript(cli, cwd);
        File.WriteAllText(CardFile(acc, sid), "{\"recordKind\":\"ccd\",\"sessionId\":\"local_" + sid + "\",\"cliSessionId\":\"" + cli + "\",\"cwd\":" + Json.Quote(cwd) + ",\"originCwd\":" + Json.Quote(cwd) +
            ",\"createdAt\":1,\"lastFocusedAt\":2,\"lastActivityAt\":" + last + ",\"isArchived\":" + (archived ? "true" : "false") + ",\"title\":" + Json.Quote(title) + ",\"titleSource\":\"auto\",\"completedTurns\":3" +
            ",\"permissionMode\":\"bypassPermissions\",\"chromePermissionMode\":\"skip_all_permission_checks\",\"alwaysAllowedReasons\":[\"x\"],\"sessionPermissionUpdates\":[{\"allow\":1}],\"remoteMcpServersConfig\":[{\"uuid\":\"secret-connector\"}]" +
            ",\"enabledMcpTools\":{\"local:Files:x\":true,\"local:files:x\":false},\"postTurnSummary\":{\"status_detail\":\"private summary\"}" +
            (prior == null ? "" : ",\"priorCliSessionIds\":[" + string.Join(",", prior.Select(p => "\"" + p + "\"")) + "]") + extra + "}");
        return sid;
    }
    public string CardFile(string acc, string sid) { return Path.Combine(acc, "local_" + sid + ".json"); }
    public bool Has(string acc, string sid) { return File.Exists(CardFile(acc, sid)); }
    public JNode Card(string acc, string sid) { for (int i = 0; ; i++) try { return Json.Parse(Files.Text(Files.ReadShared(CardFile(acc, sid), 1 << 20, false))); } catch (IOException) { if (i > 20) throw; Thread.Sleep(20); } }
    public int Count(string acc) { return Directory.GetFiles(acc, "local_*.json").Length; }
    public string Key(string acc) { return (Root + "|" + Path.GetFileName(Path.GetDirectoryName(acc)) + "/" + Path.GetFileName(acc)).ToLowerInvariant(); }

    public Engine Open() { return new Engine(Env, new MarkerProbe(Dir)); }
    public Engine Live(params string[] accounts)
    {
        var e = Open();
        foreach (string a in accounts.Length == 0 ? new[] { A, B } : accounts) e.Settings.Approved[Key(a)] = "";
        e.Settings.LiveWrites = true; e.SaveSettings();
        return e;
    }
    // Everything that must never change: transcripts and anything outside the sidebar and state folders.
    public string Text(string cli) { return Directory.GetFiles(Env.ProjectsDir, cli + ".jsonl", SearchOption.AllDirectories).Single(); }
    public string Cli(string acc, string sid) { return Card(acc, sid).GetString("cliSessionId"); }
    public string TranscriptHashes() { return T.Tree(Env.ProjectsDir); }
    public string SidebarHashes() { return T.Tree(Root); }
}

static class T
{
    public static string Work, Bin, V3Setup, V4Setup, Only;
    static int _pass, _fail, _skip;
    public static string Tree(string d) { return string.Join("\n", Directory.GetFiles(d, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).Select(f => f + " " + Files.ShaOfFile(f) + " " + File.GetLastWriteTimeUtc(f).Ticks)); }
    static void Is(bool ok, string what) { if (!ok) throw new Exception(what); }
    static ApplyResult Sync(Engine e) { return e.Apply(e.Preview(e.Scan())); }
    static int N(Engine e, Kind k) { return e.Preview(e.Scan()).Count(i => i.Kind == k); }
    static int Changes(Engine e) { return e.Preview(e.Scan()).Count(i => i.IsChange); }
    static void Test(string name, Action a)
    {
        if (Only != null && !name.Contains(Only)) return;
        try { a(); _pass++; Console.WriteLine("PASS  " + name); }
        catch (Exception x) { _fail++; Console.WriteLine("FAIL  " + name + "  -> " + x.GetType().Name + ": " + x.Message + (x is IOException ? x.StackTrace : "")); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args[0] == "--crash-child") return CrashChild(args[1], args[2], args[3]);
        Only = args.Where(a => a.StartsWith("--only=")).Select(a => a.Substring(7)).FirstOrDefault(); args = args.Where(a => !a.StartsWith("--")).ToArray();
        V3Setup = args.Length > 2 ? args[2] : null; V4Setup = args.Length > 3 ? args[3] : null;
        Work = Path.GetFullPath(args[0]); Bin = Path.GetFullPath(args[1]);
        if (Directory.Exists(Work) && Directory.GetFileSystemEntries(Work).Length > 0) { Console.WriteLine("work folder must be empty"); return 2; }
        Directory.CreateDirectory(Work);
        L.Fa = true;
        Core(); Safety(); Crash(); V3Defects(); V4Defects(); Backup(); Background(); Quiet(); Cycles(); App(); Window(); Static();
        Console.WriteLine("\n" + _pass + " passed, " + _fail + " failed, " + _skip + " not run");
        return _fail == 0 ? 0 : 1;
    }

    static void Core()
    {
        Test("A -> B -> A: both directions, then nothing left to do", () =>
        {
            var b = new Box(); string s1 = b.Chat(b.A, "چت یک"), s2 = b.Chat(b.B, "two"); var e = b.Live(); string h = b.TranscriptHashes();
            Is(Sync(e).Done == 2, "first sync");
            Is(b.Has(b.B, s1) && b.Has(b.A, s2), "both visible");
            string s3 = b.Chat(b.B, "made in B"); h = b.TranscriptHashes();
            Is(Sync(e).Done == 1 && b.Has(b.A, s3), "new session in B reaches A");
            string before = b.SidebarHashes();
            Is(Changes(e) == 0 && Sync(e).Done == 0 && b.SidebarHashes() == before, "idempotent");
            Is(b.TranscriptHashes() == h, "transcripts unchanged");
            Is(b.Card(b.B, s1).GetString("cliSessionId") == b.Card(b.A, s1).GetString("cliSessionId"), "same conversation");
        });
        Test("three accounts and the older folder layout", () =>
        {
            var b = new Box(true); b.C = b.Acc(); string s = b.Chat(b.A, "x"); var e = b.Live(b.A, b.B, b.C);
            Is(Sync(e).Done == 2 && b.Has(b.B, s) && b.Has(b.C, s), "spread"); Is(Changes(e) == 0, "settled");
        });
        Test("approvals, connectors and summaries never cross accounts", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x", extra: ",\"somethingNew\":\"leak\""); var e = b.Live(); e.AcceptFields(new[] { "somethingNew" }); Is(Sync(e).Done == 1, "synced");
            string t = File.ReadAllText(b.CardFile(b.B, s));
            foreach (string bad in new[] { "bypassPermissions", "skip_all", "secret-connector", "private summary", "\"x\"]", "allow", "leak", "enabledMcpTools" }) Is(!t.Contains(bad), "leaked " + bad);
            Is(b.Card(b.B, s).GetString("permissionMode") == "default", "default mode");
        });
        Test("unapproved account is neither read into nor written to", () =>
        {
            var b = new Box(); b.C = b.Acc(); string s = b.Chat(b.C, "private"), a = b.Chat(b.A, "x"); var e = b.Live();
            Sync(e); Is(!b.Has(b.A, s) && !b.Has(b.B, s) && !b.Has(b.C, a) && b.Count(b.C) == 1, "isolated");
            Is(e.Scan().Single(x => x.Key == b.Key(b.C)).Cards.Count == 0, "its records are not even opened in the background");
            using (new FileStream(b.CardFile(b.C, s), FileMode.Open, FileAccess.Read, FileShare.None)) Is(Changes(e) == 0, "works while that file is locked");
        });
        Test("deduplication by conversation ID", () =>
        {
            var b = new Box(); string cli = Box.Id(); b.Chat(b.A, "x", cli: cli); b.Chat(b.B, "x", cli: cli); var e = b.Live();
            Is(Changes(e) == 0 && N(e, Kind.Duplicate) == 2, "recognised"); Sync(e); Is(b.Count(b.A) == 1 && b.Count(b.B) == 1, "no duplicate");
        });
        Test("deleted chat is not brought back (Claude's deletion marker)", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); File.WriteAllText(Path.Combine(b.B, "deleted_" + s), "1"); var e = b.Live();
            Is(N(e, Kind.KeptDeleted) == 1 && Changes(e) == 0, "respected"); Sync(e); Is(!b.Has(b.B, s) && b.Has(b.A, s), "kept as is");
            string s2 = b.Chat(b.A, "y"); File.WriteAllText(Path.Combine(b.B, "deleted_" + b.Card(b.A, s2).GetString("cliSessionId")), "1");
            Sync(e); Is(!b.Has(b.B, s2), "marker by conversation ID");
        });
        Test("removed chat is not brought back even without a marker", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); File.Delete(b.CardFile(b.B, s));
            Is(N(e, Kind.Missing) == 1, "noticed"); Sync(b.Open()); Is(!b.Has(b.B, s), "still removed after restart");
        });
        Test("archive state is preserved on both sides", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "old", archived: true); var e = b.Live(); Is(N(e, Kind.KeptArchived) == 1, "not added"); Sync(e); Is(!b.Has(b.B, s), "stays hidden");
            string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 9000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10, archived: true);
            string before = File.ReadAllText(b.CardFile(b.B, sid)); Sync(e); Is(File.ReadAllText(b.CardFile(b.B, sid)) == before, "archived copy untouched");
        });
        Test("rename on one side spreads; rename on both sides is a conflict", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "first"); var e = b.Live(); Sync(e); string f = b.CardFile(b.A, s), g = b.CardFile(b.B, s);
            File.WriteAllText(f, File.ReadAllText(f).Replace("\"first\"", "\"renamed\"")); Is(Sync(e).Done == 1 && b.Card(b.B, s).GetString("title") == "renamed", "spread");
            File.WriteAllText(f, File.ReadAllText(f).Replace("\"renamed\"", "\"A name\"")); File.WriteAllText(g, File.ReadAllText(g).Replace("\"renamed\"", "\"B name\""));
            Is(N(e, Kind.Conflict) == 2, "reported"); Sync(e); Is(b.Card(b.A, s).GetString("title") == "A name" && b.Card(b.B, s).GetString("title") == "B name", "both kept");
        });
        Test("a refresh keeps every other value of the target exactly", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10, extra: ",\"future\":{\"a\":1.50}");
            string want = File.ReadAllText(b.CardFile(b.B, sid)).Replace("\"lastActivityAt\":10", "\"lastActivityAt\":5000"); var e = b.Live(); e.AcceptFields(new[] { "future" });
            Is(N(e, Kind.Refresh) == 1, "planned"); Sync(e); Is(File.ReadAllText(b.CardFile(b.B, sid)) == want, "byte-exact otherwise");
        });
        Test("conversation that moved on is followed; diverged ones are a conflict", () =>
        {
            var b = new Box(); string sid = Box.Id(), c1 = Box.Id(), c2 = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: c2, prior: new[] { c1 }, last: 50); b.Chat(b.B, "n", sid: sid, cli: c1); var e = b.Live();
            Is(N(e, Kind.Advance) == 1, "planned"); Sync(e); var t = b.Card(b.B, sid); Is(t.GetString("cliSessionId") == c2 && t.GetString("permissionMode") == "bypassPermissions", "followed, own settings kept"); Is(Changes(e) == 0, "settled");
            string q = Box.Id(); b.Chat(b.A, "q", sid: q); b.Chat(b.B, "q", sid: q); string h = b.SidebarHashes(); Is(N(e, Kind.Conflict) == 2, "diverged"); Sync(e); Is(b.SidebarHashes() == h, "untouched");
        });
    }

    static void Safety()
    {
        Test("default is dry-run: nothing is written anywhere in Claude's folders", () =>
        {
            var b = new Box(); b.Chat(b.A, "x"); string h = b.SidebarHashes(); var e = b.Open(); Is(!e.Settings.LiveWrites && e.Settings.Approved.Count == 0 && Changes(e) == 0, "defaults");
            e.Settings.Approved[b.Key(b.A)] = ""; e.Settings.Approved[b.Key(b.B)] = ""; Is(Changes(e) == 1, "preview works"); Is(Sync(e).Stopped == "dry-run" && b.SidebarHashes() == h, "no write");
        });
        Test("nothing is written while Desktop is open, or if it opens midway", () =>
        {
            var b = new Box(); b.Chat(b.A, "1"); b.Chat(b.A, "2"); b.Chat(b.A, "3"); var e = b.Live(); b.Running = true; string h = b.SidebarHashes();
            Is(Sync(e).Stopped == "desktop-running" && b.SidebarHashes() == h, "refused"); b.Running = false;
            e.Fault = p => { if (p == "written") b.Running = true; }; var r = Sync(e); Is(r.Done == 1 && r.Stopped == "desktop-running", "stopped after one"); Is(Sync(e).Stopped != null, "still refused");
            e.Fault = null; b.Running = false; Is(Sync(e).Done == 2, "rest completed later");
        });
        Test("corrupted and unsupported records are skipped and left alone", () =>
        {
            var b = new Box(); var e = b.Live(); string[] bad = { "", "{", "[]", "{\"a\":1,\"a\":2}", "{\"recordKind\":\"cloud\"}", "{\"title\":\"\u0001\"}" };
            foreach (string t in bad) File.WriteAllText(b.CardFile(b.A, Box.Id()), t);
            File.WriteAllBytes(b.CardFile(b.A, Box.Id()), new byte[] { 0x7b, 0xff, 0xfe, 0x7d });
            string mism = b.Chat(b.A, "m"); File.Move(b.CardFile(b.A, mism), b.CardFile(b.A, Box.Id()));
            string unc = b.Chat(b.A, "net", cwd: @"\\server\share"); string good = b.Chat(b.A, "good"); string h = Tree(b.A);
            Is(N(e, Kind.Unsupported) == 9, "count " + N(e, Kind.Unsupported)); Sync(e); Is(b.Has(b.B, good) && b.Count(b.B) == 1 && Tree(b.A) == h, "only the good one");
        });
        Test("corrupted copy in the target is never replaced", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); File.WriteAllText(b.CardFile(b.B, s), "{broken"); var e = b.Live(); Sync(e); Is(File.ReadAllText(b.CardFile(b.B, s)) == "{broken", "untouched");
        });
        Test("unknown folder layout blocks that account (fail closed)", () =>
        {
            var b = new Box(); b.Chat(b.A, "x"); b.Chat(b.B, "y"); File.WriteAllText(Path.Combine(b.B, "index.sqlite"), ""); var e = b.Live(); string h = b.SidebarHashes(); Sync(e); Is(Changes(e) == 0 && b.SidebarHashes() == h, "blocked");
        });
        Test("cloud, missing, mismatched and ambiguous transcripts are excluded", () =>
        {
            var b = new Box(); var e = b.Live(); b.Chat(b.A, "cloud", extra: ",\"startedFromEnvironmentId\":\"env_1\"");
            string s = b.Chat(b.A, "no file"), cli = b.Card(b.A, s).GetString("cliSessionId"); File.Delete(Directory.GetFiles(b.Env.ProjectsDir, cli + ".jsonl", SearchOption.AllDirectories)[0]);
            s = b.Chat(b.A, "wrong project"); cli = b.Card(b.A, s).GetString("cliSessionId"); string f = Directory.GetFiles(b.Env.ProjectsDir, cli + ".jsonl", SearchOption.AllDirectories)[0]; File.WriteAllText(f, "{\"sessionId\":\"" + cli + "\",\"cwd\":\"C:\\\\other\"}\n");
            s = b.Chat(b.A, "twice"); cli = b.Card(b.A, s).GetString("cliSessionId"); b.Transcript(cli, @"D:\else");
            Is(N(e, Kind.NotEligible) == 3 && N(e, Kind.Remote) == 1 && Changes(e) == 0, "all four");
        });
        Test("links (junctions) are not followed", () =>
        {
            var b = new Box(); string other = Path.Combine(b.Dir, "elsewhere", Box.Id()); Directory.CreateDirectory(other); string link = Path.Combine(b.Root, Box.Id());
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + Path.GetDirectoryName(other) + "\"") { UseShellExecute = false, RedirectStandardOutput = true })) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
            Is(Directory.Exists(link), "junction made"); Is(b.Open().Scan().Count == 2, "ignored"); Directory.Delete(link);
        });
        Test("concurrent change between preview and write is detected", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10); string add = b.Chat(b.A, "add"), del = b.Chat(b.A, "del"), src = b.Chat(b.A, "src"); var e = b.Live();
            var plan = e.Preview(e.Scan()); string g = b.CardFile(b.B, sid); File.WriteAllText(g, File.ReadAllText(g).Replace("\"n\"", "\"edited\"")); string edited = File.ReadAllText(g);
            File.WriteAllText(b.CardFile(b.B, add), "theirs"); File.WriteAllText(Path.Combine(b.B, "deleted_" + del), "1"); File.AppendAllText(b.CardFile(b.A, src), " ");
            var r = e.Apply(plan); Is(r.Done == 0 && r.Skipped == 4, "done " + r.Done + " skipped " + r.Skipped); Is(File.ReadAllText(g) == edited && File.ReadAllText(b.CardFile(b.B, add)) == "theirs" && !b.Has(b.B, del) && !b.Has(b.B, src), "their versions win");
            Is(Directory.GetFiles(b.Root, ".css3-*", SearchOption.AllDirectories).Length == 0, "no temp files left");
        });
        Test("locked file: bounded retries, then skipped; short lock succeeds", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10); var e = b.Live(); var plan = e.Preview(e.Scan());
            var w = Stopwatch.StartNew(); using (new FileStream(b.CardFile(b.B, sid), FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) Is(e.Apply(plan).Skipped == 1, "skipped"); Is(w.ElapsedMilliseconds < 5000, "bounded");
            var l = new FileStream(b.CardFile(b.B, sid), FileMode.Open, FileAccess.ReadWrite, FileShare.Read); var t = new Thread(() => { Thread.Sleep(250); l.Dispose(); }); t.Start(); Is(e.Apply(plan).Done == 1, "succeeded after release"); t.Join();
        });
        Test("concurrent writer: 200 rewrites during repeated syncs lose nothing", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "w"); for (int i = 0; i < 10; i++) b.Chat(b.A, "c" + i); var e = b.Live(); Exception err = null; string f = b.CardFile(b.A, s), text = File.ReadAllText(f);
            var t = new Thread(() => { try { for (int i = 1; i <= 200; i++) { int n = i; string tmp = f + ".w"; File.WriteAllText(tmp, text.Replace("\"lastActivityAt\":1000", "\"lastActivityAt\":" + (1000 + n))); for (int k = 0; ; k++) try { File.Replace(tmp, f, null); break; } catch (IOException) { if (k > 50) throw; Thread.Sleep(5); } Thread.Sleep(3); } } catch (Exception x) { err = x; } });
            t.Start(); while (t.IsAlive) Sync(e); t.Join(); Is(err == null, "writer failed: " + err); Sync(e);
            Is(b.Card(b.A, s).GetLong("lastActivityAt") == 1200 && b.Card(b.B, s).GetLong("lastActivityAt") == 1200 && b.Count(b.B) == 11, "final state");
        });
        Test("damaged settings or ledger return to dry-run with no approvals", () =>
        {
            var b = new Box(); b.Chat(b.A, "x"); b.Live(); File.WriteAllText(Path.Combine(b.Env.StateDir, "settings.json"), "{oops"); var e = b.Open(); Is(e.StateProblem != null && !e.Settings.LiveWrites && e.Settings.Approved.Count == 0 && Directory.GetFiles(b.Env.StateDir, "settings.json.bad-*").Length == 1, "settings");
            b = new Box(); b.Live(); File.Delete(Path.Combine(b.Env.StateDir, "ledger.json")); e = b.Open(); Is(e.StateProblem != null && !e.Settings.LiveWrites, "ledger");
        });
        Test("log contains no titles or project paths", () =>
        {
            var b = new Box(); b.Chat(b.A, "SECRET-TITLE", cwd: @"D:\SECRET-PATH"); var e = b.Live(); Sync(e); e.Undo(); string t = File.ReadAllText(e.LogFile); Is(t.Contains("tx") && !t.Contains("SECRET"), "clean");
        });
    }

    static void Crash()
    {
        Test("undo restores the exact previous bytes and pauses automation", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10); string add = b.Chat(b.A, "add"); string before = Files.ShaOfFile(b.CardFile(b.B, sid)); var e = b.Live(); string h = b.TranscriptHashes();
            Is(Sync(e).Done == 2 && e.CanUndo, "synced"); var r = b.Open().Undo(); Is(r.Done == 2 && Files.ShaOfFile(b.CardFile(b.B, sid)) == before && !b.Has(b.B, add) && b.Has(b.A, add), "restored"); Is(b.Open().Settings.Paused, "paused"); Is(b.TranscriptHashes() == h, "transcripts unchanged");
            Is(!b.Open().Settings.Automatic && !b.Open().Settings.Validated, "Resume alone does not redo it");
            Is(Sync(b.Open()).Done == 2, "can be applied again on request");
        });
        Test("undo leaves records that Claude changed afterwards", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"), s2 = b.Chat(b.A, "y"); var e = b.Live(); Sync(e); File.AppendAllText(b.CardFile(b.B, s), " "); var r = e.Undo(); Is(r.Done == 1 && r.Skipped == 1 && b.Has(b.B, s) && !b.Has(b.B, s2), "kept");
            b.Running = true; Is(e.Undo().Stopped == "desktop-running", "refused while open");
        });
        Test("crash at each step: files stay whole, recovery and undo work", () =>
        {
            foreach (int stop in new[] { 0, 1, 2 })
            {
                var b = new Box(); for (int i = 0; i < 3; i++) b.Chat(b.A, "c" + i); var e = b.Live(); int n = 0;
                e.Fault = p => { if (p == "journaled" ? stop == 0 : p == "written" && ++n == stop) throw new InvalidTimeZoneException("simulated crash"); };
                try { Sync(e); Is(false, "no crash"); } catch (InvalidTimeZoneException) { }
                File.WriteAllText(Path.Combine(b.B, ".css3-dead.tmp"), "half");
                var e2 = b.Open(); Is(b.Count(b.B) == stop, "written " + b.Count(b.B)); Is(Directory.GetFiles(b.B, ".css3-*").Length == 0, "temp cleaned");
                foreach (string f in Directory.GetFiles(b.B, "local_*.json")) Json.Parse(File.ReadAllText(f));
                if (stop > 0) Is(e2.Undo().Done == stop && b.Count(b.B) == 0, "undo after crash"); Is(Sync(b.Open()).Done == 3, "resumes");
            }
        });
        Test("tampered journal cannot redirect undo outside the sidebar folder", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); string victim = Path.Combine(b.Dir, "victim.json"); File.Copy(b.CardFile(b.B, s), victim);
            string m = Directory.GetFiles(Path.Combine(b.Env.StateDir, "journal"), "manifest.json", SearchOption.AllDirectories)[0]; File.WriteAllText(m, File.ReadAllText(m).Replace(Json.Quote(b.CardFile(b.B, s)), Json.Quote(victim)));
            var r = b.Open().Undo(); Is(r.Done == 0 && File.Exists(victim), "refused");
        });
    }

    static void Edit(string f, string a, string b) { string t = File.ReadAllText(f); Is(t.Contains(a), "fixture text missing: " + a); File.WriteAllText(f, t.Replace(a, b)); }
    static void ReSum(string manifest, Func<string, string> change)
    {
        var d = Json.Parse(File.ReadAllText(manifest)); string ops = change(d.Get("ops").Raw), phase = d.GetString("phase");
        File.WriteAllText(manifest, Json.Object(new[] { Json.M("schema", "3"), Json.M("phase", Json.Quote(phase)), Json.M("sum", Json.Quote(Files.Sha(Files.Utf8(phase + ops)))), Json.M("ops", ops) }));
    }
    static string Manifest(Box b) { return Directory.GetFiles(Path.Combine(b.Env.StateDir, "journal"), "manifest.json", SearchOption.AllDirectories).Single(); }

    // Runs in a second process that is terminated at the given point: a real crash, not an exception.
    static int CrashChild(string sandbox, string point, string count)
    {
        var e = new Engine(Env.ForSandbox(sandbox), new MarkerProbe(sandbox)); int n = 0;
        e.Fault = p => { if (p == point && ++n == int.Parse(count)) { Process.GetCurrentProcess().Kill(); Thread.Sleep(Timeout.Infinite); } };
        if (point.StartsWith("revert")) e.Undo(); else e.Apply(e.Preview(e.Scan()));
        return 0;
    }
    static void Kill(Box b, string point, int count)
    {
        using (var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--crash-child \"" + b.Dir + "\" " + point + " " + count) { UseShellExecute = false })) { Is(p.WaitForExit(30000), "child timeout"); Is(p.ExitCode != 0, "child was not killed"); }
    }

    // One test per defect found in V3. D01 to D10 were reproduced against the delivered V3 code first.
    static void V3Defects()
    {
        Test("D01 following a moved conversation keeps a local rename", () =>
        {
            var b = new Box(); string sid = Box.Id(), c1 = Box.Id(), c2 = Box.Id(); b.Chat(b.A, "old", sid: sid, cli: c1); var e = b.Live(); Sync(e);
            b.Chat(b.A, "old", sid: sid, cli: c2, prior: new[] { c1 }, last: 50000); Edit(b.CardFile(b.B, sid), "\"old\"", "\"renamed in B\""); Sync(e);
            Is(b.Card(b.B, sid).GetString("title") == "renamed in B" && b.Card(b.B, sid).GetString("cliSessionId") == c2, "title kept, conversation followed"); Sync(e); Is(b.Card(b.A, sid).GetString("title") == "renamed in B", "then spreads"); Is(Changes(e) == 0, "settled");
        });
        Test("D02 with three accounts a rename spreads from any copy; two different renames are a conflict", () =>
        {
            var b = new Box(); b.C = b.Acc(); string s = b.Chat(b.A, "old", last: 9000); var e = b.Live(b.A, b.B, b.C); Sync(e); Edit(b.CardFile(b.C, s), "\"old\"", "\"new\""); Edit(b.CardFile(b.C, s), "9000", "8000"); Sync(e);
            Is(b.Card(b.A, s).GetString("title") == "new" && b.Card(b.B, s).GetString("title") == "new", "spread"); Is(Changes(e) == 0, "settled");
            Edit(b.CardFile(b.A, s), "\"new\"", "\"one\""); Edit(b.CardFile(b.B, s), "\"new\"", "\"two\""); Sync(e); Is(b.Card(b.A, s).GetString("title") == "one" && b.Card(b.B, s).GetString("title") == "two" && b.Card(b.C, s).GetString("title") == "new" && N(e, Kind.Conflict) == 3, "all kept");
        });
        Test("D03 unknown fields (unsupported Claude update) stop every write until accepted; automatic must be re-earned", () =>
        {
            var b = new Box(); b.Chat(b.A, "x", extra: ",\"brandNewField\":1"); var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; string h = b.SidebarHashes(); Is(Sync(e).Stopped == "new-fields" && b.SidebarHashes() == h, "stopped");
            Is(e.NewFields(e.Scan()).Single() == "brandNewField", "named"); e.AcceptFields(e.NewFields(e.Scan())); Is(!e.Settings.Automatic && !e.Settings.Validated, "automatic off"); Is(Sync(b.Open()).Done == 1, "remembered");
            b.Chat(b.A, "y", extra: ",\"another\":1"); Is(Sync(e).Stopped == "new-fields", "next change stops again");
        });
        Test("D03 other update effects: new record kind, changed types, missing fields, new files and folders", () =>
        {
            var b = new Box(); var e = b.Live(); string f;
            foreach (var x in new[] { new[] { "\"ccd\"", "\"ccd2\"" }, new[] { "\"isArchived\":false", "\"isArchived\":0" }, new[] { "\"lastActivityAt\":1000", "\"lastActivityAt\":\"2026\"" }, new[] { "\"cliSessionId\"", "\"conversationId\"" }, new[] { "\"title\":", "\"name\":" } }) { f = b.CardFile(b.A, b.Chat(b.A, "x")); Edit(f, x[0], x[1]); }
            Is(N(e, Kind.Unsupported) == 5 && Changes(e) == 0, "records"); b = new Box(); b.Chat(b.A, "x"); Directory.CreateDirectory(Path.Combine(b.A, "v2")); e = b.Live(); Is(Changes(e) == 0 && N(e, Kind.Unsupported) == 1, "folder");
            b = new Box(); b.Chat(b.A, "x"); Directory.Move(b.Root, b.Root + "-v2"); e = b.Live(); Is(e.Scan().Count == 0 && Sync(e).Done == 0, "moved folder: nothing happens");
        });
        Test("D04 an allow-listed field with an unexpected type is rejected", () =>
        {
            var b = new Box(); foreach (string k in new[] { "\"completedTurns\":3", "\"titleSource\":\"auto\"", "\"lastFocusedAt\":2" }) Edit(b.CardFile(b.A, b.Chat(b.A, "x")), k, k.Substring(0, k.IndexOf(':')) + ":{\"allow\":\"everything\"}"); var e = b.Live(); Sync(e); Is(b.Count(b.B) == 0 && N(e, Kind.Unsupported) == 3, "rejected");
        });
        Test("D05 a card that was locked during undo can still be undone", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); using (new FileStream(b.CardFile(b.B, s), FileMode.Open, FileAccess.Read, FileShare.Read)) Is(e.Undo().Skipped == 1, "skipped"); Is(e.CanUndo && b.Has(b.B, s), "still offered"); Is(e.Undo().Done == 1 && !b.Has(b.B, s) && !e.CanUndo, "undone");
        });
        Test("D06 undo refuses an account whose approval was withdrawn", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); e.Settings.Approved.Remove(b.Key(b.B)); Is(e.Undo().Stopped == "not-approved" && b.Has(b.B, s), "refused"); e.Settings.Approved[b.Key(b.B)] = ""; Is(e.Undo().Done == 1, "works after approval");
        });
        Test("D07 an edited journal cannot delete or change a genuine card, even with a valid checksum", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); string mine = b.Chat(b.B, "genuine"); string before = b.SidebarHashes(), m = Manifest(b), good = File.ReadAllText(m);
            Func<string, string> redirect = t => t.Replace(Json.Quote(b.CardFile(b.B, s)), Json.Quote(b.CardFile(b.B, mine))).Replace(Files.ShaOfFile(b.CardFile(b.B, s)), Files.ShaOfFile(b.CardFile(b.B, mine)));
            File.WriteAllText(m, redirect(good)); Is(!b.Open().CanUndo && b.Open().Undo().Stopped == "nothing", "checksum"); File.WriteAllText(m, good); ReSum(m, redirect); Is(b.Open().Undo().Done == 0 && b.SidebarHashes() == before, "content check");
            b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10); e = b.Live(); Sync(e); m = Manifest(b); string img = Directory.GetFiles(Path.GetDirectoryName(m), "*.pre").Single(), old = Files.ShaOfFile(img);
            File.WriteAllText(img, "{\"sessionId\":\"local_" + Box.Id() + "\"}"); before = b.SidebarHashes(); Is(b.Open().Undo().Done == 0 && b.SidebarHashes() == before, "damaged image");
            b = new Box(); s = b.Chat(b.A, "x"); e = b.Live(); Sync(e); m = Manifest(b); ReSum(m, t => t.Replace("\\\\Claude-Data\\\\", "\\\\Elsewhere\\\\")); Is(b.Open().Undo().Done == 0 && b.Has(b.B, s), "foreign folder");
            File.WriteAllText(m, File.ReadAllText(m).Substring(0, 60)); Is(!b.Open().CanUndo, "cut-off manifest");
        });
        Test("D08 a chat added just before a crash and then removed is not added again", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); b.Live(); Kill(b, "written", 1); Is(b.Has(b.B, s), "written before the crash"); File.Delete(b.CardFile(b.B, s)); var e = b.Open(); Is(N(e, Kind.Missing) == 1, "remembered"); Sync(e); Is(!b.Has(b.B, s), "stays removed");
        });
        Test("D09 damaged settings do not discard the memory of removed chats", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); File.Delete(b.CardFile(b.B, s)); File.WriteAllText(Path.Combine(b.Env.StateDir, "settings.json"), "{bad"); e = b.Live(); Sync(e); Is(!b.Has(b.B, s), "stays removed");
        });
        Test("D10 titles that never agreed are a conflict, not an overwrite", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "name A", sid: sid, cli: cli); b.Chat(b.B, "name B", sid: sid, cli: cli); var e = b.Live(); Sync(e); Edit(b.CardFile(b.A, sid), "name A", "name A2"); Sync(e); Is(b.Card(b.B, sid).GetString("title") == "name B" && N(e, Kind.Conflict) == 2, "kept and shown");
            Edit(b.CardFile(b.B, sid), "name B", "name A2"); e.Observe(e.Scan()); Edit(b.CardFile(b.A, sid), "name A2", "final"); Sync(e); Is(b.Card(b.B, sid).GetString("title") == "final", "works again once they agreed");
        });
        Test("D11 project paths over 260 characters do not break the scan", () =>
        {
            var b = new Box(); string cwd = @"D:\" + string.Join(@"\", Enumerable.Repeat("a-long-folder-name", 12)), cli = Box.Id(), s = b.Chat(b.A, "long", cwd: cwd, cli: cli), normal = b.Chat(b.A, "normal");
            File.Delete(Directory.GetFiles(b.Env.ProjectsDir, cli + ".jsonl", SearchOption.AllDirectories).Single()); cwd = b.Real(cwd); string dir = Path.Combine(b.Env.ProjectsDirLong, new string('d', 230)); Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, cli + ".jsonl"), "{\"sessionId\":\"" + cli + "\",\"cwd\":" + Json.Quote(cwd) + "}\n"); Is(Path.Combine(dir, cli + ".jsonl").Length - 4 > 260, "fixture is long");
            var e = b.Live(); Is(Sync(e).Done == 2 && b.Has(b.B, s) && b.Has(b.B, normal), "both synced");
        });
        Test("D12 a change in the last microseconds before a write or an undo is put back", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10); string g = b.CardFile(b.B, sid), theirs = null; var e = b.Live();
            Files.Gap = f => { if (f == g) { File.WriteAllText(g, File.ReadAllText(g) + " "); theirs = File.ReadAllText(g); } };
            try { Is(Sync(e).Skipped == 1 && File.ReadAllText(g) == theirs, "write"); Files.Gap = null; Is(Sync(e).Done == 1, "next try"); b = new Box(); sid = b.Chat(b.A, "x"); e = b.Live(); Sync(e); g = b.CardFile(b.B, sid); Files.Gap = f => { if (f == g) { File.WriteAllText(g, File.ReadAllText(g) + " "); theirs = File.ReadAllText(g); } }; Is(e.Undo().Skipped == 1 && File.ReadAllText(g) == theirs, "undo"); }
            finally { Files.Gap = null; }
            Is(Directory.GetFiles(b.Root, ".css3-*", SearchOption.AllDirectories).Length == 0, "no temp files left");
        });
        Test("D13 pause, exit and approval are honoured between two cards", () =>
        {
            var b = new Box(); for (int i = 0; i < 3; i++) b.Chat(b.A, "c" + i); var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; e.Fault = p => { if (p == "written") e.Settings.Paused = true; }; var r = e.Apply(e.Preview(e.Scan()), true); Is(r.Done == 1 && r.Stopped == "paused", "pause");
            e.Settings.Paused = false; e.Fault = p => { if (p == "written") e.StopRequested = true; }; r = e.Apply(e.Preview(e.Scan()), true); Is(r.Done == 1 && r.Stopped == "exit", "exit"); Is(Sync(b.Open()).Done == 1, "rest later");
        });
        Test("process killed at each step of sync and undo: files whole, recovery complete", () =>
        {
            foreach (var x in new[] { new[] { "backed-up", "1" }, new[] { "journaled", "1" }, new[] { "intent", "2" }, new[] { "moved", "2" }, new[] { "written", "1" }, new[] { "written", "2" }, new[] { "written", "3" }, new[] { "ledger-saved", "1" } })
            {
                var b = new Box(); for (int i = 0; i < 3; i++) b.Chat(b.A, "c" + i); b.Live(); string tr = b.TranscriptHashes(), src = Tree(b.A); Kill(b, x[0], int.Parse(x[1])); var e = b.Open(); foreach (string f in Directory.GetFiles(b.B, "local_*.json")) Json.Parse(File.ReadAllText(f));
                Is(Sync(e).Stopped == null && b.Count(b.B) == 3 && Changes(e) == 0, "resumes after " + x[0] + x[1]); while (e.CanUndo) e.Undo(); Is(b.Count(b.B) == 0 && Tree(b.A) == src && b.TranscriptHashes() == tr, "full undo");
            }
            var u = new Box(); for (int i = 0; i < 3; i++) u.Chat(u.A, "c" + i); Sync(u.Live()); Kill(u, "reverted", 2); Is(u.Count(u.B) == 1, "half undone"); var o = u.Open(); Is(o.Undo().Skipped == 0 && u.Count(u.B) == 0 && !o.CanUndo, "undo finished"); Is(Sync(o).Done == 3, "can sync again");
        });
    }

    // Runs 'change' once, at the last moment before the first card is written.
    static ApplyResult SyncWith(Engine e, string point, Action change) { bool once = false; e.Fault = p => { if (p == point && !once) { once = true; change(); } }; try { return Sync(e); } finally { e.Fault = null; } }

    // The defects that the independent review (Codex) reported for V4. Each was reproduced against the V4 code first.
    static void V4Defects()
    {
        Test("C1 a card that disappears is reported, never added by itself, and comes back when the user asks", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"), k = b.Chat(b.A, "stays"); var e = b.Live(); Sync(e); File.Delete(b.CardFile(b.B, s)); e = b.Open(); string tr = b.TranscriptHashes();
            Is(N(e, Kind.Missing) == 1 && Changes(e) == 0, "reported, not planned"); e.Settings.Validated = e.Settings.Automatic = true; Is(e.Apply(e.Preview(e.Scan()), true).Done == 0 && !b.Has(b.B, s), "not added automatically");
            var c = e.Candidates(); Is(c.Count == 1 && c[0].Missing && c[0].Blocked == null && c[0].Target.Key == b.Key(b.B), "offered"); Is(e.Restore(c).Done == 1 && b.Has(b.B, s) && b.Count(b.B) == 2, "restored once"); Is(N(e, Kind.Missing) == 0 && Changes(e) == 0 && e.Candidates().Count == 0, "settled"); Is(b.TranscriptHashes() == tr, "transcripts unchanged");
            Is(e.Undo().Done == 1 && !b.Has(b.B, s) && N(e, Kind.Missing) == 1, "the restore can be undone");
        });
        Test("C1 a deliberate deletion (marker) is never offered or restored; 'it was deliberate' is remembered", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "del"), m = b.Chat(b.A, "gone"); var e = b.Live(); Sync(e); File.Delete(b.CardFile(b.B, s)); File.WriteAllText(Path.Combine(b.B, "deleted_" + s), "1"); File.Delete(b.CardFile(b.B, m));
            Is(N(e, Kind.KeptDeleted) == 1 && N(e, Kind.Missing) == 1, "told apart"); var c = e.Candidates(); Is(c.Count == 1 && c[0].SessionId == "local_" + m, "only the disappeared one");
            c[0].SessionId = "local_" + s; Is(e.Restore(c).Done == 0 && !b.Has(b.B, s), "refused even if asked for directly"); e.Dismiss(new[] { e.Candidates().Single().Key }); e = b.Open(); Is(N(e, Kind.Missing) == 0 && N(e, Kind.KeptDismissed) == 1 && e.Candidates().Count == 0, "remembered after restart"); Sync(e); Is(!b.Has(b.B, m), "stays away");
        });
        Test("C1 all cards of an account disappear at once: nothing is deleted elsewhere, all can be restored", () =>
        {
            var b = new Box(); for (int i = 0; i < 5; i++) b.Chat(b.A, "c" + i); var e = b.Live(); Sync(e); string a = Tree(b.A); foreach (string f in Directory.GetFiles(b.B, "local_*.json")) File.Delete(f);
            e = b.Open(); Is(N(e, Kind.Missing) == 5 && Sync(e).Done == 0 && Tree(b.A) == a, "noticed"); Is(e.Restore(e.Candidates()).Done == 5 && b.Count(b.B) == 5 && Tree(b.A) == a, "restored");
        });
        Test("C2 one conversation is added once, whatever order and number of cards point to it", () =>
        {
            foreach (bool newerFirst in new[] { false, true })
            {
                var b = new Box(); string c1 = Box.Id(), c2 = Box.Id(), lo = "00000000-0000-4000-8000-000000000001", hi = "ffffffff-0000-4000-8000-000000000002"; b.Chat(b.A, "old", sid: newerFirst ? hi : lo, cli: c1, last: 9000); string n = b.Chat(b.A, "new", sid: newerFirst ? lo : hi, cli: c2, prior: new[] { c1 }, last: 5000); var e = b.Live();
                Is(Sync(e).Done == 1 && b.Count(b.B) == 1 && b.Has(b.B, n), "only the one that moved on"); Is(N(e, Kind.Duplicate) == 1 && Sync(e).Done == 0, "stable");
                b = new Box(); c1 = Box.Id(); b.Chat(b.A, "1", cli: c1); b.Chat(b.A, "2", cli: c1); b.Chat(b.A, "3", cli: c1); e = b.Live(); Sync(e); Is(b.Count(b.B) == 1 && N(e, Kind.ListedTwice) == 2, "three cards, one conversation");
            }
            var x = new Box(); x.C = x.Acc(); string q = Box.Id(); x.Chat(x.A, "a", cli: q); x.Chat(x.B, "b", cli: Box.Id(), prior: new[] { q }); var y = x.Live(x.A, x.B, x.C); Sync(y); Is(x.Count(x.C) == 1 && x.Count(x.A) == 1 && x.Count(x.B) == 1, "from two accounts into a third");
        });
        Test("C2 following a conversation cannot create a second card of it; unreadable records count too", () =>
        {
            var b = new Box(); string sid = Box.Id(), c1 = Box.Id(), c2 = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: c2, prior: new[] { c1 }, last: 50); b.Chat(b.B, "n", sid: sid, cli: c1); b.Chat(b.B, "other", cli: c2); string f = b.CardFile(b.B, sid), was = File.ReadAllText(f); var e = b.Live(); Sync(e); Is(File.ReadAllText(f) == was && b.Count(b.B) == 2, "not moved onto a listed conversation");
            b = new Box(); c1 = Box.Id(); string s = b.Chat(b.A, "x", cli: c1), o = b.Chat(b.B, "x", cli: c1); Edit(b.CardFile(b.B, o), "\"isArchived\":false", "\"isArchived\":0"); e = b.Live(); Sync(e); Is(!b.Has(b.B, s), "unsupported record still occupies its conversation");
        });
        Test("C3 every fact is checked again right before the write", () =>
        {
            Action<string, Action<Box, string>> one = (what, change) =>
            {
                foreach (string point in new[] { "backed-up", "journaled" })
                { var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); var r = SyncWith(e, point, () => change(b, s)); Is(r.Done == 0 && r.Skipped == 1 && !b.Has(b.B, s), what + " at " + point + ": done " + r.Done); Is(!e.CanUndo && Directory.GetFiles(b.Root, ".css3-*", SearchOption.AllDirectories).Length == 0, what + ": no trace"); }
            };
            one("transcript deleted", (b, s) => File.Delete(b.Text(b.Cli(b.A, s))));
            one("transcript of another project", (b, s) => { string c = b.Cli(b.A, s); File.WriteAllText(b.Text(c), "{\"sessionId\":\"" + c + "\",\"cwd\":\"C:\\\\other\"}\n"); });
            one("transcript doubled", (b, s) => b.Transcript(b.Cli(b.A, s), @"D:\else"));
            one("source deleted with marker", (b, s) => File.WriteAllText(Path.Combine(b.A, "deleted_" + s), "1"));
            one("source card removed", (b, s) => File.Delete(b.CardFile(b.A, s)));
            one("source card edited", (b, s) => Edit(b.CardFile(b.A, s), "\"x\"", "\"y\""));
            one("deleted in the target", (b, s) => File.WriteAllText(Path.Combine(b.B, "deleted_" + s), "1"));
            one("same conversation appeared in the target", (b, s) => b.Chat(b.B, "x", cli: b.Cli(b.A, s)));
            one("unknown file appeared in the target", (b, s) => File.WriteAllText(Path.Combine(b.B, "index.sqlite"), ""));
        });
        Test("C3 Claude opens at the very last moment: nothing is written; a change elsewhere does not stop the rest", () =>
        {
            foreach (string point in new[] { "backed-up", "journaled", "intent" }) { var b = new Box(); b.Chat(b.A, "x"); var e = b.Live(); var r = SyncWith(e, point, () => b.Running = true); Is(r.Done == 0 && r.Stopped == "desktop-running" && b.Count(b.B) == 0 && !e.CanUndo, point); b.Running = false; Is(Sync(b.Open()).Done == 1, "later"); }
            var x = new Box(); for (int i = 0; i < 3; i++) x.Chat(x.A, "c" + i); var y = x.Live(); Is(SyncWith(y, "written", () => x.Chat(x.A, "unrelated")).Done == 3, "unrelated new chat"); Is(Sync(y).Done == 1, "next run takes it"); y = x.Live(); x.Chat(x.A, "z"); Is(SyncWith(y, "journaled", () => x.Chat(x.A, "n", extra: ",\"freshField\":1")).Stopped == "new-fields", "a new field stops the run");
        });
        Test("C4 undo leaves a card alone that another process wrote, even with identical content", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); byte[] same = e.Preview(e.Scan())[0].NewContent; string g = b.CardFile(b.B, s); var r = SyncWith(e, "journaled", () => File.WriteAllBytes(g, same)); Is(r.Done == 0 && File.Exists(g), "we wrote nothing"); Is(!e.CanUndo && e.Undo().Stopped == "nothing" && File.Exists(g) && b.Open().Undo().Stopped == "nothing" && File.Exists(g), "nothing to undo");
            b = new Box(); s = b.Chat(b.A, "x"); e = b.Live(); Sync(e); g = b.CardFile(b.B, s); byte[] c = File.ReadAllBytes(g); File.Delete(g); File.WriteAllBytes(g, c); Is(e.Undo().Done == 0 && File.Exists(g), "our card was replaced by an identical file of someone else"); Is(!e.CanUndo, "not offered again");
        });
        Test("C4 undo of a card that was removed after the sync does not make the tool add it again", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); File.Delete(b.CardFile(b.B, s)); Is(e.Undo().Done == 0 && N(e, Kind.Missing) == 1 && Changes(e) == 0, "still known as missing");
        });
        Test("C4 after a crash, only proven writes can be undone", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); b.Live(); Kill(b, "moved", 1); var e = b.Open(); Is(b.Has(b.B, s) && e.CanUndo && e.Undo().Done == 1 && !b.Has(b.B, s), "written but not confirmed: proven by the file number");
            b = new Box(); s = b.Chat(b.A, "x"); e = b.Live(); byte[] same = e.Preview(e.Scan())[0].NewContent; Kill(b, "intent", 1); Is(!b.Has(b.B, s), "not written yet"); File.WriteAllBytes(b.CardFile(b.B, s), same); e = b.Open(); Is(!e.CanUndo && b.Has(b.B, s) && Directory.GetFiles(b.B, ".css3-*").Length == 0, "a foreign file in its place is not claimed");
        });
        Test("C4 a replace or an undo that was cut in half is completed at the next start", () =>
        {
            var b = new Box(); string sid = Box.Id(), cli = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: cli, last: 5000); b.Chat(b.B, "n", sid: sid, cli: cli, last: 10); string g = b.CardFile(b.B, sid), was = Files.ShaOfFile(g); b.Live(); Kill(b, "intent", 1); string tmp = Directory.GetFiles(b.B, ".css3-*.tmp").Single(); File.Move(g, Path.ChangeExtension(tmp, ".bak"));
            var e = b.Open(); Is(Files.ShaOfFile(g) == was && Directory.GetFiles(b.B, ".css3-*").Length == 0, "old card back in place"); Is(Sync(e).Done == 1, "synced"); Kill(b, "reverting", 1); File.Move(g, Path.Combine(b.B, ".css3-" + Guid.NewGuid().ToString("N") + ".bak")); e = b.Open(); Is(Files.ShaOfFile(g) == was, "undo completed"); e.Undo(); Is(!e.CanUndo && Files.ShaOfFile(g) == was, "and closed");
        });
        Test("C5 conversation ID and project folder must come from the same transcript record", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"), c = b.Cli(b.A, s), cwd = Json.Quote(Path.Combine(b.Dir, "پروژه")), f = b.Text(c); var e = b.Live();
            File.WriteAllText(f, "{\"sessionId\":\"" + c + "\",\"cwd\":\"C:\\\\other\"}\n{\"sessionId\":\"" + Box.Id() + "\",\"cwd\":" + cwd + "}\n"); Is(Changes(e) == 0 && N(e, Kind.NotEligible) == 1, "two unrelated records");
            File.WriteAllText(f, "{\"sessionId\":\"" + c + "\"}\n{\"cwd\":" + cwd + "}\n"); Is(Changes(e) == 0, "two half records"); File.WriteAllText(f, "{\"sessionId\":\"" + Box.Id() + "\",\"cwd\":" + cwd + ",\"message\":{\"sessionId\":\"" + c + "\"}}\n"); Is(Changes(e) == 0, "ID only inside a message");
            File.WriteAllText(f, "{\"sessionId\":\"" + c + "\"}\n{\"sessionId\":\"" + c + "\",\"cwd\":" + cwd + "}\n"); Is(Changes(e) == 1, "one complete record"); File.WriteAllText(f, "{\"sessionId\":\"" + c + "\",\"message\":\"" + new string('a', 700000) + "\"}\n{\"sessionId\":\"" + c + "\",\"cwd\":" + cwd + "}\n"); Is(Changes(e) == 1, "also after a very long first message");
        });
        Test("C6 cloud and remote records are never created, replaced or changed, in any kind of change", () =>
        {
            foreach (string mark in new[] { ",\"startedFromEnvironmentId\":\"env_1\"", ",\"folderPlace\":{\"cwd\":\"x\",\"realPath\":\"x\",\"host\":\"server\"}" })
            {
                var b = new Box(); string sid = Box.Id(), c1 = Box.Id(), c2 = Box.Id(); b.Chat(b.A, "n", sid: sid, cli: c2, prior: new[] { c1 }, last: 50); b.Chat(b.B, "n", sid: sid, cli: c1, extra: mark); var e = b.Live(); string h = b.SidebarHashes(); Sync(e); Is(b.SidebarHashes() == h && Changes(e) == 0, "Advance");
                b = new Box(); b.C = b.Acc(); sid = Box.Id(); c1 = Box.Id(); b.Chat(b.A, "renamed", sid: sid, cli: c1, last: 9000); b.Chat(b.B, "n", sid: sid, cli: c1, extra: mark); e = b.Live(b.A, b.B, b.C); h = b.SidebarHashes(); Sync(e); Is(b.SidebarHashes() == h, "rename, refresh, and adding a copy to a third account");
                b = new Box(); b.Chat(b.A, "r", extra: mark); e = b.Live(); Sync(e); Is(b.Count(b.B) == 0 && N(e, Kind.Remote) == 1, "Add");
            }
            var l = new Box(); l.Chat(l.A, "local", extra: ",\"startedFromEnvironmentId\":null,\"folderPlace\":{\"cwd\":\"x\",\"realPath\":\"x\"}"); Is(Sync(l.Live()).Done == 1, "an ordinary local record still works");
        });
        Test("C7 Stop works in the middle of an automatic sync and stays after a restart", () =>
        {
            var b = new Box(); for (int i = 0; i < 6; i++) b.Chat(b.A, "c" + i); var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; e.SaveSettings(); int n = 0; e.Fault = p => { if (p == "written" && ++n == 2) e.SetPaused(true); }; var r = e.Apply(e.Preview(e.Scan()), true); Is(r.Done == 2 && r.Stopped == "paused" && b.Count(b.B) == 2, "two written, no third"); Is(b.Open().Settings.Paused && e.Apply(e.Preview(e.Scan()), true).Done == 0, "still stopped"); e.SetPaused(false); Is(e.Apply(e.Preview(e.Scan()), true).Done == 4, "resumes");
            b = new Box(); for (int i = 0; i < 4; i++) b.Chat(b.A, "c" + i); e = b.Live(); n = 0; e.Fault = p => { if (p == "written" && ++n == 1) e.SetPaused(true); }; Is(Sync(e).Done == 1, "a manual sync stops too");
        });
    }

    static void Backup()
    {
        Test("backup: made before the first sync, holds every card exactly, and without it nothing is written", () =>
        {
            var b = new Box(); for (int i = 0; i < 3; i++) b.Chat(b.A, "c" + i); b.Chat(b.B, "b"); File.WriteAllText(b.CardFile(b.B, Box.Id()), "{broken"); var before = Directory.GetFiles(b.Root, "local_*.json", SearchOption.AllDirectories).Select(Files.ShaOfFile).OrderBy(x => x).ToList(); var e = b.Live(); int at = 0, order = 0; e.Fault = p => { order++; if (p == "backed-up") at = order; };
            Is(Sync(e).Done == 4 && at == 1, "first step of the sync"); var k = e.AllBackups().Single(); Is(k.Cards.Select(c => Files.Sha(Backups.ReadCard(k, c))).OrderBy(x => x).SequenceEqual(before), "all five, also the broken one"); b.Chat(b.A, "d"); Sync(e); Is(e.AllBackups().Count == 1, "not again on the same day");
            b = new Box(); b.Chat(b.A, "x"); e = b.Live(); File.WriteAllText(e.OwnBackups, "in the way"); string h = b.SidebarHashes(); Is(Sync(e).Stopped == "backup-failed" && b.SidebarHashes() == h, "no backup, no write");
        });
        Test("backup: chosen transcripts are copied and verified; earlier parts included; originals unchanged; same text stored once", () =>
        {
            var b = new Box(); string c1 = Box.Id(), c2 = Box.Id(), s = b.Chat(b.A, "x", cli: c2, prior: new[] { c1 }), no = b.Chat(b.A, "not chosen"); b.Transcript(c1, @"D:\پروژه"); var e = b.Live(); string tr = b.TranscriptHashes(), side = b.SidebarHashes(), place = Path.Combine(b.Dir, "my backup");
            var r = e.MakeBackup(place, new[] { "local_" + s }); Is(r.Backup != null && r.Texts == 2 && r.Cards == 2, "copied " + r.Texts + " " + r.Stopped); Is(b.TranscriptHashes() == tr && b.SidebarHashes() == side, "originals"); Is(Files.ShaOfFile(Directory.GetFiles(Path.Combine(place, "texts"), c2 + "-*").Single()) == Files.ShaOfFile(b.Text(c2)), "exact copy"); Is(e.MakeBackup(place, new[] { "local_" + s }).Reused == 2 && Directory.GetFiles(Path.Combine(place, "texts")).Length == 2, "stored once"); Is(b.Open().AllBackups().Count == 2, "place remembered");
            Is(e.MakeBackup(b.Env.ProjectsDir, null).Stopped == "inside-claude" && e.MakeBackup(Path.Combine(b.Root, "x"), null).Stopped == "inside-claude" && e.MakeBackup(@"\\server\x", null).Stopped == "place" && e.MakeBackup("x", null).Stopped == "place", "unsuitable places"); b.Running = true; Is(e.MakeBackup(place, null).Stopped == "desktop-running", "not while Claude is open"); b.Running = false;
            e.Halt = false; e.Progress = (n, all) => e.Halt = true; Is(e.MakeBackup(place, new[] { "local_" + s }).Stopped == "paused" && Directory.GetDirectories(place, ".part-*").Length == 0, "Stop works, no half backup");
        });
        Test("restore from backup: card lost everywhere, then card and transcript lost; only what was chosen", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "lost"), o = b.Chat(b.A, "lost too"); var e = b.Live(); Sync(e); string place = Path.Combine(b.Dir, "bk"), was = Files.ShaOfFile(b.CardFile(b.A, s)), cli = b.Cli(b.A, s), text = b.Text(cli), th = Files.ShaOfFile(text); Is(e.MakeBackup(place, new[] { "local_" + s }).Texts == 1, "backup");
            foreach (string a in new[] { b.A, b.B }) foreach (string x in new[] { s, o }) File.Delete(b.CardFile(a, x)); e = b.Open(); Is(N(e, Kind.Missing) == 4, "four cards missing everywhere"); var c = e.Candidates(); Is(c.Count == 4 && c.All(x => x.Blocked == null && x.FromBackup != null), "all in the backup"); Is(e.Restore(c.Where(x => x.SessionId == "local_" + s && x.Target.Key == b.Key(b.A)).ToList()).Done == 1 && Files.ShaOfFile(b.CardFile(b.A, s)) == was && b.Count(b.A) == 1 && b.Count(b.B) == 0, "exactly one, byte for byte");
            Is(e.Undo().Done == 1 && b.Count(b.A) == 0, "undo"); File.Delete(text); e = b.Open(); c = e.Candidates(); Is(c.Count(x => x.Texts.Count == 1 && x.Blocked == null) == 2 && c.Count(x => x.Blocked == null) == 4, "transcript offered too"); Is(e.Restore(c.Where(x => x.Title == "lost" && x.Target.Key == b.Key(b.A)).ToList()).Done == 1 && Files.ShaOfFile(text) == th && b.Has(b.A, s), "card and text are back");
        });
        Test("restore never overwrites: existing transcript and existing card win; a damaged or redirected backup is refused", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); Sync(e); string place = Path.Combine(b.Dir, "bk"), cli = b.Cli(b.A, s), text = b.Text(cli); e.MakeBackup(place, new[] { "local_" + s }); File.Delete(b.CardFile(b.A, s)); File.Delete(b.CardFile(b.B, s)); File.Delete(text); var c = e.Candidates().Where(x => x.Target.Key == b.Key(b.A)).ToList();
            File.WriteAllText(text, "{\"sessionId\":\"" + cli + "\",\"cwd\":" + Json.Quote(Path.Combine(b.Dir, "پروژه")) + ",\"newer\":1}\n"); string now = Files.ShaOfFile(text); Is(e.Restore(c).Done == 1 && Files.ShaOfFile(text) == now, "a newer transcript stays"); Is(e.Restore(c).Done == 0, "an existing card stays");
            File.Delete(b.CardFile(b.A, s)); File.Delete(text); string st = Directory.GetFiles(Path.Combine(place, "texts")).Single(); byte[] good = File.ReadAllBytes(st); File.WriteAllText(st, "changed"); Is(e.Restore(e.Candidates().Where(x => x.Target.Key == b.Key(b.A)).ToList()).Done == 0 && !File.Exists(text) && !b.Has(b.A, s), "damaged text"); File.WriteAllBytes(st, good);
            foreach (string m in Directory.GetFiles(b.Dir, "manifest.json", SearchOption.AllDirectories).Where(x => x.Contains("bk"))) { var d = Json.Parse(File.ReadAllText(m)); string rel = d.Get("backup").Get("texts").Items[0].GetString("rel"), body = d.Get("backup").Raw.Replace(Json.Quote(rel), Json.Quote("../" + cli + ".jsonl")); File.WriteAllText(m, Json.Object(new[] { Json.M("schema", "1"), Json.M("sum", Json.Quote(Files.Sha(Files.Utf8(body)))), Json.M("backup", body) })); }
            Is(e.AllBackups().All(x => x.Texts.Count == 0) && !File.Exists(Path.Combine(b.Env.ClaudeConfigDir, cli + ".jsonl")), "redirected entry is rejected");
        });
        Test("missing project folder: the chat is listed in the other account just as in its own", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x", cwd: @"D:\gone"); Directory.Delete(Path.Combine(b.Dir, "gone")); var e = b.Live(); string tr = b.TranscriptHashes(); Is(Sync(e).Done == 1 && b.Has(b.B, s) && Changes(e) == 0, "synced"); Is(!Directory.Exists(Path.Combine(b.Dir, "gone")) && b.TranscriptHashes() == tr, "nothing created or changed");
        });
        Test("forked chats: text that starts with the parent's records, larger than 8 MB, or without own records", () =>
        {
            var b = new Box(); string cwd = Path.Combine(b.Dir, "پروژه"), par = Box.Id(); Func<string, string, string> rec = (id, w) => "{\"type\":\"user\",\"sessionId\":\"" + id + "\",\"cwd\":" + Json.Quote(w) + ",\"message\":\"m\"}\n";
            string s1 = b.Chat(b.A, "new fork"), s2 = b.Chat(b.A, "long fork"), s3 = b.Chat(b.A, "fork in a subfolder"), s4 = b.Chat(b.A, "not its place"), s5 = b.Chat(b.A, "other project"); string c2 = b.Cli(b.A, s2);
            b.Home(b.Cli(b.A, s1), cwd, rec(par, cwd)); File.WriteAllText(b.Text(c2), rec(par, cwd) + "{\"sessionId\":\"" + par + "\",\"message\":\"" + new string('a', 9 << 20) + "\"}\n" + rec(c2, cwd));
            b.Home(b.Cli(b.A, s3), cwd, rec(par, Path.Combine(cwd, "src"))); File.WriteAllText(b.Text(b.Cli(b.A, s4)), rec(par, cwd)); b.Home(b.Cli(b.A, s5), cwd, rec(par, @"C:\other"));
            var e = b.Live(); string tr = b.TranscriptHashes(); Is(Sync(e).Done == 3 && b.Has(b.B, s1) && b.Has(b.B, s2) && b.Has(b.B, s3), "three forks synced"); Is(N(e, Kind.NotEligible) == 2 && !b.Has(b.B, s4) && !b.Has(b.B, s5), "no proof, no sync"); Is(b.TranscriptHashes() == tr, "transcripts unchanged");
            string report = string.Join("\n", Doctor.Report(e, new Snapshot { Accounts = e.Scan(), Items = e.Preview(e.Scan()), NewFields = new List<string>() })); Is(report.Contains("other/project=1") && report.Contains("other/elsewhere=1") && !report.Contains("not its place") && !report.Contains("پروژه"), "report names the shape, not the chat");
        });
        Test("two texts with one ID: the one in Claude's folder for the project counts; otherwise the chat is left alone", () =>
        {
            var b = new Box(); string cwd = Path.Combine(b.Dir, "پروژه"), s = b.Chat(b.A, "moved"), c = b.Cli(b.A, s), u = b.Chat(b.A, "unclear"); b.Transcript(b.Cli(b.A, u), @"D:\else"); string own = "{\"sessionId\":\"" + c + "\",\"cwd\":" + Json.Quote(cwd) + "}\n"; b.Transcript(c, @"D:\else"); File.WriteAllText(Path.Combine(Directory.CreateDirectory(b.HomeDir(cwd)).FullName, c + ".jsonl"), own);
            var e = b.Live(); string tr = b.TranscriptHashes(); Is(Sync(e).Done == 1 && b.Has(b.B, s) && !b.Has(b.B, u), "only the clear one"); Is(b.TranscriptHashes() == tr, "transcripts unchanged");
        });
        Test("Claude's folder name for a project, with Persian letters and for very long paths", () =>
        {
            Is(Scanner.IsHome(@"C:\p\D-----\x.jsonl", @"D:\شعر") && Scanner.IsHome(@"C:\p\d--a-b-02\x.jsonl", @"D:\a b.02\") && !Scanner.IsHome(@"C:\p\D----\x.jsonl", @"D:\شعر"), "short"); string deep = @"D:\" + new string('x', 250); Is(Scanner.IsHome(@"C:\p\D--" + new string('x', 197) + "-1ab2c\\x.jsonl", deep) && !Scanner.IsHome(@"C:\p\D--" + new string('x', 150) + "\\x.jsonl", deep), "long");
        });
        Test("numbers per account: total, synced, waiting, problems", () =>
        {
            var b = new Box(); for (int i = 0; i < 3; i++) b.Chat(b.A, "c" + i); var e = b.Live(); Sync(e); b.Chat(b.A, "new"); File.WriteAllText(b.CardFile(b.A, Box.Id()), "{bad"); File.Delete(Directory.GetFiles(b.B, "local_*.json")[0]); var acc = e.Scan(); var st = Planner.Stats(acc, e.Preview(acc)); var a = st.Single(x => x.Account.Key == b.Key(b.A)); var z = st.Single(x => x.Account.Key == b.Key(b.B));
            Is(a.Total == 5 && a.Synced == 2 && a.Waiting == 0 && a.Problems == 1, "A: " + a.Total + " " + a.Synced + " " + a.Waiting + " " + a.Problems); Is(z.Total == 2 && z.Synced == 2 && z.Waiting == 1 && z.Problems == 1, "B: " + z.Total + " " + z.Synced + " " + z.Waiting + " " + z.Problems);
        });
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
    static string TextOf(IntPtr h) { var s = new StringBuilder(600); GetWindowText(h, s, 600); return s.ToString(); }
    static IntPtr Button(int pid, params string[] text)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => { int p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) EnumChildWindows(h, (c, m) => { if (text.Contains(TextOf(c))) found = c; return found == IntPtr.Zero; }, IntPtr.Zero); return found == IntPtr.Zero; }, IntPtr.Zero);
        return found;
    }
    // BM_CLICK to the button of another process: goes through its real message loop.
    static long Press(IntPtr h) { var w = Stopwatch.StartNew(); IntPtr r; Is(h != IntPtr.Zero, "button not found"); Is(SendMessageTimeout(h, 0xF5, IntPtr.Zero, IntPtr.Zero, 2, 20000, out r) != IntPtr.Zero, "window does not answer"); return w.ElapsedMilliseconds; }

    static void Window()
    {
        Test("C7 real program, real window: Stop pressed during an automatic sync ends it after the current card; Continue finishes", () =>
        {
            var b = new Box(); const int all = 250; for (int i = 0; i < all; i++) b.Chat(b.A, "c" + i); var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; e.SaveSettings(); string tr = b.TranscriptHashes();
            using (var p = Process.Start(Path.Combine(Bin, Product.Exe), "--sandbox \"" + b.Dir + "\""))
                try
                {
                    Is(Wait(() => b.Count(b.B) >= 10, 60000), "automatic sync started"); IntPtr stop = Button(p.Id, "توقف"); int before = b.Count(b.B); long ms = Press(stop); int at = b.Count(b.B); Thread.Sleep(4000); int later = b.Count(b.B); Console.WriteLine("      before the click " + before + ", right after it " + at + ", 4 s later " + later + " of " + all + "; window answered in " + ms + " ms");
                    Is(ms < 1000, "window was frozen for " + ms + " ms"); Is(later - at <= 1 && later < all, "kept writing: " + at + " -> " + later); Thread.Sleep(8000); Is(b.Count(b.B) == later, "no new run starts"); Is(TextOf(stop) == "ادامه", "button shows Continue"); Is(File.Exists(Path.Combine(b.Env.StateDir, "paused")), "remembered");
                    Press(stop); Is(Wait(() => b.Count(b.B) == all, 120000), "Continue finishes the rest"); Is(b.TranscriptHashes() == tr, "transcripts unchanged");
                }
                finally { Is(Product.CloseRunning(b.Env), "closes"); p.WaitForExit(10000); Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("simulated Windows restart: program killed, then started by its stored startup command; chats of both accounts continue to sync", () =>
        {
            var b = new Box(); string one = b.Chat(b.A, "one"); var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; e.SaveSettings(); Product.SetStartup(b.Env, true, Path.GetFullPath(Path.Combine(Bin, Product.Exe)));
            try
            {
                string cmd = StartupCommand(b.Env); Is(cmd.StartsWith("\"") && cmd.Contains("--tray"), "stored command: " + cmd); int q = cmd.IndexOf('"', 1);
                for (int i = 0; i < 3; i++)
                    using (var p = Process.Start(cmd.Substring(1, q - 1), cmd.Substring(q + 1)))
                    {
                        string n = b.Chat(i % 2 == 0 ? b.B : b.A, "after start " + i); string tr = b.TranscriptHashes(); Is(Wait(() => b.Has(b.A, n) && b.Has(b.B, n) && b.Has(b.B, one), 30000), "start " + i); Is(b.Count(b.A) == i + 2 && b.Count(b.B) == i + 2 && b.TranscriptHashes() == tr, "each once, transcripts unchanged");
                        p.Kill(); p.WaitForExit();      // our own test process, as in a power cut
                    }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("window: start opens the choice of accounts; the ticked ones sync, an unticked one stays out, also after a restart", () =>
        {
            var b = new Box(); b.C = b.Acc(); foreach (string a in new[] { b.A, b.B, b.C }) b.Chat(a, "from " + a.Substring(a.Length - 4)); var e = b.Open();
            try
            {
                using (var f = new MainForm(e, false)) using (var t = new System.Windows.Forms.Timer { Interval = 100 })
                {
                    t.Tick += (o, a) =>
                    {
                        var g = Application.OpenForms.OfType<AccountsForm>().FirstOrDefault(x => x.Visible && x.DialogResult == DialogResult.None); if (g == null) { Dismiss(); return; }
                        foreach (DataGridViewRow row in Table(g).Rows) row.Cells[0].Value = ((string[])row.Tag)[0] != b.Key(b.C);
                        var ok = All(g).OfType<Button>().Single(q => q.Text == "تأیید"); Is(!ok.Enabled, "needs the confirmation"); All(g).OfType<CheckBox>().Single().Checked = true; t.Stop(); Application.DoEvents(); t.Start(); Shot(g, "accounts-fa.png"); ok.PerformClick();
                    };
                    t.Start(); f.Show(); Pump(3500); Is(Ctl(f, "_next").Visible && b.Count(b.B) == 1 && !Ctl(f, "_pause").Enabled, "nothing before the yes"); Click(f, "_next"); var w = Stopwatch.StartNew(); while ((b.Count(b.A) < 2 || b.Count(b.B) < 2) && w.ElapsedMilliseconds < 20000) Pump(200);
                    Pump(3000); Is(b.Count(b.A) == 2 && b.Count(b.B) == 2 && b.Count(b.C) == 1, "only the ticked ones"); Is(!Ctl(f, "_next").Visible && Product.GetStartup(e.Env) && e.AllBackups().Count == 1, "finished, startup on, backup made"); Is(Ctl(f, "_head").Text == "همه‌ی چت‌ها همگام است", Ctl(f, "_head").Text); Shot(f, "synced-fa.png");
                }
                e = b.Open(); string late = b.Acc(); using (var m = new SidebarSync.App.Monitor(e)) { m.Start(); Is(Wait(() => b.Count(late) == 2, 20000), "a later account is included"); } Is(b.Count(b.C) == 1, "the unticked one still stays out");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("real installer window in both languages: one click on Install is enough; accounts that come later are included", () =>
        {
            foreach (bool fa in new[] { true, false })
            {
                var b = new Box(); for (int i = 0; i < 3; i++) b.Chat(i == 0 ? b.A : b.B, "c" + i); Directory.CreateDirectory(b.Env.StateDir); File.WriteAllText(Path.Combine(b.Env.StateDir, "language"), fa ? "en" : "fa");
                try
                {
                    using (var p = Process.Start(Path.Combine(Bin, "Setup.exe"), "--sandbox \"" + b.Dir + "\""))
                    {
                        IntPtr h = IntPtr.Zero; Is(Wait(() => (h = Button(p.Id, fa ? "فارسی" : "English")) != IntPtr.Zero, 15000), "installer window"); Press(h); Is(Wait(() => (h = Button(p.Id, fa ? "نصب" : "Install")) != IntPtr.Zero, 15000), "window in the other language");
                        Is(b.Count(b.A) == 1, "nothing before the click"); Press(h); Is(p.WaitForExit(30000), "installer closes");
                    }
                    Is(Wait(() => b.Count(b.A) == 3 && b.Count(b.B) == 3, 30000), "synced without any other click"); Is(Product.GetStartup(b.Env), "starts with Windows"); Is(File.ReadAllText(Path.Combine(b.Env.StateDir, "language")) == (fa ? "fa" : "en"), "language kept");
                    string c = b.Acc(); Is(Wait(() => b.Count(c) == 3, 30000), "a later account gets all chats"); string n = b.Chat(c, "made in the new account"); Is(Wait(() => b.Has(b.A, n) && b.Has(b.B, n), 30000), "and shares its own");
                    Is(Product.CloseRunning(b.Env), "closes"); Is(RunExe(Path.Combine(Product.InstallDir(b.Env), Product.Uninstaller), "--uninstall --silent --sandbox \"" + b.Dir + "\"") == 0 && Wait(() => !Directory.Exists(Product.InstallDir(b.Env)), 30000), "uninstalled"); Is(b.Count(c) == 4, "chats stay");
                }
                finally { Product.CloseRunning(b.Env); Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
            }
        });
        Test("real installer window: with the box for work accounts ticked, nothing is synced before the accounts are chosen, also on an upgrade", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Open(); e.EnableAll(); e.Settings.Excluded.Add(b.Key(b.B)); e.Settings.Approved.Remove(b.Key(b.B)); e.SaveSettings(); string side = b.SidebarHashes();
            try
            {
                using (var p = Process.Start(Path.Combine(Bin, "Setup.exe"), "--sandbox \"" + b.Dir + "\""))
                {
                    IntPtr h = IntPtr.Zero; Is(Wait(() => (h = Button(p.Id, "اکانت کاری یا سازمانی هم دارم؛ خودم اکانت‌ها را انتخاب می‌کنم")) != IntPtr.Zero, 15000), "box"); Press(h); Press(Button(p.Id, "نصب")); Is(p.WaitForExit(30000), "installer closes");
                }
                Is(Wait(() => IsAlive(b.Env), 15000), "program runs"); b.Acc(); Thread.Sleep(9000); Is(b.Count(b.B) == 0 && !b.Open().Settings.LiveWrites && !b.Open().Settings.AllAccounts, "nothing written"); Is(b.Open().Settings.Excluded.Contains(b.Key(b.B)), "earlier choice kept");
            }
            finally { Product.CloseRunning(b.Env); Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("window: the restore button appears only when a chat disappeared, and brings back only the ticked one", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "back please"), o = b.Chat(b.A, "leave"); var e = b.Open(); e.EnableAll(); Sync(e);
            try
            {
                using (var f = new MainForm(e, false)) using (var t = new System.Windows.Forms.Timer { Interval = 150 })
                {
                    t.Tick += (x, a) =>
                    {
                        var r = Application.OpenForms.OfType<RestoreForm>().FirstOrDefault(g => g.Visible && g.DialogResult == DialogResult.None); if (r == null) { Dismiss(); return; }
                        foreach (DataGridViewRow row in Table(r).Rows) if ((string)row.Cells[1].Value == "back please") row.Cells[0].Value = true;
                        t.Stop(); Application.DoEvents(); t.Start(); Shot(r, "restore-fa.png"); All(r).OfType<Button>().Single(q => q.Text == "برگردان").PerformClick();
                    };
                    t.Start(); f.Show(); Pump(4000); Is(!Ctl(f, "_restore").Visible, "hidden while nothing is missing"); File.Delete(b.CardFile(b.B, s)); File.Delete(b.CardFile(b.B, o)); Pump(7000); Is(Ctl(f, "_restore").Visible && Ctl(f, "_restore").Text.Contains("(2)"), "shown: " + Ctl(f, "_restore").Text); Click(f, "_restore"); Pump(4000); Is(b.Has(b.B, s) && !b.Has(b.B, o), "only the chosen one");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("every text of the interface exists in Persian and in English, with the right direction", () =>
        {
            var b = new Box(); var e = b.Live(); var asm = Assembly.LoadFrom(Path.Combine(Bin, "Setup.exe")); var asmFa = asm.GetType("SidebarSync.L").GetField("Fa");
            try
            {
                foreach (bool fa in new[] { true, false })
                {
                    L.Fa = fa; asmFa.SetValue(null, fa); Func<string, bool> good = x => fa ? Persian(x) : !Persian(x) && x.Any(char.IsLetter);
                    foreach (var x in typeof(Why).GetFields()) { string w = Words.Reason((string)x.GetValue(null)); Is(w != Words.Unknown && good(w), "reason " + x.Name); }
                    foreach (Kind k in Enum.GetValues(typeof(Kind))) Is(good(Words.State(k)), "state " + k);
                    foreach (string x in new[] { "desktop-running", "paused", "exit", "nothing", "dry-run", "not-approved", "no-accounts", "new-fields", "preview-changed", "backup-failed", "no-space", "place", "inside-claude" }) Is(good(Words.Stopped(x)) && Words.Stopped(x) != Words.Stopped("?"), "stop " + x);
                    var forms = new List<Form> { new MainForm(e, true), new AccountsForm(e.Scan(), e.Settings), new RestoreForm(new List<Candidate>(), a => ""), new HelpForm(@"C:\x") };
                    forms.Add((Form)Activator.CreateInstance(asm.GetType("SidebarSync.Setup.SetupForm"), asm.GetType("SidebarSync.Product").GetMethod("ParseEnv").Invoke(null, new object[] { new[] { "--sandbox", b.Dir } })));
                    foreach (var f in forms)
                    {
                        var texts = All(f).Where(c => c.Text != (fa ? "English" : "فارسی")).Select(c => c.Text).Concat(All(f).OfType<DataGridView>().SelectMany(g => g.Columns.Cast<DataGridViewColumn>()).Select(c => c.HeaderText)).ToList();
                        if (f is MainForm) { texts.AddRange(((NotifyIcon)typeof(MainForm).GetField("_tray", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f)).ContextMenuStrip.Items.Cast<ToolStripItem>().Select(i => i.Text)); var tips = (ToolTip)typeof(MainForm).GetField("_tips", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f); texts.AddRange(All(f).Where(c => c.Text != "English" && c.Text != "فارسی").Select(c => tips.GetToolTip(c))); }
                        foreach (string x in texts.Where(q => !string.IsNullOrEmpty(q))) Is(good(x), (fa ? "fa " : "en ") + f.GetType().Name + ": " + x); Is(f.RightToLeft == (fa ? RightToLeft.Yes : RightToLeft.No) && f.RightToLeftLayout == fa, "direction");
                        foreach (var c in All(f).OfType<Label>().Where(c => !c.AutoSize)) { f.PerformLayout(); int need = TextRenderer.MeasureText(c.Text, c.Font, new Size(c.Width - c.Padding.Horizontal, 0), TextFormatFlags.WordBreak).Height + c.Padding.Vertical; Is(need <= c.Height, "text is cut off in " + f.GetType().Name + ": needs " + need + ", has " + c.Height); }
                        f.Dispose();
                    }
                }
            }
            finally { L.Fa = true; Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
    }
    static DataGridView Table(GridForm g) { return (DataGridView)typeof(GridForm).GetField("Grid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(g); }
    static string StartupCommand(Env e) { using (var k = Registry.CurrentUser.OpenSubKey(Product.RunKey(e))) return (string)k.GetValue(Product.RunValue); }
    static bool Persian(string s) { return s.Any(c => c >= '\u0600' && c <= '\u06FF'); }
    static IEnumerable<Control> All(Control c) { return c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x))); }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string a, string b, uint flags);
    static void Quiet()
    {
        Test("D14 while Desktop is open the background opens no card or transcript, so Claude's own saves cannot fail", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"), f = b.CardFile(b.A, s), t = File.ReadAllText(f); b.Running = true; var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; int bad = 0, n = 0; string tr = Directory.GetFiles(b.Env.ProjectsDir, "*.jsonl", SearchOption.AllDirectories).Single();
            using (var m = new SidebarSync.App.Monitor(e))
            {
                m.Start(); var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 12000) { File.WriteAllText(f + ".w", t); if (!MoveFileEx(f + ".w", f, 1)) bad++; n++; if (n % 100 == 0) Thread.Sleep(3000); }      // bursts, so the debounce fires in between
                Is(bad == 0, bad + " of " + n + " saves failed"); Is(m.Last != null && m.Last.NamesOnly, "names only");
                using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) using (new FileStream(tr, FileMode.Open, FileAccess.Read, FileShare.None)) { m.MarkDirty(); Thread.Sleep(6000); }
                Is(!File.Exists(e.LogFile) || !File.ReadAllText(e.LogFile).Contains("monitor error"), "no access attempted"); b.Running = false; Is(Wait(() => b.Has(b.B, s), 12000), "synced after close");
            }
        });
    }

    // Plays Claude Desktop's part: rewrites the card with its own fields and appends to the transcript.
    static void Desk(Box b, string acc, string sid, string msg, long now)
    {
        var c = b.Card(acc, sid); string cli = c.GetString("cliSessionId"), f = Directory.GetFiles(b.Env.ProjectsDir, cli + ".jsonl", SearchOption.AllDirectories).Single();
        File.AppendAllText(f, "{\"type\":\"user\",\"sessionId\":\"" + cli + "\",\"message\":\"" + msg + "\"}\n");
        var m = c.Members.Where(x => x.Key != "lastActivityAt" && x.Key != "permissionMode" && x.Key != "alwaysAllowedReasons").Select(x => Json.M(x.Key, x.Value.Raw)).ToList();
        m.Add(Json.M("lastActivityAt", Json.L(now))); m.Add(Json.M("permissionMode", acc == b.A ? "\"acceptEdits\"" : "\"plan\"")); m.Add(Json.M("alwaysAllowedReasons", "[\"grant-" + (acc == b.A ? "A" : "B") + "\"]"));
        string tmp = b.CardFile(acc, sid) + ".w"; File.WriteAllText(tmp, Json.Object(m)); File.Replace(tmp, b.CardFile(acc, sid), null);
    }
    static void Cycles()
    {
        Test("simulated: 8 accounts, bought one after the other, 24 switches; every chat once in every account with all messages", () =>
        {
            var b = new Box(); var e = b.Open(); e.EnableAll(); var accs = new List<string> { b.A, b.B }; var want = new Dictionary<string, List<string>>(); long now = 10000; string shared = b.Chat(b.A, "shared", last: now); want[shared] = new List<string>();
            using (var m = new SidebarSync.App.Monitor(e))
            {
                m.Start(); Is(Wait(() => b.Has(b.B, shared), 20000), "first sync");
                for (int r = 0; r < 24; r++)
                {
                    b.Running = true; if (r % 4 == 3) accs.Add(b.Acc()); string acc = accs[r % 4 == 3 ? accs.Count - 1 : r % accs.Count];
                    if (b.Count(acc) == 0) { b.Running = false; Is(Wait(() => b.Count(acc) == want.Count, 20000), "new account filled at " + r); b.Running = true; }
                    Is(b.Count(acc) == want.Count && want.Keys.All(k => b.Has(acc, k)), "switch " + r + ": each chat once"); Desk(b, acc, shared, "m" + r, now += 10); want[shared].Add("m" + r); string fresh = b.Chat(acc, "new " + r, last: now += 10); want[fresh] = new List<string>(); string tr = b.TranscriptHashes();
                    b.Running = false; Is(Wait(() => accs.All(x => b.Has(x, fresh) && b.Card(x, shared).GetLong("lastActivityAt") == b.Card(acc, shared).GetLong("lastActivityAt")), 20000), "switch " + r + " synced"); m.Exclusive(() => 0); Is(b.TranscriptHashes() == tr, "transcripts unchanged");
                }
            }
            Is(accs.Count == 8 && accs.All(x => b.Count(x) == 25), "25 chats in each of 8 accounts"); string t = File.ReadAllText(b.Text(b.Cli(b.A, shared))); int at = 0; foreach (string x in want[shared]) { at = t.IndexOf("\"" + x + "\"", at, StringComparison.Ordinal); Is(at >= 0, x + " kept, in order"); }
        });
        Test("other computers: every known install layout works after one consent, with a running monitor", () =>
        {
            foreach (string home in new[] { @"Roaming\Claude", @"Local\Claude", @"Local\Claude-Data\claude_other", @"Local\Claude-Data\anything", @"Local\Packages\Claude_abc123\LocalCache\Roaming\Claude", @"Local\Packages\Claude_abc123\LocalCache\Local\Claude", @"Local\Packages\MyClaude_x\LocalCache\Local\Claude-Data\claude_x" })
            {
                var b = new Box(home: home); string s = b.Chat(b.A, "x"), r = b.Chat(b.B, "y"); var e = b.Open(); e.EnableAll(); using (var m = new SidebarSync.App.Monitor(e)) { m.Start(); Is(Wait(() => b.Has(b.B, s) && b.Has(b.A, r), 20000), home); } Is(b.Count(b.A) == 2 && b.Count(b.B) == 2, "once each in " + home);
            }
            var n = new Box(home: @"Local\Claude-3p"); n.Chat(n.A, "x"); var q = n.Open(); q.EnableAll(); Is(q.Scan().Count == 0, "installations of organisations are left out");
        });
        Test("other Claude versions: unknown fields and files present at the consent do not stop the sync; later ones do, until accepted", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x", extra: ",\"fieldOfOtherVersion\":{\"a\":1}"); File.WriteAllText(Path.Combine(b.A, "cache-12.db"), "?"); Directory.CreateDirectory(Path.Combine(b.B, "other-folder")); File.WriteAllText(Path.Combine(b.B, Box.Id() + ".tmp"), ""); var e = b.Open(); e.EnableAll();
            using (var m = new SidebarSync.App.Monitor(e))
            {
                m.Start(); Is(Wait(() => b.Has(b.B, s), 20000), "synced"); Is(!File.ReadAllText(b.CardFile(b.B, s)).Contains("fieldOfOtherVersion"), "the unknown field is not copied"); File.WriteAllText(Path.Combine(b.A, "cache-99.db"), ""); string s2 = b.Chat(b.A, "same structure"); Is(Wait(() => b.Has(b.B, s2), 20000), "a different number in the name does not matter");
                string s3 = b.Chat(b.A, "z", extra: ",\"appearedLater\":1"); Is(Wait(() => m.Last.NewFields.Contains("appearedLater"), 20000), "noticed"); Thread.Sleep(4000); Is(!b.Has(b.B, s3), "stopped"); Is(Doctor.Now(e, m.Last).Head == "Claude عوض شده است", "explained"); m.Exclusive(() => { e.AcceptFields(m.Last.NewFields); return 0; }); m.MarkDirty(); Is(Wait(() => b.Has(b.B, s3), 20000), "goes on by itself after the yes");
                File.WriteAllText(Path.Combine(b.B, "index.sqlite"), ""); string s4 = b.Chat(b.A, "w"); Is(Wait(() => m.Last.NewFields.Contains("name:index.sqlite"), 20000), "unknown file is named, not silent"); Thread.Sleep(4000); Is(!b.Has(b.B, s4), "that account waits"); m.Exclusive(() => { e.AcceptFields(m.Last.NewFields); return 0; }); m.MarkDirty(); Is(Wait(() => b.Has(b.B, s4), 20000), "and goes on");
            }
            Is(!b.Open().Settings.Baseline, "only once");
        });
        Test("the window's state names the obstacle and the remedy; the report has no chat names, no account names and no full IDs", () =>
        {
            var b = new Box(); var e = b.Open(); Is(Doctor.Now(e, null).Head.Contains("روشن نیست"), "off before the consent"); e.EnableAll(); Func<string> head = () => { using (var m = new SidebarSync.App.Monitor(e)) { var n = Doctor.Now(e, m.Refresh(e.DesktopRunning)); return n.Head + " " + n.Todo; } };
            string s = b.Chat(b.A, "secret title"); b.Running = true; Is(head().Contains("Quit"), "Claude is open"); b.Running = false; Is(head().Contains("در حال"), "about to sync: " + head()); e.StopRequested = false; Sync(e); Is(head().Contains("همگام است"), "in sync: " + head());
            e.Settings.Approved[b.Key(b.A)] = "my private name"; string other = e.Settings.Approved[b.Key(b.B)];
            using (var m = new SidebarSync.App.Monitor(e))
            {
                var snap = m.Refresh(); string rep = string.Join("\n", Doctor.Report(e, snap)); Is(rep.Contains("approved=True chats=1") && !rep.Contains("secret title") && !rep.Contains(s) && !rep.Contains("my private name"), rep);
                string sum = string.Join("\n", Doctor.Summary(e, snap)); Is(sum.Contains("my private name: 1 چت") && sum.Contains(Words.Account(other) + ": 1 چت") && sum.Contains("2 اکانت اضافه شد") && sum.Contains("1 مورد همگام شد") && sum.Contains("پشتیبان ساخته شد") && !sum.Contains("secret title"), sum);
                L.Fa = false; try { sum = string.Join("\n", Doctor.Summary(e, snap)); Is(sum.Contains(Words.Account(other) + ": 1 chat") && sum.Contains("Account ") && sum.Contains("2 accounts added") && sum.Contains("1 synced") && !Persian(sum), sum); } finally { L.Fa = true; }
            }
            e.SetPaused(true); Is(head().Contains("متوقف"), "paused"); e.SetPaused(false);
            Directory.Delete(Path.GetDirectoryName(b.B), true); Is(head().Contains("فقط یک اکانت"), "one account"); Directory.Delete(b.Root, true); Is(head().Contains("پیدا نشد"), "no data");
        });
        Test("language: follows Windows first, an upgrade from a Persian-only version stays Persian, the user's choice is kept", () =>
        {
            var b = new Box(); bool win = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
            try { L.Load(b.Env); Is(L.Fa == win, "new"); b.Live(); L.Load(b.Env); Is(L.Fa, "upgrade"); L.Fa = false; L.Save(b.Env); L.Load(b.Env); Is(!L.Fa, "English kept"); L.Fa = true; L.Save(b.Env); L.Load(b.Env); Is(L.Fa, "Persian kept"); } finally { L.Fa = true; }
        });
        Test("automatic for all accounts: an unticked account stays out, also after a restart; damaged settings turn it off", () =>
        {
            var b = new Box(); b.Chat(b.A, "x"); string work = b.Acc(); var e = b.Open(); Is(!e.Discover() && e.Settings.Approved.Count == 0, "nothing without the yes"); e.EnableAll(); Is(e.Settings.Approved.Count == 3 && e.Settings.Approved.Values.Distinct().Count() == 3, "all, with different names"); e.Settings.Approved.Remove(b.Key(work)); e.Settings.Excluded.Add(b.Key(work)); e.SaveSettings();
            e = b.Open(); Is(!e.Discover() && e.Settings.AllAccounts && e.Settings.MayRunAutomatically, "remembered"); Is(e.Apply(e.Preview(e.Scan()), true).Done == 1 && b.Count(work) == 0 && b.Count(b.B) == 1, "left out"); string later = b.Acc(); Is(e.Discover() && e.Settings.Approved.ContainsKey(b.Key(later)) && !e.Settings.Approved.ContainsKey(b.Key(work)), "a later one is added");
            e.Undo(); e = b.Open(); Is(!e.Settings.MayRunAutomatically && b.Count(b.B) == 0, "undo stops the automation"); File.WriteAllText(Path.Combine(b.Env.StateDir, "settings.json"), "{"); e = b.Open(); Is(!e.Settings.AllAccounts && !e.Settings.LiveWrites && !e.Discover(), "fail closed");
        });
        Test("simulated A -> B -> A, 20 full cycles with the background monitor (Desktop and accounts are simulated)", () =>
        {
            var b = new Box(); var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; e.SaveSettings(); long now = 10000; var want = new Dictionary<string, List<string>>(); string shared = b.Chat(b.A, "disposable", last: now); want[shared] = new List<string>();
            string project = Path.Combine(b.Dir, "project"); Directory.CreateDirectory(project); File.WriteAllText(Path.Combine(project, "main.txt"), "data"); string ph = Tree(project);
            using (var m = new SidebarSync.App.Monitor(e))
            {
                m.Start();
                for (int c = 1; c <= 20; c++) foreach (string acc in new[] { b.A, b.B })
                {
                    b.Running = true; string other = acc == b.A ? b.B : b.A, who = (acc == b.A ? "A" : "B") + c;
                    foreach (string id in want.Keys) Is(b.Has(acc, id), who + " sees every chat"); Is(b.Count(acc) == want.Count, who + " sees each once");
                    Desk(b, acc, shared, "msg-" + who, now += 10); want[shared].Add("msg-" + who); string fresh = b.Chat(acc, "new " + who, last: now += 10); want[fresh] = new List<string>(); Desk(b, acc, fresh, "first-" + who, now += 10); want[fresh].Add("first-" + who);
                    string tr = b.TranscriptHashes(); b.Running = false; Is(Wait(() => b.Has(other, fresh) && b.Card(other, shared).GetLong("lastActivityAt") == b.Card(acc, shared).GetLong("lastActivityAt"), 20000), who + " synced"); m.Exclusive(() => 0); Is(b.TranscriptHashes() == tr, "transcripts unchanged by the sync");
                }
            }
            Is(b.Count(b.A) == 41 && b.Count(b.B) == 41, "41 chats on each side");
            foreach (var w in want) { string cli = b.Card(b.A, w.Key).GetString("cliSessionId"); Is(b.Card(b.B, w.Key).GetString("cliSessionId") == cli, "same conversation"); string t = File.ReadAllText(Directory.GetFiles(b.Env.ProjectsDir, cli + ".jsonl", SearchOption.AllDirectories).Single()); int at = 0; foreach (string x in w.Value) { at = t.IndexOf("\"" + x + "\"", at, StringComparison.Ordinal); Is(at >= 0, "message " + x + " kept, in order"); } }
            Is(b.Card(b.A, shared).GetString("permissionMode") == "acceptEdits" && b.Card(b.B, shared).GetString("permissionMode") == "plan" && Directory.GetFiles(b.A, "local_*.json").All(f => !File.ReadAllText(f).Contains("grant-B")) && Directory.GetFiles(b.B, "local_*.json").All(f => !File.ReadAllText(f).Contains("grant-A")), "permissions stayed with their account"); Is(Tree(project) == ph, "project files unchanged");
        });
    }

    static bool Wait(Func<bool> f, int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(100); } return f(); }

    static void Background()
    {
        Test("watcher: queue while open, sync after close, new sessions need no click", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); b.Running = true; var e = b.Live(); e.Settings.Validated = e.Settings.Automatic = true; e.SaveSettings(); int queued = 0, scans = 0;
            using (var m = new SidebarSync.App.Monitor(e))
            {
                m.Queued += () => queued++; m.Updated += x => scans++; m.Start(); Is(Wait(() => scans > 0, 8000), "started"); Edit(b.CardFile(b.A, s), "\"completedTurns\":3", "\"completedTurns\":4"); Is(Wait(() => queued == 1, 8000), "queued"); Is(!b.Has(b.B, s), "not written while open");
                Thread.Sleep(3500); int s0 = scans; string f = b.CardFile(b.A, s), t = File.ReadAllText(f); for (int i = 0; i < 40; i++) { File.WriteAllText(f, t); Thread.Sleep(25); } Thread.Sleep(6000); Is(scans - s0 <= 2, "debounced, scans=" + (scans - s0));
                b.Running = false; Is(Wait(() => b.Has(b.B, s), 12000), "synced after close");
                string s2 = b.Chat(b.B, "new in B"); Is(Wait(() => b.Has(b.A, s2), 15000), "new session synced by itself");
                e.Settings.Paused = true; string s3 = b.Chat(b.A, "paused"); Thread.Sleep(7000); Is(!b.Has(b.B, s3), "pause respected"); e.Settings.Paused = false; m.MarkDirty(); Is(Wait(() => b.Has(b.B, s3), 12000), "resume");
            }
        });
        Test("watcher: automatic writes need live + validated + automatic; new account is announced, not synced", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Live(); e.Settings.Automatic = true; string seen = null;
            using (var m = new SidebarSync.App.Monitor(e)) { m.NewAccount += id => seen = id; m.Start(); Thread.Sleep(7000); Is(!b.Has(b.B, s), "not validated, not written"); string c = b.Acc(); Is(Wait(() => seen != null, 9000), "announced"); e.Settings.Validated = true; m.MarkDirty(); Is(Wait(() => b.Has(b.B, s), 12000), "approved pair synced"); Is(b.Count(c) == 0, "new account left alone"); }
        });
    }

    static int RunExe(string exe, string args) { using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false })) { Is(p.WaitForExit(60000), "timeout"); return p.ExitCode; } }
    static object Reg(string key, string name) { using (var k = Registry.CurrentUser.OpenSubKey(key)) return k == null ? null : k.GetValue(name); }
    static bool IsAlive(Env e) { Mutex m; if (!Mutex.TryOpenExisting(Product.MutexName(e), out m)) return false; m.Dispose(); return true; }

    static void App()
    {
        Test("installer: install, startup entry, start in tray, upgrade, uninstall (redirected folders and registry)", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); string side = b.SidebarHashes(), tr = b.TranscriptHashes(); var e = b.Env; string sb = " --sandbox \"" + e.Sandbox + "\"", setup = Path.Combine(Bin, "Setup.exe"), exe = Path.Combine(Product.InstallDir(e), Product.Exe);
            try
            {
                Is(RunExe(setup, "--silent" + sb) == 0, "setup exit code"); Is(Files.ShaOfFile(exe) == Files.ShaOfFile(Path.Combine(Bin, Product.Exe)), "installed file is the built file");
                string run = (string)Reg(Product.RunKey(e), Product.RunValue); Is(run != null && run.StartsWith("\"" + exe + "\" --tray"), "startup entry"); Is((string)Reg(Product.UninstallKey(e), "DisplayVersion") == Product.Version, "uninstall entry");
                Process.Start(exe, run.Substring(exe.Length + 3)).Dispose(); Is(Wait(() => IsAlive(e), 10000), "startup command starts the app"); Thread.Sleep(4000); Is(b.SidebarHashes() == side, "fresh install writes nothing");
                Is(RunExe(setup, "--silent --no-startup" + sb) == 0, "upgrade exit code"); Is(!IsAlive(e), "upgrade closes the old one"); Is(Reg(Product.RunKey(e), Product.RunValue) == null, "startup off");
                b.Live(); Process.Start(exe, "--tray" + sb).Dispose(); Is(Wait(() => IsAlive(e), 10000), "running again");
                Is(RunExe(Path.Combine(Product.InstallDir(e), Product.Uninstaller), "--uninstall --silent" + sb) == 0, "uninstall"); Is(Wait(() => !Directory.Exists(Product.InstallDir(e)), 30000), "program removed"); Is(!IsAlive(e), "app closed");
                Is(Reg(Product.UninstallKey(e), "DisplayName") == null && Reg(Product.RunKey(e), Product.RunValue) == null && !File.Exists(Path.Combine(e.RoamingAppData, "Programs", Product.Name + ".lnk")), "no leftovers"); Is(Directory.Exists(e.StateDir), "journal kept"); Is(b.SidebarHashes() == side && b.TranscriptHashes() == tr, "Claude data untouched");
            }
            finally { Product.CloseRunning(e); Registry.CurrentUser.DeleteSubKeyTree(e.RegistryBase, false); }
        });
        Test("installer: keeps the startup choice on upgrade, refuses a downgrade, cleans old uninstall copies", () =>
        {
            var b = new Box(); var e = b.Env; string sb = " --silent --sandbox \"" + e.Sandbox + "\"", setup = Path.Combine(Bin, "Setup.exe"), old = Path.Combine(Path.GetTempPath(), "css3-uninstall-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(old, "Uninstall.exe"), "");
            try
            {
                Is(RunExe(setup, "--no-startup" + sb) == 0 && !Product.GetStartup(e), "installed without startup"); Is(!Directory.Exists(old), "old copy removed"); Is(RunExe(setup, sb) == 0 && !Product.GetStartup(e), "upgrade keeps it off"); Product.SetStartup(e, true, "x"); Is(RunExe(setup, sb) == 0 && ((string)Reg(Product.RunKey(e), Product.RunValue)).Contains(Product.Exe), "upgrade keeps it on");
                using (var k = Registry.CurrentUser.CreateSubKey(Product.UninstallKey(e))) k.SetValue("DisplayVersion", "9.0.0"); Is(RunExe(setup, sb) == 1, "newer version is not replaced"); Product.SetStartup(e, false, null); Registry.CurrentUser.DeleteSubKeyTree(Product.UninstallKey(e), false);
                string exe = Path.Combine(Product.InstallDir(e), Product.Exe); File.AppendAllText(exe, "old"); var l = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read); var t = new Thread(() => { Thread.Sleep(2500); l.Dispose(); }); t.Start(); Is(RunExe(setup, sb) == 0 && Files.ShaOfFile(exe) == Files.ShaOfFile(Path.Combine(Bin, Product.Exe)), "waits for a briefly locked program file"); t.Join();
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(e.RegistryBase, false); }
        });
        if (V3Setup == null) { _skip++; Console.WriteLine("SKIP  upgrade from V3 (V3 Setup.exe not given)"); }
        else Test("upgrade from the delivered V3: program replaced, old state leads to dry-run, cards untouched", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Env; string sb = "--silent --sandbox \"" + e.Sandbox + "\"", side = b.SidebarHashes(); string exe = Path.Combine(Product.InstallDir(e), Product.Exe);
            try
            {
                Is(RunExe(V3Setup, sb) == 0 && FileVersionInfo.GetVersionInfo(exe).FileVersion == "3.0.0.0", "V3 installed"); Directory.CreateDirectory(e.StateDir); File.WriteAllText(Path.Combine(e.StateDir, "settings.json"), "{\"schema\":1,\"approved\":{" + Json.Quote(b.Key(b.A)) + ":\"\"," + Json.Quote(b.Key(b.B)) + ":\"\"},\"liveWrites\":true,\"validated\":true,\"automatic\":true,\"paused\":false}"); File.WriteAllText(Path.Combine(e.StateDir, "ledger.json"), "{\"schema\":1,\"sessions\":{}}");
                Is(RunExe(Path.Combine(Bin, "Setup.exe"), sb) == 0 && FileVersionInfo.GetVersionInfo(exe).FileVersion == "6.1.0.0", "V6 in place"); Process.Start(exe, "--tray --sandbox \"" + e.Sandbox + "\"").Dispose(); Is(Wait(() => IsAlive(e), 10000), "starts"); Thread.Sleep(7000); Is(b.SidebarHashes() == side, "nothing written"); Is(Directory.GetFiles(e.StateDir, "*.bad-*").Length == 2, "old state kept aside"); Is(Product.CloseRunning(e), "closes");
            }
            finally { Product.CloseRunning(e); Registry.CurrentUser.DeleteSubKeyTree(e.RegistryBase, false); }
        });
        if (V4Setup == null) { _skip++; Console.WriteLine("SKIP  upgrade from V4 (V4 Setup.exe not given)"); }
        else Test("upgrade from the delivered V4: preview mode, cards untouched, memory of removed chats kept, backups survive uninstall", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Env; string sb = "--silent --sandbox \"" + e.Sandbox + "\"", side = b.SidebarHashes(), exe = Path.Combine(Product.InstallDir(e), Product.Exe);
            try
            {
                Is(RunExe(V4Setup, sb) == 0 && FileVersionInfo.GetVersionInfo(exe).FileVersion == "4.0.0.0", "V4 installed"); Directory.CreateDirectory(e.StateDir); File.WriteAllText(Path.Combine(e.StateDir, "settings.json"), "{\"schema\":2,\"approved\":{" + Json.Quote(b.Key(b.A)) + ":\"\"," + Json.Quote(b.Key(b.B)) + ":\"\"},\"acceptedKeys\":[],\"liveWrites\":true,\"validated\":true,\"automatic\":true,\"paused\":false}"); File.WriteAllText(Path.Combine(e.StateDir, "ledger.json"), "{\"schema\":2,\"sessions\":{" + Json.Quote(b.Key(b.B) + "|local_" + s) + ":{\"title\":\"x\",\"cli\":\"" + b.Cli(b.A, s) + "\"}}}");
                Is(RunExe(Path.Combine(Bin, "Setup.exe"), sb) == 0 && FileVersionInfo.GetVersionInfo(exe).FileVersion == "6.1.0.0", "V6 in place"); Process.Start(exe, "--tray --sandbox \"" + e.Sandbox + "\"").Dispose(); Is(Wait(() => IsAlive(e), 10000), "starts"); Thread.Sleep(7000); Is(b.SidebarHashes() == side, "nothing written"); Is(Product.CloseRunning(e), "closes");
                var en = b.Live(); Is(N(en, Kind.Missing) == 1 && Changes(en) == 0, "a chat that V4 knew is not added silently"); b.Chat(b.A, "y"); Is(Sync(en).Done == 1 && en.AllBackups().Count == 1, "works");
                Is(RunExe(Path.Combine(Product.InstallDir(e), Product.Uninstaller), "--uninstall --remove-state " + sb) == 0 && Wait(() => !Directory.Exists(Product.InstallDir(e)) && !Directory.Exists(Path.Combine(e.StateDir, "journal")), 30000), "uninstalled with state"); Is(Directory.Exists(Path.Combine(e.StateDir, "backups")) && !File.Exists(Path.Combine(e.StateDir, "settings.json")), "backups kept, settings gone");
            }
            finally { Product.CloseRunning(e); Registry.CurrentUser.DeleteSubKeyTree(e.RegistryBase, false); }
        });
        Test("window: a changed Claude stops the sync until the button is pressed, then it goes on by itself", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Open(); e.EnableAll();
            try
            {
                using (var f = new MainForm(e, false)) using (var t = new System.Windows.Forms.Timer { Interval = 100 })
                {
                    t.Tick += (o, a) => Dismiss(); t.Start(); f.Show(); var w = Stopwatch.StartNew(); while (!b.Has(b.B, s) && w.ElapsedMilliseconds < 20000) Pump(200); Is(b.Has(b.B, s), "first sync");
                    string n = b.Chat(b.A, "n", extra: ",\"freshField\":1"); Pump(9000); Is(!b.Has(b.B, n) && Ctl(f, "_next").Visible && Ctl(f, "_next").Text.Contains("می‌پذیرم"), "waits for the yes"); Shot(f, "changed-fa.png");
                    Click(f, "_next"); Pump(500); Is(LastText.Contains("freshField"), "names what is new"); w.Restart(); while (!b.Has(b.B, n) && w.ElapsedMilliseconds < 15000) Pump(200); Is(b.Has(b.B, n) && !File.ReadAllText(b.CardFile(b.B, n)).Contains("freshField"), "goes on; the new field is not copied"); Pump(1500); Is(!Ctl(f, "_next").Visible, "button gone");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("buttons: pause, continue, undo, start again and help work through the real window", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Open(); e.EnableAll(); int help = 0;
            try
            {
                using (var f = new MainForm(e, false)) using (var t = new System.Windows.Forms.Timer { Interval = 100 })
                {
                    t.Tick += (o, a) => { var h = Application.OpenForms.OfType<HelpForm>().FirstOrDefault(x => x.Visible && x.DialogResult == DialogResult.None); if (h != null) { help++; h.DialogResult = DialogResult.Cancel; } else Dismiss(); };
                    Action<Func<bool>> until = c => { var w = Stopwatch.StartNew(); while (!c() && w.ElapsedMilliseconds < 20000) Pump(200); };
                    t.Start(); f.Show(); until(() => b.Has(b.B, s)); Is(b.Has(b.B, s), "first sync"); Pump(1500);
                    Click(f, "_pause"); Pump(300); Is(e.Settings.Paused && Ctl(f, "_pause").Text == "ادامه" && !Ctl(f, "_next").Visible, "pause"); string p = b.Chat(b.A, "later"); Pump(7000); Is(!b.Has(b.B, p), "pause holds"); Click(f, "_pause"); until(() => b.Has(b.B, p)); Is(!e.Settings.Paused && b.Has(b.B, p), "continue"); Pump(1500);
                    Click(f, "_undo"); Pump(3500); Is(!b.Has(b.B, p) && b.Has(b.B, s) && !e.Settings.Automatic, "undo takes back the last sync only"); Is(Ctl(f, "_next").Visible && !Ctl(f, "_pause").Enabled && Ctl(f, "_pause").Text == "توقف" && Ctl(f, "_head").Text == "همگام‌سازی روشن نیست", "off, with a start button"); Pump(6000); Is(!b.Has(b.B, p), "stays off");
                    Click(f, "_next"); until(() => b.Has(b.B, p)); Is(b.Has(b.B, p) && e.Settings.MayRunAutomatically, "started again with one yes"); Click(f, "_help"); Pump(800); Is(help >= 1, "help");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("real program: the language button rebuilds the window in the other language and syncing goes on", () =>
        {
            var b = new Box(); string s = b.Chat(b.A, "x"); var e = b.Open(); e.EnableAll();
            using (var p = Process.Start(Path.Combine(Bin, Product.Exe), "--sandbox \"" + b.Dir + "\""))
                try
                {
                    IntPtr h = IntPtr.Zero; Is(Wait(() => b.Has(b.B, s), 30000), "synced"); Thread.Sleep(2500); Is(Wait(() => (h = Button(p.Id, "English")) != IntPtr.Zero, 10000), "Persian window"); Press(h); Is(Wait(() => Button(p.Id, "Pause") != IntPtr.Zero && Button(p.Id, "فارسی") != IntPtr.Zero, 15000), "English window"); Is(Button(p.Id, "توقف") == IntPtr.Zero, "only one window");
                    string n = b.Chat(b.B, "after the switch"); Is(Wait(() => b.Has(b.A, n), 30000), "still syncs"); Is(!p.HasExited, "same process");
                }
                finally { Is(Product.CloseRunning(b.Env), "closes"); p.WaitForExit(10000); Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
        Test("windows render in both languages (screenshots saved)", () =>
        {
            Application.EnableVisualStyles(); var asm = Assembly.LoadFrom(Path.Combine(Bin, "Setup.exe")); var b = new Box(); for (int i = 0; i < 6; i++) b.Chat(i % 2 == 0 ? b.A : b.B, "chat " + i, cwd: @"D:\site"); b.Chat(b.A, "gone", cwd: @"D:\gone"); Directory.Delete(Path.Combine(b.Dir, "gone")); var e = b.Open(); e.EnableAll(); Sync(e);
            try
            {
                foreach (bool fa in new[] { true, false })
                {
                    L.Fa = fa; asm.GetType("SidebarSync.L").GetField("Fa").SetValue(null, fa); string x = fa ? "-fa.png" : "-en.png";
                    b.Running = false; using (var f = new MainForm(e, false)) { f.Show(); Pump(3500); Shot(f, "main" + x); b.Running = true; Pump(4000); Shot(f, "open" + x); }
                    using (var f = new AccountsForm(e.Scan(), e.Settings)) { f.Show(); Application.DoEvents(); Shot(f, "accounts2" + x); }
                    using (var f = new HelpForm(@"C:\Users\you\AppData\Local\ClaudeSidebarSync\backups")) { f.Show(); Application.DoEvents(); Shot(f, "help" + x); }
                    using (var f = (Form)Activator.CreateInstance(asm.GetType("SidebarSync.Setup.SetupForm"), asm.GetType("SidebarSync.Product").GetMethod("ParseEnv").Invoke(null, new object[] { new[] { "--sandbox", b.Dir } }))) { f.Show(); Application.DoEvents(); Shot(f, "setup" + x); }
                }
            }
            finally { L.Fa = true; Registry.CurrentUser.DeleteSubKeyTree(b.Env.RegistryBase, false); }
        });
    }
    // Presses the first button (yes / ok) of the open message window.
    static bool Dismiss() { var d = Application.OpenForms.OfType<Dlg>().FirstOrDefault(x => x.Visible); if (d == null) return false; LastText = d.Controls[0].Controls[0].Text; d.Buttons[0].PerformClick(); return true; }
    static string LastText;
    static void Pump(int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); } }
    static Control Ctl(Form f, string name) { return (Control)f.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(f); }
    static void Click(Form f, string name) { typeof(Control).GetMethod("InvokeOnClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { Ctl(f, name), EventArgs.Empty }); }
    static void Shot(Form f, string name) { using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height)); bmp.Save(Path.Combine(Work, name)); } }

    static void Static()
    {
        Test("CLI/Desktop process classification", () =>
        {
            Is(DesktopProbe.IsStandaloneCli(@"C:\Users\x\.local\bin\claude.exe"), "cli"); Is(!DesktopProbe.IsStandaloneCli(@"C:\Program Files\WindowsApps\Claude_1\app\Claude.exe"), "desktop"); Is(!DesktopProbe.IsStandaloneCli(@"C:\Users\x\AppData\Local\Claude-Data\claude_x\claude-code\2\a\claude.exe"), "desktop's own agent"); Is(!DesktopProbe.IsStandaloneCli(null), "unknown counts as desktop"); Is(DesktopProbe.IsStandaloneCli(@"C:\Users\x\.vscode\extensions\anthropic.claude-code-2.1.0-win32-x64\resources\native-binary\claude.exe"), "editor copy");
        });
        Test("binaries: no network or crypto-store types, only the expected native calls", () =>
        {
            foreach (string n in new[] { "ClaudeSidebarSync.exe", "Setup.exe" })
            {
                var a = Assembly.ReflectionOnlyLoadFrom(Path.Combine(Bin, n)); var refs = a.GetReferencedAssemblies().Select(r => r.Name).OrderBy(x => x).ToList(); Is(refs.All(r => new[] { "mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms" }.Contains(r)), string.Join(",", refs));
                string raw = Encoding.ASCII.GetString(File.ReadAllBytes(a.Location)); foreach (string bad in new[] { "System.Net", "HttpClient", "WebClient", "ProtectedData", "WriteProcessMemory", "ReadProcessMemory", "CreateRemoteThread", "TerminateProcess" }) Is(!raw.Contains(bad), n + " has " + bad);
                var bad2 = new List<string>(); foreach (string w in new[] { ".credentials.json", "Network\\Cookies", "config.json", "Local State" }) if (Encoding.Unicode.GetString(File.ReadAllBytes(a.Location)).Contains(w)) bad2.Add(w); Is(bad2.Count == 0, string.Join(",", bad2));
            }
        });
    }
}
