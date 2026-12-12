// The two windows with a table: choice of accounts, restore.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SidebarSync.Core;

namespace SidebarSync.App
{
    // A note, a table with a tick column and a row of buttons.
    public class GridForm : Form
    {
        protected readonly DataGridView Grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window };
        protected readonly FlowLayoutPanel Foot = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(4) };

        protected GridForm(string title, string note, Size size, params string[] columns)
        {
            Text = title; L.Apply(this); Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = size; StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false;
            for (int i = 0; i < columns.Length; i++)
            {
                var p = columns[i].Split('|');
                if (i == 0) Grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = p[0] }); else Grid.Columns.Add(p[0], p[0]);
                Grid.Columns[i].FillWeight = int.Parse(p[1]); Grid.Columns[i].ReadOnly = i > 0;
            }
            // A tick counts at once, not only when another cell is selected.
            Grid.CurrentCellDirtyStateChanged += (o, e) => { if (Grid.IsCurrentCellDirty && Grid.CurrentCell is DataGridViewCheckBoxCell) Grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));     // long texts wrap instead of widening the window
            t.RowStyles.Add(new RowStyle()); t.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); t.RowStyles.Add(new RowStyle());
            t.Controls.Add(new Label { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8), Text = note }, 0, 0); t.Controls.Add(Grid, 0, 1); t.Controls.Add(Foot, 0, 2);
            Controls.Add(t);
        }
        protected Button Add(string text, DialogResult result)
        {
            var b = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2) }; Foot.Controls.Add(b);
            if (result != DialogResult.None) b.Click += (o, e) => DialogResult = result;
            if (result == DialogResult.Cancel) CancelButton = b;
            return b;
        }
        protected IEnumerable<DataGridViewRow> Ticked { get { return Grid.Rows.Cast<DataGridViewRow>().Where(r => true.Equals(r.Cells[0].Value)); } }
        protected void Lock(int row) { Grid.Rows[row].Cells[0].ReadOnly = true; Grid.Rows[row].DefaultCellStyle.ForeColor = SystemColors.GrayText; }
    }

    public sealed class AccountsForm : GridForm
    {
        readonly CheckBox _attest = new CheckBox { AutoSize = true, MaximumSize = new Size(760, 0), Padding = new Padding(4), Text = L.T("اکانت‌های تیک‌خورده شخصی و مال خودم هستند؛ شرکت، مدرسه یا سازمانی آن‌ها را مدیریت نمی‌کند.", "The ticked accounts are personal and mine; no company, school or organisation manages them.") };
        public readonly Dictionary<string, string> Selected = new Dictionary<string, string>();

        public AccountsForm(List<Account> accounts, Settings st)
            : base(L.T("انتخاب اکانت‌ها", "Choose accounts"), L.T("کنار اکانت‌هایی که چت‌هایشان باید یکی شود تیک بزنید. اکانت‌ها را از روی اسم چت‌ها بشناسید. اکانت تازه‌ای که بعداً اضافه شود، خودکار وارد می‌شود.", "Tick the accounts that should share their chats. The chat names help you recognise them. An account that you add later is included automatically."), new Size(820, 360),
                L.T("تیک", "Use") + "|22", L.T("نام دلخواه", "Your name for it") + "|60", L.T("آخرین فعالیت", "Last used") + "|65", L.T("تعداد چت", "Chats") + "|34", L.T("نمونه‌ی چت‌ها", "Some chats") + "|184")
        {
            Grid.Columns[1].ReadOnly = false;
            foreach (var a in accounts)
            {
                string l; bool on = st.Approved.TryGetValue(a.Key, out l);
                var good = a.Cards.Values.Where(c => c.Problem == null).OrderByDescending(c => c.LastActivity).Take(3).Select(c => c.Title);
                string shown = Words.Account(l ?? "");
                int r = Grid.Rows.Add(on, shown, a.LastWriteUtc == default(DateTime) ? "-" : Words.When(a.LastWriteUtc), a.Cards.Count, a.LayoutProblem != null ? Words.Reason(a.LayoutProblem) : string.Join(L.T("، ", ", "), good));
                Grid.Rows[r].Tag = new[] { a.Key, l ?? "", shown };
                if (a.LayoutProblem != null) Lock(r);          // keeps the state it has
            }
            Foot.Controls.Add(_attest); Foot.SetFlowBreak(_attest, true);
            var ok = Add(L.T("تأیید", "OK"), DialogResult.None); Add(L.T("انصراف", "Cancel"), DialogResult.Cancel); ok.Enabled = false;
            _attest.CheckedChanged += (o, e) => ok.Enabled = _attest.Checked;
            ok.Click += (o, e) =>
            {
                Grid.EndEdit();
                foreach (var r in Ticked) { var t = (string[])r.Tag; string name = (Convert.ToString(r.Cells[1].Value) ?? "").Trim(); Selected[t[0]] = name == t[2] ? t[1] : name; }
                DialogResult = DialogResult.OK;
            };
        }
    }

    public sealed class RestoreForm : GridForm
    {
        public List<Candidate> Chosen { get { return Ticked.Select(r => (Candidate)r.Tag).ToList(); } }

        public RestoreForm(List<Candidate> l, Func<Account, string> label)
            : base(L.T("برگرداندن چت‌ها", "Bring chats back"), L.T("این چت‌ها قبلاً در این اکانت‌ها بوده‌اند و حالا نیستند. هرکدام را می‌خواهید تیک بزنید. چیزی که الان وجود دارد عوض نمی‌شود.", "These chats used to be in these accounts and are gone. Tick the ones you want back. Nothing that exists now is changed."), new Size(820, 400),
                L.T("تیک", "Use") + "|24", L.T("چت", "Chat") + "|130", L.T("اکانت", "Account") + "|60", L.T("از کجا", "From") + "|90", L.T("توضیح", "Note") + "|130")
        {
            foreach (var c in l)
            {
                string from = c.Blocked != null ? "-" : c.FromBackup == null ? L.T("اکانت دیگر", "another account") : L.T("پشتیبان ", "backup ") + Words.When(c.Time.Value);
                int r = Grid.Rows.Add(false, c.Title, label(c.Target), from, c.Blocked != null ? Words.Reason(c.Blocked) : c.Texts.Count > 0 ? L.T("متن چت هم برمی‌گردد", "the chat text comes back too") : "");
                Grid.Rows[r].Tag = c;
                if (c.Blocked != null && !c.Missing) Lock(r);
            }
            var ok = Add(L.T("برگردان", "Bring back"), DialogResult.None); var no = Add(L.T("عمدی بوده؛ دیگر نشان نده", "Removed on purpose; do not show again"), DialogResult.None); Add(L.T("انصراف", "Cancel"), DialogResult.Cancel);
            ok.Click += (o, e) => { if (Chosen.Count > 0) DialogResult = DialogResult.OK; };
            no.Click += (o, e) => { if (Chosen.Count > 0) DialogResult = DialogResult.Ignore; };
        }
    }
}
