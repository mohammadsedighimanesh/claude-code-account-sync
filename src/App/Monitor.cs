// An open read handle can make another program's "replace by rename" fail. So while Claude Desktop is open the
// background never opens a card or transcript; it only notes that something changed and looks again after it closes.
// Background worker: debounced folder watching, queueing while Desktop is open, syncing once it is closed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SidebarSync.Core;

namespace SidebarSync.App
{
    public sealed class Snapshot
    {
        public List<Account> Accounts; public List<Item> Items; public List<AccountStat> Stats; public List<string> NewFields; public bool DesktopRunning, NamesOnly; public Account MostRecent;
        public int Changes { get { return Items.Count(i => i.IsChange); } }
        // Identifies exactly what the user was shown.
        public static string Signature(List<Item> items) { return Files.Sha(Files.Utf8(string.Join("\n", items.Where(i => i.IsChange).Select(i => i.Kind + "|" + i.Target.Key + "|" + i.SessionId + "|" + Files.Sha(i.NewContent))))); }
    }

    public sealed class Monitor : IDisposable
    {
        public const int DebounceMs = 2500, TickMs = 2000, ClosedTicksNeeded = 2, FullRescanMs = 10 * 60 * 1000, RootsMs = 15 * 1000;
        readonly Engine _e;
        readonly object _gate = new object();          // one scan or write at a time
        readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();
        readonly Timer _timer;
        HashSet<string> _known;
        long _dirtyAt = 1, _lastScan, _lookedAt;
        int _closedTicks, _ticking, _retries, _missing;
        bool _needSync = true, _announced, _fieldsAnnounced;
        volatile bool _disposed, _changeSeen, _rewatch = true, _working;
        string _watched = "";

        public Snapshot Last;
        public bool Working { get { return _working; } }       // an automatic sync is running
        public bool ChangeSeen { get { return _changeSeen; } }
        public event Action<Snapshot> Updated;
        public event Action<string> NewAccount;
        public event Action Queued;
        public event Action<ApplyResult> AutoSynced;
        public event Action<ApplyResult> AutoProblem;
        public event Action<int> ChatsMissing;
        public event Action<Exception> Failed;
        public event Action FieldsChanged;

        public Monitor(Engine e) { _e = e; _timer = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite); }
        public void Start() { _timer.Change(0, TickMs); }
        static long Now { get { return System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency + 1; } }
        public void MarkDirty() { Interlocked.Exchange(ref _dirtyAt, Now); }
        public T Exclusive<T>(Func<T> f) { lock (_gate) return f(); }

        void Tick(object state)
        {
            if (_disposed || Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                if (_rewatch || Now - _lookedAt >= RootsMs) { _lookedAt = Now; Rewatch(); }
                bool running = _e.DesktopRunning;
                _closedTicks = running ? 0 : _closedTicks + 1;
                long d = Interlocked.Read(ref _dirtyAt);
                bool due = Last == null || (d != 0 && Now - d >= DebounceMs) || Now - _lastScan > FullRescanMs || Last.DesktopRunning != running;
                if (due) { Interlocked.CompareExchange(ref _dirtyAt, 0, d); Refresh(running); _needSync = true; }

                if (_needSync && _closedTicks >= ClosedTicksNeeded && _e.Settings.MayRunAutomatically)
                {
                    _needSync = false;
                    var r = Exclusive(() =>
                    {
                        _e.Discover();
                        var plan = _e.Preview(_e.Scan());
                        if (!plan.Any(i => i.IsChange)) return null;
                        _working = true;
                        try { return _e.Apply(plan, true); } finally { _working = false; }
                    });
                    if (r != null && (r.Stopped == "desktop-running" || r.Skipped > 0)) _needSync = r.Stopped != null || ++_retries <= 3;   // bounded
                    else _retries = 0;
                    if (r != null && r.Done > 0 && AutoSynced != null) AutoSynced(r);
                    if (r != null && r.Stopped == "backup-failed" && AutoProblem != null) AutoProblem(r);
                    if (r != null) Refresh(_e.DesktopRunning);
                }
            }
            catch (Exception ex)
            {
                _e.Log("monitor error " + ex.GetType().Name);
                if (!(ex is IOException || ex is UnauthorizedAccessException)) { _e.SetPaused(true); if (Failed != null) Failed(ex); }
            }
            finally { Interlocked.Exchange(ref _ticking, 0); }
        }

        // namesOnly: the background while Desktop is open. The last full preview stays on screen.
        public Snapshot Refresh(bool namesOnly = false)
        {
            var s = Exclusive(() =>
            {
                _e.Discover();
                if (namesOnly)
                {
                    var p = Last;
                    return new Snapshot { NamesOnly = true, DesktopRunning = true, Accounts = _e.ScanNames(), Items = p == null ? new List<Item>() : p.Items, Stats = p == null ? new List<AccountStat>() : p.Stats, NewFields = p == null ? new List<string>() : p.NewFields, MostRecent = p == null ? null : p.MostRecent };
                }
                var acc = _e.Scan();
                if (_e.TakeBaseline(acc)) acc = _e.Scan();
                _e.Observe(acc);
                var items = _e.Preview(acc);
                return new Snapshot
                {
                    Accounts = acc, Items = items, Stats = Planner.Stats(acc.Where(a => _e.Settings.Approved.ContainsKey(a.Key)).ToList(), items), NewFields = _e.NewThings(acc), DesktopRunning = _e.DesktopRunning,
                    MostRecent = acc.Where(a => a.Cards.Count > 0).OrderByDescending(a => a.LastWriteUtc).FirstOrDefault()
                };
            });
            _lastScan = Now; Last = s;
            var keys = new HashSet<string>(s.Accounts.Select(a => a.Key));
            if (_known != null) foreach (var a in s.Accounts) if (!_known.Contains(a.Key) && NewAccount != null) NewAccount(a.Id);
            _known = keys;
            if (!s.DesktopRunning) _changeSeen = false;
            bool queued = s.DesktopRunning && _changeSeen && _e.Settings.LiveWrites && !_e.Settings.Paused;
            if (queued && !_announced && Queued != null) Queued();
            _announced = queued;
            int missing = s.Items.Count(i => i.Kind == Kind.Missing);
            if (missing > _missing && ChatsMissing != null) ChatsMissing(missing);
            _missing = missing;
            if (s.NewFields.Count > 0 && !_fieldsAnnounced && FieldsChanged != null) FieldsChanged();
            _fieldsAnnounced = s.NewFields.Count > 0;
            if (Updated != null) Updated(s);
            return s;
        }

        void Rewatch()
        {
            var roots = _e.Env.SessionRoots().ToList();
            string sig = string.Join("|", roots);
            if (sig == _watched && !_rewatch) return;
            _rewatch = false;
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
            foreach (string r in roots)
            {
                var w = new FileSystemWatcher(r) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                FileSystemEventHandler h = (o, a) => { if (!Path.GetFileName(a.FullPath).StartsWith(Files.TempPrefix, StringComparison.Ordinal)) { _changeSeen = true; MarkDirty(); } };
                w.Changed += h; w.Created += h; w.Deleted += h;
                w.Renamed += (o, a) => { _changeSeen = true; MarkDirty(); };
                w.Error += (o, a) => { _rewatch = true; MarkDirty(); };      // lost events: rebuild and rescan
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            _watched = sig;
            MarkDirty();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true; _e.StopRequested = true;
            using (var done = new ManualResetEvent(false)) if (_timer.Dispose(done)) done.WaitOne(10000);   // let a running write finish
            foreach (var w in _watchers) w.Dispose();
            if (Monitor_TryEnter(10000)) System.Threading.Monitor.Exit(_gate);      // a manual job finishes its current card
        }
        bool Monitor_TryEnter(int ms) { return System.Threading.Monitor.TryEnter(_gate, ms); }
    }
}
