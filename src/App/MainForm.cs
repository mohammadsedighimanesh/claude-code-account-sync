// Tray icon and the one main window: state, what to do next, a report and a few buttons.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SidebarSync.Core;

namespace SidebarSync.App
{
    public sealed class MainForm : Form
    {
        readonly Engine _e;
        readonly Monitor _m;
        readonly NotifyIcon _tray;
        readonly Icon _icon = MakeIcon();
        readonly Label _head = new Label { Dock = DockStyle.Fill, AutoSize = true, UseMnemonic = false, Padding = new Padding(12, 12, 12, 2) };
        readonly Label _todo = new Label { Dock = DockStyle.Fill, AutoSize = true, UseMnemonic = false, Padding = new Padding(13, 0, 12, 8) };
        readonly TextBox _report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window, Margin = new Padding(14, 4, 14, 6), TabStop = false };
        readonly Button _next, _restore, _pause, _undo, _copy, _help, _lang;
        readonly ToolStripMenuItem _tPause, _tUndo, _tRestore;
        readonly ToolTip _tips = new ToolTip();
        readonly EventWaitHandle _exit, _show;
        readonly RegisteredWaitHandle _wExit, _wShow;
        bool _hidden, _quit, _busy;
        string _work; int _workShown;
        public bool Reopen;         // the language was changed: the program builds the window again

        public MainForm(Engine e, bool startHidden)
        {
            _e = e; _hidden = startHidden; _m = new Monitor(e);
            Text = Product.Name + " " + Product.Version + (e.Env.Sandbox != null ? L.T("  [محیط آزمایشی]", "  [sandbox]") : "");
            Icon = _icon; Font = new Font("Segoe UI", 10f); L.Apply(this); _head.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(660, 470); MinimumSize = new Size(560, 400); StartPosition = FormStartPosition.CenterScreen;

            var main = Row();
            _next = Add(main, "", null, Next); _next.Font = new Font(Font, FontStyle.Bold);
            _restore = Add(main, "", L.T("چت‌هایی که از یک اکانت ناپدید شده‌اند", "Chats that disappeared from an account"), RestoreChats);
            var row = Row();
            _help = Add(row, L.T("راهنما", "Help"), L.T("برنامه چطور کار می‌کند", "How the program works"), Help);
            _pause = Add(row, L.T("توقف", "Pause"), L.T("همگام‌سازی را موقتاً نگه می‌دارد", "Holds syncing for a while"), TogglePause);
            _undo = Add(row, L.T("واگرد", "Undo"), L.T("آخرین همگام‌سازی را برمی‌گرداند", "Takes back the last sync"), Undo);
            _copy = Add(row, L.T("کپی گزارش", "Copy report"), L.T("برای پرسیدن مشکل؛ بدون اسم چت‌ها و پیام‌ها", "For asking about a problem; without chat names or messages"), CopyReport);
            _lang = Add(row, L.T("English", "فارسی"), L.T("Switch to English", "تغییر زبان به فارسی"), SwitchLanguage);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++) t.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle());
            t.Controls.Add(_head, 0, 0); t.Controls.Add(_todo, 0, 1); t.Controls.Add(main, 0, 2); t.Controls.Add(_report, 0, 3); t.Controls.Add(row, 0, 4);
            Controls.Add(t);

            var menu = new ContextMenuStrip { RightToLeft = L.Fa ? RightToLeft.Yes : RightToLeft.No };
            menu.Items.Add(L.T("باز کردن", "Open"), null, (s, a) => ShowWindow());
            _tPause = (ToolStripMenuItem)menu.Items.Add(L.T("توقف", "Pause"), null, (s, a) => TogglePause());
            _tUndo = (ToolStripMenuItem)menu.Items.Add(L.T("واگرد", "Undo"), null, (s, a) => Undo());
            _tRestore = (ToolStripMenuItem)menu.Items.Add(L.T("برگرداندن چت‌ها…", "Bring chats back…"), null, (s, a) => RestoreChats());
            menu.Items.Add(L.T("انتخاب اکانت‌ها…", "Choose accounts…"), null, (s, a) => ChooseAccounts());
            menu.Items.Add(L.T("راهنما", "Help"), null, (s, a) => Help());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.T("حذف برنامه…", "Uninstall…"), null, (s, a) => Uninstall());
            menu.Items.Add(L.T("خروج", "Exit"), null, (s, a) => Quit());
            _tray = new NotifyIcon { Icon = _icon, Text = Product.Name, ContextMenuStrip = menu, Visible = true };
            _tray.DoubleClick += (s, a) => ShowWindow();

            CreateHandle();   // so background events can reach the UI thread while the window is hidden
            _e.Progress = (n, all) => { int now = Environment.TickCount; if (n == 0 || now - _workShown > 150) { _workShown = now; Ui(() => { _work = L.T(n + " از " + all, n + " of " + all); Labels(); }); } };
            _m.Updated += s => Ui(Render);
            _m.NewAccount += id => Ui(() => { if (_e.Settings.AllAccounts) Tip(L.T("یک اکانت تازه اضافه شد. وقتی Claude را Quit کنید، چت‌ها به آن هم می‌روند.", "A new account was added. It gets the chats when you quit Claude.")); });
            _m.Queued += () => Ui(() => { if (_e.Settings.MayRunAutomatically) Tip(L.T("وقتی Claude را Quit کنید، چت‌ها همگام می‌شوند.", "Your chats are synced when you quit Claude.")); });
            _m.AutoSynced += r => Ui(() => Tip(L.T("همگام شد. حالا می‌توانید Claude را باز کنید.", "Synced. You can open Claude now.")));
            _m.AutoProblem += r => Ui(() => Tip(Words.Stopped(r.Stopped)));
            _m.FieldsChanged += () => Ui(() => { if (_e.Settings.AllAccounts) { Tip(L.T("Claude عوض شده است. همگام‌سازی منتظر تأیید شماست.", "Claude has changed. Syncing waits for your OK.")); ShowWindow(); } });
            _m.ChatsMissing += n => Ui(() => Tip(L.T(n + " چت ناپدید شده است. در پنجره‌ی برنامه می‌توانید برشان گردانید.", n + (n == 1 ? " chat has" : " chats have") + " disappeared. You can bring them back in the program window.")));
            _m.Failed += x => Ui(() => { Tip(L.T("خطای پیش‌بینی‌نشده؛ همگام‌سازی متوقف شد.", "Unexpected error; syncing was paused.")); Labels(); });
            _exit = new EventWaitHandle(false, EventResetMode.AutoReset, Product.ExitEvent(e.Env));
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, Product.ShowEvent(e.Env));
            _wExit = ThreadPool.RegisterWaitForSingleObject(_exit, (o, b) => Ui(Quit), null, -1, true);
            _wShow = ThreadPool.RegisterWaitForSingleObject(_show, (o, b) => Ui(ShowWindow), null, -1, false);
            Render();
            Shown += (s, a) => _help.Focus();
            _m.Start();
        }

        static FlowLayoutPanel Row() { return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(10, 2, 10, 6) }; }
        Button Add(Control p, string t, string tip, Action a)
        {
            var b = new Button { Text = t, AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
            if (tip != null) _tips.SetToolTip(b, tip);
            b.Click += (s, e) => a(); p.Controls.Add(b); return b;
        }
        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32)) using (var g = Graphics.FromImage(b)) using (var cap = new AdjustableArrowCap(2.4f, 2.4f)) using (var p = new Pen(Color.White, 3f) { CustomEndCap = cap }) using (var br = new SolidBrush(Color.FromArgb(38, 110, 120)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(br, 0, 0, 31, 31);
                g.DrawLine(p, 7, 12, 25, 12); g.DrawLine(p, 25, 20, 7, 20);
                return Icon.FromHandle(b.GetHicon());
            }
        }
        void Ui(Action a) { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Tip(string s) { if (!string.IsNullOrEmpty(s)) _tray.ShowBalloonTip(6000, Product.Name, s, ToolTipIcon.Info); }
        protected override void SetVisibleCore(bool v) { base.SetVisibleCore(v && !_hidden); }
        void ShowWindow()
        {
            _hidden = false; Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate(); _m.MarkDirty();
        }
        void Quit() { _quit = true; Close(); Application.Exit(); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_quit && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                _wExit.Unregister(null); _wShow.Unregister(null); _exit.Dispose(); _show.Dispose();
                _tray.Visible = false; _tray.Dispose(); _tips.Dispose(); _m.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---------- what is on screen ----------
        int Missing { get { var s = _m.Last; return s == null ? 0 : s.Items.Where(i => i.Kind == Kind.Missing).Select(i => i.SessionId).Distinct().Count(); } }
        bool NeedsYes { get { return _m.Last != null && _m.Last.NewFields.Count > 0 && _e.Settings.LiveWrites; } }
        bool On { get { return _e.Settings.MayRunAutomatically || _e.Settings.Paused && _e.Settings.Automatic; } }
        void Render()
        {
            if (!_busy && !_m.Working) _work = null;
            string t = string.Join(Environment.NewLine, Doctor.Summary(_e, _m.Last));
            if (_report.Text != t) _report.Text = t;      // no flicker, no lost scroll position
            Labels();
        }
        void Labels()
        {
            var now = Doctor.Now(_e, _m.Last); bool work = _busy || _m.Working, paused = _e.Settings.Paused;
            if (_m.Working && !paused) now = new Status { Head = L.T("در حال همگام‌سازی…", "Syncing…") + (_work == null ? "" : " " + _work), Todo = L.T("چند ثانیه صبر کنید و Claude را باز نکنید.", "Wait a few seconds before you open Claude.") };
            _head.Text = now.Head; _todo.Text = now.Todo;
            _head.ForeColor = now.Mood == Mood.Good ? Color.FromArgb(24, 120, 70) : now.Mood == Mood.Wait ? Color.FromArgb(160, 90, 0) : now.Mood == Mood.Stop ? Color.Firebrick : SystemColors.ControlText;
            _next.Visible = !On || NeedsYes && !paused; _next.Enabled = !work;
            _next.Text = !On ? L.T("شروع همگام‌سازی", "Start syncing") : L.T("می‌پذیرم؛ ادامه بده", "Accept and continue");
            int gone = Missing; _restore.Visible = gone > 0; _restore.Enabled = _tRestore.Enabled = !work; _restore.Text = L.T("برگرداندن چت‌ها (", "Bring chats back (") + gone + ")";
            _pause.Text = _tPause.Text = paused && On ? L.T("ادامه", "Continue") : L.T("توقف", "Pause"); _pause.Enabled = _tPause.Enabled = On;
            _undo.Enabled = _tUndo.Enabled = !work && _e.CanUndo; _copy.Enabled = _lang.Enabled = !work;
        }

        // ---------- jobs ----------
        // Runs engine work off the UI thread, one job at a time. The Pause button stays usable.
        void Run<T>(Func<T> f, Action<T> done) where T : class
        {
            if (_busy) return;
            _busy = true; _e.Halt = false; Labels();
            Task.Run(f).ContinueWith(t => Ui(() =>
            {
                _busy = false; _work = null; Labels();
                if (t.IsFaulted) { _e.Log("error " + t.Exception.InnerException.GetType().Name); Msg(L.T("کار انجام نشد. نوع خطا: ", "That did not work. Error: ") + L.Ltr(t.Exception.InnerException.GetType().Name)); }
                else if (t.Result != null) done(t.Result);
                Render();
            }));
        }
        void Msg(string s) { Dlg.Say(this, s); }
        bool Ask(string s) { return Dlg.Ask(this, s); }
        void Report(ApplyResult r)
        {
            string stopped = Words.Stopped(r.Stopped);
            if (stopped != null && r.Done == 0 && r.Skipped == 0) { Msg(stopped); return; }
            string left = r.Skipped == 0 ? "" : L.T("\nانجام نشد: ", "\nNot done: ") + r.Skipped + "\n\n" + string.Join("\n", r.Notes.Take(8).Select(x => "\"" + x.Title + "\": " + Words.Reason(x.Why)));
            Msg(L.T("انجام شد: ", "Done: ") + r.Done + left + (stopped != null ? "\n\n" + stopped : ""));
        }
        // Settings are changed behind the same lock as the sync, but never on the UI thread: the window must not freeze.
        void Change(Action a)
        {
            Task.Run(() => { _m.Exclusive(() => { a(); _e.SaveSettings(); return 0; }); _m.MarkDirty(); })
                .ContinueWith(t => Ui(() => { if (t.IsFaulted) Msg(L.T("تنظیمات ذخیره نشد.", "The settings could not be saved.")); Labels(); }));
        }

        // The one big button: start, or accept a changed Claude.
        void Next()
        {
            if (On)
            {
                var names = _m.Last.NewFields;
                if (Ask(L.T("Claude در داده‌هایش چیز تازه‌ای گذاشته که این نسخه نمی‌شناسد:\n\n", "Claude's data contains something new that this version does not know:\n\n") + L.Ltr(string.Join(", ", names.Take(12).Select(n => n.Replace(Scanner.NamePrefix, ""))))
                    + L.T("\n\nمعمولاً یعنی Claude به‌روز شده است. این چیز تازه کپی نمی‌شود. بعد از ادامه، یک بار ببینید چت‌ها در Claude درست باز می‌شوند.\n\nادامه پیدا کند؟", "\n\nThis usually means that Claude was updated. The new part is not copied. Afterwards, check once that your chats open correctly in Claude.\n\nContinue?")))
                    Change(() => _e.AcceptFields(names));
                return;
            }
            if (!_e.Settings.AllAccounts) { ChooseAccounts(); return; }
            if (Ask(L.T("همگام‌سازی خودکار بین اکانت‌های این کامپیوتر دوباره روشن شود؟", "Turn automatic syncing between the accounts on this computer on again?"))) Change(Start);
        }
        void Start() { Product.SetStartup(_e.Env, true, Application.ExecutablePath); _e.EnableAll(); }

        // Accounts without a tick stay out, also after a restart. New ones are included later by themselves.
        void ChooseAccounts()
        {
            ShowWindow();
            Run(() => _m.Exclusive(() => _e.ScanForApproval()), accounts =>
            {
                if (accounts.Count == 0) { Msg(L.T("هنوز اکانتی پیدا نشد. در برنامه‌ی Claude یک چت محلی Claude Code بسازید و دوباره امتحان کنید.", "No account found yet. Start one local Claude Code chat in the Claude app and try again.")); return; }
                using (var f = new AccountsForm(accounts, _e.Settings) { Icon = _icon })
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    var chosen = f.Selected;
                    if (chosen.Count == 0) { Msg(L.T("کنار هیچ اکانتی تیک نزدید؛ چیزی عوض نشد.", "No account was ticked; nothing was changed.")); return; }
                    Change(() =>
                    {
                        _e.Settings.Excluded.Clear(); foreach (var a in accounts) if (!chosen.ContainsKey(a.Key)) _e.Settings.Excluded.Add(a.Key);
                        _e.Settings.Approved = new Dictionary<string, string>(chosen, StringComparer.Ordinal);
                        if (!_e.Settings.AllAccounts) Start();
                    });
                }
            });
        }

        // Needs no lock, so it works in the middle of an automatic sync.
        void TogglePause() { _e.SetPaused(!_e.Settings.Paused); Labels(); _m.MarkDirty(); }
        void Undo()
        {
            if (!Ask(L.T("آخرین همگام‌سازی برگردانده شود؟\n\nفقط چیزهایی برمی‌گردند که این برنامه نوشته است. همگام‌سازی هم خاموش می‌شود تا دوباره روشنش کنید.", "Take back the last sync?\n\nOnly what this program wrote is taken back. Syncing is also turned off until you start it again."))) return;
            Run(() => { var r = _m.Exclusive(() => _e.Undo()); _m.Refresh(); return r; }, Report);
        }
        void RestoreChats()
        {
            ShowWindow();
            Run(() => _m.Exclusive(() => _e.Candidates()), l =>
            {
                if (l.Count == 0) { Msg(L.T("چتی برای برگرداندن نیست.\n\nچت‌هایی که خودتان در Claude حذف کرده‌اید اینجا نمی‌آیند.", "There is no chat to bring back.\n\nChats that you deleted in Claude yourself are not listed here.")); return; }
                using (var f = new RestoreForm(l, a => Doctor.Name(_e, a)) { Icon = _icon })
                {
                    var answer = f.ShowDialog(this); var chosen = f.Chosen;      // read now: the table is empty once the window is disposed
                    if (answer == DialogResult.OK) Run(() => { var r = _m.Exclusive(() => _e.Restore(chosen)); _m.Refresh(); return r; }, Report);
                    else if (answer == DialogResult.Ignore) Change(() => _e.Dismiss(chosen.Select(c => c.Key)));
                }
            });
        }
        void CopyReport()
        {
            Run(() => _m.Exclusive(() => Doctor.Report(_e, _m.Last)), l =>
            {
                try { Clipboard.SetText(string.Join(Environment.NewLine, l)); Msg(L.T("گزارش کپی شد. اسم چت‌ها و متن پیام‌ها در آن نیست.", "The report was copied. It has no chat names or messages.")); }
                catch (ExternalException) { Msg(L.T("کپی نشد؛ دوباره امتحان کنید.", "Copying failed; try again.")); }
            });
        }
        void Help() { ShowWindow(); using (var f = new HelpForm(_e.OwnBackups) { Icon = _icon }) f.ShowDialog(this); }
        void SwitchLanguage() { L.Fa = !L.Fa; L.Save(_e.Env); Reopen = _quit = true; Close(); }
        void Uninstall()
        {
            string u = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), Product.Uninstaller);
            if (!File.Exists(u)) { Msg(L.T("این نسخه نصب نشده است؛ فقط برنامه را ببندید و فایلش را پاک کنید.", "This copy is not installed; just exit the program and delete its file.")); return; }
            Process.Start(u, "--uninstall" + Product.SandboxArgs(_e.Env)).Dispose();
        }
    }
}
