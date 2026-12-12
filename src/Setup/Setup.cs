// Per-user installer and uninstaller. No elevation, no downloads, no services, no PATH changes.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;
using SidebarSync.Core;

namespace SidebarSync.Setup
{
    public static class Installer
    {
        static byte[] Payload()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Product.Exe))
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }
        static string MenuLink(Env e)
        {
            return Path.Combine(e.Sandbox == null ? Environment.GetFolderPath(Environment.SpecialFolder.Programs) : Path.Combine(e.RoamingAppData, "Programs"), Product.Name + ".lnk");
        }

        static void CheckSystem()
        {
            if (!Environment.Is64BitOperatingSystem || Environment.OSVersion.Version.Major < 10) throw new InvalidOperationException(L.T("ویندوز ۱۰ یا ۱۱ شصت‌وچهار بیتی لازم است.", "64-bit Windows 10 or 11 is required."));
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                if (k == null || !(k.GetValue("Release") is int) || (int)k.GetValue("Release") < 528040) throw new InvalidOperationException(L.T(".NET Framework 4.8 لازم است. آن را از Windows Update نصب کنید.", ".NET Framework 4.8 is required. Install it from Windows Update."));
        }

        static string Installed(Env e, string name) { using (var k = Registry.CurrentUser.OpenSubKey(Product.UninstallKey(e))) return k == null ? null : k.GetValue(name) as string; }
        // An upgrade keeps the user's earlier startup choice.
        public static bool StartupDefault(Env e) { return Installed(e, "DisplayVersion") == null || Product.GetStartup(e); }

        public static void Install(Env e, bool startup)
        {
            CheckSystem();
            Version old;
            if (Version.TryParse(Installed(e, "DisplayVersion") ?? "", out old) && old > new Version(Product.Version)) throw new InvalidOperationException(L.T("نسخه‌ی تازه‌تری نصب است. اول آن را حذف کنید.", "A newer version is installed. Uninstall it first."));
            CleanTemp();
            string dir = Product.InstallDir(e), exe = Path.Combine(dir, Product.Exe), un = Path.Combine(dir, Product.Uninstaller);
            if (Directory.Exists(dir) && Files.IsReparse(dir)) throw new InvalidOperationException(L.T("پوشه‌ی نصب یک لینک است.", "The install folder is a link."));
            if (!Product.CloseRunning(e)) throw new InvalidOperationException(L.T("نسخه‌ی در حال اجرا بسته نشد. از آیکون کنار ساعت «خروج» را بزنید.", "The running version did not close. Choose Exit in its icon menu next to the clock."));
            Directory.CreateDirectory(dir);
            byte[] app = Payload();
            Put(exe, app);
            Put(un, File.ReadAllBytes(Assembly.GetExecutingAssembly().Location));
            if (Files.ShaOfFile(exe) != Files.Sha(app)) throw new IOException("installed file differs");
            string sb = Product.SandboxArgs(e);
            using (var k = Registry.CurrentUser.CreateSubKey(Product.UninstallKey(e)))
            {
                k.SetValue("DisplayName", Product.Name); k.SetValue("DisplayVersion", Product.Version); k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + un + "\" --uninstall" + sb);
                k.SetValue("QuietUninstallString", "\"" + un + "\" --uninstall --silent" + sb);
                k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
                k.SetValue("EstimatedSize", (app.Length + (int)new FileInfo(un).Length) / 1024);
            }
            Product.SetStartup(e, startup, exe);
            Shortcut(MenuLink(e), exe, sb.Trim());
        }
        // Only after the user's yes. Writes this tool's own settings; the sync itself is done by the app.
        public static void EnableAll(Env e) { new Engine(e, e.Sandbox == null ? (IDesktopProbe)new DesktopProbe() : new MarkerProbe(e.Sandbox)).EnableAll(); }
        // The user wants to choose the accounts: nothing is synced until that is done in the program.
        public static void Manual(Env e)
        {
            var en = new Engine(e, e.Sandbox == null ? (IDesktopProbe)new DesktopProbe() : new MarkerProbe(e.Sandbox)); var s = en.Settings;
            s.AllAccounts = s.LiveWrites = s.Validated = s.Automatic = false; en.SaveSettings();
        }
        static void Put(string path, byte[] data)
        {
            WhenFree(() =>
            {
                string old = Files.ShaOfFile(path);
                if (old == null) Files.AtomicCreate(path, data); else if (old != Files.Sha(data)) Files.AtomicReplace(path, data, old);
            });
        }
        static void Shortcut(string lnk, string exe, string args)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnk));
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, Activator.CreateInstance(t), new object[] { lnk });
            l.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, l, new object[] { exe });
            l.GetType().InvokeMember("Arguments", BindingFlags.SetProperty, null, l, new object[] { args });
            l.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
        }

        // Removes the program only. Claude's files are never touched here; the journal is kept unless asked, and backups always.
        public static void Uninstall(Env e, bool removeState)
        {
            if (!Product.CloseRunning(e)) throw new InvalidOperationException(L.T("برنامه بسته نشد. از آیکون کنار ساعت «خروج» را بزنید و دوباره امتحان کنید.", "The program did not close. Choose Exit in its icon menu next to the clock and try again."));
            Product.SetStartup(e, false, null);
            Registry.CurrentUser.DeleteSubKeyTree(Product.UninstallKey(e), false);
            if (File.Exists(MenuLink(e))) File.Delete(MenuLink(e));
            string dir = Product.InstallDir(e);
            if (Directory.Exists(dir) && !Files.IsReparse(dir))
            {
                // Only the two files this installer created. Anything else in the folder stays.
                foreach (string f in new[] { Product.Exe, Product.Uninstaller }) DeleteWhenFree(Path.Combine(dir, f));
                foreach (string f in Directory.GetFiles(dir, Files.TempPrefix + "*")) Files.TryDelete(f);
                if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
            }
            if (removeState) RemoveState(e);
        }
        // Settings, memory, undo records and logs. Backups always stay: they may be the only copy of a chat.
        static void RemoveState(Env e)
        {
            if (!Directory.Exists(e.StateDir) || Files.IsReparse(e.StateDir)) return;
            foreach (string f in Directory.GetFiles(e.StateDir)) File.Delete(f);
            foreach (string d in new[] { "journal", "logs" }) { string p = Path.Combine(e.StateDir, d); if (Directory.Exists(p) && !Files.IsReparse(p)) Directory.Delete(p, true); }
            if (Directory.GetFileSystemEntries(e.StateDir).Length == 0) Directory.Delete(e.StateDir);
        }
        // Copies left by earlier uninstalls: only folders with our exact name pattern that hold nothing but the copy.
        static void CleanTemp()
        {
            foreach (string d in Directory.GetDirectories(Path.GetTempPath(), "css3-uninstall-*"))
                try
                {
                    if (Files.IsReparse(d) || Path.GetFileName(d).Length != 47) continue;
                    string[] f = Directory.GetFileSystemEntries(d);
                    if (f.Length > 1 || (f.Length == 1 && Path.GetFileName(f[0]) != Product.Uninstaller)) continue;
                    if (f.Length == 1) File.Delete(f[0]);
                    Directory.Delete(d);
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }       // still in use
        }
        static void DeleteWhenFree(string f) { WhenFree(() => File.Delete(f)); }
        // A closing process or a virus scanner may hold a program file for a moment. At most 5 seconds.
        static void WhenFree(Action a)
        {
            for (int i = 0; ; i++)
                try { a(); return; }
                catch (UnauthorizedAccessException) { if (i >= 20) throw; System.Threading.Thread.Sleep(250); }
                catch (IOException) { if (i >= 20) throw; System.Threading.Thread.Sleep(250); }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Env e = Product.ParseEnv(args);
            bool silent = Has(args, "--silent");
            L.Load(e);
            Application.EnableVisualStyles();
            try
            {
                if (Has(args, "--uninstall-final"))
                {
                    int i = Array.IndexOf(args, "--wait");
                    if (i >= 0) try { using (var p = Process.GetProcessById(int.Parse(args[i + 1]))) p.WaitForExit(30000); } catch (ArgumentException) { }
                    Installer.Uninstall(e, Has(args, "--remove-state"));
                    if (!silent) Box(L.T("برنامه حذف شد. چت‌ها و پروژه‌ها دست نخوردند.", "The program was removed. Your chats and projects were not touched."));
                    return 0;
                }
                if (Has(args, "--uninstall")) return StartUninstall(e, args, silent);
                if (silent) { Installer.Install(e, !Has(args, "--no-startup") && Installer.StartupDefault(e)); if (Has(args, "--auto")) Installer.EnableAll(e); return 0; }
                for (bool again = true; again; ) using (var f = new SetupForm(e)) { Application.Run(f); again = f.Reopen; }
                return 0;
            }
            catch (Exception x)
            {
                if (!Expected(x)) throw;
                if (silent) Console.Error.WriteLine(x.GetType().Name + " 0x" + x.HResult.ToString("X8")); else Box(L.T("انجام نشد: ", "That did not work: ") + Text(x));
                return 1;
            }
        }
        static bool Has(string[] a, string s) { return Array.IndexOf(a, s) >= 0; }
        // Our own messages are translated; those of Windows may be in another language.
        public static string Text(Exception x) { return x is InvalidOperationException ? x.Message : L.T("فایلی قفل بود یا اجازه‌ی دسترسی نبود. کد: ", "A file was locked or access was denied. Code: ") + L.Ltr("0x" + x.HResult.ToString("X8")); }
        public static bool Expected(Exception x) { return x is IOException || x is InvalidOperationException || x is UnauthorizedAccessException || x is ConflictException; }
        public static void Box(string s) { Dlg.Say(null, s); }

        // A program cannot delete its own file, so a temporary copy finishes the job.
        static int StartUninstall(Env e, string[] args, bool silent)
        {
            bool state = Has(args, "--remove-state");
            if (!silent)
            {
                int r = Dlg.Choose(null, L.T("برنامه حذف شود؟\n\nچت‌هایی که به اکانت‌ها اضافه شده‌اند می‌مانند. پشتیبان‌ها هم می‌مانند.", "Remove the program?\n\nChats that were added to your accounts stay. The backups stay too."), 2, L.T("حذف برنامه", "Remove"), L.T("حذف برنامه و تنظیمات", "Remove with settings"), L.T("انصراف", "Cancel"));
                if (r == 2) return 2;
                state = r == 1;
            }
            string d = Path.Combine(Path.GetTempPath(), "css3-uninstall-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            string copy = Path.Combine(d, Product.Uninstaller);
            File.Copy(Assembly.GetExecutingAssembly().Location, copy);
            string a = "--uninstall-final --wait " + Process.GetCurrentProcess().Id + (silent ? " --silent" : "") + (state ? " --remove-state" : "") + Product.SandboxArgs(e);
            Process.Start(new ProcessStartInfo(copy, a) { UseShellExecute = false, WorkingDirectory = d }).Dispose();
            return 0;
        }
    }
}
