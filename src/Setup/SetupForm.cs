// The installer window: one button.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using SidebarSync.Core;

namespace SidebarSync.Setup
{
    sealed class SetupForm : Form
    {
        public bool Reopen;         // the language was changed

        public SetupForm(Env e)
        {
            Text = L.T("نصب ", "Install ") + Product.Name + " " + Product.Version; L.Apply(this); Font = new Font("Segoe UI", 10f);
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(580, 480); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            var title = new Label { Dock = DockStyle.Fill, AutoSize = true, Font = new Font("Segoe UI", 14f, FontStyle.Bold), Padding = new Padding(16, 16, 16, 4), Text = L.T("چت‌های Claude Code در همه‌ی اکانت‌هایتان", "Your Claude Code chats in all your accounts") };
            var text = new Label { Dock = DockStyle.Fill, Padding = new Padding(17, 4, 16, 4), Text = L.T(
                "وقتی در برنامه‌ی Claude اکانت عوض می‌کنید، چت‌های محلی در اکانت قبلی می‌مانند. این برنامه آن‌ها را به همه‌ی اکانت‌ها می‌آورد. بعد از نصب، همه‌چیز خودکار است.\n\n• فقط وقتی Claude کامل بسته باشد (Quit) کار می‌کند و اول پشتیبان می‌گیرد.\n• به اینترنت وصل نمی‌شود و رمزها را نمی‌خواند.\n• برنامه‌ای غیررسمی است و Anthropic آن را نساخته است.\n\nبا زدن «نصب» اجازه می‌دهید چت‌های محلی همه‌ی اکانت‌های این کامپیوتر، حالا و بعداً، یکی شوند.",
                "When you switch accounts in the Claude app, your local chats stay behind in the old account. This program brings them to all your accounts. After the installation everything is automatic.\n\n• It works only while Claude is fully closed (Quit), and makes a backup first.\n• It does not use the internet and does not read passwords.\n• It is unofficial and not made by Anthropic.\n\nBy pressing Install you allow the local chats of all accounts on this computer, now and later, to be shared between them.") };
            var work = new CheckBox { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(16, 0, 16, 4), Text = L.T("اکانت کاری یا سازمانی هم دارم؛ خودم اکانت‌ها را انتخاب می‌کنم", "I also have a work or school account; let me choose the accounts") };
            var go = new Button { Text = L.T("نصب", "Install"), AutoSize = true, MinimumSize = new Size(150, 0), Padding = new Padding(16, 4, 16, 4), Font = new Font(Font, FontStyle.Bold) };
            var lang = new Button { Text = L.T("English", "فارسی"), AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
            lang.Click += (s, a) => { L.Fa = !L.Fa; Reopen = true; Close(); };
            go.Click += (s, a) =>
            {
                go.Enabled = lang.Enabled = work.Enabled = false;
                try
                {
                    Installer.Install(e, true);
                    if (work.Checked) Installer.Manual(e); else Installer.EnableAll(e);
                    L.Save(e);
                    Process.Start(Path.Combine(Product.InstallDir(e), Product.Exe), Product.SandboxArgs(e).Trim()).Dispose();
                    Close();
                }
                catch (Exception x)
                {
                    if (!Program.Expected(x)) throw;
                    Program.Box(L.T("نصب نشد: ", "Not installed: ") + Program.Text(x)); go.Enabled = lang.Enabled = work.Enabled = true;
                }
            };
            var b = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(12, 4, 12, 12) }; b.Controls.Add(go); b.Controls.Add(lang);
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 }; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle()); t.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); t.RowStyles.Add(new RowStyle()); t.RowStyles.Add(new RowStyle());
            t.Controls.Add(title, 0, 0); t.Controls.Add(text, 0, 1); t.Controls.Add(work, 0, 2); t.Controls.Add(b, 0, 3);
            Controls.Add(t); Shown += (s, a) => go.Focus();
        }
    }
}
