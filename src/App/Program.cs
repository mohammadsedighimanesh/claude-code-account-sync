using System;
using System.Threading;
using System.Windows.Forms;
using SidebarSync.Core;

namespace SidebarSync.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Env env = Product.ParseEnv(args);
            bool first;
            using (var mutex = new Mutex(true, Product.MutexName(env), out first))
            {
                if (!first) { Product.Signal(Product.ShowEvent(env)); return 0; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                IDesktopProbe probe = env.Sandbox == null ? (IDesktopProbe)new DesktopProbe() : new MarkerProbe(env.Sandbox);
                L.Load(env);
                for (bool hidden = Array.IndexOf(args, "--tray") >= 0, again = true; again; hidden = false)
                    using (var f = new MainForm(new Engine(env, probe), hidden)) { Application.Run(f); again = f.Reopen; }
                mutex.ReleaseMutex();
            }
            return 0;
        }
    }
}
