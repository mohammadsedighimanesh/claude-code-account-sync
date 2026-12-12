// Interface language: Persian or English. The choice lives in a small file of its own next to the settings.
using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using SidebarSync.Core;

namespace SidebarSync
{
    public static class L
    {
        public static bool Fa;
        public static string T(string fa, string en) { return Fa ? fa : en; }
        // Keeps a path or an ID left-to-right inside a Persian sentence.
        public static string Ltr(string s) { return Fa ? "‎" + s : s; }
        static string FileOf(Env e) { return Path.Combine(e.StateDir, "language"); }

        // First start: the language of Windows. Versions before 6 were Persian only, so an upgrade stays Persian.
        public static void Load(Env e)
        {
            string s = null;
            try { if (File.Exists(FileOf(e))) s = File.ReadAllText(FileOf(e)).Trim(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Fa = s == "fa" || s != "en" && (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" || File.Exists(Path.Combine(e.StateDir, "settings.json")));
        }
        public static void Save(Env e)
        {
            try { Directory.CreateDirectory(e.StateDir); File.WriteAllText(FileOf(e), Fa ? "fa" : "en"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public static void Apply(Form f) { f.RightToLeft = Fa ? RightToLeft.Yes : RightToLeft.No; f.RightToLeftLayout = Fa; }
    }
}
