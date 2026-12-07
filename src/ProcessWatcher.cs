using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ServiceProcess;
using System.Threading;

namespace ClaudeProcessKiller
{
    internal enum WatchState
    {
        Idle,
        Starting,
        Active,
        ClosingDebounce
    }

    internal sealed class KillSummary
    {
        public int ProcessesKilled { get; set; }
        public bool ServiceStopped { get; set; }
        public string Reason { get; set; }
        public DateTime Timestamp { get; set; }
    }

    internal sealed class ProcessWatcher
    {
        private const string CoworkServiceName = "CoworkVMService";

        private readonly AppSettings _settings;
        private readonly int _selfPid;
        private WatchState _state;
        private DateTime _stateEnteredUtc;
        private bool _paused;
        private bool _startupSweepDone;

        public event Action<WatchState, int, int> StateUpdated;
        public event Action<KillSummary> ProcessesKilled;

        public WatchState State
        {
            get { return _state; }
        }

        public bool Paused
        {
            get { return _paused; }
            set
            {
                _paused = value;
                if (_paused)
                {
                    _state = WatchState.Idle;
                    _stateEnteredUtc = DateTime.UtcNow;
                }
                _settings.Log(_paused ? "Watcher paused by user." : "Watcher resumed by user.");
            }
        }

        public ProcessWatcher(AppSettings settings)
        {
            _settings = settings;
            _selfPid = Process.GetCurrentProcess().Id;
            _state = WatchState.Idle;
            _stateEnteredUtc = DateTime.UtcNow;
        }

        public static bool IsClaudeDesktopExePath(string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath))
            {
                return false;
            }

            string lower = imagePath.ToLowerInvariant();
            if (lower.Contains("\\npm\\") || lower.Contains("\\node_modules\\") ||
                lower.Contains("\\.local\\") || lower.Contains("\\.claude\\"))
            {
                return false;
            }

            if (lower.Contains("\\windowsapps\\claude_") && lower.EndsWith("\\claude.exe"))
            {
                return true;
            }

            if (lower.EndsWith("\\programs\\claude\\claude.exe") ||
                lower.EndsWith("\\anthropic\\claude\\claude.exe"))
            {
                return true;
            }

            return false;
        }

        public static bool IsClaudeDesktopHelperPath(string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath))
            {
                return false;
            }

            string lower = imagePath.ToLowerInvariant();
            if (!lower.Contains("\\windowsapps\\claude_"))
            {
                return false;
            }

            if (lower.EndsWith("\\claude.exe") || lower.EndsWith("\\cowork-svc.exe"))
            {
                return false;
            }

            return true;
        }

        public void Tick()
        {
            if (_paused)
            {
                RaiseStateUpdated(0, 0);
                return;
            }

            HashSet<int> claudePids;
            DateTime oldestStartUtc;
            FindClaudeDesktopMainAndRendererPids(out claudePids, out oldestStartUtc);

            // On first tick after watcher launch, if Claude isn't active and CoworkVMService is sitting idle, stop it
            if (!_startupSweepDone)
            {
                _startupSweepDone = true;
                if (claudePids.Count == 0 && _settings.StopCoworkService)
                {
                    if (StopCoworkServiceIfRunning())
                    {
                        _settings.Log("Startup sweep: stopped idle CoworkVMService.");
                    }
                }
            }

            int visibleWindows = claudePids.Count > 0
                ? Win32Native.CountVisibleWindows(claudePids)
                : 0;

            switch (_state)
            {
                case WatchState.Idle:
                    if (claudePids.Count > 0)
                    {
                        if (visibleWindows > 0)
                        {
                            TransitionTo(WatchState.Active);
                        }
                        else
                        {
                            double runningSeconds = (DateTime.UtcNow - oldestStartUtc).TotalSeconds;
                            if (runningSeconds < _settings.StartupGraceSeconds)
                            {
                                TransitionTo(WatchState.Starting);
                            }
                            else
                            {
                                _settings.Log("Detected pre-existing headless Claude Desktop process(es) with no visible window.");
                                TransitionTo(WatchState.ClosingDebounce);
                            }
                        }
                    }
                    break;

                case WatchState.Starting:
                    if (claudePids.Count == 0)
                    {
                        TransitionTo(WatchState.Idle);
                    }
                    else if (visibleWindows > 0)
                    {
                        TransitionTo(WatchState.Active);
                    }
                    else
                    {
                        double runningSeconds = (DateTime.UtcNow - oldestStartUtc).TotalSeconds;
                        if (runningSeconds >= _settings.StartupGraceSeconds)
                        {
                            _settings.Log("Claude Desktop startup grace period elapsed without a visible window.");
                            TransitionTo(WatchState.ClosingDebounce);
                        }
                    }
                    break;

                case WatchState.Active:
                    if (claudePids.Count == 0)
                    {
                        _settings.Log("Claude Desktop exited on its own; sweeping any leftover helpers/service.");
                        KillSummary cleanup = KillAllClaudeRelated("Claude exited cleanly (cleanup)");
                        if (cleanup.ProcessesKilled > 0 || cleanup.ServiceStopped)
                        {
                            RaiseProcessesKilled(cleanup);
                        }
                        TransitionTo(WatchState.Idle);
                    }
                    else if (visibleWindows == 0)
                    {
                        _settings.Log("Claude Desktop window closed; waiting debounce period before terminating.");
                        TransitionTo(WatchState.ClosingDebounce);
                    }
                    break;

                case WatchState.ClosingDebounce:
                    if (claudePids.Count == 0)
                    {
                        KillSummary cleanup = KillAllClaudeRelated("Claude exited during debounce (cleanup)");
                        if (cleanup.ProcessesKilled > 0 || cleanup.ServiceStopped)
                        {
                            RaiseProcessesKilled(cleanup);
                        }
                        TransitionTo(WatchState.Idle);
                    }
                    else if (visibleWindows > 0)
                    {
                        _settings.Log("Claude Desktop window became visible again; returning to Active state.");
                        TransitionTo(WatchState.Active);
                    }
                    else if ((DateTime.UtcNow - _stateEnteredUtc).TotalSeconds >= _settings.CloseDebounceSeconds)
                    {
                        KillSummary summary = KillAllClaudeRelated("Claude Desktop window closed");
                        RaiseProcessesKilled(summary);
                        TransitionTo(WatchState.Idle);
                    }
                    break;
            }

            RaiseStateUpdated(claudePids.Count, visibleWindows);
        }

        public KillSummary KillAllClaudeRelated(string reason)
        {
            int killedCount = 0;

            // Two passes to catch any child process spawned right before parent termination
            for (int pass = 0; pass < 2; pass++)
            {
                int passKilled = KillRelatedProcessesPass();
                killedCount += passKilled;

                if (pass == 0 && passKilled > 0)
                {
                    Thread.Sleep(200);
                }
                else
                {
                    break;
                }
            }

            bool serviceStopped = false;
            if (_settings.StopCoworkService)
            {
                serviceStopped = StopCoworkServiceIfRunning();
            }

            KillSummary summary = new KillSummary
            {
                ProcessesKilled = killedCount,
                ServiceStopped = serviceStopped,
                Reason = reason,
                Timestamp = DateTime.Now
            };

            if (killedCount > 0 || serviceStopped)
            {
                _settings.Log(string.Format(
                    "Action [{0}]: killed {1} process(es), CoworkVMService stopped={2}.",
                    reason, killedCount, serviceStopped));
            }

            return summary;
        }

        private int KillRelatedProcessesPass()
        {
            Process[] allProcs = Process.GetProcesses();
            Dictionary<int, Process> procById = new Dictionary<int, Process>();
            List<int> claudeDesktopPids = new List<int>();
            List<int> helperPids = new List<int>();

            try
            {
                foreach (Process p in allProcs)
                {
                    int pid = p.Id;
                    procById[pid] = p;
                    if (pid == _selfPid || pid <= 4)
                    {
                        continue;
                    }

                    string path = Win32Native.GetProcessImagePath(pid);
                    if (IsClaudeDesktopExePath(path))
                    {
                        claudeDesktopPids.Add(pid);
                    }
                    else if (IsClaudeDesktopHelperPath(path))
                    {
                        helperPids.Add(pid);
                    }
                }

                HashSet<int> rootPids = new HashSet<int>(claudeDesktopPids);
                foreach (int h in helperPids)
                {
                    rootPids.Add(h);
                }

                if (rootPids.Count == 0)
                {
                    return 0;
                }

                Dictionary<int, int> parentMap = Win32Native.GetProcessParentMap();
                HashSet<int> descendantPids = CollectDescendantPids(rootPids, parentMap, procById);

                int killed = 0;

                // Kill main/claude.exe processes first so Electron cannot respawn child processes
                foreach (int pid in claudeDesktopPids)
                {
                    if (TryKillProcess(procById, pid))
                    {
                        killed++;
                    }
                }

                foreach (int pid in helperPids)
                {
                    if (!claudeDesktopPids.Contains(pid) && TryKillProcess(procById, pid))
                    {
                        killed++;
                    }
                }

                foreach (int pid in descendantPids)
                {
                    if (!rootPids.Contains(pid) && TryKillProcess(procById, pid))
                    {
                        killed++;
                    }
                }

                return killed;
            }
            finally
            {
                foreach (Process p in allProcs)
                {
                    try
                    {
                        p.Dispose();
                    }
                    catch
                    {
                    }
                }
            }
        }

        private HashSet<int> CollectDescendantPids(
            HashSet<int> rootPids,
            Dictionary<int, int> parentMap,
            Dictionary<int, Process> procById)
        {
            Dictionary<int, List<int>> childrenMap = new Dictionary<int, List<int>>();
            foreach (KeyValuePair<int, int> kv in parentMap)
            {
                int childPid = kv.Key;
                int parentPid = kv.Value;
                if (childPid == parentPid || childPid <= 4 || childPid == _selfPid)
                {
                    continue;
                }

                List<int> list;
                if (!childrenMap.TryGetValue(parentPid, out list))
                {
                    list = new List<int>();
                    childrenMap[parentPid] = list;
                }
                list.Add(childPid);
            }

            HashSet<int> visited = new HashSet<int>();
            Queue<int> queue = new Queue<int>();

            foreach (int root in rootPids)
            {
                visited.Add(root);
                queue.Enqueue(root);
            }

            while (queue.Count > 0)
            {
                int currentPid = queue.Dequeue();
                List<int> children;
                if (!childrenMap.TryGetValue(currentPid, out children))
                {
                    continue;
                }

                DateTime parentStart = DateTime.MinValue;
                Process parentProc;
                bool hasParentStart = procById.TryGetValue(currentPid, out parentProc) &&
                                      TryGetStartTimeUtc(parentProc, out parentStart);

                foreach (int childPid in children)
                {
                    if (visited.Contains(childPid))
                    {
                        continue;
                    }

                    // Guard against Windows PID reuse: child must not be older than parent
                    if (hasParentStart)
                    {
                        Process childProc;
                        DateTime childStart;
                        if (procById.TryGetValue(childPid, out childProc) &&
                            TryGetStartTimeUtc(childProc, out childStart))
                        {
                            if (childStart < parentStart.AddSeconds(-1))
                            {
                                continue;
                            }
                        }
                    }

                    visited.Add(childPid);
                    queue.Enqueue(childPid);
                }
            }

            return visited;
        }

        private bool TryKillProcess(Dictionary<int, Process> procById, int pid)
        {
            Process proc;
            if (!procById.TryGetValue(pid, out proc))
            {
                return false;
            }

            try
            {
                if (proc.HasExited)
                {
                    return false;
                }

                proc.Kill();
                return true;
            }
            catch (Exception ex)
            {
                _settings.Log(string.Format("Failed to kill PID {0}: {1}", pid, ex.Message));
                return false;
            }
        }

        private void FindClaudeDesktopMainAndRendererPids(out HashSet<int> claudePids, out DateTime oldestStartUtc)
        {
            claudePids = new HashSet<int>();
            oldestStartUtc = DateTime.UtcNow;

            Process[] procs = Process.GetProcessesByName("claude");
            try
            {
                foreach (Process p in procs)
                {
                    int pid = p.Id;
                    if (pid == _selfPid)
                    {
                        continue;
                    }

                    string path = Win32Native.GetProcessImagePath(pid);
                    if (IsClaudeDesktopExePath(path))
                    {
                        claudePids.Add(pid);
                        DateTime startUtc;
                        if (TryGetStartTimeUtc(p, out startUtc) && startUtc < oldestStartUtc)
                        {
                            oldestStartUtc = startUtc;
                        }
                    }
                }
            }
            finally
            {
                foreach (Process p in procs)
                {
                    try
                    {
                        p.Dispose();
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static bool TryGetStartTimeUtc(Process p, out DateTime startUtc)
        {
            try
            {
                startUtc = p.StartTime.ToUniversalTime();
                return true;
            }
            catch
            {
                startUtc = DateTime.MinValue;
                return false;
            }
        }

        private bool StopCoworkServiceIfRunning()
        {
            try
            {
                using (ServiceController sc = new ServiceController(CoworkServiceName))
                {
                    ServiceControllerStatus status = sc.Status;
                    if (status == ServiceControllerStatus.Stopped ||
                        status == ServiceControllerStatus.StopPending)
                    {
                        return false;
                    }

                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                    return true;
                }
            }
            catch (InvalidOperationException)
            {
                // Service is not installed on this machine
                return false;
            }
            catch (Exception ex)
            {
                _settings.Log("Could not stop CoworkVMService: " + ex.Message);
                return false;
            }
        }

        private void TransitionTo(WatchState next)
        {
            if (_state != next)
            {
                _state = next;
                _stateEnteredUtc = DateTime.UtcNow;
            }
        }

        private void RaiseStateUpdated(int pidCount, int windowCount)
        {
            Action<WatchState, int, int> handler = StateUpdated;
            if (handler != null)
            {
                handler(_state, pidCount, windowCount);
            }
        }

        private void RaiseProcessesKilled(KillSummary summary)
        {
            Action<KillSummary> handler = ProcessesKilled;
            if (handler != null)
            {
                handler(summary);
            }
        }
    }
}
