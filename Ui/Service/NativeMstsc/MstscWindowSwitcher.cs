using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using _1RM.View.Host;

namespace _1RM.Service.NativeMstsc
{
    internal static class MstscWindowSwitcher
    {
        public const string TSC_CLASS_NAME = "TscShellContainerClass";

        private static readonly IntPtr HWND_TOP = IntPtr.Zero;
        private static readonly IntPtr HWND_TOPMOST = new(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new(-2);
        private const uint GW_HWNDPREV = 3;

        private const int SW_MINIMIZE = 6;
        private const int SW_RESTORE = 9;

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private const uint GA_ROOT = 2;
        private const uint GA_ROOTOWNER = 3;
        private const uint WM_CLOSE = 0x0010;
        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12;
        private const ushort VK_END = 0x23;

        internal readonly record struct MstscWindowInfo(
            IntPtr Hwnd,
            int Pid,
            string Title,
            bool IsMinimized,
            bool IsFullScreen);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(TabBarOverlayLayoutHelper.POINT pt, uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public static string GetWindowClassName(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return string.Empty;
            var sb = new StringBuilder(128);
            int len = GetClassName(hwnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString() : string.Empty;
        }

        public static string GetWindowTitle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return string.Empty;
            int len = GetWindowTextLength(hwnd);
            if (len <= 0)
                return string.Empty;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static IntPtr GetRootWindow(IntPtr hwnd)
            => hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GA_ROOT);

        public static IntPtr GetRootOwnerWindow(IntPtr hwnd)
            => hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GA_ROOTOWNER);

        public static bool IsFullScreenTscWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                return false;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
                return false;
            if (!TabBarOverlayLayoutHelper.GetWindowRect(hwnd, out var rcWin))
                return false;
            if (!TabBarOverlayLayoutHelper.TryGetMonitorPhysicalRect(hwnd, out var rcMon))
                return false;
            return rcWin.Width >= rcMon.Width - 16 && rcWin.Height >= rcMon.Height - 16;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        public static int GetWindowProcessId(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                return 0;
            GetWindowThreadProcessId(hwnd, out var pid);
            return unchecked((int)pid);
        }

        /// <summary>
        /// Checks whether any visible TscShellContainerClass window currently sits above targetHwnd in Z-order.
        /// </summary>
        public static bool IsAnyTscWindowAbove(IntPtr targetHwnd)
        {
            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd))
                return false;

            var cur = GetWindow(targetHwnd, GW_HWNDPREV);
            int guard = 0;
            while (cur != IntPtr.Zero && guard++ < 256)
            {
                if (IsWindowVisible(cur) && string.Equals(GetWindowClassName(cur), TSC_CLASS_NAME, StringComparison.Ordinal))
                    return true;
                cur = GetWindow(cur, GW_HWNDPREV);
            }
            return false;
        }

        /// <summary>
        /// Re-asserts HWND_TOPMOST without activating the window.
        /// When bounce=true, toggles HWND_NOTOPMOST -> HWND_TOPMOST to defeat mstsc full-screen Z-order promotion.
        /// </summary>
        public static void ForceTopmostNoActivate(IntPtr hwnd, bool bounce = true)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
                return;

            const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            if (bounce)
                SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, flags);
        }

        public static List<MstscWindowInfo> EnumerateMstscWindows()
        {
            var list = new List<MstscWindowInfo>();
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd))
                    return true;

                if (!string.Equals(GetWindowClassName(hwnd), TSC_CLASS_NAME, StringComparison.Ordinal))
                    return true;

                GetWindowThreadProcessId(hwnd, out uint pid);
                bool minimized = IsIconic(hwnd);
                bool fullScreen = !minimized && IsFullScreenTscWindow(hwnd);
                list.Add(new MstscWindowInfo(hwnd, (int)pid, GetWindowTitle(hwnd), minimized, fullScreen));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static IntPtr FindMstscMainWindowByPid(int pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd))
                    return true;
                if (!string.Equals(GetWindowClassName(hwnd), TSC_CLASS_NAME, StringComparison.Ordinal))
                    return true;
                GetWindowThreadProcessId(hwnd, out uint winPid);
                if ((int)winPid == pid)
                {
                    found = hwnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>
        /// Brings targetHwnd straight to the top of the z-order and activates it WITHOUT touching
        /// any previously active full-screen session (never minimizes the old session), so switching
        /// never flashes the local desktop. Re-asserts overlayBarHwnd as HWND_TOPMOST afterwards.
        /// </summary>
        public static bool SwitchTo(IntPtr targetHwnd, IntPtr overlayBarHwnd = default)
        {
            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd))
                return false;

            if (IsIconic(targetHwnd))
                ShowWindow(targetHwnd, SW_RESTORE);

            SetWindowPos(targetHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);

            bool fgOk = SetForegroundWindow(targetHwnd) && GetForegroundWindow() == targetHwnd;
            if (!fgOk)
            {
                GetWindowThreadProcessId(targetHwnd, out uint targetPid);
                if (targetPid != 0)
                    AllowSetForegroundWindow((int)targetPid);

                IntPtr currentFg = GetForegroundWindow();
                uint fgTid = currentFg != IntPtr.Zero ? GetWindowThreadProcessId(currentFg, out _) : 0;
                uint myTid = GetCurrentThreadId();
                bool attached = false;
                try
                {
                    if (fgTid != 0 && fgTid != myTid)
                        attached = AttachThreadInput(fgTid, myTid, true);
                    SetWindowPos(targetHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                    SetForegroundWindow(targetHwnd);
                }
                finally
                {
                    if (attached)
                        AttachThreadInput(fgTid, myTid, false);
                }
            }

            if (overlayBarHwnd != IntPtr.Zero && IsWindow(overlayBarHwnd))
            {
                ForceTopmostNoActivate(overlayBarHwnd, bounce: true);
            }

            return GetForegroundWindow() == targetHwnd;
        }

        public static void MinimizeWindows(IEnumerable<IntPtr> hwnds)
        {
            foreach (var hwnd in hwnds)
            {
                if (hwnd != IntPtr.Zero && IsWindow(hwnd) && !IsIconic(hwnd))
                    ShowWindow(hwnd, SW_MINIMIZE);
            }
        }

        public static void CloseWindowGracefully(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero && IsWindow(hwnd))
                PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        public static void SendCtrlAltEnd(IntPtr targetHwnd)
        {
            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd))
                return;

            SwitchTo(targetHwnd);

            var inputs = new INPUT[]
            {
                MakeKeyInput(VK_CONTROL, 0),
                MakeKeyInput(VK_MENU, 0),
                MakeKeyInput(VK_END, KEYEVENTF_EXTENDEDKEY),
                MakeKeyInput(VK_END, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP),
                MakeKeyInput(VK_MENU, KEYEVENTF_KEYUP),
                MakeKeyInput(VK_CONTROL, KEYEVENTF_KEYUP),
            };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        }

        private static INPUT MakeKeyInput(ushort vk, uint flags) => new()
        {
            type = INPUT_KEYBOARD,
            u = new INPUTUNION
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero,
                }
            }
        };

        public static bool IsSameMonitor(IntPtr hwndA, IntPtr hwndB)
        {
            if (hwndA == IntPtr.Zero || hwndB == IntPtr.Zero)
                return false;
            return MonitorFromWindow(hwndA, MONITOR_DEFAULTTONEAREST) == MonitorFromWindow(hwndB, MONITOR_DEFAULTTONEAREST);
        }

        public static TabBarOverlayLayoutHelper.RECT GetCursorMonitorPhysicalRect()
        {
            if (TabBarOverlayLayoutHelper.GetCursorPos(out var pt))
            {
                var hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    // Find screen bounds matching cursor position
                    foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    {
                        if (s.Bounds.Contains(pt.X, pt.Y))
                        {
                            return new TabBarOverlayLayoutHelper.RECT
                            {
                                Left = s.Bounds.Left,
                                Top = s.Bounds.Top,
                                Right = s.Bounds.Right,
                                Bottom = s.Bounds.Bottom,
                            };
                        }
                    }
                }
            }
            TabBarOverlayLayoutHelper.TryGetMonitorPhysicalRect(IntPtr.Zero, out var fallback);
            return fallback;
        }
    }
}
