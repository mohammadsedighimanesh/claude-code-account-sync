// The help window.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace SidebarSync.App
{
    public sealed class HelpForm : Form
    {
        // Heading and text, Persian and English.
        static readonly string[][] Parts =
        {
            new[] { "این برنامه چه می‌کند؟", "What does it do?",
                "وقتی در برنامه‌ی Claude اکانت عوض می‌کنید، چت‌های محلی Claude Code در اکانت دیگر دیده نمی‌شوند. این برنامه آن‌ها را در همه‌ی اکانت‌های همین کامپیوتر نشان می‌دهد.",
                "When you switch accounts in the Claude app, your local Claude Code chats do not show up in the other account. This program makes them appear in every account on this computer." },
            new[] { "هر بار که اکانت عوض می‌کنید", "Each time you switch accounts",
                "۱. Claude را از آیکون کنار ساعت Quit کنید. بستن پنجره کافی نیست.\n۲. چند ثانیه صبر کنید تا اینجا نوشته شود «همه‌ی چت‌ها همگام است».\n۳. Claude را باز کنید و با اکانت دیگر وارد شوید.",
                "1. Quit Claude from its icon next to the clock. Closing the window is not enough.\n2. Wait a few seconds until this window says \"All chats are in sync\".\n3. Open Claude and sign in with the other account." },
            new[] { "اکانت جدید", "A new account",
                "با اکانت جدید وارد شوید و یک چت کوتاه محلی در Claude Code بسازید. بعد یک بار Claude را Quit کنید. بقیه‌اش خودکار است و تعداد اکانت‌ها محدود نیست.",
                "Sign in with it and start one short local chat in Claude Code. Then quit Claude once. The rest is automatic, for any number of accounts." },
            new[] { "دکمه‌ها", "The buttons",
                "• توقف / ادامه: همگام‌سازی را موقتاً نگه می‌دارد.\n• واگرد: آخرین همگام‌سازی را برمی‌گرداند و همگام‌سازی را خاموش می‌کند. Claude باید بسته باشد.\n• کپی گزارش: متنی برای پرسیدن مشکل. اسم چت‌ها و پیام‌ها در آن نیست.\n• برگرداندن چت‌ها: فقط وقتی دیده می‌شود که چتی ناپدید شده باشد.\n• انتخاب اکانت‌ها و حذف برنامه: روی آیکون برنامه کنار ساعت، کلیک راست کنید.",
                "• Pause / Continue: holds syncing for a while.\n• Undo: takes back the last sync and turns syncing off. Claude must be closed.\n• Copy report: a text for asking about a problem. It has no chat names or messages.\n• Bring chats back: only shown when a chat has disappeared.\n• Choose accounts and uninstall: right-click the program's icon next to the clock." },
            new[] { "چت‌ها نیامدند؟", "The chats did not appear?",
                "خط بزرگ بالای پنجره می‌گوید برنامه منتظر چیست. چت‌های ابری و چت‌هایی که خودتان حذف یا بایگانی کرده‌اید اضافه نمی‌شوند. چت‌ها بین دو کامپیوتر جابه‌جا نمی‌شوند.",
                "The big line at the top says what the program is waiting for. Cloud chats, and chats that you deleted or archived, are not added. Chats are not moved between two computers." },
            new[] { "امنیت", "Safety",
                "برنامه به اینترنت وصل نمی‌شود، رمز و اطلاعات ورود را نمی‌خواند و متن چت‌ها را عوض نمی‌کند. فقط وقتی Claude بسته است می‌نویسد و پیش از اولین نوشتن، از فهرست چت‌ها پشتیبان می‌گیرد. محل پشتیبان‌ها:\n",
                "The program does not use the internet, does not read passwords or sign-in data and does not change the text of your chats. It writes only while Claude is closed, and backs up the chat list before its first change. The backups are in:\n" },
            new[] { "غیررسمی", "Unofficial",
                "این برنامه ساخته‌ی Anthropic نیست. اگر Claude ساختارش را عوض کند، ممکن است تا نسخه‌ی بعدی کار نکند.",
                "This program is not made by Anthropic. If Claude changes its structure, it may stop working until the next version." },
        };

        public HelpForm(string backups)
        {
            Text = L.T("راهنما", "Help"); L.Apply(this); Font = new Font("Segoe UI", 10f);
            AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(600, 560); StartPosition = FormStartPosition.CenterParent; MinimizeBox = MaximizeBox = false;
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, Padding = new Padding(14, 8, 14, 8), BackColor = SystemColors.Window };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var p in Parts)
            {
                bool path = p[2].EndsWith("\n", StringComparison.Ordinal);
                page.Controls.Add(new Label { Text = L.T(p[0], p[1]), AutoSize = true, UseMnemonic = false, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 10, 0, 2) });
                page.Controls.Add(new Label { Text = L.T(p[2], p[3]) + (path ? L.Ltr(backups) : ""), AutoSize = true, UseMnemonic = false, MaximumSize = new Size(540, 0), Margin = new Padding(0) });
            }
            var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
            var ok = new Button { Text = L.T("بستن", "Close"), AutoSize = true, Padding = new Padding(8, 2, 8, 2), DialogResult = DialogResult.Cancel };
            foot.Controls.Add(ok); CancelButton = ok; Controls.Add(page); Controls.Add(foot);
            Shown += (o, e) => ok.Focus();
        }
    }
}
