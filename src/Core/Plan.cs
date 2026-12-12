// Pure decision logic: scan result + ledger in, list of proposed changes out. Writes nothing.
using System;
using System.Collections.Generic;
using System.Linq;

namespace SidebarSync.Core
{
    public enum Kind
    {
        Add, Restore, Rename, Refresh, Advance,                    // changes
        KeptDeleted, KeptDismissed, KeptArchived, Duplicate, Remote,   // intentionally left alone
        Missing, ListedTwice, Conflict, Unsupported, NotEligible   // needs attention
    }

    public sealed class Item
    {
        public Kind Kind;
        public string Title, Project, Detail, SessionId;
        public Account Target, Source;                   // Source is null when the card comes from a backup
        public Card TargetCard, SourceCard, TitleCard;   // TitleCard: set if the title comes from another copy
        public byte[] NewContent;
        public bool IsChange { get { return Kind <= Kind.Advance; } }
        public bool IsProblem { get { return Kind >= Kind.Missing; } }
        public string Key { get { return Ledger.K(Target, SessionId); } }
        public string TargetFile { get { return System.IO.Path.Combine(Target.Dir, SessionId + ".json"); } }
        // What will be written, where, and over what.
        public string Sign { get { return Key + "|" + Files.Sha(NewContent) + "|" + (TargetCard == null ? "" : TargetCard.Sha); } }
    }

    public sealed class LedgerEntry
    {
        public string Title, Cli;
        public bool Dismissed;         // the user said that the removal was deliberate
        public LedgerEntry(string t, string c, bool dismissed = false) { Title = t; Cli = c; Dismissed = dismissed; }
    }

    public sealed class Ledger
    {
        public readonly Dictionary<string, LedgerEntry> Map = new Dictionary<string, LedgerEntry>(StringComparer.Ordinal);
        public static string K(Account a, string sid) { return a.Key + "|" + sid.ToLowerInvariant(); }
        public LedgerEntry Get(Account a, string sid) { LedgerEntry e; return Map.TryGetValue(K(a, sid), out e) ? e : null; }
        public IEnumerable<string> Ids(Account a) { string p = a.Key + "|"; return Map.Keys.Where(k => k.StartsWith(p, StringComparison.Ordinal)).Select(k => k.Substring(p.Length)).Where(Scanner.IsSessionId); }

        // Remembers what exists, so that a later disappearance is noticed.
        // Existing entries are left as they are: they are the base of the three-way comparison.
        public bool Observe(IEnumerable<Account> accounts)
        {
            bool changed = false;
            foreach (var a in accounts) foreach (var c in a.Cards.Values)
            {
                if (c.Problem != null || c.Remote) continue;
                var e = Get(a, c.SessionId);
                if (e == null) { Map[K(a, c.SessionId)] = new LedgerEntry(c.Title, c.CliSessionId); changed = true; }
                else if (e.Dismissed) { e.Dismissed = false; changed = true; }
            }
            return changed;
        }
        // Once all copies agree on a title, that title becomes the new base.
        public bool Settle(IList<Account> accounts)
        {
            bool changed = false;
            foreach (var g in accounts.SelectMany(a => a.Cards.Values.Where(c => c.Problem == null && !c.Remote).Select(c => new { a, c })).GroupBy(x => x.a.Root + "|" + x.c.SessionId))
                if (g.Select(x => x.c.Title).Distinct().Count() == 1)
                    foreach (var x in g)
                    {
                        LedgerEntry e; string k = K(x.a, x.c.SessionId);
                        if (Map.TryGetValue(k, out e) && e != null && e.Title == x.c.Title && e.Cli == x.c.CliSessionId) continue;
                        Map[k] = new LedgerEntry(x.c.Title, x.c.CliSessionId); changed = true;
                    }
            return changed;
        }
    }

    public sealed class AccountStat { public Account Account; public int Total, Synced, Waiting, Problems; }

    public static class Planner
    {
        // 'restores': chats that the user asked to bring back, by Item.Key. The value is a card from a backup, or null to use the copy of another account.
        public static List<Item> Build(IList<Account> all, ICollection<string> approved, Ledger ledger, IDictionary<string, Card> restores = null)
        {
            var items = new List<Item>();
            foreach (var rootGroup in all.Where(a => approved.Contains(a.Key)).GroupBy(a => a.Root))
            {
                var accounts = new List<Account>();
                foreach (var a in rootGroup)
                {
                    if (a.LayoutProblem != null) { items.Add(new Item { Kind = Kind.Unsupported, Target = a, SessionId = "", Title = "", Detail = a.LayoutProblem }); continue; }
                    accounts.Add(a);
                    foreach (var c in a.Cards.Values)
                        if (c.Problem != null) items.Add(Own(Kind.Unsupported, a, c, c.Problem));
                        else if (c.NotEligible != null) items.Add(Own(c.Remote ? Kind.Remote : Kind.NotEligible, a, c, c.NotEligible));
                    foreach (var g in a.Cards.Values.Where(c => c.CliSessionId != null).GroupBy(c => c.CliSessionId, StringComparer.OrdinalIgnoreCase))
                        foreach (var c in g.OrderBy(c => c.SessionId, StringComparer.Ordinal).Skip(1)) items.Add(Own(Kind.ListedTwice, a, c, Why.ListedTwice));
                }
                foreach (var t in accounts) new TargetPlan(items, accounts, t, ledger, restores).Run();
            }
            return items;
        }
        static Item Own(Kind k, Account a, Card c, string why) { return new Item { Kind = k, Target = a, TargetCard = c, SessionId = c.SessionId, Title = c.Title ?? c.SessionId, Project = c.Cwd, Detail = why }; }

        public static List<AccountStat> Stats(IList<Account> approved, List<Item> items)
        {
            return approved.Select(a =>
            {
                var others = approved.Where(o => o != a && o.Root == a.Root).ToList();
                return new AccountStat
                {
                    Account = a, Total = a.Cards.Count,
                    Synced = others.Count == 0 ? 0 : a.Cards.Values.Count(c => c.Problem == null && !c.Remote && others.All(o => o.Cards.Values.Any(x => Scanner.Same(x.CliSessionId, c.CliSessionId)))),
                    Waiting = items.Count(i => i.IsChange && i.Target.Key == a.Key),
                    Problems = items.Where(i => i.IsProblem && i.Target.Key == a.Key).Select(i => i.SessionId).Distinct().Count()
                };
            }).ToList();
        }

        // All decisions for one target account.
        sealed class TargetPlan
        {
            readonly List<Item> _items; readonly List<Account> _accounts; readonly Account _t; readonly Ledger _ledger; readonly IDictionary<string, Card> _restores;
            // What the sidebar of this account will hold: every existing card, updated with every change planned so far.
            readonly Dictionary<string, Card> _shown;

            public TargetPlan(List<Item> items, List<Account> accounts, Account t, Ledger ledger, IDictionary<string, Card> restores)
            {
                _items = items; _accounts = accounts; _t = t; _ledger = ledger; _restores = restores;
                _shown = new Dictionary<string, Card>(t.Cards, StringComparer.OrdinalIgnoreCase);
            }
            bool Listed(Card c) { return _shown.Any(x => !Scanner.Same(x.Key, c.SessionId) && x.Value.SameTalk(c)); }

            sealed class NewCard { public Account From; public Card Card; public bool Restore; }

            public void Run()
            {
                var ids = _accounts.SelectMany(a => a.Cards.Keys).Concat(_ledger.Ids(_t)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
                foreach (string sid in ids.Where(_t.Cards.ContainsKey)) Update(sid, _t.Cards[sid]);      // first, because they can change which conversations are listed
                var found = new List<NewCard>();
                foreach (string sid in ids.Where(i => !_t.Cards.ContainsKey(i))) { var n = Absent(sid); if (n != null) found.Add(n); }
                // If several cards belong to one conversation, the one that moved on furthest wins.
                foreach (var n in found.OrderBy(x => found.Count(o => Scanner.Has(o.Card.Prior, x.Card.CliSessionId))).ThenByDescending(x => x.Card.LastActivity).ThenBy(x => x.Card.SessionId, StringComparer.Ordinal).ToList())
                {
                    var s = new KeyValuePair<Account, Card>(n.From, n.Card);
                    if (Listed(n.Card)) { _items.Add(New(Kind.Duplicate, null, s, Why.Listed)); continue; }
                    var add = New(n.Restore ? Kind.Restore : Kind.Add, null, s, null);
                    add.NewContent = n.From == null ? n.Card.Raw : CardWriter.Create(n.Card);
                    _items.Add(add); _shown[n.Card.SessionId] = n.Card;
                }
            }

            // The best source is the one every other copy descends to. No pick although there are sources = histories diverged.
            List<KeyValuePair<Account, Card>> Sources(string sid, out KeyValuePair<Account, Card> pick)
            {
                var l = new List<KeyValuePair<Account, Card>>(); Card c;
                foreach (var a in _accounts) if (a != _t && a.Cards.TryGetValue(sid, out c) && c.Problem == null && c.NotEligible == null) l.Add(new KeyValuePair<Account, Card>(a, c));
                l = l.OrderByDescending(s => s.Value.LastActivity).ThenBy(s => s.Key.Key, StringComparer.Ordinal).ToList();
                pick = l.FirstOrDefault(s => l.All(o => Scanner.Same(o.Value.CliSessionId, s.Value.CliSessionId) || Scanner.Has(s.Value.Prior, o.Value.CliSessionId)));
                return l;
            }
            // A record that is remote in any account is left alone in all of them.
            bool RemoteSomewhere(string sid) { Card c; return _accounts.Any(a => a.Cards.TryGetValue(sid, out c) && c.Remote); }

            // This account has no such card. Returns the card to add, or records why not.
            NewCard Absent(string sid)
            {
                KeyValuePair<Account, Card> pick;
                var sources = Sources(sid, out pick);
                Card sc = pick.Value, backup = null;
                var was = _ledger.Get(_t, sid);
                if (sc == null && sources.Count > 0) { _items.Add(New(Kind.Conflict, null, sources[0], Why.Conversations)); return null; }
                if (RemoteSomewhere(sid)) return null;
                bool restore = _restores != null && _restores.TryGetValue(Ledger.K(_t, sid), out backup);
                if (sc == null && restore) sc = backup;
                // Deliberate: Claude leaves a marker file when the user deletes a chat.
                if (_t.Deleted.Contains(sid.Substring(6)) || (was != null && _t.Deleted.Contains(was.Cli ?? "")) || (sc != null && Scanner.IsDeleted(_t, sc)))
                {
                    if (sc != null) _items.Add(New(Kind.KeptDeleted, null, new KeyValuePair<Account, Card>(pick.Key, sc), Why.Deleted));
                    return null;
                }
                if (restore) return sc == null || sc.NotEligible != null || sc.Problem != null ? null : new NewCard { From = pick.Key, Card = sc, Restore = true };
                // No marker, but it was here before: something else removed it. Reported, and brought back only when the user asks.
                if (was != null)
                {
                    var m = sc != null ? New(Kind.Missing, null, pick, Why.Missing) : new Item { Kind = Kind.Missing, Target = _t, SessionId = sid, Title = was.Title ?? sid, Detail = Why.MissingAll };
                    if (was.Dismissed) { m.Kind = Kind.KeptDismissed; m.Detail = Why.Dismissed; }
                    _items.Add(m); return null;
                }
                if (sc == null) return null;
                if (sc.Archived) { _items.Add(New(Kind.KeptArchived, null, pick, Why.Archived)); return null; }
                return new NewCard { From = pick.Key, Card = sc };
            }

            void Update(string sid, Card tc)
            {
                if (tc.Problem != null || tc.Remote || tc.Deleted) return;      // already reported; never repaired or replaced
                KeyValuePair<Account, Card> pick;
                var sources = Sources(sid, out pick);
                if (sources.Count == 0) return;
                if (RemoteSomewhere(sid)) { _items.Add(New(Kind.Conflict, tc, sources[0], Why.MixedRemote)); return; }
                if (pick.Value == null) { _items.Add(New(Kind.Conflict, tc, sources[0], Why.Conversations)); return; }
                Card sc = pick.Value;
                if (Scanner.Norm(tc.Cwd) != Scanner.Norm(sc.Cwd)) { _items.Add(New(Kind.Conflict, tc, pick, Why.Folders)); return; }
                if (!Scanner.Same(tc.CliSessionId, sc.CliSessionId))
                {
                    if (Scanner.Has(tc.Prior, sc.CliSessionId)) return;            // the target is the newer one
                    if (!Scanner.Has(sc.Prior, tc.CliSessionId)) { _items.Add(New(Kind.Conflict, tc, pick, Why.Conversations)); return; }
                    if (tc.Archived || (tc.NotEligible != null && tc.NotEligible != Why.NoText)) return;      // the text of the old conversation may have been cleaned up
                    if (Listed(sc)) { _items.Add(New(Kind.Duplicate, tc, pick, Why.Listed)); return; }
                    var adv = New(Kind.Advance, tc, pick, null);
                    adv.TitleCard = NewTitle(tc, sources);
                    adv.NewContent = CardWriter.Advance(tc, sc, adv.TitleCard ?? tc);
                    _items.Add(adv); _shown[sid] = sc;
                    return;
                }
                if (tc.Archived || tc.NotEligible != null) return;         // hidden or doubtful records stay untouched

                Card title = NewTitle(tc, sources);
                if (title != null || sc.LastActivity > tc.LastActivity)
                {
                    var up = New(title != null ? Kind.Rename : Kind.Refresh, tc, pick, null);
                    if (title != null) { up.Title = title.Title; up.TitleCard = title; }
                    up.NewContent = CardWriter.Patch(tc, sc, title);
                    _items.Add(up);
                }
            }

            // Three-way title merge over all copies. Returns the card whose title the target should take, or null to keep its own.
            // A title counts as "changed" unless both sides once agreed on a title and this side still has it.
            Card NewTitle(Card tc, List<KeyValuePair<Account, Card>> sources)
            {
                var bt = _ledger.Get(_t, tc.SessionId);
                var moved = new List<KeyValuePair<Account, Card>>();
                bool targetMoved = false;
                foreach (var s in sources.Where(x => !string.Equals(x.Value.Title, tc.Title, StringComparison.Ordinal)))
                {
                    var bs = _ledger.Get(s.Key, tc.SessionId);
                    bool agreed = bt != null && bs != null && bt.Title == bs.Title;
                    if (agreed && bs.Title == s.Value.Title) continue;            // only the target changed; it keeps its title
                    moved.Add(s);
                    if (!agreed || bt.Title != tc.Title) targetMoved = true;
                }
                if (moved.Count == 0) return null;
                if (targetMoved || moved.Select(s => s.Value.Title).Distinct().Count() > 1)
                {
                    var c = New(Kind.Conflict, tc, moved[0], Why.Titles); c.Title = tc.Title; _items.Add(c);
                    return null;
                }
                return moved[0].Value;
            }
            Item New(Kind k, Card tc, KeyValuePair<Account, Card> s, string detail)
            {
                return new Item { Kind = k, Target = _t, TargetCard = tc, Source = s.Key, SourceCard = s.Value, SessionId = s.Value.SessionId, Title = s.Value.Title, Project = s.Value.Cwd, Detail = detail };
            }
        }
    }

    // Decides which fields may cross between accounts. This is an allow-list.
    public static class CardWriter
    {
        static readonly string[] Portable = {
            "recordKind", "sessionId", "cliSessionId", "cwd", "originCwd", "createdAt", "lastFocusedAt", "lastActivityAt",
            "title", "titleSource", "completedTurns", "priorCliSessionIds" };

        // Never copied from another account: approvals, permission modes, connectors, summaries, model choices.
        static readonly string[] TargetOwned = {
            "isArchived", "model", "effort", "permissionMode", "chromePermissionMode", "enabledMcpTools", "remoteMcpServersConfig",
            "alwaysAllowedReasons", "sessionPermissionUpdates", "classifierSummaryEnabled", "spawnSeed", "sessionSettings" };

        public static byte[] Create(Card s)
        {
            var m = Take(s.Doc, Portable);
            m.Add(Json.M("isArchived", "false"));
            m.Add(Json.M("permissionMode", "\"default\""));
            m.Add(Json.M("remoteMcpServersConfig", "[]"));
            m.Add(Json.M("alwaysAllowedReasons", "[]"));
            m.Add(Json.M("sessionPermissionUpdates", "[]"));
            m.Add(Json.M("spawnSeed", "{}"));
            return Files.Utf8(Json.Object(m));
        }

        // The conversation moved on (for example /clear) in the source. Verified by priorCliSessionIds.
        public static byte[] Advance(Card t, Card s, Card title)
        {
            var m = Take(s.Doc, Portable.Where(k => k != "title" && k != "titleSource").ToArray());
            m.AddRange(Take(title.Doc, new[] { "title", "titleSource" }));
            m.AddRange(Take(t.Doc, TargetOwned));
            return Files.Utf8(Json.Object(m));
        }

        // Same conversation: only title and time change; every other value keeps its exact text.
        public static byte[] Patch(Card t, Card s, Card title)
        {
            var set = new Dictionary<string, string>(StringComparer.Ordinal);
            if (s.LastActivity > t.LastActivity) set["lastActivityAt"] = Json.L(s.LastActivity);
            if (title != null)
            {
                set["title"] = title.Doc.Get("title").Raw;
                if (title.Doc.Get("titleSource") != null && t.Doc.Get("titleSource") != null) set["titleSource"] = title.Doc.Get("titleSource").Raw;
            }
            string v;
            return Files.Utf8(Json.Object(t.Doc.Members.Select(x => Json.M(x.Key, set.TryGetValue(x.Key, out v) ? v : x.Value.Raw))));
        }

        // True only for the reduced form that Create writes. Claude's own records always have more fields.
        public static bool IsOurs(JNode d, string sessionId)
        {
            var own = new HashSet<string>(Portable, StringComparer.Ordinal) { "isArchived", "permissionMode", "remoteMcpServersConfig", "alwaysAllowedReasons", "sessionPermissionUpdates", "spawnSeed" };
            return d.Type == JType.Object && d.GetString("sessionId") == sessionId && d.Members.All(m => own.Contains(m.Key)) && d.Get("spawnSeed") != null && d.Get("spawnSeed").Raw == "{}";
        }

        static List<KeyValuePair<string, string>> Take(JNode d, string[] keys)
        {
            var l = new List<KeyValuePair<string, string>>();
            foreach (string k in keys) { var n = d.Get(k); if (n != null) l.Add(Json.M(k, n.Raw)); }
            return l;
        }
    }
}
