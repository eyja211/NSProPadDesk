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
        struct POINT { public int X, Y; }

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
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint uCode, uint uMapType);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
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

        const long WS_POPUP = 0x80000000L;
        const long WS_MAXIMIZE = 0x01000000L;
        const long WS_BORDER = 0x00800000L;
        const long WS_DLGFRAME = 0x00400000L;
        const long WS_CAPTION = 0x00C00000L;
        const long WS_SYSMENU = 0x00080000L;
        const long WS_THICKFRAME = 0x00040000L;
        const long WS_MINIMIZEBOX = 0x00020000L;
        const long WS_MAXIMIZEBOX = 0x00010000L;
        const long WS_FRAME_MASK = WS_MAXIMIZE | WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU | WS_BORDER | WS_DLGFRAME;

        const long WS_EX_DLGMODALFRAME = 0x00000001L;
        const long WS_EX_TOOLWINDOW = 0x00000080L;
        const long WS_EX_WINDOWEDGE = 0x00000100L;
        const long WS_EX_CLIENTEDGE = 0x00000200L;
        const long WS_EX_STATICEDGE = 0x00020000L;
        const long WS_EX_FRAME_MASK = WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE;

        const uint WM_KEYDOWN = 0x0100;
        const uint WM_KEYUP = 0x0101;
        const uint WM_SYSKEYDOWN = 0x0104;
        const uint WM_SYSKEYUP = 0x0105;

        const ushort VK_RETURN = 0x0D;
        const ushort VK_MENU = 0x12;
        const ushort VK_F4 = 0x73;
        const ushort VK_F11 = 0x7A;

        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_FRAMECHANGED = 0x0020;
        const uint SWP_SHOWWINDOW = 0x0040;
        const uint SWP_NOOWNERZORDER = 0x0200;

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

        enum EngineKind
        {
            Generic,
            RpgMakerNw,
            Chromium,
            RpgMakerLegacy
        }

        enum StepKind
        {
            HotkeyF4,
            HotkeyAltEnter,
            HotkeyF11,
            PopupBorderless
        }

        enum Phase
        {
            Idle,
            Searching,
            Settling,
            HoldingKey,
            WaitingStepVerify,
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
        readonly System.Windows.Forms.Timer pollTimer = new System.Windows.Forms.Timer { Interval = 160 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;

        Phase phase = Phase.Idle;
        LaunchContext context;
        uint launchedPid;
        IntPtr targetHwnd;
        uint targetPid;
        EngineKind engineKind;
        StepKind[] plan;
        int planIndex;
        bool borderlessApplied;
        long searchDeadline;
        long phaseUntil;
        ushort heldVk;
        bool heldWithAlt;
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
            engineKind = EngineKind.Generic;
            plan = null;
            planIndex = 0;
            borderlessApplied = false;
            hasSavedStyle = false;
            recheckCount = 0;
            phase = Phase.Searching;
            searchDeadline = clock.ElapsedMilliseconds + 40000;
            pollTimer.Interval = 160;
            pollTimer.Start();
        }

        public void Cancel()
        {
            ReleaseHeldKeyIfAny();
            phase = Phase.Idle;
            context = null;
            targetHwnd = IntPtr.Zero;
            targetPid = 0;
            plan = null;
            planIndex = 0;
            borderlessApplied = false;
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
                case Phase.HoldingKey:
                    if (now >= phaseUntil) TickReleaseHeldKey(now);
                    break;
                case Phase.WaitingStepVerify:
                    if (now >= phaseUntil) TickVerifyStep(now);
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
                engineKind = DetectEngine(found, targetPid, context != null ? context.ExpectedDir : null);
                plan = BuildPlan(engineKind);
                planIndex = 0;
                phase = Phase.Settling;
                // NW.js / Chromium games boot JS/PixiJS asynchronously after HWND creation; give a brief head start.
                phaseUntil = now + (engineKind == EngineKind.RpgMakerNw || engineKind == EngineKind.Chromium ? 1100 : 750);
            }
        }

        void TickSettling(long now)
        {
            if (now < phaseUntil) return;

            // Check if splash window closed or a larger main window appeared for the same game
            IntPtr refreshed = FindCandidateWindow();
            if (refreshed != IntPtr.Zero && refreshed != targetHwnd)
            {
                if (!IsValidGameWindow(targetHwnd) || GetWindowArea(refreshed) >= GetWindowArea(targetHwnd))
                {
                    targetHwnd = refreshed;
                    GetWindowThreadProcessId(refreshed, out targetPid);
                    engineKind = DetectEngine(refreshed, targetPid, context != null ? context.ExpectedDir : null);
                    plan = BuildPlan(engineKind);
                    planIndex = 0;
                    phaseUntil = now + 500;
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

            // Already in TRUE fullscreen (native exclusive or true borderless covering full monitor client area)
            if (IsWindowFullscreen(targetHwnd))
            {
                recheckCount = 0;
                phase = Phase.ReEnforce;
                phaseUntil = now + 1800;
                return;
            }

            ExecuteCurrentPlanStep(now);
        }

        void ExecuteCurrentPlanStep(long now)
        {
            IntPtr active = RefreshTargetHandle();
            if (active == IntPtr.Zero || plan == null || planIndex >= plan.Length)
            {
                Cancel();
                return;
            }

            if (IsWindowFullscreen(active))
            {
                recheckCount = 0;
                phase = Phase.ReEnforce;
                phaseUntil = now + 1500;
                return;
            }

            // Safety: if user switched away to another app, abort cleanly without sending keys or touching windows.
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsSameGameForeground(active))
            {
                if (planIndex == 0)
                    ForceForeground(active);
                else
                {
                    Cancel();
                    return;
                }
            }
            else if (fg == IntPtr.Zero)
            {
                ForceForeground(active);
            }

            StepKind step = plan[planIndex];
            if (step == StepKind.PopupBorderless)
            {
                borderlessApplied = true;
                ApplyPopupBorderlessFullscreen(active, context.TargetMonitor, true);
                phase = Phase.WaitingStepVerify;
                phaseUntil = now + 450;
                pollTimer.Interval = 160;
                return;
            }

            ushort vk = step == StepKind.HotkeyF4 ? VK_F4 : (step == StepKind.HotkeyF11 ? VK_F11 : VK_RETURN);
            bool withAlt = step == StepKind.HotkeyAltEnter;
            if (!BeginDeliverHotkey(active, vk, withAlt, now))
            {
                Cancel();
                return;
            }
        }

        bool BeginDeliverHotkey(IntPtr hwnd, ushort vk, bool withAlt, long now)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsSameGameForeground(hwnd))
                return false;

            if (fg != IntPtr.Zero && input != null)
            {
                // Hold the hardware-scancode key for ~50ms so both WM_KEYDOWN (NW.js/Chromium/Win32)
                // and per-frame polled engines (DirectInput/Unity/SDL/RGSS) register it reliably.
                if (withAlt) input.KeyDown(VK_MENU);
                input.KeyDown(vk);
                heldVk = vk;
                heldWithAlt = withAlt;
                phase = Phase.HoldingKey;
                phaseUntil = now + 50;
                pollTimer.Interval = 25;
                return true;
            }

            // Targeted PostMessage fallback when no foreground window exists (e.g. non-interactive desktop)
            uint scan = MapVirtualKey(vk, 0);
            uint downL = (scan << 16) | 1u;
            uint upL = 0xC0000001u | (scan << 16);
            if (withAlt)
            {
                PostMessage(hwnd, WM_SYSKEYDOWN, (IntPtr)vk, unchecked((IntPtr)(downL | 0x20000000u)));
                PostMessage(hwnd, WM_SYSKEYUP, (IntPtr)vk, unchecked((IntPtr)(upL | 0x20000000u)));
            }
            else
            {
                PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, unchecked((IntPtr)downL));
                PostMessage(hwnd, WM_KEYUP, (IntPtr)vk, unchecked((IntPtr)upL));
            }
            phase = Phase.WaitingStepVerify;
            phaseUntil = now + VerifyDelayForStep(plan[planIndex]);
            pollTimer.Interval = 160;
            return true;
        }

        void TickReleaseHeldKey(long now)
        {
            ReleaseHeldKeyIfAny();
            phase = Phase.WaitingStepVerify;
            phaseUntil = now + (plan != null && planIndex < plan.Length ? VerifyDelayForStep(plan[planIndex]) : 750);
            pollTimer.Interval = 160;
        }

        void ReleaseHeldKeyIfAny()
        {
            if (heldVk == 0) return;
            ushort vk = heldVk;
            bool alt = heldWithAlt;
            heldVk = 0;
            heldWithAlt = false;
            if (input != null)
            {
                input.KeyUp(vk);
                if (alt) input.KeyUp(VK_MENU);
            }
        }

        int VerifyDelayForStep(StepKind step)
        {
            if (engineKind == EngineKind.RpgMakerNw || engineKind == EngineKind.Chromium)
                return step == StepKind.HotkeyF4 ? 950 : 750;
            return 750;
        }

        void TickVerifyStep(long now)
        {
            IntPtr active = RefreshTargetHandle();
            if (active == IntPtr.Zero) { Cancel(); return; }

            if (IsWindowFullscreen(active))
            {
                // TRUE fullscreen confirmed!
                recheckCount = 0;
                phase = Phase.ReEnforce;
                phaseUntil = now + 1500;
                return;
            }

            // If a PopupBorderless attempt failed to reach true fullscreen, restore original styles cleanly
            // rather than leaving a half-broken frame! NEVER fall back to SW_MAXIMIZE.
            if (plan != null && planIndex < plan.Length && plan[planIndex] == StepKind.PopupBorderless)
            {
                RestoreOriginalStyles(active);
                borderlessApplied = false;
            }

            planIndex++;
            if (plan == null || planIndex >= plan.Length)
            {
                Cancel();
                return;
            }

            ExecuteCurrentPlanStep(now);
        }

        void TickReEnforce(long now)
        {
            IntPtr active = RefreshTargetHandle();
            if (active == IntPtr.Zero) { Cancel(); return; }

            if (!IsWindowFullscreen(active))
            {
                if (borderlessApplied)
                {
                    ApplyPopupBorderlessFullscreen(active, context.TargetMonitor, false);
                }
                else
                {
                    // Native fullscreen reverted (e.g. fullscreen splash transitioned into windowed title screen):
                    // restart the native plan once.
                    planIndex = 0;
                    recheckCount = 2;
                    ExecuteCurrentPlanStep(now);
                    return;
                }
            }

            recheckCount++;
            if (recheckCount >= 2)
            {
                Cancel();
                return;
            }
            phaseUntil = now + 1800;
        }

        static StepKind[] BuildPlan(EngineKind kind)
        {
            switch (kind)
            {
                case EngineKind.RpgMakerNw:
                    // NW.js / RPG Maker MV & MZ: native F4 toggles true borderless fullscreen once rpg_core.js loads.
                    // Retry F4 over the boot window (~1s..9s), then try F11 / Alt+Enter, never fake SW_MAXIMIZE.
                    return new StepKind[]
                    {
                        StepKind.HotkeyF4,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyF11,
                        StepKind.HotkeyAltEnter,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyF4
                    };

                case EngineKind.Chromium:
                    return new StepKind[]
                    {
                        StepKind.HotkeyF11,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyAltEnter,
                        StepKind.HotkeyF11,
                        StepKind.HotkeyF4
                    };

                case EngineKind.RpgMakerLegacy:
                    return new StepKind[]
                    {
                        StepKind.HotkeyAltEnter,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyAltEnter,
                        StepKind.HotkeyF4
                    };

                default:
                    // Generic games (Unity, Unreal, Godot, SDL, Flash, DirectX, VN, custom):
                    // 1. Try native fullscreen hotkeys first (Alt+Enter -> F4 -> F11) so engine handles aspect/DPI cleanly.
                    // 2. If game has no fullscreen hotkey at all, apply true WS_POPUP borderless fullscreen.
                    // 3. One late native retry pass in case engine finished booting late.
                    return new StepKind[]
                    {
                        StepKind.HotkeyAltEnter,
                        StepKind.HotkeyF4,
                        StepKind.HotkeyF11,
                        StepKind.PopupBorderless,
                        StepKind.HotkeyAltEnter,
                        StepKind.HotkeyF4
                    };
            }
        }

        static EngineKind DetectEngine(IntPtr hwnd, uint pid, string expectedDir)
        {
            string exePath = QueryProcessPath(pid);
            string exeDir = !String.IsNullOrEmpty(exePath) ? Path.GetDirectoryName(exePath) : null;
            string checkDir = !String.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir) ? exeDir : expectedDir;

            StringBuilder clsSb = new StringBuilder(128);
            GetClassName(hwnd, clsSb, clsSb.Capacity);
            string cls = clsSb.ToString();

            if (!String.IsNullOrEmpty(checkDir) && Directory.Exists(checkDir))
            {
                try
                {
                    bool hasRpgmJs = File.Exists(Path.Combine(Path.Combine(checkDir, "www"), "index.html")) ||
                                     File.Exists(Path.Combine(Path.Combine(checkDir, "js"), "rpg_core.js")) ||
                                     File.Exists(Path.Combine(Path.Combine(checkDir, "js"), "rmmz_core.js")) ||
                                     File.Exists(Path.Combine(Path.Combine(Path.Combine(checkDir, "www"), "js"), "rpg_core.js"));
                    bool hasNw = File.Exists(Path.Combine(checkDir, "nw.dll")) ||
                                 File.Exists(Path.Combine(checkDir, "nw_elf.dll")) ||
                                 File.Exists(Path.Combine(checkDir, "nw_100_percent.pak"));
                    if (hasRpgmJs || hasNw)
                        return EngineKind.RpgMakerNw;

                    bool hasElectron = File.Exists(Path.Combine(Path.Combine(checkDir, "resources"), "app.asar")) ||
                                       File.Exists(Path.Combine(checkDir, "electron.exe"));
                    if (hasElectron)
                        return EngineKind.Chromium;

                    if (Directory.GetFiles(checkDir, "RGSS*.dll").Length > 0 ||
                        File.Exists(Path.Combine(checkDir, "Data.wolf")) ||
                        String.Equals(cls, "RGSS Player", StringComparison.OrdinalIgnoreCase))
                        return EngineKind.RpgMakerLegacy;
                }
                catch { }
            }

            if (cls.StartsWith("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase))
                return EngineKind.Chromium;

            return EngineKind.Generic;
        }

        IntPtr RefreshTargetHandle()
        {
            if (IsValidGameWindow(targetHwnd)) return targetHwnd;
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

        void ApplyPopupBorderlessFullscreen(IntPtr hwnd, Rectangle targetBounds, bool saveOriginals)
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

            // Strip all caption/frame/maximize chrome AND set WS_POPUP for true taskbar-covering borderless fullscreen.
            long newStyle = (style & ~WS_FRAME_MASK) | WS_POPUP;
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

            // Window outer rect must cover the FULL monitor (including taskbar area, NOT just WorkingArea!)
            bool outerCoversMonitor =
                w >= mon.Width - 6 &&
                h >= mon.Height - 6 &&
                Math.Abs(wr.Left - mon.Left) <= 6 &&
                Math.Abs(wr.Top - mon.Top) <= 6;
            if (!outerCoversMonitor) return false;

            // Client area (actual game pixels, excluding titlebar & borders) MUST ALSO cover the full monitor!
            // Transform both (0,0) and (cr.Right, cr.Bottom) via ClientToScreen so DPI-unaware games on
            // high-DPI displays still map cleanly into physical monitor coordinates.
            RECT cr;
            if (GetClientRect(hwnd, out cr))
            {
                POINT topLeft = new POINT { X = cr.Left, Y = cr.Top };
                POINT bottomRight = new POINT { X = cr.Right, Y = cr.Bottom };
                if (ClientToScreen(hwnd, ref topLeft) && ClientToScreen(hwnd, ref bottomRight))
                {
                    int cw = bottomRight.X - topLeft.X;
                    int ch = bottomRight.Y - topLeft.Y;
                    bool clientCoversMonitor =
                        cw >= mon.Width - 6 &&
                        ch >= mon.Height - 6 &&
                        Math.Abs(topLeft.X - mon.Left) <= 6 &&
                        Math.Abs(topLeft.Y - mon.Top) <= 6;
                    return clientCoversMonitor;
                }
            }

            long style = GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64();
            return (style & WS_CAPTION) != WS_CAPTION;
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
