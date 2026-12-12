// Read-only view of the sidebar metadata. Anything unexpected is rejected, not guessed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SidebarSync.Core
{
    public sealed class Card
    {
        public string File, SessionId, CliSessionId, Cwd, OriginCwd, RealCwd, Title, Sha;   // File is null for a card read from a backup
        public List<string> Prior = new List<string>();
        public bool Archived, Remote, Deleted;
        public long LastActivity;
        public JNode Doc;
        public byte[] Raw;
        public string Problem;       // unreadable or unsupported record
        public string NotEligible;   // valid record that must not be used as a source
        public List<string> UnknownKeys = new List<string>();
        // Two cards show the same conversation if one currently points to a conversation that the other points to or came from.
        public bool SameTalk(Card o)
        {
            if (CliSessionId == null || o.CliSessionId == null) return false;
            return Scanner.Same(CliSessionId, o.CliSessionId) || Scanner.Has(Prior, o.CliSessionId) || Scanner.Has(o.Prior, CliSessionId);
        }
    }

    public sealed class Account
    {
        public string Root, Dir, Id;                 // Id = "<account folder>/<org folder>"
        public string LayoutProblem; public readonly HashSet<string> UnknownNames = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, Card> Cards = new Dictionary<string, Card>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public DateTime LastWriteUtc;
        public string Key { get { return (Root + "|" + Id).ToLowerInvariant(); } }
    }

    public sealed class Scanner
    {
        public const int MaxCardBytes = 8 << 20;
        const string G = "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
        public static readonly Regex GuidRx = new Regex("^" + G + "\\z", RegexOptions.CultureInvariant);
        static readonly Regex CardRx = new Regex("^local_" + G + "\\.json\\z", RegexOptions.CultureInvariant);
        static readonly Regex IdRx = new Regex("^local_" + G + "\\z", RegexOptions.CultureInvariant);
        static readonly Regex DeletedRx = new Regex("^deleted_(" + G + ")\\z", RegexOptions.CultureInvariant);
        static readonly HashSet<string> KnownFiles = new HashSet<string>(StringComparer.Ordinal) { "scheduled-tasks.json", "account-plugins-sent.json" };
        static readonly HashSet<string> KnownDirs = new HashSet<string>(StringComparer.Ordinal) { "waiting-input" };

        // Keys seen in the records of Claude Desktop 19.9903.1.0. Unknown keys are never copied, and they stop all writes until the user accepts them.
        static readonly HashSet<string> KnownKeys = new HashSet<string>((
            "recordKind sessionId cliSessionId cwd originCwd gitAnchorsFolderRealpath folderPlace lastFocusedAt createdAt lastActivityAt " +
            "lastTurnEdgeAt model effort sessionSettings isArchived title titleSource previousTitles permissionMode remoteMcpServersConfig " +
            "chromePermissionMode completedTurns usedBeforeMcpScan postTurnSummary postTurnSummaryFor lastAssistantUuid lastAssistantCliSessionId " +
            "interruptedAwaitingPerson lastSpawnRootDetected autoChosenInApp appSpokeLast saidFirstParty startedFromEnvironmentId " +
            "remoteControlAutoEligible steeredByRemoteClient latestUserFrameAt alwaysAllowedReasons sessionPermissionUpdates classifierSummaryEnabled " +
            "reportFindingsCard turnBoxDeclared turnBoxMounted autoModeServerFallbackPrompt sendToProjectRemoteControlOffer spawnSeed " +
            "promptAppendSnapshot toolSurfaceSnapshot connectorKeyHolders shellFolders cronMade enabledMcpTools subagentsTruncatedFor " +
            "priorCliSessionIds priorCliSessionLeftAt rewindEdges transcriptModelStates turnOpenAt cliMcpAppServerNames titleSetAtMs " +
            "sideSessionNotes firstMessageFromElsewhere gitAnchorsLookupOnly forkedFromSessionId cliSessionIdsLeftSinceAnswer indexedAt " +
            "spawnedFrom lastTurnReport forkedWithBoxAfterAnswer servedConnectorCalls turnWrapUp standingAsk answerBox").Split(' '), StringComparer.Ordinal);

        public static bool IsCardName(string n) { return CardRx.IsMatch(n); }
        public static bool IsSessionId(string n) { return n != null && IdRx.IsMatch(n); }
        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        public static bool Has(List<string> l, string id) { return l.Contains(id, StringComparer.OrdinalIgnoreCase); }

        readonly Env _env;
        Dictionary<string, List<string>> _transcripts;

        public Scanner(Env env) { _env = env; }

        // Records are opened only for accounts that 'mayRead' accepts; the others are listed by folder name.
        public List<Account> Scan(Func<string, bool> mayRead)
        {
            IndexTranscripts();
            var result = new List<Account>();
            foreach (string root in _env.SessionRoots())
                foreach (string a in Directory.GetDirectories(root))
                {
                    if (!GuidRx.IsMatch(Path.GetFileName(a)) || Files.IsReparse(a)) continue;
                    foreach (string o in Directory.GetDirectories(a))
                        if (GuidRx.IsMatch(Path.GetFileName(o))) result.Add(ReadAccount(root, o, mayRead));
                }
            return result;
        }

        // Unknown names block their account until the user accepts them. IDs and numbers inside a name do not matter.
        public const string NamePrefix = "name:";
        public HashSet<string> Accepted;
        bool Taken(Account acc, string name)
        {
            string n = NamePrefix + Regex.Replace(Regex.Replace(name, "[0-9a-fA-F]{8}-[0-9a-fA-F-]{27}", "<id>"), "[0-9]+", "#");
            if (Accepted != null && Accepted.Contains(n)) return true;
            acc.UnknownNames.Add(n); return false;
        }

        Account ReadAccount(string root, string dir, Func<string, bool> mayRead)
        {
            var acc = new Account { Root = root, Dir = dir, Id = Path.GetFileName(Path.GetDirectoryName(dir)) + "/" + Path.GetFileName(dir) };
            if (Files.IsReparse(dir)) { acc.LayoutProblem = Why.Link; return acc; }
            if (!mayRead(acc.Key)) return acc;
            foreach (string d in Directory.GetDirectories(dir))
                if (!KnownDirs.Contains(Path.GetFileName(d)) && !Taken(acc, Path.GetFileName(d))) acc.LayoutProblem = Why.UnknownFolder + "|" + Path.GetFileName(d);
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f);
                var del = DeletedRx.Match(name);
                if (del.Success) { acc.Deleted.Add(del.Groups[1].Value); continue; }
                if (name.StartsWith(Files.TempPrefix, StringComparison.Ordinal)) continue;
                if (CardRx.IsMatch(name))
                {
                    var c = ReadCard(f);
                    acc.Cards[name.Substring(0, name.Length - 5)] = c;
                    if (c.Problem == null && File.GetLastWriteTimeUtc(f) > acc.LastWriteUtc) acc.LastWriteUtc = File.GetLastWriteTimeUtc(f);
                    continue;
                }
                if (!KnownFiles.Contains(name) && !Taken(acc, name)) acc.LayoutProblem = Why.UnknownFile + "|" + name;
            }
            foreach (var c in acc.Cards.Values)
                if (c.Problem == null && IsDeleted(acc, c)) { c.Deleted = true; if (!c.Remote) c.NotEligible = Why.DeletedHere; }
            return acc;
        }

        public static bool IsDeleted(Account a, Card c)
        {
            return a.Deleted.Contains(c.SessionId.Substring(6)) || a.Deleted.Contains(c.CliSessionId) || c.Prior.Any(a.Deleted.Contains);
        }

        Card ReadCard(string file)
        {
            string sid = Path.GetFileNameWithoutExtension(file);
            byte[] raw;
            try
            {
                if (Files.IsReparse(file)) return new Card { File = file, SessionId = sid, Problem = Why.Link };
                raw = Files.ReadShared(file, MaxCardBytes, false);
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)) throw;
                return new Card { File = file, SessionId = sid, Problem = Why.Unreadable };
            }
            var c = FromBytes(sid, raw);
            c.File = file;
            if (c.Problem == null) c.NotEligible = Verify(c, false);
            return c;
        }

        // Validates structure only. Also used for cards that come from a backup.
        public static Card FromBytes(string sid, byte[] raw)
        {
            var c = new Card { SessionId = sid, Sha = Files.Sha(raw), Raw = raw };
            try { Parse(c, Json.Parse(Files.Text(raw))); }
            catch (Exception e)
            {
                if (!(e is InvalidDataException || e is JsonFormatException || e is ArgumentException)) throw;
                c.Problem = e is InvalidDataException ? Why.Format : Why.Unreadable;
            }
            return c;
        }

        static void Parse(Card c, JNode d)
        {
            if (d.Type != JType.Object) throw new InvalidDataException("not a JSON object");
            // The conversation ID is taken first: even an unsupported record counts when looking for duplicates.
            c.CliSessionId = d.GetString("cliSessionId");
            if (c.CliSessionId != null && !GuidRx.IsMatch(c.CliSessionId)) c.CliSessionId = null;
            string kind = d.Get("recordKind") == null ? "ccd" : d.GetString("recordKind");
            if (kind != "ccd") throw new InvalidDataException("unsupported record kind");
            if (!string.Equals(d.GetString("sessionId"), c.SessionId, StringComparison.Ordinal) || !IdRx.IsMatch(c.SessionId)) throw new InvalidDataException("session ID does not match the file name");
            if (c.CliSessionId == null) throw new InvalidDataException("missing or invalid cliSessionId");
            c.Remote = IsRemote(d);
            c.Title = d.GetString("title");
            if (c.Title == null) throw new InvalidDataException("missing title");
            c.Cwd = LocalPath(d.GetString("cwd")); c.OriginCwd = LocalPath(d.GetString("originCwd"));
            var place = d.Get("folderPlace"); string real = place == null || place.Type != JType.Object ? null : place.GetString("realPath");   // the same folder when a link or a substituted drive is used
            try { c.RealCwd = real == null ? null : LocalPath(real); } catch (InvalidDataException) { }
            var arch = d.Get("isArchived");
            if (arch == null || arch.Type != JType.Bool) throw new InvalidDataException("missing isArchived");
            c.Archived = arch.Bool;
            long? la = d.GetLong("lastActivityAt");
            if (la == null || d.GetLong("createdAt") == null) throw new InvalidDataException("missing timestamps");
            c.LastActivity = la.Value;
            var prior = d.Get("priorCliSessionIds");
            if (prior != null)
            {
                if (prior.Type != JType.Array || prior.Items.Any(i => i.Type != JType.String || !GuidRx.IsMatch(i.Str))) throw new InvalidDataException("invalid priorCliSessionIds");
                c.Prior.AddRange(prior.Items.Select(i => i.Str));
            }
            c.UnknownKeys.AddRange(d.Members.Select(m => m.Key).Where(k => !KnownKeys.Contains(k)));
            // Every field that may cross accounts must have the type that was validated.
            foreach (string k in new[] { "lastFocusedAt", "completedTurns" }) if (d.Get(k) != null && d.GetLong(k) == null) throw new InvalidDataException("unexpected type of " + k);
            if (d.Get("titleSource") != null && (d.GetString("titleSource") == null || d.GetString("titleSource").Length > 64)) throw new InvalidDataException("unexpected type of titleSource");
            if (c.Title.Length > 10000) throw new InvalidDataException("title too long");
            c.Doc = d;
        }

        // A local chat has no environment, and its folder is described by a local path only. Anything more counts as remote.
        static bool IsRemote(JNode d)
        {
            var env = d.Get("startedFromEnvironmentId");
            if (env != null && env.Type != JType.Null) return true;
            var place = d.Get("folderPlace");
            return place != null && place.Type != JType.Null && (place.Type != JType.Object || place.Members.Any(m => m.Key != "cwd" && m.Key != "realPath"));
        }

        static string LocalPath(string p)
        {
            if (p == null || p.Length < 3 || !char.IsLetter(p[0]) || p[1] != ':' || (p[2] != '\\' && p[2] != '/')) throw new InvalidDataException("project path is not a local drive path");
            return p;
        }
        public static string Norm(string p) { return p.Replace('/', '\\').TrimEnd('\\').ToUpperInvariant(); }

        IEnumerable<string> ProjectFolders()
        {
            if (!Directory.Exists(_env.ProjectsDir)) return new string[0];
            return Directory.GetDirectories(_env.ProjectsDirLong).Where(d => !Files.IsReparse(d));
        }
        void IndexTranscripts()
        {
            _transcripts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in ProjectFolders())
                foreach (string f in Directory.GetFiles(d, "*.jsonl"))
                {
                    string id = Path.GetFileNameWithoutExtension(f);
                    if (!GuidRx.IsMatch(id)) continue;
                    List<string> l;
                    if (!_transcripts.TryGetValue(id, out l)) _transcripts[id] = l = new List<string>();
                    l.Add(f);
                }
        }
        // Looks at the disk now, not at the index of the last scan.
        public List<string> FindTranscripts(string cli) { return ProjectFolders().Select(d => Path.Combine(d, cli + ".jsonl")).Where(File.Exists).ToList(); }

        // Claude keeps the text of a chat in a folder named after the project path: every character other than A-Z, a-z and 0-9 becomes '-'.
        // Very long names are cut after 200 characters and get a suffix.
        public static bool IsHome(string file, string cwd)
        {
            string dir = Path.GetFileName(Path.GetDirectoryName(file)), n = Regex.Replace(cwd.TrimEnd('\\', '/'), "[^A-Za-z0-9]", "-");
            return n.Length <= 200 ? Same(dir, n) : dir.StartsWith(n.Substring(0, 200) + "-", StringComparison.OrdinalIgnoreCase);
        }

        // One text, or the one in the folder where Claude itself looks for it. Otherwise it is unclear which one is meant.
        static string Pick(List<string> files, Card c)
        {
            if (files.Count == 1) return files[0];
            foreach (string p in new[] { c.Cwd, c.OriginCwd }) { var l = files.Where(f => IsHome(f, p)).ToList(); if (l.Count > 0) return l.Count == 1 ? l[0] : null; }
            return null;
        }

        // null = this is a local chat with a transcript that belongs to it.
        // The project folder itself may be gone: the chat is then listed just as it is in its own account.
        // fresh: nothing remembered from the scan is used. Called right before every write.
        public string Verify(Card c, bool fresh)
        {
            if (c.Remote) return Why.Remote;
            List<string> files;
            if (fresh) files = FindTranscripts(c.CliSessionId); else if (!_transcripts.TryGetValue(c.CliSessionId, out files)) files = new List<string>();
            if (files.Count == 0) return Why.NoText;
            string file = Pick(files, c);
            if (file == null) return Why.ManyTexts;
            if (fresh) return CheckTranscript(file, c);
            string key, r;
            try { var i = new FileInfo(file); key = file + "|" + i.Length + "|" + i.LastWriteTimeUtc.Ticks + "|" + Norm(c.Cwd) + "|" + Norm(c.OriginCwd) + "|" + c.RealCwd; }
            catch (IOException) { return Why.TextUnreadable; } catch (UnauthorizedAccessException) { return Why.TextUnreadable; }
            lock (Proofs) if (Proofs.TryGetValue(key, out r)) return r;
            r = CheckTranscript(file, c);
            if (r != Why.TextUnreadable) lock (Proofs) { if (Proofs.Count > 20000) Proofs.Clear(); Proofs[key] = r; }
            return r;
        }
        static readonly Dictionary<string, string> Proofs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // The file name is the conversation ID. The proof that the text belongs to this project is one of:
        // - a single record that carries both this ID and this project folder, anywhere in the file;
        // - the file lies in Claude's folder for this project, and a record names this project folder. A forked chat starts with the
        //   records of its parent, under the parent's ID, and may have none of its own yet.
        // An ID from one record and a folder from another, in some other place, prove nothing.
        public static string CheckTranscript(string file, Card c)
        {
            bool home = IsHome(file, c.Cwd) || IsHome(file, c.OriginCwd);
            try
            {
                foreach (var n in Records(file))
                {
                    string place = Place(n.GetString("cwd"), c);
                    if (place == "project" && (home || Same(n.GetString("sessionId"), c.CliSessionId))) return null;
                    if (place == "inside" && home) return null;
                }
            }
            catch (IOException) { return Why.TextUnreadable; }
            catch (UnauthorizedAccessException) { return Why.TextUnreadable; }
            return Why.Unproven;
        }
        static string Place(string cwd, Card c)
        {
            string n = Norm(cwd);
            foreach (string p in new[] { c.Cwd, c.OriginCwd, c.RealCwd }) if (p != null && n == Norm(p)) return "project";
            foreach (string p in new[] { c.Cwd, c.OriginCwd, c.RealCwd }) if (p != null && n.StartsWith(Norm(p) + "\\", StringComparison.Ordinal)) return "inside";
            return "elsewhere";
        }
        // Records of the chat itself that name a folder and a conversation. Read one by one: these files can be larger than 100 MB.
        static IEnumerable<JNode> Records(string file)
        {
            using (var r = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16), new UTF8Encoding(false, false)))
                for (string line; (line = r.ReadLine()) != null;)
                {
                    if (line.IndexOf("\"cwd\"", StringComparison.Ordinal) < 0) continue;
                    JNode n;
                    try { n = Json.Parse(line); } catch (JsonFormatException) { continue; }   // cut-off line
                    if (n.Type == JType.Object && n.GetString("cwd") != null && n.GetString("sessionId") != null && GuidRx.IsMatch(n.GetString("sessionId"))) yield return n;
                }
        }

        // For the support report: the shape of a refused chat in numbers, without names, paths or text.
        public string Facts(Card c)
        {
            var l = new List<string> { "folder=" + (Directory.Exists(Files.Long(c.Cwd)) ? "yes" : "no"), "moved=" + (Norm(c.Cwd) != Norm(c.OriginCwd) ? "yes" : "no") };
            try
            {
                foreach (string f in FindTranscripts(c.CliSessionId))
                    l.Add("text[home=" + (IsHome(f, c.Cwd) ? "now" : IsHome(f, c.OriginCwd) ? "origin" : "no") + " mb=" + (new FileInfo(f).Length >> 20) + " " +
                        string.Join(" ", Records(f).GroupBy(n => (Same(n.GetString("sessionId"), c.CliSessionId) ? "own" : "other") + "/" + Place(n.GetString("cwd"), c)).Select(g => g.Key + "=" + g.Count())) + "]");
            }
            catch (IOException) { l.Add("unreadable"); } catch (UnauthorizedAccessException) { l.Add("unreadable"); }
            return string.Join(" ", l);
        }
    }
}
