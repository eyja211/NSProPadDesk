using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PadDesk
{
    internal sealed class FullscreenEnforcer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr hObject);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const uint GW_OWNER = 4;
        const uint MONITOR_DEFAULTTONEAREST = 2;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        const long WS_MAXIMIZE = 0x01000000L;
        const long WS_BORDER = 0x00800000L;
        const long WS_DLGFRAME = 0x00400000L;
        const long WS_CAPTION = 0x00C00000L;
        const long WS_SYSMENU = 0x00080000L;
        const long WS_THICKFRAME = 0x00040000L;
        const long WS_MINIMIZEBOX = 0x00020000L;
        const long WS_MAXIMIZEBOX = 0x00010000L;
        const long WS_FRAME_MASK = WS_MAXIMIZE | WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU | WS_BORDER | WS_DLGFRAME;

        const uint WM_KEYDOWN = 0x0100;
        const uint WM_KEYUP = 0x0101;
        const uint WM_SYSKEYDOWN = 0x0104;
        const uint WM_SYSKEYUP = 0x0105;

        const long WS_EX_DLGMODALFRAME = 0x00000001L;
        const long WS_EX_TOOLWINDOW = 0x00000080L;
        const long WS_EX_WINDOWEDGE = 0x00000100L;
        const long WS_EX_CLIENTEDGE = 0x00000200L;
        const long WS_EX_STATICEDGE = 0x00020000L;
        const long WS_EX_FRAME_MASK = WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE;

        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_FRAMECHANGED = 0x0020;
        const uint SWP_SHOWWINDOW = 0x0040;
        const uint SWP_NOOWNERZORDER = 0x0200;

        const int SW_MAXIMIZE = 3;
        const int SW_RESTORE = 9;

        static readonly HashSet<string> IgnoredProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "steam", "steamwebhelper", "steamservice", "gameoverlayui",
            "textinputhost", "applicationframehost", "searchhost", "shellexperiencehost",
            "startmenuexperiencehost", "taskmgr", "dwm", "conhost", "cmd", "powershell",
            "pwsh", "openconsole", "windowsterminal", "osk", "runtimebroker", "lockapp",
            "systemsettings", "ctfmon", "sihost", "pickerhost", "consent"
        };

        static readonly HashSet<string> IgnoredClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WorkerW", "Progman", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "Windows.UI.Core.CoreWindow", "ApplicationFrameWindow",
            "Shell_InputSwitchTopLevelWindow", "UAC_InputIndicatorOverlayWnd"
        };

        enum Phase
        {
            Idle,
            Searching,
            Settling,
            VerifyBorderless,
            WaitHotkeyAltEnter,
            WaitHotkeyF4,
            WaitHotkeyF11,
            ReEnforce
        }

        internal sealed class LaunchContext
        {
            public HashSet<IntPtr> PreExisting;
            public Rectangle TargetMonitor;
            public string ExpectedDir;
            public string ExpectedExe;
            public string GameName;
        }

        readonly InputWriter input;
        readonly System.Windows.Forms.Timer pollTimer = new System.Windows.Forms.Timer { Interval = 220 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;

        Phase phase = Phase.Idle;
        LaunchContext context;
        uint launchedPid;
        IntPtr targetHwnd;
        uint targetPid;
        long searchDeadline;
        long phaseUntil;
        long origStyle;
        long origExStyle;
        bool hasSavedStyle;
        int recheckCount;
        bool disposed;

        public FullscreenEnforcer(InputWriter input)
        {
            this.input = input;
            pollTimer.Tick += OnTick;
        }

        public bool IsTracking { get { return phase != Phase.Idle; } }
        internal IntPtr TrackedWindow { get { return targetHwnd; } }

        public LaunchContext CaptureContext(GameEntry entry, Screen targetScreen)
        {
            LaunchContext ctx = new LaunchContext();
            ctx.PreExisting = SnapshotTopLevelWindows();
            Screen sc = targetScreen ?? Screen.PrimaryScreen;
            ctx.TargetMonitor = sc != null ? sc.Bounds : new Rectangle(0, 0, 1920, 1080);
            ctx.GameName = entry != null ? (entry.Name ?? "") : "";

            if (entry != null && !String.IsNullOrEmpty(entry.Target))
            {
                string t = entry.Target.Trim();
                if (t.StartsWith("steam://rungameid/", StringComparison.OrdinalIgnoreCase))
                {
                    string appId = t.Substring("steam://rungameid/".Length).Trim('/');
                    string installDir = GameLibrary.TryResolveSteamInstallDir(appId);
                    if (!String.IsNullOrEmpty(installDir))
                        ctx.ExpectedDir = NormalizeDir(installDir);
                }
                else
                {
                    string resolved = ResolveTargetPath(t);
                    if (!String.IsNullOrEmpty(resolved) && File.Exists(resolved))
                    {
                        ctx.ExpectedExe = Path.GetFileNameWithoutExtension(resolved);
                        string dir = Path.GetDirectoryName(resolved);
                        if (!String.IsNullOrEmpty(dir)) ctx.ExpectedDir = NormalizeDir(dir);
                    }
                    else if (!String.IsNullOrEmpty(entry.WorkingDir) && Directory.Exists(entry.WorkingDir))
                    {
                        ctx.ExpectedDir = NormalizeDir(entry.WorkingDir);
                    }
                }
            }
            return ctx;
        }

        public void BeginTracking(LaunchContext ctx, int pid)
        {
            if (disposed || ctx == null) return;
            Cancel();
            context = ctx;
            launchedPid = pid > 0 ? (uint)pid : 0u;
            targetHwnd = IntPtr.Zero;
            targetPid = 0;
            hasSavedStyle = false;
            recheckCount = 0;
            phase = Phase.Searching;
            searchDeadline = clock.ElapsedMilliseconds + 40000;
            pollTimer.Interval = 220;
            pollTimer.Start();
        }

        public void Cancel()
        {
            phase = Phase.Idle;
            context = null;
            targetHwnd = IntPtr.Zero;
            targetPid = 0;
            hasSavedStyle = false;
            recheckCount = 0;
            pollTimer.Stop();
        }

        void OnTick(object sender, EventArgs e)
        {
            if (disposed || phase == Phase.Idle || context == null)
            {
                Cancel();
                return;
            }

            long now = clock.ElapsedMilliseconds;
            switch (phase)
            {
                case Phase.Searching:
                    TickSearching(now);
                    break;
                case Phase.Settling:
                    TickSettling(now);
                    break;
                case Phase.VerifyBorderless:
                    if (now >= phaseUntil) TickVerifyBorderless(now);
                    break;
                case Phase.WaitHotkeyAltEnter:
                    if (now >= phaseUntil) TickAfterHotkey(now, Phase.WaitHotkeyF4, 0x73, false); // F4
                    break;
                case Phase.WaitHotkeyF4:
                    if (now >= phaseUntil) TickAfterHotkey(now, Phase.WaitHotkeyF11, 0x7A, false); // F11
                    break;
                case Phase.WaitHotkeyF11:
                    if (now >= phaseUntil) TickAfterFinalHotkey();
                    break;
                case Phase.ReEnforce:
                    if (now >= phaseUntil) TickReEnforce(now);
                    break;
            }
        }

        void TickSearching(long now)
        {
            if (now > searchDeadline)
            {
                Cancel();
                return;
            }

            IntPtr found = FindCandidateWindow();
            if (found != IntPtr.Zero)
            {
                targetHwnd = found;
                GetWindowThreadProcessId(found, out targetPid);
                phase = Phase.Settling;
                phaseUntil = now + 650;
            }
        }

        void TickSettling(long now)
        {
            if (now < phaseUntil) return;

            // Check if splash window closed or a better main window appeared for the same game
            IntPtr refreshed = FindCandidateWindow();
            if (refreshed != IntPtr.Zero && refreshed != targetHwnd)
            {
                if (!IsValidGameWindow(targetHwnd) || GetWindowArea(refreshed) >= GetWindowArea(targetHwnd))
                {
                    targetHwnd = refreshed;
                    GetWindowThreadProcessId(refreshed, out targetPid);
                    phaseUntil = now + 450;
                    return;
                }
            }

            if (!IsValidGameWindow(targetHwnd))
            {
                targetHwnd = IntPtr.Zero;
                targetPid = 0;
                phase = Phase.Searching;
                return;
            }

            // If the game already launched in true fullscreen (exclusive or borderless), don't touch it!
            if (IsWindowFullscreen(targetHwnd))
            {
                recheckCount = 0;
                phase = Phase.ReEnforce;
                phaseUntil = now + 1500;
                return;
            }

            // Stage 1: Universal Win32 Borderless Fullscreen (hotkey-agnostic!)
            ApplyBorderlessFullscreen(targetHwnd, context.TargetMonitor, true);
            phase = Phase.VerifyBorderless;
            phaseUntil = now + 380;
        }

        void TickVerifyBorderless(long now)
        {
            IntPtr active = RefreshTargetHandle();
            if (active == IntPtr.Zero) { Cancel(); return; }

            if (IsWindowFullscreen(active))
            {
                // Stage 1 succeeded! Re-verify twice in case engine resets its own window after loading assets.
                recheckCount = 0;
                phase = Phase.ReEnforce;
                phaseUntil = now + 1100;
                return;
            }

            // Window refused Win32 borderless resize (e.g. fixed-size RGSS/DirectDraw/WM_GETMINMAXINFO clamp).
            // Restore original styles cleanly so the game's own native fullscreen hotkey works cleanly.
            RestoreOriginalStyles(active);
            ForceForeground(active);

            // Stage 2 Step 1: Try universal Alt+Enter
            if (!TryDeliverFullscreenHotkey(active, 0x0d, true))
            {
                Cancel();
                return;
            }
            phase = Phase.WaitHotkeyAltEnter;
            phaseUntil = now + 680;
        }

        void TickAfterHotkey(long now, Phase nextPhase, ushort nextVk, bool withAlt)
        {
            IntPtr active = RefreshTargetHandle();
            if (active == IntPtr.Zero) { Cancel(); return; }

            if (IsWindowFullscreen(active))
            {
                Cancel();
                return;
            }

            if (!TryDeliverFullscreenHotkey(active, nextVk, withAlt))
            {
                Cancel();
                return;
            }
            phase = nextPhase;
            phaseUntil = now + 680;
        }

        bool TryDeliverFullscreenHotkey(IntPtr hwnd, ushort vk, bool withAlt)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsSameGameForeground(hwnd))
                return false; // User switched to a different app; abort safely.

            if (fg != IntPtr.Zero)
            {
                if (input != null)
                {
                    if (withAlt) input.Shortcut(0x12, vk);
                    else input.Key(vk);
                }
                return true;
            }

            // No active foreground window (e.g. right after desktop switch or non-interactive session):
            // post directly to the target game HWND without affecting any other window.
            if (withAlt)
            {
                PostMessage(hwnd, WM_SYSKEYDOWN, (IntPtr)vk, (IntPtr)0x20000001);
                PostMessage(hwnd, WM_SYSKEYUP, (IntPtr)vk, unchecked((IntPtr)0xE0000001));
            }
            else
            {
                PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, (IntPtr)0x00000001);
                PostMessage(hwnd, WM_KEYUP, (IntPtr)vk, unchecked((IntPtr)0xC0000001));
            }
            return true;
        }

        void ForceForeground(IntPtr hwnd)
        {
            if (!IsWindow(hwnd)) return;
            if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
            IntPtr fg = GetForegroundWindow();
            uint curTid = GetCurrentThreadId();
            uint dummyPid;
            uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out dummyPid) : 0;
            uint tgtTid = GetWindowThreadProcessId(hwnd, out dummyPid);
            bool attachedFg = false, attachedTgt = false;
            try
            {
                if (fgTid != 0 && fgTid != curTid) attachedFg = AttachThreadInput(curTid, fgTid, true);
                if (tgtTid != 0 && tgtTid != curTid && tgtTid != fgTid) attachedTgt = AttachThreadInput(curTid, tgtTid, true);
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attachedTgt) AttachThreadInput(curTid, tgtTid, false);
                if (attachedFg) AttachThreadInput(curTid, fgTid, false);
            }
        }

        void TickAfterFinalHotkey()
        {
            IntPtr active = RefreshTargetHandle();
            if (active != IntPtr.Zero && !IsWindowFullscreen(active) && IsSameGameForeground(active))
            {
                // Last-resort best-effort borderless + maximize
                ApplyBorderlessFullscreen(active, context.TargetMonitor, false);
                ShowWindowAsync(active, SW_MAXIMIZE);
            }
            Cancel();
        }

        void TickReEnforce(long now)
        {
            IntPtr active = RefreshTargetHandle();
            if (active == IntPtr.Zero) { Cancel(); return; }

            if (!IsWindowFullscreen(active))
            {
                // Engine reverted its window size/border after initial load — re-apply borderless!
                ApplyBorderlessFullscreen(active, context.TargetMonitor, false);
            }

            recheckCount++;
            if (recheckCount >= 2)
            {
                Cancel();
                return;
            }
            phaseUntil = now + 1500;
        }

        IntPtr RefreshTargetHandle()
        {
            if (IsValidGameWindow(targetHwnd)) return targetHwnd;
            // Some DirectX/RGSS games recreate their HWND when toggling exclusive fullscreen; re-match by PID/dir.
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && IsWindowBelongingToTrackedGame(fg))
            {
                targetHwnd = fg;
                GetWindowThreadProcessId(fg, out targetPid);
                return fg;
            }
            IntPtr alt = FindCandidateWindow();
            if (alt != IntPtr.Zero)
            {
                targetHwnd = alt;
                GetWindowThreadProcessId(alt, out targetPid);
                return alt;
            }
            return IntPtr.Zero;
        }

        bool IsSameGameForeground(IntPtr hwnd)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (fg == hwnd) return true;
            uint fgPid;
            GetWindowThreadProcessId(fg, out fgPid);
            if (targetPid != 0 && fgPid == targetPid) return true;
            if (launchedPid != 0 && fgPid == launchedPid) return true;
            return IsWindowBelongingToTrackedGame(fg);
        }

        bool IsWindowBelongingToTrackedGame(IntPtr hwnd)
        {
            if (!IsWindow(hwnd)) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid == selfPid) return false;
            if (targetPid != 0 && pid == targetPid) return true;
            if (launchedPid != 0 && pid == launchedPid) return true;
            string exePath = QueryProcessPath(pid);
            if (String.IsNullOrEmpty(exePath)) return false;
            if (context != null && !String.IsNullOrEmpty(context.ExpectedDir) &&
                exePath.StartsWith(context.ExpectedDir, StringComparison.OrdinalIgnoreCase))
                return true;
            if (context != null && !String.IsNullOrEmpty(context.ExpectedExe) &&
                String.Equals(Path.GetFileNameWithoutExtension(exePath), context.ExpectedExe, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        void ApplyBorderlessFullscreen(IntPtr hwnd, Rectangle targetBounds, bool saveOriginals)
        {
            if (!IsWindow(hwnd)) return;
            if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);

            long style = GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64();
            long exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
            if (saveOriginals && !hasSavedStyle)
            {
                origStyle = style;
                origExStyle = exStyle;
                hasSavedStyle = true;
            }

            long newStyle = style & ~WS_FRAME_MASK;
            long newExStyle = exStyle & ~WS_EX_FRAME_MASK;

            SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(newStyle));
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(newExStyle));

            Rectangle bounds = targetBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                bounds = GetMonitorBoundsForWindow(hwnd);

            SetWindowPos(
                hwnd,
                IntPtr.Zero, // HWND_TOP
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                SWP_FRAMECHANGED | SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
            ForceForeground(hwnd);
        }

        void RestoreOriginalStyles(IntPtr hwnd)
        {
            if (!hasSavedStyle || !IsWindow(hwnd)) return;
            SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(origStyle));
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(origExStyle));
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
        }

        internal static bool IsWindowFullscreen(IntPtr hwnd)
        {
            if (!IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            RECT wr;
            if (!GetWindowRect(hwnd, out wr)) return false;
            int w = wr.Right - wr.Left;
            int h = wr.Bottom - wr.Top;
            if (w <= 0 || h <= 0) return false;

            Rectangle mon = GetMonitorBoundsForWindow(hwnd);
            if (mon.Width <= 0 || mon.Height <= 0) return false;

            bool coversMonitor =
                w >= mon.Width - 10 &&
                h >= mon.Height - 10 &&
                Math.Abs(wr.Left - mon.Left) <= 10 &&
                Math.Abs(wr.Top - mon.Top) <= 10;
            if (!coversMonitor) return false;

            long style = GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64();
            bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
            if (!hasCaption) return true;

            // Some fullscreen apps keep WS_CAPTION bit set while stretching client area to full monitor
            RECT cr;
            if (GetClientRect(hwnd, out cr))
            {
                int cw = cr.Right - cr.Left;
                int ch = cr.Bottom - cr.Top;
                if (cw >= mon.Width - 10 && ch >= mon.Height - 10) return true;
            }
            return false;
        }

        static Rectangle GetMonitorBoundsForWindow(IntPtr hwnd)
        {
            IntPtr mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
            {
                return new Rectangle(
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    mi.rcMonitor.Right - mi.rcMonitor.Left,
                    mi.rcMonitor.Bottom - mi.rcMonitor.Top);
            }
            Screen primary = Screen.PrimaryScreen;
            return primary != null ? primary.Bounds : new Rectangle(0, 0, 1920, 1080);
        }

        IntPtr FindCandidateWindow()
        {
            IntPtr fg = GetForegroundWindow();
            IntPtr tier0 = IntPtr.Zero;
            IntPtr tier1 = IntPtr.Zero;
            IntPtr tier2 = IntPtr.Zero;
            IntPtr tier3 = IntPtr.Zero;
            long tier0Area = -1;
            long tier1Area = -1;
            long tier3Area = -1;

            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (!IsValidGameWindow(hwnd)) return true;

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0 || pid == selfPid) return true;

                string exePath = QueryProcessPath(pid);
                string procName = !String.IsNullOrEmpty(exePath) ? Path.GetFileNameWithoutExtension(exePath) : "";
                if (!String.IsNullOrEmpty(procName) && IgnoredProcesses.Contains(procName)) return true;

                long area = GetWindowArea(hwnd);
                bool isNew = context == null || context.PreExisting == null || !context.PreExisting.Contains(hwnd);

                if (launchedPid != 0 && pid == launchedPid)
                {
                    if (area > tier0Area)
                    {
                        tier0 = hwnd;
                        tier0Area = area;
                    }
                    return true;
                }

                bool dirMatch = context != null && !String.IsNullOrEmpty(context.ExpectedDir) && !String.IsNullOrEmpty(exePath) &&
                    exePath.StartsWith(context.ExpectedDir, StringComparison.OrdinalIgnoreCase);
                bool exeMatch = context != null && !String.IsNullOrEmpty(context.ExpectedExe) && !String.IsNullOrEmpty(procName) &&
                    String.Equals(procName, context.ExpectedExe, StringComparison.OrdinalIgnoreCase);

                if ((isNew && (dirMatch || exeMatch)) || exeMatch)
                {
                    if (area > tier1Area)
                    {
                        tier1 = hwnd;
                        tier1Area = area;
                    }
                    return true;
                }

                if (isNew)
                {
                    if (hwnd == fg)
                        tier2 = hwnd;
                    else if (area >= 400L * 300L && area > tier3Area)
                    {
                        tier3 = hwnd;
                        tier3Area = area;
                    }
                }
                return true;
            }, IntPtr.Zero);

            if (tier0 != IntPtr.Zero) return tier0;
            if (tier1 != IntPtr.Zero) return tier1;
            if (tier2 != IntPtr.Zero) return tier2;
            return tier3;
        }

        bool IsValidGameWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd))
                return false;
            if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)
                return false;

            long exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return false;

            StringBuilder cls = new StringBuilder(128);
            GetClassName(hwnd, cls, cls.Capacity);
            if (IgnoredClasses.Contains(cls.ToString())) return false;

            RECT r;
            if (!GetWindowRect(hwnd, out r)) return false;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            return w >= 300 && h >= 200;
        }

        static long GetWindowArea(IntPtr hwnd)
        {
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return 0;
            long w = Math.Max(0, r.Right - r.Left);
            long h = Math.Max(0, r.Bottom - r.Top);
            return w * h;
        }

        static HashSet<IntPtr> SnapshotTopLevelWindows()
        {
            HashSet<IntPtr> set = new HashSet<IntPtr>();
            EnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (IsWindowVisible(h)) set.Add(h);
                return true;
            }, IntPtr.Zero);
            return set;
        }

        static string QueryProcessPath(uint pid)
        {
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return null;
            try
            {
                StringBuilder sb = new StringBuilder(520);
                uint size = (uint)sb.Capacity;
                if (QueryFullProcessImageName(hProc, 0, sb, ref size))
                    return sb.ToString();
                return null;
            }
            catch { return null; }
            finally { CloseHandle(hProc); }
        }

        static string ResolveTargetPath(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return path;
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object sc = shellType.InvokeMember("CreateShortcut",
                        System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path });
                    if (sc == null) return path;
                    try
                    {
                        string target = sc.GetType().InvokeMember("TargetPath",
                            System.Reflection.BindingFlags.GetProperty, null, sc, null) as string;
                        return !String.IsNullOrEmpty(target) ? target : path;
                    }
                    finally { Marshal.ReleaseComObject(sc); }
                }
                finally { Marshal.ReleaseComObject(shell); }
            }
            catch { return path; }
        }

        static string NormalizeDir(string dir)
        {
            if (String.IsNullOrEmpty(dir)) return "";
            string full;
            try { full = Path.GetFullPath(dir); }
            catch { full = dir; }
            if (!full.EndsWith("\\", StringComparison.Ordinal)) full += "\\";
            return full;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Cancel();
            pollTimer.Dispose();
        }
    }
}
