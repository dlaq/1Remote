using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _1RM.Model;
using _1RM.Model.Protocol;
using _1RM.Model.Protocol.Base;
using _1RM.Utils.RdpFile;
using _1RM.Utils.Tracing;
using _1RM.View.Host;
using Newtonsoft.Json;
using Shawn.Utils;
using Stylet;

namespace _1RM.Service.NativeMstsc
{
    public sealed class NativeMstscSessionService
    {
        private sealed class PersistedSessionHint
        {
            public int Pid { get; set; }
            public string ServerId { get; set; } = "";
            public string DataSourceName { get; set; } = "";
            public string DisplayName { get; set; } = "";
        }

        private readonly ConfigurationService _configurationService;
        private readonly GlobalData _appData;
        private readonly string _sessionCacheFile = Path.Combine(Path.GetTempPath(), "1Remote_native_mstsc_sessions.json");
        private readonly object _stateLock = new();
        private readonly HashSet<string> _ownedTempRdpFiles = new(StringComparer.OrdinalIgnoreCase);

        public ObservableCollection<ManagedMstscSession> Sessions { get; } = new();

        private ManagedMstscSession? _activeSession;
        public ManagedMstscSession? ActiveSession
        {
            get => _activeSession;
            private set
            {
                if (!ReferenceEquals(_activeSession, value))
                {
                    _activeSession = value;
                    ActiveSessionChanged?.Invoke(value);
                }
            }
        }

        public event Action<ManagedMstscSession?>? ActiveSessionChanged;
        public event Action<ManagedMstscSession>? SessionWindowBound;

        internal void SetActiveSessionHint(ManagedMstscSession session)
        {
            ActiveSession = session;
        }

        public NativeMstscSessionService(ConfigurationService configurationService, GlobalData appData)
        {
            _configurationService = configurationService;
            _appData = appData;
        }

        public void Initialize()
        {
            Execute.OnUIThread(() =>
            {
                ReadoptFromCacheAndScan();
            });
        }

        public void Release()
        {
            // Keep running mstsc.exe processes alive across 1Remote restarts, only clean up temp .rdp files
            lock (_stateLock)
            {
                foreach (var path in _ownedTempRdpFiles.ToArray())
                {
                    TryDeleteFile(path);
                }
                _ownedTempRdpFiles.Clear();
            }
            SaveSessionHints();
        }

        public void LaunchOrActivate(RDP rdp)
        {
            if (rdp == null)
                return;

            var sessionKey = rdp.BuildConnectionId();
            var dataSourceName = rdp.DataSource?.DataSourceName ?? "";

            ManagedMstscSession? existing = null;
            Execute.OnUIThreadSync(() =>
            {
                PruneDeadSessionsOnUi();
                existing = Sessions.FirstOrDefault(s =>
                    string.Equals(s.SessionKey, sessionKey, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(rdp.Id)
                        && string.Equals(s.ServerId, rdp.Id, StringComparison.Ordinal)
                        && string.Equals(s.DataSourceName ?? "", dataSourceName, StringComparison.Ordinal)));
            });

            if (existing != null)
            {
                SimpleLogHelper.Warning($"NativeMstsc: activating existing session '{existing.DisplayName}' (pid={existing.Pid}, hwnd={existing.Hwnd})");
                SwitchToSession(existing);
                return;
            }

            TabBarOverlayLayoutHelper.RECT rcMonitor;
            var activeHwnd = ActiveSession?.Hwnd ?? IntPtr.Zero;
            if (activeHwnd != IntPtr.Zero && MstscWindowSwitcher.IsWindow(activeHwnd)
                && TabBarOverlayLayoutHelper.TryGetMonitorPhysicalRect(activeHwnd, out var activeMon))
            {
                rcMonitor = activeMon;
            }
            else
            {
                rcMonitor = MstscWindowSwitcher.GetCursorMonitorPhysicalRect();
            }

            var rdpConfig = BuildFullScreenRdpConfig(rdp, rcMonitor);
            var tempRdpFile = Path.Combine(Path.GetTempPath(), $"1Remote_mstsc_{Guid.NewGuid():N}.rdp");

            try
            {
                File.WriteAllText(tempRdpFile, rdpConfig.ToString());
                lock (_stateLock)
                {
                    _ownedTempRdpFiles.Add(tempRdpFile);
                }

                string admin = rdp.IsAdministrativePurposes == true ? " /admin " : "";
                var proc = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "mstsc.exe",
                        Arguments = $"{admin}\"{tempRdpFile}\"",
                        UseShellExecute = false,
                    },
                    EnableRaisingEvents = true,
                };

                var session = new ManagedMstscSession(sessionKey, rdp.DisplayName, isExternal: false)
                {
                    RdpSnapshot = rdp,
                    ServerId = rdp.Id,
                    DataSourceName = dataSourceName,
                    IconImg = rdp.IconImg,
                    IsConnecting = true,
                    TempRdpFilePath = tempRdpFile,
                    Process = proc,
                };

                proc.Exited += (_, _) =>
                {
                    TryDeleteFile(tempRdpFile);
                    lock (_stateLock)
                    {
                        _ownedTempRdpFiles.Remove(tempRdpFile);
                    }
                    try
                    {
                        rdp.RunScriptAfterDisconnected();
                    }
                    catch (Exception ex)
                    {
                        SimpleLogHelper.Warning(ex);
                    }
                    Execute.OnUIThread(() =>
                    {
                        RemoveSessionOnUi(session);
                        SaveSessionHints();
                    });
                };

                proc.Start();
                session.Pid = proc.Id;

                Execute.OnUIThreadSync(() =>
                {
                    Sessions.Add(session);
                    ActiveSession = session;
                    SaveSessionHints();
                });

                SimpleLogHelper.Warning($"NativeMstsc: launched '{session.DisplayName}' (pid={session.Pid}, mon={rcMonitor.Width}x{rcMonitor.Height})");
                BeginBindWindowAsync(session, tempRdpFile);
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempRdpFile);
                lock (_stateLock)
                {
                    _ownedTempRdpFiles.Remove(tempRdpFile);
                }
                UnifyTracing.Error(ex);
                SimpleLogHelper.Error(ex);
            }
        }

        private static RdpConfig BuildFullScreenRdpConfig(RDP rdp, TabBarOverlayLayoutHelper.RECT rcMonitor)
        {
            var rdpConfig = rdp.ToRdpConfig();
            rdpConfig.ScreenModeId = 2;
            rdpConfig.DisplayConnectionBar = 0;
            rdpConfig.SmartSizing = 0;
            rdpConfig.DynamicResolution = 1;
            rdpConfig.KeyboardHook = 2;
            rdpConfig.VideoPlaybackMode = 1;
            rdpConfig.AllowFontSmoothing = 1;
            rdpConfig.AllowDesktopComposition = 1;

            if (rdp.RdpFullScreenFlag == ERdpFullScreenFlag.EnableFullAllScreens)
            {
                rdpConfig.UseMultimon = 1;
            }
            else
            {
                rdpConfig.UseMultimon = 0;
                if (rcMonitor.Width > 0 && rcMonitor.Height > 0)
                {
                    rdpConfig.DesktopWidth = rcMonitor.Width;
                    rdpConfig.DesktopHeight = rcMonitor.Height;
                    rdpConfig.Winposstr = $"0,3,{rcMonitor.Left},{rcMonitor.Top},{rcMonitor.Right},{rcMonitor.Bottom}";
                }
            }

            return rdpConfig;
        }

        private void BeginBindWindowAsync(ManagedMstscSession session, string tempRdpFile)
        {
            Task.Run(async () =>
            {
                for (int i = 0; i < 100; i++)
                {
                    if (session.Process == null || session.Process.HasExited)
                        break;

                    var hwnd = MstscWindowSwitcher.FindMstscMainWindowByPid(session.Pid);
                    if (hwnd != IntPtr.Zero)
                    {
                        Execute.OnUIThread(() =>
                        {
                            session.Hwnd = hwnd;
                            session.IsConnecting = false;
                            if (MstscWindowSwitcher.GetForegroundWindow() == hwnd)
                                ActiveSession = session;
                            SimpleLogHelper.Warning($"[E1] Bound mstsc pid={session.Pid} hwnd=0x{hwnd.ToInt64():X} title={session.DisplayName}");
                            SessionWindowBound?.Invoke(session);
                        });
                        break;
                    }
                    await Task.Delay(250);
                }

                // Give mstsc.exe plenty of time to finish reading the .rdp file before deleting it
                await Task.Delay(10_000);
                TryDeleteFile(tempRdpFile);
                lock (_stateLock)
                {
                    _ownedTempRdpFiles.Remove(tempRdpFile);
                }
            });
        }

        public void SyncWindows()
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                SyncWindowsCore();
            }
            else
            {
                dispatcher.Invoke(SyncWindowsCore);
            }
        }

        private void SyncWindowsCore()
        {
            PruneDeadSessionsOnUi();

                var enumerated = MstscWindowSwitcher.EnumerateMstscWindows();
                var byPid = enumerated.GroupBy(w => w.Pid).ToDictionary(g => g.Key, g => g.First());

                foreach (var session in Sessions.ToArray())
                {
                    if (session.Hwnd == IntPtr.Zero && session.Pid > 0 && byPid.TryGetValue(session.Pid, out var match))
                    {
                        session.Hwnd = match.Hwnd;
                        session.IsConnecting = false;
                    }
                    else if (session.IsExternal && session.Hwnd != IntPtr.Zero)
                    {
                        // Remove external sessions if restored to a small non-fullscreen window
                        var info = enumerated.FirstOrDefault(w => w.Hwnd == session.Hwnd);
                        if (info.Hwnd == IntPtr.Zero || (!info.IsMinimized && !info.IsFullScreen))
                        {
                            RemoveSessionOnUi(session);
                        }
                    }
                }

                if (_configurationService.General.NativeMstscIncludeExternalWindows)
                {
                    foreach (var win in enumerated)
                    {
                        if (!win.IsFullScreen)
                            continue;
                        if (Sessions.Any(s => s.Hwnd == win.Hwnd || (s.Pid > 0 && s.Pid == win.Pid)))
                            continue;

                        var title = CleanMstscWindowTitle(win.Title, win.Pid);
                        var extSession = new ManagedMstscSession($"ext:{win.Hwnd.ToInt64()}", title, isExternal: true)
                        {
                            Pid = win.Pid,
                            Hwnd = win.Hwnd,
                            IsConnecting = false,
                        };
                        Sessions.Add(extSession);
                    }
                }
        }

        public ManagedMstscSession? TryFindSessionByForegroundHwnd(IntPtr fgHwnd)
        {
            if (fgHwnd == IntPtr.Zero)
                return null;

            var root = MstscWindowSwitcher.GetRootWindow(fgHwnd);
            if (root == IntPtr.Zero)
                root = fgHwnd;

            var match = Sessions.FirstOrDefault(s => s.Hwnd == root || s.Hwnd == fgHwnd);
            if (match != null)
            {
                ActiveSession = match;
                return match;
            }

            if (string.Equals(MstscWindowSwitcher.GetWindowClassName(root), MstscWindowSwitcher.TSC_CLASS_NAME, StringComparison.Ordinal))
            {
                SyncWindowsCore();
                match = Sessions.FirstOrDefault(s => s.Hwnd == root || s.Hwnd == fgHwnd);
                if (match == null)
                {
                    var pid = MstscWindowSwitcher.GetWindowProcessId(root);
                    if (pid > 0)
                    {
                        match = Sessions.FirstOrDefault(s => s.Pid == pid);
                        if (match != null)
                        {
                            match.Hwnd = root;
                            match.IsConnecting = false;
                            SimpleLogHelper.Warning($"[E1] Matched foreground mstsc by pid={pid} hwnd=0x{root.ToInt64():X} title={match.DisplayName}");
                        }
                    }
                }
                if (match != null)
                {
                    ActiveSession = match;
                    return match;
                }
                SimpleLogHelper.Warning($"[E1] Foreground TscShellContainerClass hwnd=0x{root.ToInt64():X} pid={MstscWindowSwitcher.GetWindowProcessId(root)} not matched in {Sessions.Count} sessions.");
            }

            return null;
        }

        public bool SwitchToSession(ManagedMstscSession session, IntPtr overlayBarHwnd = default)
        {
            if (session.Hwnd == IntPtr.Zero && session.Pid > 0)
            {
                session.Hwnd = MstscWindowSwitcher.FindMstscMainWindowByPid(session.Pid);
            }
            if (session.Hwnd == IntPtr.Zero || !MstscWindowSwitcher.IsWindow(session.Hwnd))
            {
                SyncWindows();
                if (session.Hwnd == IntPtr.Zero)
                    return false;
            }

            ActiveSession = session;
            return MstscWindowSwitcher.SwitchTo(session.Hwnd, overlayBarHwnd);
        }

        public bool SwitchToIndex(int index, IntPtr overlayBarHwnd = default)
        {
            if (index < 0 || index >= Sessions.Count)
                return false;
            return SwitchToSession(Sessions[index], overlayBarHwnd);
        }

        public bool MoveSession(int oldIndex, int newIndex)
        {
            if (oldIndex == newIndex
                || oldIndex < 0 || oldIndex >= Sessions.Count
                || newIndex < 0 || newIndex >= Sessions.Count)
                return false;

            var active = ActiveSession;
            Sessions.Move(oldIndex, newIndex);
            if (active != null && !ReferenceEquals(ActiveSession, active))
                ActiveSession = active;
            return true;
        }

        public void ReconnectSession(ManagedMstscSession session)
        {
            var rdp = ResolveReconnectRdp(session);
            if (rdp == null)
                return;

            var oldHwnd = session.Hwnd;
            var oldProcess = session.Process;

            Task.Run(async () =>
            {
                if (oldHwnd != IntPtr.Zero && MstscWindowSwitcher.IsWindow(oldHwnd))
                {
                    MstscWindowSwitcher.CloseWindowGracefully(oldHwnd);
                }

                if (oldProcess != null)
                {
                    for (int i = 0; i < 25; i++)
                    {
                        if (oldProcess.HasExited)
                            break;
                        await Task.Delay(100);
                    }
                }
                else if (oldHwnd != IntPtr.Zero)
                {
                    for (int i = 0; i < 25; i++)
                    {
                        if (!MstscWindowSwitcher.IsWindow(oldHwnd))
                            break;
                        await Task.Delay(100);
                    }
                }

                Execute.OnUIThread(() =>
                {
                    RemoveSessionOnUi(session);
                    LaunchOrActivate(rdp);
                });
            });
        }

        private RDP? ResolveReconnectRdp(ManagedMstscSession session)
        {
            if (session.RdpSnapshot != null)
                return session.RdpSnapshot;

            if (!string.IsNullOrEmpty(session.ServerId))
            {
                var vm = _appData.GetItemById(session.DataSourceName ?? "", session.ServerId);
                if (vm?.Server is RDP savedRdp && savedRdp.Clone() is RDP cloned)
                {
                    cloned.DecryptToConnectLevel();
                    cloned.GenerateSessionId();
                    return cloned;
                }
            }
            return null;
        }

        public void CloseSession(ManagedMstscSession session)
        {
            if (session.Hwnd != IntPtr.Zero && MstscWindowSwitcher.IsWindow(session.Hwnd))
            {
                MstscWindowSwitcher.CloseWindowGracefully(session.Hwnd);
            }
            else if (session.Process is { HasExited: false })
            {
                try { session.Process.CloseMainWindow(); } catch { }
            }
        }

        public void CloseAllSessions()
        {
            foreach (var session in Sessions.ToArray())
            {
                CloseSession(session);
            }
        }

        public void MinimizeAllOnActiveMonitor(IntPtr referenceHwnd)
        {
            var targets = Sessions
                .Where(s => s.Hwnd != IntPtr.Zero && MstscWindowSwitcher.IsWindow(s.Hwnd))
                .Where(s => referenceHwnd == IntPtr.Zero || MstscWindowSwitcher.IsSameMonitor(s.Hwnd, referenceHwnd))
                .Select(s => s.Hwnd)
                .ToList();

            if (targets.Count == 0 && referenceHwnd != IntPtr.Zero)
            {
                targets = Sessions
                    .Where(s => s.Hwnd != IntPtr.Zero && MstscWindowSwitcher.IsWindow(s.Hwnd))
                    .Select(s => s.Hwnd)
                    .ToList();
            }

            MstscWindowSwitcher.MinimizeWindows(targets);
        }

        public void MinimizeSingleSession(ManagedMstscSession? session)
        {
            if (session == null || session.Hwnd == IntPtr.Zero)
                return;
            MstscWindowSwitcher.MinimizeWindows(new[] { session.Hwnd });
        }

        public void SendCtrlAltDel(ManagedMstscSession session)
        {
            if (session.Hwnd != IntPtr.Zero)
                MstscWindowSwitcher.SendCtrlAltEnd(session.Hwnd);
        }

        public bool IsServerOpen(ProtocolBase server)
        {
            return Sessions.Any(s =>
                string.Equals(s.ServerId, server.Id, StringComparison.Ordinal)
                && string.Equals(s.DataSourceName ?? "", server.DataSource?.DataSourceName ?? "", StringComparison.Ordinal));
        }

        private void PruneDeadSessionsOnUi()
        {
            foreach (var session in Sessions.ToArray())
            {
                bool dead = false;
                if (session.Process != null)
                {
                    try { dead = session.Process.HasExited; } catch { dead = true; }
                }
                else if (session.Hwnd != IntPtr.Zero)
                {
                    dead = !MstscWindowSwitcher.IsWindow(session.Hwnd);
                }

                if (dead)
                {
                    RemoveSessionOnUi(session);
                }
            }
        }

        private void RemoveSessionOnUi(ManagedMstscSession session)
        {
            Sessions.Remove(session);
            if (ReferenceEquals(ActiveSession, session))
                ActiveSession = Sessions.FirstOrDefault();
        }

        private void ReadoptFromCacheAndScan()
        {
            var hints = LoadSessionHints();
            var enumerated = MstscWindowSwitcher.EnumerateMstscWindows();
            var hintByPid = hints.ToDictionary(h => h.Pid);

            foreach (var win in enumerated)
            {
                if (!win.IsFullScreen && !hintByPid.ContainsKey(win.Pid))
                    continue;
                if (Sessions.Any(s => s.Hwnd == win.Hwnd || s.Pid == win.Pid))
                    continue;

                if (hintByPid.TryGetValue(win.Pid, out var hint))
                {
                    var vm = !string.IsNullOrEmpty(hint.ServerId)
                        ? _appData.GetItemById(hint.DataSourceName ?? "", hint.ServerId)
                        : null;
                    var sessionKey = vm?.Server?.BuildConnectionId() ?? $"pid:{win.Pid}";
                    var displayName = !string.IsNullOrWhiteSpace(vm?.DisplayName)
                        ? vm!.DisplayName
                        : (!string.IsNullOrWhiteSpace(hint.DisplayName) ? hint.DisplayName : CleanMstscWindowTitle(win.Title, win.Pid));

                    Process? proc = null;
                    try { proc = Process.GetProcessById(win.Pid); } catch { }

                    var session = new ManagedMstscSession(sessionKey, displayName, isExternal: vm?.Server is not RDP)
                    {
                        Pid = win.Pid,
                        Hwnd = win.Hwnd,
                        Process = proc,
                        ServerId = hint.ServerId,
                        DataSourceName = hint.DataSourceName,
                        IconImg = vm?.Server?.IconImg,
                        IsConnecting = false,
                    };
                    if (proc != null)
                    {
                        proc.EnableRaisingEvents = true;
                        proc.Exited += (_, _) => Execute.OnUIThread(() =>
                        {
                            RemoveSessionOnUi(session);
                            SaveSessionHints();
                        });
                    }
                    Sessions.Add(session);
                }
                else if (_configurationService.General.NativeMstscIncludeExternalWindows && win.IsFullScreen)
                {
                    Sessions.Add(new ManagedMstscSession($"ext:{win.Hwnd.ToInt64()}", CleanMstscWindowTitle(win.Title, win.Pid), isExternal: true)
                    {
                        Pid = win.Pid,
                        Hwnd = win.Hwnd,
                        IsConnecting = false,
                    });
                }
            }

            SaveSessionHints();
        }

        private List<PersistedSessionHint> LoadSessionHints()
        {
            try
            {
                if (!File.Exists(_sessionCacheFile))
                    return new List<PersistedSessionHint>();
                var json = File.ReadAllText(_sessionCacheFile);
                return JsonConvert.DeserializeObject<List<PersistedSessionHint>>(json) ?? new List<PersistedSessionHint>();
            }
            catch
            {
                return new List<PersistedSessionHint>();
            }
        }

        private void SaveSessionHints()
        {
            try
            {
                var hints = Sessions
                    .Where(s => !s.IsExternal && s.Pid > 0)
                    .Select(s => new PersistedSessionHint
                    {
                        Pid = s.Pid,
                        ServerId = s.ServerId ?? "",
                        DataSourceName = s.DataSourceName ?? "",
                        DisplayName = s.DisplayName,
                    })
                    .ToList();
                File.WriteAllText(_sessionCacheFile, JsonConvert.SerializeObject(hints));
            }
            catch
            {
                // Ignore cache write errors
            }
        }

        private static string CleanMstscWindowTitle(string title, int pid)
        {
            if (string.IsNullOrWhiteSpace(title))
                return $"mstsc ({pid})";

            foreach (var suffix in new[] { " - 远程桌面连接", " - Remote Desktop Connection" })
            {
                if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return title[..^suffix.Length].Trim();
            }
            return title.Trim();
        }

        private static void TryDeleteFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Ignore transient cleanup failure
            }
        }
    }
}
