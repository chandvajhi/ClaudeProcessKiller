using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace ClaudeProcessKiller
{
    internal sealed class TrayAppContext : ApplicationContext
    {
        private readonly AppSettings _settings;
        private readonly ProcessWatcher _watcher;
        private readonly Timer _timer;
        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _lastKillItem;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly ToolStripMenuItem _stopServiceItem;
        private readonly ToolStripMenuItem _notificationsItem;
        private readonly ToolStripMenuItem _autoStartItem;

        private Icon _activeIcon;
        private IntPtr _activeIconHandle;
        private Icon _idleIcon;
        private IntPtr _idleIconHandle;
        private bool _isTickRunning;

        public TrayAppContext(AppSettings settings, ProcessWatcher watcher)
        {
            _settings = settings;
            _watcher = watcher;

            _idleIcon = CreateBadgeIcon(Color.FromArgb(217, 119, 87), out _idleIconHandle);
            _activeIcon = CreateBadgeIcon(Color.FromArgb(46, 160, 67), out _activeIconHandle);

            _statusItem = new ToolStripMenuItem("Status: Watching (Idle)") { Enabled = false };
            _lastKillItem = new ToolStripMenuItem("Last cleanup: Never") { Enabled = false };

            ToolStripMenuItem killNowItem = new ToolStripMenuItem("Kill Claude Processes Now");
            killNowItem.Font = new Font(killNowItem.Font, FontStyle.Bold);
            killNowItem.Click += OnKillNowClick;

            _pauseItem = new ToolStripMenuItem("Pause Watching") { CheckOnClick = true, Checked = false };
            _pauseItem.Click += OnPauseClick;

            _stopServiceItem = new ToolStripMenuItem("Stop CoworkVMService on Close")
            {
                CheckOnClick = true,
                Checked = _settings.StopCoworkService
            };
            _stopServiceItem.Click += OnStopServiceClick;

            _notificationsItem = new ToolStripMenuItem("Show Notifications")
            {
                CheckOnClick = true,
                Checked = _settings.ShowNotifications
            };
            _notificationsItem.Click += OnNotificationsClick;

            _autoStartItem = new ToolStripMenuItem("Run at Windows Startup")
            {
                CheckOnClick = true,
                Checked = _settings.IsAutoStartEnabled()
            };
            _autoStartItem.Click += OnAutoStartClick;

            ToolStripMenuItem openLogItem = new ToolStripMenuItem("Open Log File");
            openLogItem.Click += OnOpenLogClick;

            ToolStripMenuItem openFolderItem = new ToolStripMenuItem("Open App Folder");
            openFolderItem.Click += OnOpenFolderClick;

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += OnExitClick;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(_statusItem);
            menu.Items.Add(_lastKillItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(killNowItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_pauseItem);
            menu.Items.Add(_stopServiceItem);
            menu.Items.Add(_notificationsItem);
            menu.Items.Add(_autoStartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(openLogItem);
            menu.Items.Add(openFolderItem);
            menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon
            {
                Icon = _idleIcon,
                Text = "Claude Process Killer - Watching",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += OnTrayDoubleClick;

            _watcher.StateUpdated += OnWatcherStateUpdated;
            _watcher.ProcessesKilled += OnWatcherProcessesKilled;

            _timer = new Timer();
            _timer.Interval = _settings.PollIntervalMs;
            _timer.Tick += OnTimerTick;
            _timer.Start();

            // Perform initial tick immediately on launch
            RunTickSafe();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            RunTickSafe();
        }

        private void RunTickSafe()
        {
            if (_isTickRunning)
            {
                return;
            }

            _isTickRunning = true;
            try
            {
                _watcher.Tick();
            }
            catch (Exception ex)
            {
                _settings.Log("Watcher tick error: " + ex.Message);
            }
            finally
            {
                _isTickRunning = false;
            }
        }

        private void OnWatcherStateUpdated(WatchState state, int pidCount, int windowCount)
        {
            string statusText;
            Icon targetIcon = _idleIcon;

            if (_watcher.Paused)
            {
                statusText = "Paused";
            }
            else
            {
                switch (state)
                {
                    case WatchState.Idle:
                        statusText = "Watching (Claude not running)";
                        break;
                    case WatchState.Starting:
                        statusText = string.Format("Starting ({0} proc)", pidCount);
                        targetIcon = _activeIcon;
                        break;
                    case WatchState.Active:
                        statusText = string.Format("Claude Active ({0} proc, {1} win)", pidCount, windowCount);
                        targetIcon = _activeIcon;
                        break;
                    case WatchState.ClosingDebounce:
                        statusText = string.Format("Closing detected ({0} proc)...", pidCount);
                        break;
                    default:
                        statusText = "Watching";
                        break;
                }
            }

            _statusItem.Text = "Status: " + statusText;
            if (!ReferenceEquals(_trayIcon.Icon, targetIcon))
            {
                _trayIcon.Icon = targetIcon;
            }

            string tooltip = "Claude Killer: " + statusText;
            if (tooltip.Length > 63)
            {
                tooltip = tooltip.Substring(0, 63);
            }
            _trayIcon.Text = tooltip;
        }

        private void OnWatcherProcessesKilled(KillSummary summary)
        {
            string svcText = summary.ServiceStopped ? " + CoworkVMService" : "";
            _lastKillItem.Text = string.Format(
                "Last cleanup: {0:HH:mm:ss} ({1} proc{2})",
                summary.Timestamp, summary.ProcessesKilled, svcText);

            if (_settings.ShowNotifications && (summary.ProcessesKilled > 0 || summary.ServiceStopped))
            {
                string msg = string.Format(
                    "Terminated {0} Claude process(es){1}.",
                    summary.ProcessesKilled,
                    summary.ServiceStopped ? " and stopped CoworkVMService" : "");
                _trayIcon.ShowBalloonTip(2500, "Claude Process Killer", msg, ToolTipIcon.Info);
            }
        }

        private void OnKillNowClick(object sender, EventArgs e)
        {
            KillSummary summary = _watcher.KillAllClaudeRelated("Manual trigger");
            OnWatcherProcessesKilled(summary);

            if (_settings.ShowNotifications && summary.ProcessesKilled == 0 && !summary.ServiceStopped)
            {
                _trayIcon.ShowBalloonTip(2000, "Claude Process Killer", "No running Claude Desktop processes found.", ToolTipIcon.Info);
            }
            RunTickSafe();
        }

        private void OnPauseClick(object sender, EventArgs e)
        {
            _watcher.Paused = _pauseItem.Checked;
            RunTickSafe();
        }

        private void OnStopServiceClick(object sender, EventArgs e)
        {
            _settings.StopCoworkService = _stopServiceItem.Checked;
            _settings.Save();
        }

        private void OnNotificationsClick(object sender, EventArgs e)
        {
            _settings.ShowNotifications = _notificationsItem.Checked;
            _settings.Save();
        }

        private void OnAutoStartClick(object sender, EventArgs e)
        {
            bool desired = _autoStartItem.Checked;
            if (!_settings.SetAutoStart(desired))
            {
                _autoStartItem.Checked = _settings.IsAutoStartEnabled();
                MessageBox.Show(
                    "Failed to update Windows Startup registry entry.",
                    "Claude Process Killer",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OnOpenLogClick(object sender, EventArgs e)
        {
            try
            {
                if (!File.Exists(_settings.LogPath))
                {
                    File.WriteAllText(_settings.LogPath, "");
                }
                Process.Start(new ProcessStartInfo(_settings.LogPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open log file: " + ex.Message, "Claude Process Killer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenFolderClick(object sender, EventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(_settings.AppDirectory) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void OnTrayDoubleClick(object sender, EventArgs e)
        {
            _trayIcon.ShowBalloonTip(2500, "Claude Process Killer", _statusItem.Text + "\n" + _lastKillItem.Text, ToolTipIcon.Info);
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            _timer.Stop();
            _trayIcon.Visible = false;
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null)
                {
                    _timer.Dispose();
                }
                if (_trayIcon != null)
                {
                    _trayIcon.Dispose();
                }
                if (_idleIcon != null)
                {
                    _idleIcon.Dispose();
                }
                if (_activeIcon != null)
                {
                    _activeIcon.Dispose();
                }
            }

            Win32Native.SafeDestroyIcon(_idleIconHandle);
            _idleIconHandle = IntPtr.Zero;
            Win32Native.SafeDestroyIcon(_activeIconHandle);
            _activeIconHandle = IntPtr.Zero;

            base.Dispose(disposing);
        }

        private static Icon CreateBadgeIcon(Color backgroundColor, out IntPtr iconHandle)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bgBrush = new SolidBrush(backgroundColor))
                {
                    g.FillEllipse(bgBrush, 2, 2, 28, 28);
                }

                using (Pen borderPen = new Pen(Color.FromArgb(40, 0, 0, 0), 1.5f))
                {
                    g.DrawEllipse(borderPen, 2, 2, 28, 28);
                }

                using (Pen xPen = new Pen(Color.White, 3.2f))
                {
                    xPen.StartCap = LineCap.Round;
                    xPen.EndCap = LineCap.Round;
                    g.DrawLine(xPen, 10, 10, 22, 22);
                    g.DrawLine(xPen, 22, 10, 10, 22);
                }

                iconHandle = bmp.GetHicon();
                return Icon.FromHandle(iconHandle);
            }
        }
    }
}
