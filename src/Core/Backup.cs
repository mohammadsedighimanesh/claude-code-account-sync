// Backups of sidebar cards and, if the user wants, of transcripts. Creates files in its own folder only.
// Layout: <place>\<time>\manifest.json, <place>\<time>\cards\<n>\local_*.json, <place>\texts\<id>-<hash>.jsonl (shared by all backups in that place)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SidebarSync.Core
{
    public sealed class BackupCard { public string Account, SessionId, Title, File, Sha; }
    public sealed class BackupText { public string Cli, Rel, Store, Sha; public long Size; }     // Rel = "<project folder>/<id>.jsonl"
    public sealed class Backup
    {
        public string Dir, Place; public DateTime Time; public bool Automatic;
        public List<string> Accounts = new List<string>(); public List<BackupCard> Cards = new List<BackupCard>(); public List<BackupText> Texts = new List<BackupText>();
    }
    public sealed class BackupResult { public Backup Backup; public string Stopped; public int Cards, Texts, Reused; public long Bytes; public List<string> Notes = new List<string>(); }

    public static class Backups
    {
        const int Schema = 1, KeepAutomatic = 14;
        const string Manifest = "manifest.json", PartPrefix = ".part-";

        // A backup never goes into Claude's own folders or to a network path.
        public static string PlaceProblem(Env env, string place)
        {
            if (string.IsNullOrEmpty(place) || place.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Regex.IsMatch(place, @"^[A-Za-z]:[\\/]")) return "place";
            string p = Scanner.Norm(Path.GetFullPath(place)) + "\\";
            foreach (string claude in env.SessionRoots().Concat(new[] { env.ClaudeConfigDir, Path.Combine(env.LocalAppData, "Claude-Data"), Path.Combine(env.RoamingAppData, "Claude"), Path.Combine(env.LocalAppData, "Packages") }))
                if (p.StartsWith(Scanner.Norm(claude) + "\\", StringComparison.Ordinal)) return "inside-claude";
            return null;
        }

        // 'stop' is asked between two files; a non-null answer ends the job and the unfinished backup is removed.
        // texts: chats whose transcripts are included (null = cards only).
        public static BackupResult Create(string place, List<Account> accounts, List<Card> texts, Scanner scanner, bool automatic, Func<string> stop, Action<int, int> progress)
        {
            var r = new BackupResult(); var b = new Backup { Place = place, Time = DateTime.UtcNow, Automatic = automatic };
            string id = b.Time.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture), part = Path.Combine(place, PartPrefix + id);
            Directory.CreateDirectory(Path.Combine(part, "cards"));
            try
            {
                int n = 0;
                foreach (var a in accounts)
                {
                    b.Accounts.Add(a.Key);
                    string d = Path.Combine(part, "cards", n.ToString(CultureInfo.InvariantCulture)); Directory.CreateDirectory(d);
                    foreach (string f in Directory.GetFiles(a.Dir, "local_*.json"))          // unreadable ones too, exactly as they are
                    {
                        if (!Scanner.IsCardName(Path.GetFileName(f)) || Files.IsReparse(f)) continue;
                        if ((r.Stopped = stop()) != null) return r;
                        byte[] raw = Files.ReadShared(f, 64 << 20, false); string to = Path.Combine(d, Path.GetFileName(f)), sid = Path.GetFileNameWithoutExtension(f);
                        Files.AtomicCreate(to, raw);
                        if (Files.ShaOfFile(to) != Files.Sha(raw)) throw new IOException("backup copy differs");
                        Card c; a.Cards.TryGetValue(sid, out c);
                        b.Cards.Add(new BackupCard { Account = a.Key, SessionId = sid, Title = c == null ? null : c.Title, File = "cards/" + n + "/" + Path.GetFileName(f), Sha = Files.Sha(raw) });
                        r.Cards++;
                    }
                    n++;
                }
                if (texts != null && !CopyTexts(r, b, place, texts, scanner, stop, progress)) return r;
                string body = Body(b);
                Files.SaveState(Path.Combine(part, Manifest), Json.Object(new[] { Json.M("schema", Json.L(Schema)), Json.M("sum", Json.Quote(Files.Sha(Files.Utf8(body)))), Json.M("backup", body) }));
                string final = Path.Combine(place, id);
                for (int i = 0; ; i++)                // a virus scanner may hold a fresh file for a moment
                    try { Directory.Move(part, final); break; }
                    catch (IOException) { if (i >= 10) throw; System.Threading.Thread.Sleep(200); }
                b.Dir = final; r.Backup = b;
                if (automatic) Prune(place);
                return r;
            }
            finally { if (r.Backup == null && Directory.Exists(part)) try { Directory.Delete(part, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        static bool CopyTexts(BackupResult r, Backup b, string place, List<Card> cards, Scanner scanner, Func<string> stop, Action<int, int> progress)
        {
            var files = new List<string>();
            foreach (string cli in cards.SelectMany(c => c.Prior.Concat(new[] { c.CliSessionId })).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var f = scanner.FindTranscripts(cli);
                if (f.Count == 1) files.Add(f[0]); else if (f.Count > 1) r.Notes.Add(Why.ManyTexts);
            }
            string store = Path.Combine(place, "texts"); Directory.CreateDirectory(store);
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(place))).AvailableFreeSpace < files.Sum(f => new FileInfo(f).Length) + (200L << 20)) { r.Stopped = "no-space"; return false; }
            for (int i = 0; i < files.Count; i++)
            {
                if ((r.Stopped = stop()) != null) return false;
                if (progress != null) progress(i, files.Count);
                string cli = Path.GetFileNameWithoutExtension(files[i]), tmp = Path.Combine(store, Files.TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    var before = new FileInfo(files[i]); long size = before.Length; DateTime time = before.LastWriteTimeUtc;
                    string sha = Copy(files[i], tmp); var after = new FileInfo(files[i]);
                    if (after.Length != size || after.LastWriteTimeUtc != time) { r.Notes.Add(Why.TextChanged); continue; }
                    if (ShaOfBig(tmp) != sha) throw new IOException("backup copy differs");
                    string name = cli.ToLowerInvariant() + "-" + sha.Substring(0, 16) + ".jsonl", to = Path.Combine(store, name);
                    if (File.Exists(to) && ShaOfBig(to) == sha) r.Reused++;
                    else
                    {
                        if (File.Exists(to)) File.Move(to, to + ".bad-" + Guid.NewGuid().ToString("N"));
                        File.Move(tmp, to); r.Bytes += size;
                    }
                    b.Texts.Add(new BackupText { Cli = cli, Rel = Path.GetFileName(Path.GetDirectoryName(files[i])) + "/" + cli + ".jsonl", Store = name, Sha = sha, Size = size }); r.Texts++;
                }
                finally { Files.TryDelete(tmp); }
            }
            return true;
        }
        static string Copy(string from, string to)
        {
            using (var s = SHA256.Create())
            using (var i = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var o = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[1 << 20]; int n;
                while ((n = i.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, n); s.TransformBlock(buf, 0, n, null, 0); }
                s.TransformFinalBlock(buf, 0, 0); o.Flush(true); return Files.Hex(s.Hash);
            }
        }
        static string ShaOfBig(string f) { using (var s = SHA256.Create()) using (var i = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return Files.Hex(s.ComputeHash(i)); }

        static string Body(Backup b)
        {
            return Json.Object(new[] {
                Json.M("time", Json.Quote(b.Time.ToString("o", CultureInfo.InvariantCulture))), Json.M("automatic", Json.B(b.Automatic)), Json.M("accounts", Json.Array(b.Accounts.Select(Json.Quote))),
                Json.M("cards", Json.Array(b.Cards.Select(c => Json.Object(new[] { Json.M("account", Json.Quote(c.Account)), Json.M("sessionId", Json.Quote(c.SessionId)), Json.M("title", Json.Quote(c.Title)), Json.M("file", Json.Quote(c.File)), Json.M("sha", Json.Quote(c.Sha)) })))),
                Json.M("texts", Json.Array(b.Texts.Select(t => Json.Object(new[] { Json.M("cli", Json.Quote(t.Cli)), Json.M("rel", Json.Quote(t.Rel)), Json.M("store", Json.Quote(t.Store)), Json.M("sha", Json.Quote(t.Sha)), Json.M("size", Json.L(t.Size)) })))) });
        }

        // Newest first. Unfinished or damaged backups are not listed.
        public static List<Backup> List(IEnumerable<string> places)
        {
            var l = new List<Backup>();
            foreach (string place in places.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(place)) continue;
                foreach (string d in Directory.GetDirectories(place))
                    try { if (File.Exists(Path.Combine(d, Manifest)) && !Path.GetFileName(d).StartsWith(PartPrefix, StringComparison.Ordinal)) l.Add(Load(place, d)); }
                    catch (Exception e) { if (!(e is IOException || e is InvalidDataException || e is JsonFormatException || e is UnauthorizedAccessException || e is ArgumentException || e is FormatException)) throw; }
            }
            return l.OrderByDescending(b => b.Time).ToList();
        }
        static Backup Load(string place, string d)
        {
            var n = Json.Parse(Files.Text(Files.ReadShared(Path.Combine(d, Manifest), 64 << 20, false))); var m = n.Get("backup");
            if (n.GetLong("schema") != Schema || m == null || n.GetString("sum") != Files.Sha(Files.Utf8(m.Raw))) throw new InvalidDataException("backup list is damaged");
            var b = new Backup { Dir = d, Place = place, Time = DateTime.Parse(m.GetString("time") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), Automatic = m.GetBool("automatic") };
            b.Accounts.AddRange(Part(m, "accounts").Select(x => x.Str));
            foreach (var c in Part(m, "cards"))
            {
                var x = new BackupCard { Account = c.GetString("account"), SessionId = c.GetString("sessionId"), Title = c.GetString("title"), File = c.GetString("file"), Sha = c.GetString("sha") };
                if (!Scanner.IsSessionId(x.SessionId) || !Regex.IsMatch(x.File ?? "", "^cards/[0-9]{1,4}/" + x.SessionId + "\\.json\\z")) throw new InvalidDataException("bad entry");
                b.Cards.Add(x);
            }
            foreach (var t in Part(m, "texts"))
            {
                var x = new BackupText { Cli = t.GetString("cli"), Rel = t.GetString("rel"), Store = t.GetString("store"), Sha = t.GetString("sha"), Size = t.GetLong("size") ?? 0 };
                if (!Scanner.GuidRx.IsMatch(x.Cli ?? "") || !SafeRel(x) || !Regex.IsMatch(x.Sha ?? "", "^[0-9a-f]{64}\\z") || x.Store != x.Cli.ToLowerInvariant() + "-" + x.Sha.Substring(0, 16) + ".jsonl") throw new InvalidDataException("bad entry");
                b.Texts.Add(x);
            }
            return b;
        }
        static List<JNode> Part(JNode m, string name) { var n = m.Get(name); if (n == null || n.Type != JType.Array) throw new InvalidDataException("bad entry"); return n.Items; }
        // Exactly one folder name and the transcript's own name. Nothing that could lead elsewhere.
        static bool SafeRel(BackupText x)
        {
            var p = (x.Rel ?? "").Split('/');
            return p.Length == 2 && p[1] == x.Cli + ".jsonl" && p[0].Length > 0 && p[0].TrimEnd('.', ' ') == p[0] && p[0].IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
        public static byte[] ReadCard(Backup b, BackupCard c)
        {
            byte[] raw = Files.ReadShared(Path.Combine(b.Dir, c.File.Replace('/', '\\')), 64 << 20, false);
            if (Files.Sha(raw) != c.Sha) throw new InvalidDataException(Why.BackupDamaged);
            return raw;
        }

        // Puts a missing transcript back. An existing transcript is never touched.
        public static void RestoreText(Env env, Scanner scanner, Backup b, BackupText t)
        {
            if (scanner.FindTranscripts(t.Cli).Count > 0) throw new ConflictException(Why.TextExists);
            if (Directory.Exists(env.ProjectsDir) && Files.IsReparse(env.ProjectsDir)) throw new ConflictException(Why.Link);
            string from = Path.Combine(b.Place, "texts", t.Store), dir = Path.Combine(env.ProjectsDirLong, t.Rel.Split('/')[0]), tmp = Path.Combine(dir, Files.TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");
            if (!File.Exists(from)) throw new ConflictException(Why.BackupDamaged);
            Directory.CreateDirectory(dir);
            if (Files.IsReparse(dir)) throw new ConflictException(Why.Link);
            try
            {
                if (Copy(from, tmp) != t.Sha || ShaOfBig(tmp) != t.Sha) throw new ConflictException(Why.BackupDamaged);
                if (scanner.FindTranscripts(t.Cli).Count > 0) throw new ConflictException(Why.TextExists);
                File.Move(tmp, Path.Combine(dir, t.Cli + ".jsonl"));       // fails if it exists
            }
            finally { Files.TryDelete(tmp); }
        }

        // The very first backup is kept for good, and so is every backup that the user made.
        static void Prune(string place)
        {
            var l = List(new[] { place }); if (l.Count == 0) return;
            string first = l[l.Count - 1].Dir;
            foreach (var b in l.Where(x => x.Automatic && x.Dir != first).Skip(KeepAutomatic)) Directory.Delete(b.Dir, true);
        }
    }
}
