// Names and small helpers shared by the app and the installer.
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;
using SidebarSync.Core;

[assembly: AssemblyTitle("Claude Sidebar Sync")]
[assembly: AssemblyProduct("Claude Sidebar Sync (unofficial)")]
[assembly: AssemblyVersion("6.1.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyFileVersion("6.1.0.0")]

namespace SidebarSync
{
    public static class Product
    {
        public const string Name = "Claude Sidebar Sync", Version = "6.1.0", Exe = "ClaudeSidebarSync.exe", Uninstaller = "Uninstall.exe", RunValue = "ClaudeSidebarSync";
        public static string InstallDir(Env e) { return Path.Combine(e.LocalAppData, "Programs", "ClaudeSidebarSync"); }
        public static string RunKey(Env e) { return e.RegistryBase + @"\Microsoft\Windows\CurrentVersion\Run"; }
        public static string UninstallKey(Env e) { return e.RegistryBase + @"\Microsoft\Windows\CurrentVersion\Uninstall\ClaudeSidebarSync"; }
        static string Suffix(Env e) { return e.Sandbox == null ? "" : "-" + e.RegistryBase.Substring(e.RegistryBase.Length - 12); }
        public static string MutexName(Env e) { return @"Local\ClaudeSidebarSync" + Suffix(e); }
        public static string ExitEvent(Env e) { return @"Local\ClaudeSidebarSync-Exit" + Suffix(e); }
        public static string ShowEvent(Env e) { return @"Local\ClaudeSidebarSync-Show" + Suffix(e); }
        public static string SandboxArgs(Env e) { return e.Sandbox == null ? "" : " --sandbox \"" + e.Sandbox + "\""; }

        public static bool GetStartup(Env e) { using (var k = Registry.CurrentUser.OpenSubKey(RunKey(e))) return k != null && k.GetValue(RunValue) != null; }
        public static void SetStartup(Env e, bool on, string exe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey(e)))
                if (on) k.SetValue(RunValue, "\"" + exe + "\" --tray" + SandboxArgs(e)); else k.DeleteValue(RunValue, false);
        }
        public static bool Signal(string name)
        {
            EventWaitHandle h;
            if (!EventWaitHandle.TryOpenExisting(name, out h)) return false;
            using (h) return h.Set();
        }
        // Asks this tool's own tray app to close. Never terminates a process.
        public static bool CloseRunning(Env e)
        {
            for (int i = 0; i < 150; i++)
            {
                Mutex m;
                if (!Mutex.TryOpenExisting(MutexName(e), out m)) return true;
                m.Dispose();
                Signal(ExitEvent(e));      // repeated: an app that is still starting does not listen yet
                Thread.Sleep(100);
            }
            return false;
        }
        public static Env ParseEnv(string[] args)
        {
            int i = Array.IndexOf(args, "--sandbox");
            if (i < 0) return Env.Real();
            if (i + 1 >= args.Length) throw new ArgumentException("--sandbox needs a folder");
            return Env.ForSandbox(args[i + 1]);
        }
    }
}
