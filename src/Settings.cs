using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace ClaudeProcessKiller
{
    internal sealed class AppSettings
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "ClaudeProcessKiller";
        private const long MaxLogBytes = 512 * 1024;

        public int PollIntervalMs { get; set; }
        public int StartupGraceSeconds { get; set; }
        public int CloseDebounceSeconds { get; set; }
        public bool StopCoworkService { get; set; }
        public bool ShowNotifications { get; set; }
        public bool EnableLogging { get; set; }

        public string AppDirectory { get; private set; }
        public string SettingsPath { get; private set; }
        public string LogPath { get; private set; }

        public AppSettings()
        {
            string exePath = Assembly.GetExecutingAssembly().Location;
            AppDirectory = Path.GetDirectoryName(exePath);
            SettingsPath = Path.Combine(AppDirectory, "settings.ini");
            LogPath = Path.Combine(AppDirectory, "killer.log");

            PollIntervalMs = 1000;
            StartupGraceSeconds = 25;
            CloseDebounceSeconds = 2;
            StopCoworkService = true;
            ShowNotifications = true;
            EnableLogging = true;
        }

        public void Load()
        {
            if (!File.Exists(SettingsPath))
            {
                Save();
                return;
            }

            try
            {
                string[] lines = File.ReadAllLines(SettingsPath);
                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith(";"))
                    {
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int intVal;
                    bool boolVal;

                    if (string.Equals(key, "PollIntervalMs", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out intVal))
                    {
                        PollIntervalMs = Math.Max(250, Math.Min(10000, intVal));
                    }
                    else if (string.Equals(key, "StartupGraceSeconds", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out intVal))
                    {
                        StartupGraceSeconds = Math.Max(5, Math.Min(120, intVal));
                    }
                    else if (string.Equals(key, "CloseDebounceSeconds", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out intVal))
                    {
                        CloseDebounceSeconds = Math.Max(0, Math.Min(30, intVal));
                    }
                    else if (string.Equals(key, "StopCoworkService", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out boolVal))
                    {
                        StopCoworkService = boolVal;
                    }
                    else if (string.Equals(key, "ShowNotifications", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out boolVal))
                    {
                        ShowNotifications = boolVal;
                    }
                    else if (string.Equals(key, "EnableLogging", StringComparison.OrdinalIgnoreCase) && bool.TryParse(val, out boolVal))
                    {
                        EnableLogging = boolVal;
                    }
                }
            }
            catch
            {
                // Keep defaults if settings file cannot be parsed
            }
        }

        public void Save()
        {
            try
            {
                string content =
                    "# Claude Process Killer Settings\r\n" +
                    "PollIntervalMs=" + PollIntervalMs + "\r\n" +
                    "StartupGraceSeconds=" + StartupGraceSeconds + "\r\n" +
                    "CloseDebounceSeconds=" + CloseDebounceSeconds + "\r\n" +
                    "StopCoworkService=" + StopCoworkService + "\r\n" +
                    "ShowNotifications=" + ShowNotifications + "\r\n" +
                    "EnableLogging=" + EnableLogging + "\r\n";

                File.WriteAllText(SettingsPath, content);
            }
            catch
            {
                // Ignore write failures
            }
        }

        public bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }

                    object value = key.GetValue(RunValueName);
                    return value != null && !string.IsNullOrEmpty(value.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public bool SetAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null)
                    {
                        return false;
                    }

                    if (enable)
                    {
                        string exePath = Assembly.GetExecutingAssembly().Location;
                        key.SetValue(RunValueName, "\"" + exePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public void Log(string message)
        {
            if (!EnableLogging)
            {
                return;
            }

            try
            {
                if (File.Exists(LogPath))
                {
                    FileInfo fi = new FileInfo(LogPath);
                    if (fi.Length > MaxLogBytes)
                    {
                        string backup = LogPath + ".old";
                        if (File.Exists(backup))
                        {
                            File.Delete(backup);
                        }
                        File.Move(LogPath, backup);
                    }
                }

                string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", DateTime.Now, message, Environment.NewLine);
                File.AppendAllText(LogPath, line);
            }
            catch
            {
                // Never crash on logging failure
            }
        }
    }
}
