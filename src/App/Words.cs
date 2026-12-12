// Persian and English text for everything the core reports.
using System.Collections.Generic;
using SidebarSync.Core;

namespace SidebarSync.App
{
    public static class Words
    {
        static readonly Dictionary<string, string[]> Reasons = new Dictionary<string, string[]>
        {
            { Why.Deleted, new[] { "خودتان در این اکانت حذفش کرده‌اید", "you deleted it in this account" } },
            { Why.Dismissed, new[] { "گفته‌اید برداشتنش عمدی بوده", "you said it was removed on purpose" } },
            { Why.Archived, new[] { "در اکانت دیگر بایگانی است", "archived in the other account" } },
            { Why.Missing, new[] { "از این اکانت ناپدید شده، ولی در اکانت دیگر هست", "gone from this account, still in another one" } },
            { Why.MissingAll, new[] { "از همه‌ی اکانت‌ها ناپدید شده", "gone from every account" } },
            { Why.Listed, new[] { "همین گفتگو از قبل در این اکانت هست", "this conversation is already in this account" } },
            { Why.ListedTwice, new[] { "این گفتگو در همین اکانت دو کارت دارد", "this account has two entries for this conversation" } },
            { Why.Titles, new[] { "نام‌ها فرق دارند؛ هر دو حفظ شد", "the names differ; both were kept" } },
            { Why.Conversations, new[] { "نسخه‌ها به گفتگوهای متفاوت اشاره می‌کنند", "the copies point to different conversations" } },
            { Why.Folders, new[] { "پوشه‌ی پروژه یکی نیست", "the project folders differ" } },
            { Why.MixedRemote, new[] { "یک نسخه‌ی این کارت ابری یا ریموت است", "one copy is a cloud or remote chat" } },
            { Why.Remote, new[] { "چت ابری یا ریموت است", "cloud or remote chat" } },
            { Why.DeletedHere, new[] { "در اکانت خودش حذف شده", "deleted in its own account" } },
            { Why.NoText, new[] { "متن چت روی این کامپیوتر نیست", "the chat text is not on this computer" } },
            { Why.ManyTexts, new[] { "بیش از یک فایل متن با این شناسه هست", "more than one text file has this ID" } },
            { Why.TextUnreadable, new[] { "متن چت خوانده نشد", "the chat text could not be read" } },
            { Why.Unproven, new[] { "ثابت نشد که متن چت مال این پروژه است", "could not prove that the text belongs to this project" } },
            { Why.NoFolder, new[] { "پوشه‌ی پروژه پیدا نشد", "project folder not found" } },
            { Why.Unreadable, new[] { "کارت خراب است یا خوانده نمی‌شود", "the entry is damaged or unreadable" } },
            { Why.Format, new[] { "ساختار کارت ناشناخته است", "unknown entry format" } },
            { Why.UnknownFile, new[] { "فایل ناشناخته در پوشه‌ی اکانت", "unknown file in the account folder" } },
            { Why.UnknownFolder, new[] { "پوشه‌ی ناشناخته در پوشه‌ی اکانت", "unknown folder in the account folder" } },
            { Why.Link, new[] { "پوشه یا فایل، لینک است یا وجود ندارد", "the folder or file is a link or does not exist" } },
            { Why.SourceChanged, new[] { "کارت مبدأ عوض شده بود", "the source entry had changed" } },
            { Why.SourceDeleted, new[] { "چت در اکانت مبدأ حذف شده بود", "the chat had been deleted in the source account" } },
            { Why.TargetChanged, new[] { "کارت مقصد عوض شده بود", "the target entry had changed" } },
            { Why.TargetAppeared, new[] { "کارت در این فاصله در مقصد ساخته شده بود", "the entry had appeared in the target meanwhile" } },
            { Why.Decision, new[] { "شرایط از زمان پیش‌نمایش عوض شده بود", "the situation had changed since the check" } },
            { Why.PutBack, new[] { "کارت هم‌زمان عوض شد؛ نسخه‌ی خودش برگشت", "the entry changed at the same moment; its own version was put back" } },
            { Why.BadPath, new[] { "مسیر خارج از پوشه‌ی سایدبار است", "the path is outside the sidebar folder" } },
            { Why.NotOurs, new[] { "این کارت را این برنامه نساخته است", "this entry was not made by this program" } },
            { Why.JournalDamaged, new[] { "اطلاعات واگرد خراب است", "the undo data is damaged" } },
            { Why.BackupDamaged, new[] { "نسخه‌ی پشتیبان خراب است", "the backup is damaged" } },
            { Why.NotInBackup, new[] { "در هیچ پشتیبانی نیست", "not in any backup" } },
            { Why.TextExists, new[] { "متن این چت از قبل هست؛ دست نخورد", "the chat text already exists; left alone" } },
            { Why.TextChanged, new[] { "متن چت هنگام کپی عوض شد", "the chat text changed while it was copied" } },
            { Why.Locked, new[] { "فایل قفل بود یا اجازه‌ی دسترسی نبود", "the file was locked or access was denied" } },
        };
        public static string Unknown { get { return L.T("دلیل ناشناخته", "unknown reason"); } }
        public static string Reason(string why)
        {
            if (string.IsNullOrEmpty(why)) return "";
            int i = why.IndexOf('|'); string[] w;
            if (!Reasons.TryGetValue(i < 0 ? why : why.Substring(0, i), out w)) return Unknown;
            return L.T(w[0], w[1]) + (i < 0 ? "" : ": " + L.Ltr(why.Substring(i + 1)));
        }

        public static string State(Kind k)
        {
            switch (k)
            {
                case Kind.Add: return L.T("اضافه می‌شود", "will be added");
                case Kind.Restore: return L.T("بازیابی می‌شود", "will be restored");
                case Kind.Rename: return L.T("نام به‌روز می‌شود", "name will be updated");
                case Kind.Refresh: return L.T("ترتیب به‌روز می‌شود", "order will be updated");
                case Kind.Advance: return L.T("به ادامه‌ی چت وصل می‌شود", "will follow the continued chat");
                case Kind.KeptDeleted: case Kind.KeptDismissed: return L.T("حذف‌شده می‌ماند", "stays deleted");
                case Kind.KeptArchived: return L.T("بایگانی می‌ماند", "stays archived");
                case Kind.Duplicate: return L.T("تکراری؛ اضافه نمی‌شود", "already there");
                case Kind.Remote: return L.T("ابری؛ خارج از کار برنامه", "cloud chat; not handled");
                case Kind.Missing: return L.T("ناپدید شده؛ قابل بررسی", "disappeared");
                case Kind.ListedTwice: return L.T("دو کارت برای یک گفتگو", "two entries for one conversation");
                case Kind.Conflict: return L.T("تعارض؛ بدون تغییر", "conflict; left alone");
                case Kind.Unsupported: return L.T("ناشناخته؛ بدون تغییر", "unknown; left alone");
                default: return L.T("قابل همگام‌سازی نیست", "cannot be synced");
            }
        }

        // Why a job ended early. Null = it did not.
        public static string Stopped(string s)
        {
            switch (s)
            {
                case null: return null;
                case "desktop-running": return L.T("Claude هنوز باز است. از آیکون کنار ساعت، Quit را بزنید و دوباره امتحان کنید.", "Claude is still open. Quit it from the icon next to the clock and try again.");
                case "paused": return L.T("کار را متوقف کردید. چیز دیگری نوشته نشد.", "You paused it. Nothing more was written.");
                case "exit": return L.T("برنامه در حال بسته شدن بود.", "The program was closing.");
                case "nothing": return L.T("چیزی برای برگرداندن نیست.", "There is nothing to undo.");
                case "dry-run": return L.T("همگام‌سازی هنوز شروع نشده است.", "Syncing has not been started yet.");
                case "not-approved": return L.T("یکی از اکانت‌ها دیگر انتخاب نشده است. آیکون برنامه کنار ساعت، «انتخاب اکانت‌ها».", "One of the accounts is no longer selected. Use \"Choose accounts\" in the icon menu next to the clock.");
                case "no-accounts": return L.T("هنوز اکانتی انتخاب نشده است.", "No account is selected yet.");
                case "new-fields": return L.T("ساختار داده‌های Claude عوض شده است. چیزی نوشته نشد.", "The structure of Claude's data has changed. Nothing was written.");
                case "preview-changed": return L.T("همین حالا چیزی عوض شد. دوباره امتحان کنید.", "Something changed just now. Try again.");
                case "backup-failed": return L.T("پشتیبان‌گیری انجام نشد، پس چیزی هم نوشته نشد. فضای خالی دیسک را بررسی کنید.", "The backup failed, so nothing was written. Check the free disk space.");
                case "no-space": return L.T("فضای خالی کافی نیست.", "Not enough free disk space.");
                case "place": return L.T("مسیر پشتیبان درست نیست.", "The backup folder is not valid.");
                case "inside-claude": return L.T("پشتیبان نباید داخل پوشه‌های خود Claude باشد.", "The backup must not be inside Claude's own folders.");
                default: return L.T("کار نیمه‌تمام ماند.", "The job was not finished.");
            }
        }
        // Automatic names are stored in Persian ("اکانت 2"); names that the user typed are shown as they are.
        public static string Account(string label)
        {
            const string auto = "اکانت "; int n;
            return label.StartsWith(auto, System.StringComparison.Ordinal) && int.TryParse(label.Substring(auto.Length), out n) ? L.T(auto, "Account ") + n : label;
        }
        public static string When(System.DateTime utc) { return L.Ltr(utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)); }
    }
}
