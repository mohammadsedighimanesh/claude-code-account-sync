// What the window says: the state in one line, what to do next, and a short report.
// Also the report for support, without chat names, messages or full IDs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SidebarSync.Core;

namespace SidebarSync.App
{
    public enum Mood { Neutral, Good, Wait, Stop }
    public sealed class Status { public string Head, Todo; public Mood Mood; }

    public static class Doctor
    {
        static Status Say(Mood m, string head, string todo) { return new Status { Mood = m, Head = head, Todo = todo }; }

        // The first thing that matters, with the remedy. Opens no file of Claude.
        public static Status Now(Engine e, Snapshot s)
        {
            var st = e.Settings;
            if (!st.MayRunAutomatically && !(st.Paused && st.Automatic))
                return Say(Mood.Stop, L.T("همگام‌سازی روشن نیست", "Syncing is off"), (e.StateProblem != null ? L.T("تنظیمات ذخیره‌شده خوانده نشد. ", "The saved settings could not be read. ") : "") + L.T("دکمه‌ی «شروع همگام‌سازی» را بزنید.", "Press \"Start syncing\"."));
            if (st.Paused) return Say(Mood.Stop, L.T("متوقف است", "Paused"), L.T("تا «ادامه» را نزنید، چیزی همگام نمی‌شود.", "Nothing is synced until you press \"Continue\"."));
            if (s == null) return Say(Mood.Neutral, L.T("در حال بررسی…", "Checking…"), "");
            if (s.Accounts.Count == 0) return Say(Mood.Wait, L.T("چت محلی Claude Code پیدا نشد", "No local Claude Code chats found"), L.T("در برنامه‌ی Claude، بخش Code را باز کنید و یک چت محلی بسازید.", "Open the Code tab in the Claude app and start one local chat."));
            if (s.Accounts.Count == 1) return Say(Mood.Wait, L.T("فقط یک اکانت دیده شد", "Only one account found"), L.T("با اکانت دوم وارد Claude شوید و یک چت محلی Claude Code بسازید.", "Sign in to Claude with your second account and start one local Claude Code chat."));
            if (s.NewFields.Count > 0) return Say(Mood.Stop, L.T("Claude عوض شده است", "Claude has changed"), L.T("احتمالاً به‌روز شده. برای ادامه، «می‌پذیرم؛ ادامه بده» را بزنید.", "It was probably updated. Press \"Accept and continue\" to go on."));
            if (s.DesktopRunning) return Say(Mood.Wait, L.T("منتظر بسته شدن Claude", "Waiting for Claude to close"), L.T("پیش از عوض کردن اکانت، Claude را از آیکون کنار ساعت Quit کنید. بستن پنجره کافی نیست.", "Before you switch accounts, quit Claude from its icon next to the clock. Closing the window is not enough."));
            var bad = s.Accounts.FirstOrDefault(a => a.LayoutProblem != null && st.Approved.ContainsKey(a.Key));
            if (bad != null) return Say(Mood.Stop, L.T("یکی از اکانت‌ها خوانده نشد", "One account could not be read"), Words.Reason(bad.LayoutProblem));
            if (s.Changes > 0) return Say(Mood.Neutral, L.T("در حال همگام‌سازی…", "Syncing…"), L.T("چند ثانیه صبر کنید و Claude را باز نکنید.", "Wait a few seconds before you open Claude."));
            return Say(Mood.Good, L.T("همه‌ی چت‌ها همگام است", "All chats are in sync"), L.T("حالا می‌توانید Claude را با هر اکانتی باز کنید.", "You can now open Claude with any account."));
        }

        // The report in the window: accounts, what was left out and why, and what happened lately.
        public static List<string> Summary(Engine e, Snapshot s)
        {
            var l = new List<string>();
            if (s != null && s.Stats.Count > 0)
            {
                l.Add(L.T("اکانت‌ها", "Accounts"));
                foreach (var a in s.Stats) l.Add("   " + Name(e, a.Account) + ": " + L.T(a.Total + " چت", a.Total + (a.Total == 1 ? " chat" : " chats")) + (a.Waiting > 0 ? L.T("، " + a.Waiting + " در انتظار", ", " + a.Waiting + " waiting") : ""));
                var left = s.Items.Where(i => i.IsProblem || i.Kind == Kind.Missing).GroupBy(i => i.Detail == null ? Words.State(i.Kind) : Words.Reason(i.Detail.Split('|')[0])).ToList();
                if (left.Count > 0)
                {
                    l.Add(""); l.Add(L.T("همگام نشد", "Not synced"));
                    foreach (var g in left) { int n = g.Select(i => i.SessionId).Distinct().Count(); l.Add("   " + L.T(n + " چت: ", n + (n == 1 ? " chat: " : " chats: ")) + g.Key); }
                }
                l.Add("");
            }
            var done = History(e, 8);
            l.Add(L.T("آخرین کارها", "Recent activity"));
            if (done.Count == 0) l.Add("   " + L.T("هنوز کاری انجام نشده است.", "Nothing yet."));
            l.AddRange(done);
            return l;
        }
        public static string Name(Engine e, Account a) { string n; return e.Settings.Approved.TryGetValue(a.Key, out n) && n.Length > 0 ? Words.Account(n) : L.Ltr(a.Id.Substring(0, 8)); }

        // Newest first, from the program's own log.
        static readonly Regex Line = new Regex(@"^(\d{4}-\d\d-\d\d \d\d:\d\d):\d\d (tx|undo|accounts|backup)\b.*?(?:done=|cards=|added )(\d+)");
        static List<string> History(Engine e, int max)
        {
            var l = new List<string>();
            foreach (string x in Enumerable.Reverse(Log(e)))
            {
                var m = Line.Match(x); if (!m.Success || m.Groups[3].Value == "0") continue;
                string n = m.Groups[3].Value, what = m.Groups[2].Value;
                l.Add("   " + L.Ltr(m.Groups[1].Value) + L.T("\u200F", "") + "   " + (what == "tx" ? L.T(n + " مورد همگام شد", n + " synced") : what == "undo" ? L.T(n + " مورد برگردانده شد", n + " undone")
                    : what == "backup" ? L.T("پشتیبان ساخته شد", "backup made") : L.T(n + " اکانت اضافه شد", n + (n == "1" ? " account added" : " accounts added"))));
                if (l.Count == max) break;
            }
            return l;
        }
        static string[] Log(Engine e)
        {
            try { return File.Exists(e.LogFile) ? Files.Text(Files.ReadShared(e.LogFile, 64 << 20, false)).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries) : new string[0]; }
            catch (IOException) { return new string[0]; } catch (UnauthorizedAccessException) { return new string[0]; } catch (ArgumentException) { return new string[0]; }
        }

        // For support. Names that the user gave to accounts are left out too.
        public static List<string> Report(Engine e, Snapshot s)
        {
            var now = Now(e, s); var st = e.Settings; var roots = e.Env.SessionRoots().ToList();
            var l = new List<string> { Product.Name + " " + Product.Version + " | Windows " + Environment.OSVersion.Version, now.Head + ". " + now.Todo,
                "live=" + st.LiveWrites + " auto=" + st.Automatic + " all=" + st.AllAccounts + " paused=" + st.Paused + " claude-open=" + e.DesktopRunning, "data folders: " + roots.Count };
            foreach (string r in roots) l.Add("  " + Mask(r));
            foreach (var a in e.ScanNames())
            {
                var full = s == null ? null : s.Accounts.FirstOrDefault(x => x.Key == a.Key);
                l.Add("  account " + a.Id.Substring(0, 8) + " approved=" + st.Approved.ContainsKey(a.Key) + " chats=" + Directory.GetFiles(a.Dir, "local_*.json").Length + (full != null && full.LayoutProblem != null ? " problem=" + Mask(full.LayoutProblem) : ""));
            }
            l.Add("chat texts: " + (Directory.Exists(e.Env.ProjectsDir) ? Directory.GetDirectories(e.Env.ProjectsDirLong).Sum(d => Directory.GetFiles(d, "*.jsonl").Length) : 0) + " in " + Mask(e.Env.ProjectsDir));
            if (s != null)
            {
                foreach (var g in s.Items.GroupBy(i => i.Kind + (i.Detail == null ? "" : ": " + i.Detail.Split('|')[0]))) l.Add("  " + g.Count() + " x " + g.Key);
                var sc = new Scanner(e.Env); var odd = s.Accounts.SelectMany(a => a.Cards.Values).Where(c => c.Problem == null && (c.NotEligible == Why.Unproven || c.NotEligible == Why.ManyTexts)).GroupBy(c => c.CliSessionId).Select(g => g.First()).ToList();
                foreach (var c in odd.Take(12)) l.Add("  refused: " + sc.Facts(c));
                if (s.NewFields.Count > 0) l.Add("new names: " + string.Join(", ", s.NewFields));
            }
            if (e.Env.Sandbox == null) foreach (string b in DesktopProbe.Blockers()) l.Add("  open: " + Mask(b));
            var log = Log(e); l.AddRange(log.Skip(Math.Max(0, log.Length - 12)).Select(x => "  " + Mask(x)));
            return l;
        }
        static string Mask(string t)
        {
            t = Regex.Replace(t, Regex.Escape(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "~", RegexOptions.IgnoreCase);
            return Regex.Replace(t, "([0-9a-fA-F]{8})-[0-9a-fA-F-]{27}", "$1…");
        }
    }
}
