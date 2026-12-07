using System;
using System.Threading;
using System.Windows.Forms;

namespace ClaudeProcessKiller
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = @"Local\ClaudeTaskProcessKiller_SingleInstance";

        [STAThread]
        private static int Main(string[] args)
        {
            AppSettings settings = new AppSettings();
            settings.Load();

            bool killNow = false;
            bool headless = false;
            bool installStartup = false;
            bool uninstallStartup = false;

            if (args != null)
            {
                foreach (string arg in args)
                {
                    if (string.Equals(arg, "--kill-now", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arg, "-k", StringComparison.OrdinalIgnoreCase))
                    {
                        killNow = true;
                    }
                    else if (string.Equals(arg, "--headless", StringComparison.OrdinalIgnoreCase))
                    {
                        headless = true;
                    }
                    else if (string.Equals(arg, "--install-startup", StringComparison.OrdinalIgnoreCase))
                    {
                        installStartup = true;
                    }
                    else if (string.Equals(arg, "--uninstall-startup", StringComparison.OrdinalIgnoreCase))
                    {
                        uninstallStartup = true;
                    }
                }
            }

            if (installStartup)
            {
                bool ok = settings.SetAutoStart(true);
                settings.Log("CLI --install-startup: " + (ok ? "success" : "failed"));
                return ok ? 0 : 1;
            }

            if (uninstallStartup)
            {
                bool ok = settings.SetAutoStart(false);
                settings.Log("CLI --uninstall-startup: " + (ok ? "success" : "failed"));
                return ok ? 0 : 1;
            }

            if (killNow)
            {
                ProcessWatcher oneShot = new ProcessWatcher(settings);
                oneShot.KillAllClaudeRelated("CLI --kill-now");
                return 0;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    if (!headless)
                    {
                        MessageBox.Show(
                            "Claude Process Killer is already running in the system tray.",
                            "Claude Process Killer",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    return 0;
                }

                settings.Log(headless ? "Started in headless watcher mode." : "Started in system tray watcher mode.");
                ProcessWatcher watcher = new ProcessWatcher(settings);

                if (headless)
                {
                    while (true)
                    {
                        try
                        {
                            watcher.Tick();
                        }
                        catch (Exception ex)
                        {
                            settings.Log("Headless tick error: " + ex.Message);
                        }
                        Thread.Sleep(settings.PollIntervalMs);
                    }
                }
                else
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (TrayAppContext context = new TrayAppContext(settings, watcher))
                    {
                        Application.Run(context);
                    }
                }

                GC.KeepAlive(mutex);
            }

            return 0;
        }
    }
}
