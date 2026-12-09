using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using _1RM.View.Host;
using Shawn.Utils;
using Shawn.Utils.Wpf;

namespace _1RM.Service.NativeMstsc
{
    public sealed class NativeMstscOverlayController : IDisposable
    {
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_OBJECT_FOCUS = 0x8005;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint OBJID_WINDOW = 0x0000;

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const uint LLKHF_INJECTED = 0x10;
        private const uint LLKHF_ALTDOWN = 0x20;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_LCONTROL = 0xA2;
        private const int VK_RCONTROL = 0xA3;
        private const int VK_LMENU = 0xA4;
        private const int VK_RMENU = 0xA5;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const int VK_H = 0x48;
        private const int VK_1 = 0x31;
        private const int VK_8 = 0x38;
        private const int VK_NUMPAD1 = 0x61;
        private const int VK_NUMPAD8 = 0x68;

        private const int HOT_EDGE_PX = 6;
        private const int HOVER_PAD_DIP = 12;
        private const int AUTO_HIDE_DELAY_MS = 1800;
        private const int MIN_SHOWN_MS = 2000;
        private const int HOTKEY_MIN_SHOWN_MS = 3000;
        private const int HOT_EDGE_DEBOUNCE_MS = 250;

        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        private readonly NativeMstscSessionService _sessionService;
        private readonly ConfigurationService _configurationService;
        private readonly NativeMstscOverlayAdapter _adapter;

        private TabBarOverlayView? _overlay;
        private WinEventDelegate? _fgWinEventProc;
        private IntPtr _hFgWinEventHook;
        private WinEventDelegate? _focusWinEventProc;
        private IntPtr _hFocusWinEventHook;
        private LowLevelKeyboardProc? _llKeyboardProc;
        private IntPtr _hKeyboardHook;
        private IntPtr _cachedModuleHandle;
        private DispatcherTimer? _hoverTimer;
        private DispatcherTimer? _watchdogTimer;

        private IntPtr _activeMstscHwnd;
        private DateTime _shownAt = DateTime.MinValue;
        private DateTime _mouseLeftAt = DateTime.MinValue;
        private DateTime _lastHotEdgeShowAt = DateTime.MinValue;
        private DateTime _lastSyncAt = DateTime.MinValue;
        private DateTime _lastHookPromotedAt = DateTime.MinValue;
        private DateTime _lastFocusPromoteAt = DateTime.MinValue;
        private int _hookPromoteSeq;
        private uint _lastHotkeyVk;
        private DateTime _lastHotkeyAt = DateTime.MinValue;
        private int _minShownMs = MIN_SHOWN_MS;
        private bool _suppressHotEdgeShow;
        private bool _modalDialogActive;
        private bool _started;
        private bool _disposed;

        public NativeMstscOverlayController(NativeMstscSessionService sessionService, ConfigurationService configurationService)
        {
            _sessionService = sessionService;
            _configurationService = configurationService;
            _adapter = new NativeMstscOverlayAdapter(sessionService, this, configurationService);
        }

        public void Start()
        {
            if (_started || _disposed)
                return;
            _started = true;

            _sessionService.SessionWindowBound += OnSessionWindowBound;

            _hoverTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(50),
            };
            _hoverTimer.Tick += HoverTimerOnTick;

            _watchdogTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(300),
            };
            _watchdogTimer.Tick += WatchdogTimerOnTick;
            _watchdogTimer.Start();

            _fgWinEventProc = OnForegroundWinEvent;
            _hFgWinEventHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _fgWinEventProc,
                0,
                0,
                WINEVENT_OUTOFCONTEXT);

            _focusWinEventProc = OnFocusWinEvent;
            _hFocusWinEventHook = SetWinEventHook(
                EVENT_OBJECT_FOCUS,
                EVENT_OBJECT_FOCUS,
                IntPtr.Zero,
                _focusWinEventProc,
                0,
                0,
                WINEVENT_OUTOFCONTEXT);

            OnForegroundChanged(MstscWindowSwitcher.GetForegroundWindow());
        }

        public void OnSettingsChanged()
        {
            if (!_started || _disposed)
                return;

            if (!_configurationService.General.UseNativeMstscFullScreenSwitcher)
            {
                HideBarAndPause();
                return;
            }

            _sessionService.SyncWindows();
            OnForegroundChanged(MstscWindowSwitcher.GetForegroundWindow());
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _sessionService.SessionWindowBound -= OnSessionWindowBound;

            _hoverTimer?.Stop();
            _hoverTimer = null;

            _watchdogTimer?.Stop();
            _watchdogTimer = null;

            if (_hFgWinEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_hFgWinEventHook);
                _hFgWinEventHook = IntPtr.Zero;
            }
            _fgWinEventProc = null;

            if (_hFocusWinEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_hFocusWinEventHook);
                _hFocusWinEventHook = IntPtr.Zero;
            }
            _focusWinEventProc = null;

            UninstallKeyboardHook();
            _llKeyboardProc = null;

            if (_overlay != null)
            {
                _overlay.AllowCloseForShutdown = true;
                try { _overlay.Close(); } catch { }
                _overlay = null;
            }
            _adapter.Dispose();
        }

        internal IntPtr GetActiveMonitorReferenceHwnd()
        {
            if (_activeMstscHwnd != IntPtr.Zero && MstscWindowSwitcher.IsWindow(_activeMstscHwnd))
                return _activeMstscHwnd;
            return _sessionService.ActiveSession?.Hwnd ?? IntPtr.Zero;
        }

        internal void SwitchToSession(ManagedMstscSession session)
        {
            _activeMstscHwnd = session.Hwnd;
            var barHwnd = _overlay?.Handle ?? IntPtr.Zero;
            _sessionService.SwitchToSession(session, barHwnd);
            RefreshInteractionClock();
            PromoteKeyboardHookToTop(log: true);
            ScheduleDelayedHookPromotions(includeTopmost: true);
            if (_overlay is { IsBarVisible: true })
            {
                _overlay.UpdateDockPosition();
                _overlay.EnsureTopmostNoActivate(forceBounce: true);
            }
        }

        internal void RefocusActiveSession()
        {
            var target = _sessionService.ActiveSession?.Hwnd ?? _activeMstscHwnd;
            if (target != IntPtr.Zero && MstscWindowSwitcher.IsWindow(target))
            {
                MstscWindowSwitcher.SwitchTo(target, _overlay?.Handle ?? IntPtr.Zero);
                ScheduleDelayedHookPromotions(includeTopmost: false);
            }
        }

        internal void MinimizeAllAndHideBar()
        {
            var refHwnd = GetActiveMonitorReferenceHwnd();
            HideOverlayBar();
            _sessionService.MinimizeAllOnActiveMonitor(refHwnd);
            HideBarAndPause();
        }

        internal void MinimizeSingleSession(ManagedMstscSession session)
        {
            _sessionService.MinimizeSingleSession(session);
            _sessionService.SyncWindows();
            var fg = MstscWindowSwitcher.GetForegroundWindow();
            OnForegroundChanged(fg);
        }

        internal void OnPinnedChanged(bool pinned)
        {
            if (pinned)
            {
                _suppressHotEdgeShow = false;
                if (IsInActiveMstscFamily(MstscWindowSwitcher.GetForegroundWindow()))
                    ShowOverlayBar(fromHotkey: false);
            }
            else
            {
                RefreshInteractionClock();
            }
        }

        internal bool ConfirmOverFullScreen(string message)
        {
            _modalDialogActive = true;
            try
            {
                var bar = EnsureOverlay();
                if (!bar.IsBarVisible)
                    ShowOverlayBar(fromHotkey: false);
                return bar.ShowConfirmDialog(message);
            }
            finally
            {
                _modalDialogActive = false;
                RefreshInteractionClock();
            }
        }

        private void OnForegroundWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (idObject != OBJID_WINDOW || hwnd == IntPtr.Zero)
                return;
            OnForegroundChanged(hwnd);
        }

        private void OnFocusWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (!_started || _disposed || _modalDialogActive || idObject != OBJID_WINDOW || hwnd == IntPtr.Zero)
                return;
            if (!_configurationService.General.UseNativeMstscFullScreenSwitcher)
                return;
            if (_sessionService.Sessions.Count == 0 && !_configurationService.General.NativeMstscIncludeExternalWindows)
                return;

            var root = MstscWindowSwitcher.GetRootWindow(hwnd);
            if (root == IntPtr.Zero)
                root = hwnd;

            if (root != _activeMstscHwnd
                && !string.Equals(MstscWindowSwitcher.GetWindowClassName(root), MstscWindowSwitcher.TSC_CLASS_NAME, StringComparison.Ordinal))
            {
                return;
            }

            if (_hoverTimer is { IsEnabled: false } && MstscWindowSwitcher.IsFullScreenTscWindow(root))
            {
                OnForegroundChanged(root);
                return;
            }

            var now = DateTime.UtcNow;
            if ((now - _lastFocusPromoteAt).TotalMilliseconds >= 100)
            {
                _lastFocusPromoteAt = now;
                if (!IsAnyModifierDown())
                    PromoteKeyboardHookToTop(log: false);
                ScheduleDelayedHookPromotions(includeTopmost: false);
            }
        }

        private void OnForegroundChanged(IntPtr fgHwnd)
        {
            if (!_started || _disposed || _modalDialogActive)
                return;

            if (!_configurationService.General.UseNativeMstscFullScreenSwitcher)
            {
                HideBarAndPause();
                return;
            }

            if (IsOverlayFamilyHwnd(fgHwnd))
            {
                RefreshInteractionClock();
                EnsureKeyboardHook(forceReinstall: false);
                if (_hoverTimer is { IsEnabled: false })
                    _hoverTimer.Start();
                return;
            }

            var session = _sessionService.TryFindSessionByForegroundHwnd(fgHwnd);
            if (session != null && MstscWindowSwitcher.IsFullScreenTscWindow(session.Hwnd))
            {
                var changedSession = _activeMstscHwnd != session.Hwnd;
                _activeMstscHwnd = session.Hwnd;
                PromoteKeyboardHookToTop(log: changedSession);
                ScheduleDelayedHookPromotions(includeTopmost: true);
                if (_hoverTimer is { IsEnabled: false })
                    _hoverTimer.Start();

                if (_configurationService.General.TabBarOverlayPinned)
                {
                    _suppressHotEdgeShow = false;
                    ShowOverlayBar(fromHotkey: false);
                }
                else if (_overlay is { IsBarVisible: true })
                {
                    _overlay.UpdateDockPosition();
                    _overlay.EnsureTopmostNoActivate(forceBounce: true);
                }
                return;
            }

            HideBarAndPause();
        }

        private void HoverTimerOnTick(object? sender, EventArgs e)
        {
            if (!_started || _disposed || _modalDialogActive)
                return;

            var now = DateTime.Now;
            if ((now - _lastSyncAt).TotalMilliseconds >= 1500)
            {
                _lastSyncAt = now;
                _sessionService.SyncWindows();
            }

            var fg = MstscWindowSwitcher.GetForegroundWindow();
            if (!IsInActiveMstscFamily(fg))
            {
                HideBarAndPause();
                return;
            }

            if (System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None
                || _overlay?.IsInteracting == true)
            {
                _mouseLeftAt = DateTime.MinValue;
                return;
            }

            var refHwnd = GetActiveMonitorReferenceHwnd();
            if (refHwnd == IntPtr.Zero || !TabBarOverlayLayoutHelper.TryGetMonitorPhysicalRect(refHwnd, out var monitorPx))
                return;

            var bar = _overlay;
            var (_, scale) = TabBarOverlayLayoutHelper.GetScale(bar);
            var pad = HOVER_PAD_DIP * scale;
            var isPinned = _configurationService.General.TabBarOverlayPinned;

            TabBarOverlayLayoutHelper.RECT? barPx = null;
            if (bar != null && bar.TryGetPhysicalRect(out var rectPx))
                barPx = rectPx;
            else if (bar == null && TabBarOverlayView.TryGetRememberedFloatPhysicalRect(refHwnd, null, out var floatPx))
                barPx = floatPx;

            if (!TabBarOverlayLayoutHelper.GetCursorPos(out var mouse))
                return;

            if (bar is { IsBarVisible: true })
            {
                if (isPinned || bar.IsInteracting)
                {
                    _mouseLeftAt = DateTime.MinValue;
                    return;
                }

                var onBar = barPx.HasValue
                            && mouse.X >= barPx.Value.Left - pad && mouse.X <= barPx.Value.Right + pad
                            && mouse.Y >= barPx.Value.Top - pad && mouse.Y <= barPx.Value.Bottom + pad;
                if (onBar)
                {
                    _mouseLeftAt = DateTime.MinValue;
                    return;
                }

                if (_mouseLeftAt == DateTime.MinValue)
                    _mouseLeftAt = now;
                if ((now - _mouseLeftAt).TotalMilliseconds < AUTO_HIDE_DELAY_MS
                    || (now - _shownAt).TotalMilliseconds < _minShownMs)
                    return;

                HideOverlayBar();
                _mouseLeftAt = DateTime.MinValue;
                _suppressHotEdgeShow = true;
            }
            else
            {
                if (isPinned)
                {
                    _suppressHotEdgeShow = false;
                    ShowOverlayBar(fromHotkey: false);
                    return;
                }

                var dock = bar?.Dock ?? TabBarOverlayView.RememberedDock;
                var edge = HOT_EDGE_PX * scale;
                var onHotEdge = TabBarOverlayLayoutHelper.IsCursorOnHotEdge(
                    mouse.X, mouse.Y, monitorPx, dock, barPx, scale, edge, pad);
                if (!onHotEdge)
                {
                    _suppressHotEdgeShow = false;
                    return;
                }

                if (_suppressHotEdgeShow
                    || (now - _lastHotEdgeShowAt).TotalMilliseconds < HOT_EDGE_DEBOUNCE_MS)
                    return;

                _lastHotEdgeShowAt = now;
                ShowOverlayBar(fromHotkey: false);
            }
        }

        private TabBarOverlayView EnsureOverlay()
        {
            if (_overlay != null)
                return _overlay;

            _overlay = new TabBarOverlayView(_adapter);
            _overlay.UserInteracted += RefreshInteractionClock;
            return _overlay;
        }

        private void ShowOverlayBar(bool fromHotkey)
        {
            var bar = EnsureOverlay();
            bar.ShowWithoutActivating();
            _minShownMs = fromHotkey ? HOTKEY_MIN_SHOWN_MS : MIN_SHOWN_MS;
            _shownAt = DateTime.Now;
            _mouseLeftAt = DateTime.MinValue;
        }

        private void HideOverlayBar()
        {
            _overlay?.HideBar();
        }

        private void HideBarAndPause()
        {
            HideOverlayBar();
            _hoverTimer?.Stop();
            UninstallKeyboardHook();
            _mouseLeftAt = DateTime.MinValue;
        }

        private void OnSessionWindowBound(ManagedMstscSession session)
        {
            if (!_started || _disposed || _modalDialogActive)
                return;
            if (!_configurationService.General.UseNativeMstscFullScreenSwitcher)
                return;

            var fg = MstscWindowSwitcher.GetForegroundWindow();
            var root = MstscWindowSwitcher.GetRootWindow(fg);
            if (fg == session.Hwnd || root == session.Hwnd)
            {
                OnForegroundChanged(fg);
                ScheduleDelayedHookPromotions(includeTopmost: true, extraConnectDelays: true);
                if (!_configurationService.General.TabBarOverlayPinned
                    && MstscWindowSwitcher.IsFullScreenTscWindow(session.Hwnd))
                {
                    _suppressHotEdgeShow = false;
                    ShowOverlayBar(fromHotkey: false);
                }
            }
        }

        private void WatchdogTimerOnTick(object? sender, EventArgs e)
        {
            if (!_started || _disposed || _modalDialogActive)
                return;
            if (!_configurationService.General.UseNativeMstscFullScreenSwitcher)
                return;
            if (_sessionService.Sessions.Count == 0 && !_configurationService.General.NativeMstscIncludeExternalWindows)
                return;

            var fg = MstscWindowSwitcher.GetForegroundWindow();
            if (_hoverTimer is { IsEnabled: false } && IsInActiveMstscFamily(fg))
            {
                SimpleLogHelper.Warning($"[E1] Watchdog caught active full-screen mstsc fg=0x{fg.ToInt64():X}; activating overlay controller.");
                OnForegroundChanged(fg);
                return;
            }

            if (_hoverTimer is { IsEnabled: true } && IsInActiveMstscFamily(fg))
            {
                if ((_hKeyboardHook == IntPtr.Zero || (DateTime.UtcNow - _lastHookPromotedAt).TotalMilliseconds >= 1500)
                    && !IsAnyModifierDown())
                {
                    PromoteKeyboardHookToTop(log: _hKeyboardHook == IntPtr.Zero);
                }
            }

            if (_overlay is { IsBarVisible: true } && _overlay.Handle != IntPtr.Zero && IsInActiveMstscFamily(fg))
            {
                if (MstscWindowSwitcher.IsAnyTscWindowAbove(_overlay.Handle))
                {
                    SimpleLogHelper.Warning("[E1] Watchdog detected TscShellContainerClass above overlay bar; re-asserting topmost.");
                    _overlay.EnsureTopmostNoActivate(forceBounce: true);
                }
            }
        }

        private async void ScheduleDelayedHookPromotions(bool includeTopmost, bool extraConnectDelays = false)
        {
            int seq = ++_hookPromoteSeq;
            int[] targets = extraConnectDelays ? new[] { 150, 500, 1200, 2500 } : new[] { 120, 450, 1200 };
            int prev = 0;

            try
            {
                foreach (var targetMs in targets)
                {
                    await Task.Delay(targetMs - prev);
                    prev = targetMs;

                    if (seq != _hookPromoteSeq || _disposed)
                        return;

                    Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        if (seq != _hookPromoteSeq || _disposed || _modalDialogActive)
                            return;

                        if (!IsInActiveMstscFamily(MstscWindowSwitcher.GetForegroundWindow()))
                            return;

                        if (!IsAnyModifierDown())
                            PromoteKeyboardHookToTop(log: false);

                        if (includeTopmost && _overlay is { IsBarVisible: true })
                            _overlay.EnsureTopmostNoActivate(forceBounce: true);
                    });
                }
            }
            catch
            {
                // Ignore shutdown/async errors
            }
        }

        private void RefreshInteractionClock()
        {
            _shownAt = DateTime.Now;
            _mouseLeftAt = DateTime.MinValue;
        }

        private bool IsOverlayFamilyHwnd(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _overlay == null)
                return false;
            var barHwnd = _overlay.Handle;
            if (barHwnd == IntPtr.Zero)
                return false;
            if (hwnd == barHwnd)
                return true;
            return MstscWindowSwitcher.GetRootWindow(hwnd) == barHwnd
                   || MstscWindowSwitcher.GetRootOwnerWindow(hwnd) == barHwnd;
        }

        private bool IsInActiveMstscFamily(IntPtr fgHwnd)
        {
            if (fgHwnd == IntPtr.Zero)
                return false;
            if (IsOverlayFamilyHwnd(fgHwnd))
                return true;

            var root = MstscWindowSwitcher.GetRootWindow(fgHwnd);
            if (root == IntPtr.Zero)
                root = fgHwnd;

            var session = _sessionService.TryFindSessionByForegroundHwnd(root);
            return session != null && MstscWindowSwitcher.IsFullScreenTscWindow(session.Hwnd);
        }

        private IntPtr GetCurrentModuleHandleCached()
        {
            if (_cachedModuleHandle != IntPtr.Zero)
                return _cachedModuleHandle;

            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            _cachedModuleHandle = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
            return _cachedModuleHandle;
        }

        private static bool IsAnyModifierDown()
        {
            return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_RCONTROL) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_MENU) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_LMENU) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_RMENU) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0
                   || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
        }

        private void EnsureKeyboardHook(bool forceReinstall)
        {
            if (_hKeyboardHook == IntPtr.Zero || forceReinstall)
                PromoteKeyboardHookToTop(log: forceReinstall || _hKeyboardHook == IntPtr.Zero);
        }

        private void PromoteKeyboardHookToTop(bool log)
        {
            if (_disposed)
                return;

            _llKeyboardProc ??= LowLevelKeyboardHookCallback;
            var hMod = GetCurrentModuleHandleCached();
            var oldHook = _hKeyboardHook;
            // Install the new hook before unhooking the old one so LIFO promotion has zero unguarded gap.
            var newHook = SetWindowsHookEx(WH_KEYBOARD_LL, _llKeyboardProc, hMod, 0);
            if (newHook == IntPtr.Zero)
            {
                SimpleLogHelper.Warning($"[E1] SetWindowsHookEx(WH_KEYBOARD_LL) failed err={Marshal.GetLastWin32Error()}");
                return;
            }

            _hKeyboardHook = newHook;
            _lastHookPromotedAt = DateTime.UtcNow;
            if (oldHook != IntPtr.Zero)
                UnhookWindowsHookEx(oldHook);

            if (log)
                SimpleLogHelper.Warning($"[E1] Promoted WH_KEYBOARD_LL hook to top (hadOld={oldHook != IntPtr.Zero}).");
        }

        private void UninstallKeyboardHook()
        {
            if (_hKeyboardHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hKeyboardHook);
                _hKeyboardHook = IntPtr.Zero;
            }
        }

        private IntPtr LowLevelKeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
                {
                    var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if ((kb.flags & LLKHF_INJECTED) == 0)
                    {
                        bool ctrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0
                                    || (GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0
                                    || (GetAsyncKeyState(VK_RCONTROL) & 0x8000) != 0;
                        bool alt = (kb.flags & LLKHF_ALTDOWN) != 0
                                   || (GetAsyncKeyState(VK_MENU) & 0x8000) != 0
                                   || (GetAsyncKeyState(VK_LMENU) & 0x8000) != 0
                                   || (GetAsyncKeyState(VK_RMENU) & 0x8000) != 0;
                        bool shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                        bool win = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;

                        if (ctrl && alt && !shift && !win)
                        {
                            uint vk = kb.vkCode;
                            int tabIndex = -1;
                            if (vk >= VK_1 && vk <= VK_8)
                                tabIndex = (int)(vk - VK_1);
                            else if (vk >= VK_NUMPAD1 && vk <= VK_NUMPAD8)
                                tabIndex = (int)(vk - VK_NUMPAD1);

                            if ((vk == VK_H || tabIndex >= 0)
                                && IsInActiveMstscFamily(MstscWindowSwitcher.GetForegroundWindow()))
                            {
                                var now = DateTime.UtcNow;
                                bool isRepeat = vk == _lastHotkeyVk && (now - _lastHotkeyAt).TotalMilliseconds < 180;
                                _lastHotkeyVk = vk;
                                _lastHotkeyAt = now;

                                if (!isRepeat)
                                {
                                    int capturedTabIndex = tabIndex;
                                    Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                                    {
                                        if (vk == VK_H)
                                            HandleToggleHotkey();
                                        else if (capturedTabIndex >= 0)
                                            HandleTabIndexHotkey(capturedTabIndex);
                                    }));
                                }
                                return (IntPtr)1;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SimpleLogHelper.Warning($"[E1] WH_KEYBOARD_LL error: {ex.Message}");
            }

            return CallNextHookEx(_hKeyboardHook, nCode, wParam, lParam);
        }

        private void HandleToggleHotkey()
        {
            if (_disposed || _modalDialogActive)
                return;
            if (!IsInActiveMstscFamily(MstscWindowSwitcher.GetForegroundWindow()))
                return;

            if (_overlay is { IsBarVisible: true })
            {
                if (_configurationService.General.TabBarOverlayPinned)
                    _adapter.IsTabBarOverlayPinned = false;
                HideOverlayBar();
                _suppressHotEdgeShow = true;
                RefocusActiveSession();
            }
            else
            {
                ShowOverlayBar(fromHotkey: true);
            }
        }

        private void HandleTabIndexHotkey(int index)
        {
            if (_disposed || _modalDialogActive)
                return;
            if (!IsInActiveMstscFamily(MstscWindowSwitcher.GetForegroundWindow()))
                return;

            SimpleLogHelper.Warning($"[E1] Hotkey Ctrl+Alt+{index + 1} triggered.");
            _sessionService.SwitchToIndex(index, _overlay?.Handle ?? IntPtr.Zero);
            PromoteKeyboardHookToTop(log: false);
            ScheduleDelayedHookPromotions(includeTopmost: true);
            if (_overlay is { IsBarVisible: true })
            {
                _overlay.UpdateDockPosition();
                _overlay.EnsureTopmostNoActivate(forceBounce: true);
            }
        }
    }
}
