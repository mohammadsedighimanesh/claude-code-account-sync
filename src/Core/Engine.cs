// Settings, ledger, rollback journal, and the only code that writes Claude sidebar metadata.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SidebarSync.Core
{
    public sealed class Settings
    {
        public Dictionary<string, string> Approved = new Dictionary<string, string>(StringComparer.Ordinal); // key -> label
        public bool LiveWrites;        // false = dry-run
        public bool Validated;         // the user confirmed seeing and continuing a synced chat in Desktop
        public bool Automatic;
        public volatile bool Paused;
        public string BackupPlace;     // where the user keeps full backups; null = the tool's own folder
        public HashSet<string> AcceptedKeys = new HashSet<string>(StringComparer.Ordinal);   // new Claude fields the user accepted
        public bool Baseline;          // waiting for the first complete look after the consent
        public bool AllAccounts;       // the user agreed to every account on this PC, also later ones
        public HashSet<string> Excluded = new HashSet<string>(StringComparer.Ordinal);       // accounts the user unticked
        public bool MayRunAutomatically { get { return LiveWrites && Validated && Automatic && !Paused; } }
    }

    public sealed class Note { public string Title, Why; }
    public sealed class ApplyResult
    {
        public int Done, Skipped; public string Tx, Stopped;
        public List<Note> Notes = new List<Note>();
    }

    // One chat that could be brought back into one account.
    public sealed class Candidate
    {
        public Account Target; public string SessionId, Title, Project, Blocked;     // Blocked: why it cannot be restored
        public bool Missing;             // it disappeared (otherwise it is only known from a backup)
        public Card FromBackup;          // null = the copy of another account is used
        public DateTime? Time;
        public List<KeyValuePair<Backup, BackupText>> Texts = new List<KeyValuePair<Backup, BackupText>>();   // transcripts to put back first
        public string Key { get { return Ledger.K(Target, SessionId); } }
    }

    public sealed class Engine
    {
        public readonly Env Env;
        public readonly Settings Settings = new Settings();
        public Ledger Ledger = new Ledger();
        public string StateProblem;
        readonly IDesktopProbe _probe;
        public Action<string> Fault;   // test hook; null in production
        public volatile bool StopRequested;   // set on exit: finish the current card, start no other
        public volatile bool Halt;            // set by the Stop button: the same, for the job that is running now
        public Action<int, int> Progress;     // cards done, cards planned
        const int Schema = 3, LedgerSchemaV4 = 2;

        string SettingsFile { get { return Path.Combine(Env.StateDir, "settings.json"); } }
        string LedgerFile { get { return Path.Combine(Env.StateDir, "ledger.json"); } }
        string PauseFile { get { return Path.Combine(Env.StateDir, "paused"); } }
        public string OwnBackups { get { return Path.Combine(Env.StateDir, "backups"); } }
        string JournalDir { get { return Path.Combine(Env.StateDir, "journal"); } }
        public string LogFile { get { return Path.Combine(Env.StateDir, "logs", "sync.log"); } }

        public Engine(Env env, IDesktopProbe probe)
        {
            Env = env; _probe = probe;
            LoadSettings();
            LoadLedger();
            Settings.Paused = File.Exists(PauseFile);
            Recover();
            _canUndo = LastTx() != null;
        }

        public bool DesktopRunning { get { return _probe.IsRunning(); } }
        public List<Account> Scan() { return Reader().Scan(Settings.Approved.ContainsKey); }
        Scanner Reader() { return new Scanner(Env) { Accepted = new HashSet<string>(Settings.AcceptedKeys, StringComparer.Ordinal) }; }
        public List<Account> ScanNames() { return new Scanner(Env).Scan(k => false); }        // folder names only; opens no file
        public List<Account> ScanForApproval() { return Reader().Scan(k => true); }   // only when the user opens Manage Accounts
        public List<Item> Preview(List<Account> accounts) { return Planner.Build(accounts, Settings.Approved.Keys, Ledger); }

        // ---------- state ----------
        static bool IsBadState(Exception e) { return e is IOException || e is InvalidDataException || e is JsonFormatException || e is UnauthorizedAccessException || e is ArgumentException; }

        void LoadSettings()
        {
            if (!File.Exists(SettingsFile)) return;
            try
            {
                var d = ReadState(SettingsFile);
                foreach (var m in Need(d, "approved", JType.Object).Members) Settings.Approved[m.Key] = m.Value.Str ?? "";
                Settings.BackupPlace = d.GetString("backupPlace");
                foreach (var k in Need(d, "acceptedKeys", JType.Array).Items) if (k.Type == JType.String) Settings.AcceptedKeys.Add(k.Str);
                Settings.LiveWrites = d.GetBool("liveWrites"); Settings.Validated = d.GetBool("validated");
                Settings.Automatic = d.GetBool("automatic"); Settings.AllAccounts = d.GetBool("allAccounts"); Settings.Baseline = d.GetBool("baseline");
                var ex = d.Get("excluded"); if (ex != null && ex.Type == JType.Array) foreach (var k in ex.Items) if (k.Type == JType.String) Settings.Excluded.Add(k.Str);
            }
            catch (Exception e) { if (!IsBadState(e)) throw; Distrust(SettingsFile, e); Settings.Approved.Clear(); Settings.AcceptedKeys.Clear(); }
        }
        void LoadLedger()
        {
            try
            {
                if (File.Exists(LedgerFile))
                    foreach (var m in Need(ReadState(LedgerFile, LedgerSchemaV4), "sessions", JType.Object).Members)
                        Ledger.Map[m.Key] = ReadEntry(m.Value);
                else if (Settings.LiveWrites) throw new InvalidDataException("ledger is missing");
            }
            catch (Exception e) { if (!IsBadState(e)) throw; Distrust(LedgerFile, e); Ledger = new Ledger(); Settings.Approved.Clear(); }
        }
        // Fail closed: back to dry-run. The unreadable file is kept for inspection; the other file is not touched.
        void Distrust(string file, Exception e)
        {
            StateProblem = e.Message;
            Settings.LiveWrites = Settings.Automatic = Settings.Validated = Settings.AllAccounts = false;
            try { if (File.Exists(file)) File.Move(file, file + ".bad-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            Log("state unreadable: " + Path.GetFileName(file) + "; back to dry-run");
        }
        static JNode ReadState(string f, int alsoAccept = Schema)
        {
            var d = Json.Parse(Files.Text(Files.ReadShared(f, 64 << 20, false)));
            if (d.GetLong("schema") != Schema && d.GetLong("schema") != alsoAccept) throw new InvalidDataException("unsupported state version");
            return d;
        }
        static JNode Need(JNode d, string k, JType t)
        {
            var n = d.Get(k);
            if (n == null || n.Type != t) throw new InvalidDataException("state field '" + k + "' is invalid");
            return n;
        }
        public void SaveSettings()
        {
            SaveLedger();
            Files.SaveState(SettingsFile, Json.Object(new[] {
                Json.M("schema", Json.L(Schema)),
                Json.M("approved", Json.Object(Settings.Approved.Select(a => Json.M(a.Key, Json.Quote(a.Value))))),
                Json.M("acceptedKeys", Json.Array(Settings.AcceptedKeys.Select(Json.Quote))),
                Json.M("liveWrites", Json.B(Settings.LiveWrites)), Json.M("validated", Json.B(Settings.Validated)),
                Json.M("automatic", Json.B(Settings.Automatic)), Json.M("allAccounts", Json.B(Settings.AllAccounts)), Json.M("baseline", Json.B(Settings.Baseline)), Json.M("excluded", Json.Array(Settings.Excluded.Select(Json.Quote))), Json.M("backupPlace", Json.Quote(Settings.BackupPlace)) }));
            StateProblem = null;
        }
        void SaveLedger()
        {
            Files.SaveState(LedgerFile, Json.Object(new[] { Json.M("schema", Json.L(Schema)),
                Json.M("sessions", Json.Object(Ledger.Map.Select(e => Json.M(e.Key, Entry(e.Value))))) }));
        }
        static string Entry(LedgerEntry e) { return e == null ? "null" : Json.Object(new[] { Json.M("title", Json.Quote(e.Title)), Json.M("cli", Json.Quote(e.Cli)), Json.M("dismissed", Json.B(e.Dismissed)) }); }

        // Takes effect at once, also while a sync runs in another thread: the running card is finished and no other is started.
        // It lives in a file of its own, so it needs no lock and survives a crash.
        public void SetPaused(bool on) { Halt = on; Remember(on); }
        void Remember(bool paused)
        {
            Settings.Paused = paused;
            try { if (paused) { Directory.CreateDirectory(Env.StateDir); File.WriteAllText(PauseFile, ""); } else if (File.Exists(PauseFile)) File.Delete(PauseFile); }
            catch (IOException) { Log("pause state not saved"); } catch (UnauthorizedAccessException) { Log("pause state not saved"); }
        }

        // The user's one-time consent: every account on this PC, now and later, is synced automatically. Accounts the user unticks stay out.
        public void EnableAll()
        {
            Settings.AllAccounts = Settings.LiveWrites = Settings.Validated = Settings.Automatic = true;
            Settings.Baseline = true; SetPaused(false); Halt = false;
            Discover(); SaveSettings();
        }
        // Claude differs between computers and versions. The first complete look after the consent records the fields and file names
        // that this computer already has. They are still never copied. Anything that appears later stops the sync until the user accepts it.
        public bool TakeBaseline(List<Account> accounts)
        {
            if (!Settings.Baseline || !accounts.Any(a => Settings.Approved.ContainsKey(a.Key) && a.Cards.Values.Any(c => c.Problem == null))) return false;
            var fresh = NewThings(accounts); foreach (string n in fresh) Settings.AcceptedKeys.Add(n);
            Settings.Baseline = false; SaveSettings();
            if (fresh.Count > 0) Log("baseline: " + string.Join(", ", fresh));
            return fresh.Count > 0;
        }
        // New fields, and unknown file or folder names, in approved accounts.
        public List<string> NewThings(List<Account> accounts)
        {
            return accounts.Where(a => Settings.Approved.ContainsKey(a.Key)).SelectMany(a => a.UnknownNames.Concat(a.Cards.Values.Where(c => c.Problem == null).SelectMany(c => c.UnknownKeys)))
                .Where(k => !Settings.AcceptedKeys.Contains(k)).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        }
        // Approves accounts that appeared since the last look. Reads folder names only.
        public bool Discover()
        {
            if (!Settings.AllAccounts) return false;
            var fresh = ScanNames().Where(a => !Settings.Approved.ContainsKey(a.Key) && !Settings.Excluded.Contains(a.Key)).ToList();
            var all = new Dictionary<string, string>(Settings.Approved, StringComparer.Ordinal);      // a copy: the window may be reading the old one
            foreach (var a in fresh)
            {
                int n = all.Count + 1; while (all.ContainsValue("اکانت " + n)) n++;
                all[a.Key] = "اکانت " + n;
            }
            if (fresh.Count > 0) { Settings.Approved = all; SaveSettings(); Log("accounts added " + fresh.Count); }
            return fresh.Count > 0;
        }

        // The user says that these removals were deliberate.
        public void Dismiss(IEnumerable<string> keys)
        {
            foreach (string k in keys) { LedgerEntry e; if (Ledger.Map.TryGetValue(k, out e) && e != null) e.Dismissed = true; }
            SaveLedger();
        }

        // Called by the background monitor in live mode, so removals are noticed between syncs.
        public void Observe(List<Account> accounts)
        {
            if (!Settings.LiveWrites) return;
            var a = Approved(accounts);
            if (Ledger.Observe(a) | Ledger.Settle(a)) SaveLedger();
        }
        List<Account> Approved(List<Account> all) { return all.Where(a => Settings.Approved.ContainsKey(a.Key) && a.LayoutProblem == null).ToList(); }

        // Fields that this version was not validated with, usually after a Claude update.
        public List<string> NewFields(List<Account> accounts)
        {
            return Approved(accounts).SelectMany(a => a.Cards.Values).Where(c => c.Problem == null).SelectMany(c => c.UnknownKeys)
                .Where(k => !Settings.AcceptedKeys.Contains(k)).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        }
        // The user saw the list. Automatic mode has to be earned again.
        public void AcceptFields(IEnumerable<string> names)
        {
            foreach (string n in names) Settings.AcceptedKeys.Add(n);
            if (!Settings.AllAccounts) Settings.Validated = Settings.Automatic = false;
            SaveSettings();
        }

        // ---------- apply ----------
        string StopReason(bool automatic)
        {
            return StopRequested ? "exit" : Halt || (automatic && !Settings.MayRunAutomatically) ? "paused" : _probe.IsRunning() ? "desktop-running" : null;
        }

        // The state of the folders that decisions are based on, as seen by this run. Any difference that this run did not cause
        // leads to a complete new scan and a new plan, and a change is written only if the new plan still contains exactly the same change.
        sealed class Basis { public Dictionary<string, string> Seen; public HashSet<string> Plan; public IDictionary<string, Card> Restores; }

        Dictionary<string, string> Look()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in Env.SessionRoots())
                foreach (string acc in Directory.GetDirectories(root))
                    foreach (string org in Directory.GetDirectories(acc))
                    {
                        if (!Settings.Approved.ContainsKey((root + "|" + Path.GetFileName(acc) + "/" + Path.GetFileName(org)).ToLowerInvariant())) continue;
                        d[org] = "";
                        foreach (var f in new DirectoryInfo(org).EnumerateFileSystemInfos())
                            if (!f.Name.StartsWith(Files.TempPrefix, StringComparison.Ordinal)) d[f.FullName] = Stamp(f);
                    }
            return d;
        }
        static string Stamp(FileSystemInfo f) { var i = f as FileInfo; return i == null ? "folder" : i.Length + "|" + i.LastWriteTimeUtc.Ticks; }
        void Replan(Basis b)
        {
            b.Seen = Look();               // first the look, then the scan: a change in between is found at the next check
            var acc = Scan();
            if (NewFields(acc).Count > 0) throw new StoppedException("new-fields");
            b.Plan = new HashSet<string>(Planner.Build(acc, Settings.Approved.Keys, Ledger, b.Restores).Where(i => i.IsChange).Select(i => i.Sign));
        }

        public ApplyResult Apply(List<Item> plan, bool automatic = false, IDictionary<string, Card> restores = null)
        {
            var r = new ApplyResult();
            if (!Settings.LiveWrites) { r.Stopped = "dry-run"; return r; }
            if ((r.Stopped = StopReason(automatic)) != null) return r;
            var changes = plan.Where(i => i.IsChange).ToList();
            if (changes.Any(i => !Settings.Approved.ContainsKey(i.Target.Key) || (i.Source != null && !Settings.Approved.ContainsKey(i.Source.Key)))) { r.Stopped = "not-approved"; return r; }
            var basis = new Basis { Restores = restores };
            try { Replan(basis); } catch (StoppedException e) { r.Stopped = e.Message; return r; }
            if (changes.Count > 0 && (r.Stopped = EnsureBackup(automatic)) != null) return r;

            string dir = null; List<Op> ops = null;
            if (changes.Count > 0)
            {
                string tx = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                dir = Path.Combine(JournalDir, tx);
                ops = WriteJournal(dir, changes);
                r.Tx = tx;
                Hit("journaled");
                var written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // this transaction's own writes
                for (int n = 0; n < changes.Count; n++)
                {
                    var i = changes[n]; int index = n;
                    if (Progress != null) Progress(n, changes.Count);
                    try
                    {
                        Files.Retry(() => Write(i, index, dir, ops[index], basis, written, automatic));
                        r.Done++; Hit("written");
                    }
                    catch (StoppedException e) { Record(dir, "refused", n, null, null); r.Stopped = e.Message; break; }
                    catch (Exception e)
                    {
                        if (!(e is ConflictException || e is IOException || e is UnauthorizedAccessException)) throw;
                        Record(dir, "refused", n, null, null);
                        r.Skipped++; r.Notes.Add(new Note { Title = i.Title, Why = e is ConflictException ? e.Message : Why.Locked });
                        Log("skip " + Tag(i) + " (" + e.GetType().Name + ")");
                    }
                }
            }
            var after = Approved(Scan());
            Ledger.Observe(after); Ledger.Settle(after);
            SaveLedger();                  // before "committed": a crash here is still repaired by Recover
            Hit("ledger-saved");
            if (dir != null)
            {
                Finish(dir, ops);
                Log("tx " + r.Tx + " done=" + r.Done + " skipped=" + r.Skipped + (r.Stopped == null ? "" : " stopped=" + r.Stopped));
                Prune();
            }
            return r;
        }

        void Write(Item i, int index, string dir, Op op, Basis basis, Dictionary<string, string> written, bool automatic)
        {
            string file = i.TargetFile, id = null;
            CheckContained(i.Target.Root, file);          // before even a temporary file is created there
            Action<string> ready = tmp =>
            {
                string stop = StopReason(automatic);
                if (stop != null) throw new StoppedException(stop);
                CheckItem(i, basis, written);
                id = Files.Id(tmp);
                if (id == null) throw new ConflictException(Why.Locked);      // without the file number, undo could not prove ownership
                Record(dir, "intent", index, id, Path.GetFileName(tmp));
                Hit("intent");
                if (_probe.IsRunning()) throw new StoppedException("desktop-running");   // the very last look
            };
            if (i.TargetCard == null) Files.AtomicCreate(file, i.NewContent, ready); else Files.AtomicReplace(file, i.NewContent, i.TargetCard.Sha, ready);
            op.Ours = true; op.Id = id;
            written[file] = Files.Sha(i.NewContent);
            Hit("moved");
            Record(dir, "done", index, id, null);
            basis.Seen[file] = Stamp(new FileInfo(file));
        }

        // Everything the decision was based on is checked again, after the new content is on disk and right before it is put in place.
        void CheckItem(Item i, Basis basis, Dictionary<string, string> written)
        {
            string file = i.TargetFile;
            CheckContained(i.Target.Root, file);
            if (!Settings.Approved.ContainsKey(i.Target.Key)) throw new ConflictException(Why.Decision);
            foreach (var c in new[] { i.SourceCard, i.TitleCard })
            {
                if (c == null || c.File == null) continue;
                string now = Files.ShaOfFile(c.File), own;
                if (now != c.Sha && !(written.TryGetValue(c.File, out own) && now == own)) throw new ConflictException(now == null ? Why.SourceDeleted : Why.SourceChanged);
            }
            var ids = new List<string>(i.SourceCard.Prior) { i.SessionId.Substring(6), i.SourceCard.CliSessionId };
            if (i.Source != null && ids.Any(x => File.Exists(Path.Combine(i.Source.Dir, "deleted_" + x)))) throw new ConflictException(Why.SourceDeleted);
            if (ids.Any(x => File.Exists(Path.Combine(i.Target.Dir, "deleted_" + x)))) throw new ConflictException(Why.Deleted);
            if (i.SourceCard.Remote || (i.TargetCard != null && i.TargetCard.Remote)) throw new ConflictException(Why.Remote);
            if (i.TargetCard == null && File.Exists(file)) throw new ConflictException(Why.TargetAppeared);
            string bad = new Scanner(Env).Verify(i.SourceCard, true);       // transcript, conversation ID and project folder, read again now
            if (bad != null) throw new ConflictException(bad);
            var seen = Look(); string s;
            if (seen.Count != basis.Seen.Count || seen.Any(x => !basis.Seen.TryGetValue(x.Key, out s) || s != x.Value)) Replan(basis);
            if (!basis.Plan.Contains(i.Sign)) throw new ConflictException(Why.Decision);
        }

        static void CheckContained(string root, string file)
        {
            string org = Path.GetDirectoryName(file), acc = Path.GetDirectoryName(org);
            if (!Scanner.IsCardName(Path.GetFileName(file)) || !Scanner.GuidRx.IsMatch(Path.GetFileName(org)) || !Scanner.GuidRx.IsMatch(Path.GetFileName(acc))) throw new ConflictException(Why.BadPath);
            if (!string.Equals(Path.GetDirectoryName(acc), root, StringComparison.OrdinalIgnoreCase)) throw new ConflictException(Why.BadPath);
            foreach (string d in new[] { root, acc, org }) if (!Directory.Exists(d) || Files.IsReparse(d)) throw new ConflictException(Why.Link);
        }

        // ---------- journal ----------
        // Id: the number of the file this tool wrote. Ours: this tool recorded the write itself. Done: ours, and still in place unchanged at the end of the run.
        sealed class Op { public string File, Root, Account, Pre, Post, Image, LedgerKey, Id; public LedgerEntry Before, After; public bool Done, Ours, FromBackup; }

        List<Op> WriteJournal(string dir, List<Item> changes)
        {
            Directory.CreateDirectory(dir);
            var ops = new List<Op>();
            foreach (var i in changes)
            {
                var n = Json.Parse(Files.Text(i.NewContent));
                var op = new Op { File = i.TargetFile, Root = i.Target.Root, Account = i.Target.Key, Post = Files.Sha(i.NewContent), FromBackup = i.Source == null, LedgerKey = Ledger.K(i.Target, i.SessionId),
                    Before = Ledger.Get(i.Target, i.SessionId), After = new LedgerEntry(n.GetString("title"), n.GetString("cliSessionId")) };
                if (i.TargetCard != null)
                {
                    byte[] pre = Files.ReadShared(i.TargetFile, Scanner.MaxCardBytes, false);
                    op.Pre = Files.Sha(pre); op.Image = ops.Count + ".pre";
                    Files.AtomicCreate(Path.Combine(dir, op.Image), pre);
                }
                ops.Add(op);
            }
            SaveManifest(dir, "prepared", ops);
            return ops;
        }
        // The checksum finds damage and casual edits. It is not a signature: see SECURITY.md.
        static void SaveManifest(string dir, string phase, List<Op> ops)
        {
            string o = Json.Array(ops.Select(x => Json.Object(new[] {
                Json.M("file", Json.Quote(x.File)), Json.M("root", Json.Quote(x.Root)), Json.M("account", Json.Quote(x.Account)), Json.M("pre", Json.Quote(x.Pre)), Json.M("post", Json.Quote(x.Post)), Json.M("image", Json.Quote(x.Image)),
                Json.M("ledgerKey", Json.Quote(x.LedgerKey)), Json.M("before", Entry(x.Before)), Json.M("after", Entry(x.After)), Json.M("id", Json.Quote(x.Id)), Json.M("fromBackup", Json.B(x.FromBackup)), Json.M("done", Json.B(x.Done)) })));
            Files.SaveState(Path.Combine(dir, "manifest.json"), Json.Object(new[] { Json.M("schema", Json.L(Schema)), Json.M("phase", Json.Quote(phase)), Json.M("sum", Json.Quote(Files.Sha(Files.Utf8(phase + o)))), Json.M("ops", o) }));
        }
        static LedgerEntry ReadEntry(JNode n) { return n != null && n.Type == JType.Object ? new LedgerEntry(n.GetString("title"), n.GetString("cli"), n.GetBool("dismissed")) : null; }
        static string LoadManifest(string dir, List<Op> ops)
        {
            var d = ReadState(Path.Combine(dir, "manifest.json"));
            var list = Need(d, "ops", JType.Array);
            string phase = d.GetString("phase");
            if (d.GetString("sum") != Files.Sha(Files.Utf8(phase + list.Raw))) throw new InvalidDataException("journal checksum does not match");
            foreach (var n in list.Items)
            {
                var op = new Op { File = n.GetString("file"), Root = n.GetString("root"), Account = n.GetString("account"), Pre = n.GetString("pre"), Post = n.GetString("post"), Image = n.GetString("image"), LedgerKey = n.GetString("ledgerKey"),
                    Before = ReadEntry(n.Get("before")), After = ReadEntry(n.Get("after")), Id = n.GetString("id"), FromBackup = n.GetBool("fromBackup"), Done = n.GetBool("done") };
                if (op.File == null || op.Root == null || op.Account == null || op.Post == null || op.LedgerKey == null || (op.Pre != null && op.Image == null) || (op.Done && op.Id == null)) throw new InvalidDataException("journal entry is incomplete");
                ops.Add(op);
            }
            return phase;
        }
        // One line per step, flushed to disk: "intent n fileId tempName" before a write, "done n fileId" after it, "refused n" if it did not happen.
        // Undo and recovery believe this record, not the mere fact that a file has the expected content.
        static void Record(string dir, string step, int index, string id, string temp)
        {
            byte[] b = Files.Utf8(step + " " + Json.L(index) + (id == null ? "" : " " + id) + (temp == null ? "" : " " + temp) + "\n");
            using (var f = new FileStream(Path.Combine(dir, "progress"), FileMode.Append, FileAccess.Write, FileShare.Read, 64, FileOptions.WriteThrough)) { f.Write(b, 0, b.Length); f.Flush(true); }
        }
        // Finds out after a crash which writes this tool really made. The result tells which of them are gone again.
        static bool[] ReadRecord(string dir, List<Op> ops)
        {
            var removed = new bool[ops.Count]; var last = new string[ops.Count][]; string p = Path.Combine(dir, "progress");
            if (File.Exists(p))
                foreach (string line in Files.Text(Files.ReadShared(p, 16 << 20, false)).Split('\n'))
                {
                    var w = line.Split(' '); int n;
                    if (w.Length >= 2 && int.TryParse(w[1], NumberStyles.None, CultureInfo.InvariantCulture, out n) && n < ops.Count) last[n] = w;
                }
            for (int n = 0; n < ops.Count; n++)
            {
                var w = last[n]; var o = ops[n];
                if (w == null || w.Length < 3) continue;          // never started, or refused
                o.Id = w[2];
                if (w[0] == "done") o.Ours = true;
                else if (w[0] == "intent" && w.Length == 4)
                {
                    string temp = Path.Combine(Path.GetDirectoryName(o.File), Path.GetFileName(w[3])), bak = Path.ChangeExtension(temp, ".bak");
                    if (File.Exists(temp))             // it never reached its place
                    {
                        if (o.Pre != null && !File.Exists(o.File) && File.Exists(bak)) File.Move(bak, o.File);     // replace cut in half: the old card goes back
                        continue;
                    }
                    o.Ours = !File.Exists(o.File) || Files.Id(o.File) == o.Id;        // the temporary file was moved: it is the card now, or it was and the card is gone
                }
                removed[n] = o.Ours && !File.Exists(o.File);
            }
            return removed;
        }
        bool InKnownAccount(Op o) { return Env.SessionRoots().Contains(o.Root, StringComparer.OrdinalIgnoreCase) && string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(o.File))), o.Root, StringComparison.OrdinalIgnoreCase); }

        void Finish(string dir, List<Op> ops)
        {
            CleanTemps(dir, ops);
            foreach (var o in ops) o.Done = o.Ours && IsStillOurs(o);
            SaveManifest(dir, "committed", ops);
            _canUndo = LastTx() != null;
        }
        static bool IsStillOurs(Op o)
        {
            try { return o.Id != null && Files.ShaOfFile(o.File) == o.Post && Files.Id(o.File) == o.Id; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
        // Leftovers of this tool only. A set-aside card that is not a known before-image is kept in the journal, never deleted.
        void CleanTemps(string dir, List<Op> ops)
        {
            foreach (string d in ops.Where(InKnownAccount).Select(o => Path.GetDirectoryName(o.File)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(d) || Files.IsReparse(d)) continue;
                foreach (string t in Directory.GetFiles(d, Files.TempPrefix + "*"))
                    try
                    {
                        if (t.EndsWith(".tmp", StringComparison.Ordinal) || ops.Any(o => o.Pre != null && o.Pre == Files.ShaOfFile(t))) File.Delete(t);
                        else File.Move(t, Path.Combine(dir, "kept-" + Path.GetFileName(t).Substring(Files.TempPrefix.Length)));
                    }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // After a crash: every write is atomic, so each file is either old or new. Record which, and remember added cards.
        void Recover()
        {
            if (!Directory.Exists(JournalDir)) return;
            foreach (string dir in Directory.GetDirectories(JournalDir))
                try
                {
                    var ops = new List<Op>();
                    if (!File.Exists(Path.Combine(dir, "manifest.json"))) { Directory.Delete(dir, true); continue; } // crashed before any write
                    string phase = LoadManifest(dir, ops);
                    if (phase == "undoing") foreach (var o in ops) if (o.Done) FinishHalfRevert(dir, o);
                    if (phase != "prepared") continue;
                    if (!ops.All(InKnownAccount)) throw new InvalidDataException("unknown sidebar folder");
                    var removed = ReadRecord(dir, ops);
                    CleanTemps(dir, ops);
                    for (int i = 0; i < ops.Count; i++)
                        if (removed[i] || (ops[i].Ours && IsStillOurs(ops[i]))) Ledger.Map[ops[i].LedgerKey] = ops[i].After;
                    SaveLedger();
                    Finish(dir, ops);
                    Log("recovered tx " + Path.GetFileName(dir) + " done=" + ops.Count(o => o.Done));
                }
                catch (Exception e)
                {
                    if (!IsBadState(e) && !(e is ConflictException)) throw;
                    Log("journal entry unreadable: " + Path.GetFileName(dir));
                }
        }

        string LastTx()
        {
            if (!Directory.Exists(JournalDir)) return null;
            foreach (string dir in Directory.GetDirectories(JournalDir).OrderByDescending(x => x, StringComparer.Ordinal))
            {
                var ops = new List<Op>();
                try { string p = LoadManifest(dir, ops); if ((p == "committed" || p == "undoing") && ops.Any(o => o.Done)) return dir; }
                catch (Exception e) { if (!IsBadState(e)) throw; }
            }
            return null;
        }
        volatile bool _canUndo;
        public bool CanUndo { get { return _canUndo; } }

        // Reverts the last transaction: only writes that this tool recorded, and only while the very file it wrote is still there, unchanged.
        // Records that Claude changed in the meantime are left alone.
        // Whatever could not be reverted for a passing reason (locked file, Desktop opened) stays undoable.
        public ApplyResult Undo()
        {
            var r = new ApplyResult();
            if (_probe.IsRunning()) { r.Stopped = "desktop-running"; return r; }
            string dir = LastTx();
            if (dir == null) { r.Stopped = "nothing"; return r; }
            var ops = new List<Op>(); LoadManifest(dir, ops);
            if (ops.Any(o => o.Done && !Settings.Approved.ContainsKey(o.Account))) { r.Stopped = "not-approved"; return r; }
            Settings.Automatic = Settings.Validated = false; Remember(true);   // otherwise automation would redo it
            SaveSettings();
            SaveManifest(dir, "undoing", ops);
            Hit("reverting");
            foreach (var o in ops.Where(x => x.Done))
            {
                if ((r.Stopped = StopReason(false)) != null) break;
                try
                {
                    Files.Retry(() => Revert(dir, o));
                    if (o.Before == null) Ledger.Map.Remove(o.LedgerKey); else Ledger.Map[o.LedgerKey] = o.Before;
                    o.Done = false; r.Done++;
                }
                catch (Exception e)
                {
                    if (!(e is ConflictException || e is IOException || e is UnauthorizedAccessException || e is JsonFormatException || e is ArgumentException)) throw;
                    if (!(e is IOException || e is UnauthorizedAccessException)) o.Done = false;       // permanent: the newer version wins
                    r.Skipped++; r.Notes.Add(new Note { Title = o.After == null ? "" : o.After.Title, Why = e is ConflictException ? e.Message : e is IOException || e is UnauthorizedAccessException ? Why.Locked : Why.JournalDamaged });
                }
                Hit("reverted");
            }
            SaveLedger();
            SaveManifest(dir, ops.Any(o => o.Done) ? "committed" : "undone", ops);
            _canUndo = LastTx() != null;
            Log("undo " + Path.GetFileName(dir) + " done=" + r.Done + " skipped=" + r.Skipped);
            return r;
        }
        void Revert(string dir, Op o)
        {
            CheckContained(o.Root, o.File);
            string key = o.Root + "|" + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(o.File))) + "/" + Path.GetFileName(Path.GetDirectoryName(o.File));
            if (!InKnownAccount(o) || !string.Equals(key, o.Account, StringComparison.OrdinalIgnoreCase)) throw new ConflictException(Why.BadPath);
            string now = Files.ShaOfFile(o.File), sid = Path.GetFileNameWithoutExtension(o.File);
            // Our card is gone. If this undo removed it before a crash, all is well. If someone else did, it counts as removed and is not planned again.
            if (now == null && o.Pre == null && !File.Exists(KeptCopy(dir, o.Post))) throw new ConflictException(Why.TargetChanged);
            if (now == o.Pre) return;                       // already reverted before a crash
            if (now == null && FinishHalfRevert(dir, o)) return;
            if (now != o.Post) throw new ConflictException(Why.TargetChanged);
            if (o.Id == null || Files.Id(o.File) != o.Id) throw new ConflictException(Why.NotOurs);
            if (o.Pre == null)
            {
                byte[] cur = Files.ReadShared(o.File, Scanner.MaxCardBytes, false);
                bool known = o.FromBackup ? AllBackups().Any(b => b.Cards.Any(c => c.Account == o.Account && c.SessionId == sid && c.Sha == o.Post)) : CardWriter.IsOurs(Json.Parse(Files.Text(cur)), sid);
                if (!known) throw new ConflictException(Why.NotOurs);
                Keep(dir, cur);
                Files.AtomicDelete(o.File, o.Post, o.Id);
                return;
            }
            byte[] pre = PreImage(dir, o);
            Keep(dir, Files.ReadShared(o.File, Scanner.MaxCardBytes, false));
            Files.AtomicReplace(o.File, pre, o.Post, tmp => { if (Files.Id(o.File) != o.Id) throw new ConflictException(Why.NotOurs); });
        }
        // Undo never destroys the only copy of anything.
        static string KeptCopy(string dir, string sha) { return Path.Combine(dir, "undone-" + sha.Substring(0, 16) + ".json"); }
        static void Keep(string dir, byte[] data) { string f = KeptCopy(dir, Files.Sha(data)); if (!File.Exists(f)) Files.AtomicCreate(f, data); }
        static byte[] PreImage(string dir, Op o)
        {
            byte[] pre = Files.ReadShared(Path.Combine(dir, Path.GetFileName(o.Image)), Scanner.MaxCardBytes, false);
            if (Files.Sha(pre) != o.Pre) throw new ConflictException(Why.JournalDamaged);
            if (Json.Parse(Files.Text(pre)).GetString("sessionId") != Path.GetFileNameWithoutExtension(o.File)) throw new ConflictException(Why.JournalDamaged);
            return pre;
        }

        // An undo that a crash cut in half: our version is set aside in the same folder and the old one is not back yet.
        bool FinishHalfRevert(string dir, Op o)
        {
            if (o.Pre == null || o.Id == null || !InKnownAccount(o) || File.Exists(o.File) || !Directory.Exists(Path.GetDirectoryName(o.File))) return false;
            string bak = Directory.GetFiles(Path.GetDirectoryName(o.File), Files.TempPrefix + "*.bak").FirstOrDefault(f => Files.Id(f) == o.Id);
            if (bak == null) return false;
            Files.AtomicCreate(o.File, PreImage(dir, o)); Files.TryDelete(bak);
            return true;
        }

        // ---------- backup and restore ----------
        public List<Backup> AllBackups() { return Backups.List(new[] { OwnBackups, Settings.BackupPlace }); }

        // Nothing is written to the sidebar unless a backup of these accounts exists. At most one per day.
        string EnsureBackup(bool automatic)
        {
            var acc = Approved(Scan());
            if (Backups.List(new[] { OwnBackups }).Any(b => b.Time > DateTime.UtcNow.AddHours(-24) && b.Time <= DateTime.UtcNow.AddMinutes(5) && acc.All(a => b.Accounts.Contains(a.Key)))) return null;
            try
            {
                var r = Backups.Create(OwnBackups, acc, null, new Scanner(Env), true, () => StopReason(automatic), null);
                if (r.Backup != null) { Log("backup cards=" + r.Cards); Hit("backed-up"); }
                return r.Stopped;
            }
            catch (IOException) { Log("backup failed"); return "backup-failed"; }
            catch (UnauthorizedAccessException) { Log("backup failed"); return "backup-failed"; }
        }

        // On the user's request. sessionIds = chats whose transcripts are included (null = cards only).
        public BackupResult MakeBackup(string place, ICollection<string> sessionIds)
        {
            string s = StopReason(false) ?? (Settings.Approved.Count == 0 ? "no-accounts" : Backups.PlaceProblem(Env, place));
            if (s != null) return new BackupResult { Stopped = s };
            var acc = Approved(Scan());
            var texts = sessionIds == null ? null : acc.SelectMany(a => a.Cards.Values).Where(c => c.Problem == null && !c.Remote && sessionIds.Contains(c.SessionId)).ToList();
            var r = Backups.Create(place, acc, texts, new Scanner(Env), false, () => StopReason(false), Progress);
            if (r.Backup != null && !Scanner.Same(place, OwnBackups)) { Settings.BackupPlace = place; SaveSettings(); }
            Log("manual backup cards=" + r.Cards + " texts=" + r.Texts + (r.Stopped == null ? "" : " stopped=" + r.Stopped));
            return r;
        }

        // Every chat that is absent from an approved account, was not deliberately deleted, and is still known from another account or a backup.
        public List<Candidate> Candidates()
        {
            var acc = Scan(); var mine = Approved(acc); var items = Preview(acc); var l = new List<Candidate>(); var backups = AllBackups(); var sc = new Scanner(Env);
            foreach (var i in items.Where(x => x.Kind == Kind.Missing))
                l.Add(new Candidate { Target = i.Target, SessionId = i.SessionId, Title = i.Title, Project = i.Project, Missing = true, Blocked = i.SourceCard != null ? null : Why.NotInBackup });
            var skip = new HashSet<string>(items.Where(x => x.Kind != Kind.Missing).Select(x => x.Key));     // planned, deleted, dismissed, duplicate and so on
            foreach (var b in backups) foreach (var c in b.Cards)
            {
                var a = mine.FirstOrDefault(x => x.Key == c.Account); if (a == null) continue;
                string key = Ledger.K(a, c.SessionId);
                if (a.Cards.ContainsKey(c.SessionId) || skip.Contains(key)) continue;
                var known = l.FirstOrDefault(x => x.Key == key);
                if (known != null && known.Blocked != Why.NotInBackup) continue;          // the newest backup was already used
                Card card;
                try { card = Scanner.FromBytes(c.SessionId, Backups.ReadCard(b, c)); } catch (IOException) { continue; } catch (InvalidDataException) { continue; } catch (UnauthorizedAccessException) { continue; }
                if (card.Problem != null || Scanner.IsDeleted(a, card)) continue;
                if (known == null) l.Add(known = new Candidate { Target = a, SessionId = c.SessionId });
                known.Title = card.Title; known.Project = card.Cwd; known.FromBackup = card; known.Time = b.Time;
                known.Blocked = sc.Verify(card, true);
                if (known.Blocked != Why.NoText) continue;
                // The conversation itself is gone too. Take it, and its earlier parts, from the newest backup that has them.
                foreach (string cli in card.Prior.Concat(new[] { card.CliSessionId }))
                {
                    if (sc.FindTranscripts(cli).Count > 0) continue;
                    var src = backups.SelectMany(x => x.Texts.Select(t => new KeyValuePair<Backup, BackupText>(x, t))).FirstOrDefault(x => Scanner.Same(x.Value.Cli, cli));
                    if (src.Value != null) { known.Texts.Add(src); if (cli == card.CliSessionId) known.Blocked = null; }
                }
            }
            return l.OrderBy(x => x.Blocked != null).ThenBy(x => x.Title, StringComparer.CurrentCulture).ToList();
        }

        public ApplyResult Restore(List<Candidate> chosen)
        {
            var r = new ApplyResult();
            if (!Settings.LiveWrites) { r.Stopped = "dry-run"; return r; }
            if ((r.Stopped = StopReason(false)) != null) return r;
            var sc = new Scanner(Env); var map = new Dictionary<string, Card>(StringComparer.Ordinal); var refused = new List<Note>();
            foreach (var c in chosen)
            {
                if ((r.Stopped = StopReason(false)) != null) return r;
                try
                {
                    if (c.Blocked != null) throw new ConflictException(c.Blocked);
                    foreach (var t in c.Texts) if (sc.FindTranscripts(t.Value.Cli).Count == 0) Backups.RestoreText(Env, sc, t.Key, t.Value);
                    if (c.FromBackup != null) { c.FromBackup.NotEligible = sc.Verify(c.FromBackup, true); if (c.FromBackup.NotEligible != null) throw new ConflictException(c.FromBackup.NotEligible); }
                    map[c.Key] = c.FromBackup;
                }
                catch (Exception e)
                {
                    if (!(e is ConflictException || e is IOException || e is UnauthorizedAccessException)) throw;
                    refused.Add(new Note { Title = c.Title, Why = e is ConflictException ? e.Message : Why.Locked });
                }
            }
            var all = Planner.Build(Scan(), Settings.Approved.Keys, Ledger, map); var plan = all.Where(i => i.Kind == Kind.Restore).ToList();
            foreach (var c in chosen.Where(x => map.ContainsKey(x.Key) && !plan.Any(i => i.Key == x.Key)))
            {
                var i = all.FirstOrDefault(x => x.Key == c.Key);
                refused.Add(new Note { Title = c.Title, Why = i == null || i.Detail == null ? Why.Decision : i.Detail });
            }
            r = Apply(plan, false, map);
            r.Skipped += refused.Count; r.Notes.AddRange(refused);
            return r;
        }

        void Prune()
        {
            foreach (string d in Directory.GetDirectories(JournalDir).OrderByDescending(x => x, StringComparer.Ordinal).Skip(50)) Directory.Delete(d, true);
        }

        void Hit(string point) { if (Fault != null) Fault(point); }
        static string Tag(Item i) { return i.Kind + " " + i.SessionId.Substring(6, 8) + " -> " + i.Target.Id.Substring(0, 8); }

        // No titles, paths or message text in the log.
        public void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile));
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 1 << 20) { File.Copy(LogFile, LogFile + ".1", true); File.Delete(LogFile); }
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + line + Environment.NewLine);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
