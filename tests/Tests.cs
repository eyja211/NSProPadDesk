using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PadDesk
{
    internal sealed class Recorder : IDesktop
    {
        public int Entered, Returned, Choices, Power, Clicks, Releases, Moves, Wheels, LeftDown, LeftUp, RightDown, RightUp, Volume, VolumeMutes, Keys;
        public int VoiceStarts, VoiceStops, VoiceToggles, LaunchedGames, LastLaunchedIndex = -1, OpenedLibrarySettings;
        public int FakeLibraryCount;
        public bool FakeLaunchSucceeds = true, FakeSwitchToGameMode = true;
        public long Travel;
        public bool Held, FakeVoiceActive;
        public ReturnResult Return = ReturnResult.Done;
        public void EnterDesktop() { Entered++; }
        public ReturnResult BeginReturn() { Returned++; return Return; }
        public ReturnResult CheckReturn() { return Return; }
        public void ChooseWindow() { Choices++; }
        public void ShowDesktop() { }
        public void Keyboard() { }
        public void Shutdown() { Power++; }
        public void Mode(bool desktop) { }
        public void Overlay(Page p, int selected, int progress) { }
        public void Release() { Releases++; Held = false; }
        public void MouseButton(bool left, bool down)
        {
            if (left) { Held = down; if (down) LeftDown++; else LeftUp++; }
            else { if (down) RightDown++; else RightUp++; }
        }
        public void Move(int x, int y) { Moves++; Travel += Math.Abs(x) + Math.Abs(y); }
        public void Scroll(int n) { Wheels += n; }
        public void DoubleClick() { Clicks++; }
        public void Key(ActionKey key)
        {
            if (key == ActionKey.VolumeDown || key == ActionKey.VolumeUp) Volume++;
            else if (key == ActionKey.VolumeMute) VolumeMutes++;
            else Keys++;
        }
        public void VoiceStart(bool dictationMode) { VoiceStarts++; FakeVoiceActive = true; }
        public void VoiceStop() { if (FakeVoiceActive) { VoiceStops++; FakeVoiceActive = false; } }
        public void VoiceToggleMode() { VoiceToggles++; }
        public bool VoiceActive { get { return FakeVoiceActive; } }
        public int LibraryCount { get { return FakeLibraryCount; } }
        public bool LaunchLibraryGame(int index, out bool switchToGameMode)
        {
            LaunchedGames++;
            LastLaunchedIndex = index;
            switchToGameMode = FakeLaunchSucceeds && FakeSwitchToGameMode;
            return FakeLaunchSucceeds;
        }
        public void OpenLibrarySettings() { OpenedLibrarySettings++; }
    }

    internal sealed class Scenario
    {
        public readonly Recorder H = new Recorder();
        public readonly Preferences P = new Preferences();
        public readonly Controller C;
        long now;
        public Scenario() { C = new Controller(H, P); C.Reset(); Hold(0, 180); }
        public void Hold(Button b, int duration, double x = 0, double scroll = 0)
        {
            for (int i = 0; i <= duration; i += 10)
            { now += 10; C.Update(new Pad { Keys = b, X = x, Scroll = scroll }, now); }
        }
        public void Tap(Button b) { Hold(b, 30); Hold(0, 160); }
        public void Toggle()
        {
            Hold(P.Chord ? Button.Minus | Button.Plus : Button.Capture, 1060); Hold(0, 160);
        }
        public void ConfirmPage()
        {
            Tap(Button.Plus); Tap(Button.Up); Hold(Button.A, 1700);
            Tests.Assert(C.Page == Page.Power && H.Power == 0, "opening press cannot confirm shutdown");
        }
    }

    internal static class Tests
    {
        public static void Assert(bool ok, string message)
        { if (!ok) throw new InvalidOperationException(message); }

        static void Routing()
        {
            var s = new Scenario();
            s.Hold(Button.ZR | Button.X | Button.A | Button.Y, 600, 1, 1); s.Tap(Button.Plus); s.Tap(Button.Capture);
            Assert(!s.C.Desktop && s.H.Moves + s.H.Clicks + s.H.LeftDown + s.H.Keys + s.H.Wheels + s.H.VoiceStarts == 0, "game pass-through");
            s.Hold(Button.Capture, 2400); Assert(s.H.Entered == 1, "hold toggles once"); s.Hold(0, 180);
            s.Tap(Button.X); s.Tap(Button.ZL); s.Hold(Button.ZR, 200, 1); s.Hold(0, 100);
            Assert(s.H.Clicks == 1 && s.H.LeftDown == 1 && s.H.LeftUp == 1 && s.H.RightDown == 1 && s.H.RightUp == 1 && s.H.Travel > 0, "mouse routing");
            int moves = s.H.Moves; s.Hold(0, 500, .05); Assert(s.H.Moves == moves, "deadzone");
            s.Hold(0, 600, 0, -.9); Assert(s.H.Wheels > 0, "scroll");
            s.Tap(Button.Plus); s.Tap(Button.A);
            Assert(s.H.Choices == 1 && s.C.Page == Page.Closed && s.H.Keys == 0, "menu consumes A");
            s.Tap(Button.Plus); s.Tap(Button.Up); s.Tap(Button.Up); s.Tap(Button.A); s.Tap(Button.Left); s.Tap(Button.A);
            Assert(s.C.Page == Page.Volume && s.H.Volume == 1 && s.H.VolumeMutes == 1, "volume and mute");
            s.Tap(Button.B); s.Tap(Button.B); s.Tap(Button.A); Assert(s.H.Keys == 1, "desktop Enter");
            s.H.Return = ReturnResult.Missing; s.Toggle();
            Assert(s.C.Desktop && s.H.Choices == 2, "closed target fallback");
            s.H.Return = ReturnResult.Pending; s.Toggle(); s.H.Return = ReturnResult.Missing; s.Hold(0, 200);
            Assert(s.C.Desktop && s.H.Choices == 3, "foreground refusal");
            s.H.Return = ReturnResult.Done; s.Toggle(); Assert(!s.C.Desktop, "restore");
        }

        static void Reconnect()
        {
            var s = new Scenario(); s.Toggle(); s.Hold(Button.ZR, 250, 1); Assert(s.H.Held, "drag held");
            s.C.Reset(); s.Hold(Button.ZR | Button.Capture, 1800); Assert(!s.C.Desktop && !s.H.Held, "disconnect releases and reconnect ignores held");
            s.Hold(0, 170); s.Toggle(); Assert(s.C.Desktop, "rearm");
            s.P.Chord = true; s.Tap(Button.Capture); s.Hold(Button.Plus, 170); s.Hold(Button.Plus | Button.Minus, 450); s.Hold(Button.Plus, 40); s.Hold(0, 170);
            Assert(s.C.Desktop && s.C.Page == Page.Closed, "aborted chord consumes plus");
            s.Toggle(); Assert(!s.C.Desktop, "alternate chord");
        }

        static void Shutdown()
        {
            var s = new Scenario(); s.Toggle(); s.ConfirmPage(); s.Hold(0, 80); s.Hold(Button.A, 600); s.Hold(0, 70);
            s.Hold(Button.A, 1000); s.Hold(Button.B | Button.A, 50); s.Hold(0, 160);
            Assert(s.H.Power == 0 && s.C.Page == Page.Menu, "cancel partial hold"); s.Tap(Button.B);
            s.ConfirmPage(); s.Hold(0, 80); s.Hold(Button.A, 1100); s.C.Reset(); s.Hold(Button.A, 2000);
            Assert(s.H.Power == 0 && s.C.Page == Page.Closed, "disconnect cancels power");
            s.Hold(0, 170); s.Toggle(); s.ConfirmPage(); s.Hold(0, 50); s.Hold(Button.A, 2500);
            Assert(s.H.Power == 1, "one simulated shutdown after fresh full hold");
        }

        static void VoiceAndLibrary()
        {
            // 1. Toggle voice on Y, mouse stays usable while listening, X toggles mode, B stops voice
            var s = new Scenario();
            s.Toggle();
            s.Tap(Button.Y);
            Assert(s.H.VoiceStarts == 1 && s.H.VoiceActive, "Y activates voice in desktop mode");
            int clicksBefore = s.H.Clicks;
            int movesBefore = s.H.Moves;
            s.Hold(0, 160, 0.9);
            Assert(s.H.Moves > movesBefore, "pointer still moves while voice dock is active");
            s.Tap(Button.X);
            Assert(s.H.VoiceToggles == 1 && s.H.Clicks == clicksBefore, "X switches voice mode instead of double click");
            s.Tap(Button.B);
            Assert(!s.H.VoiceActive && s.H.VoiceStops == 1 && s.H.Keys == 0, "B stops voice without sending Escape");

            // 2. Push-to-talk on L shoulder button
            s.P.VoiceKey = (int)VoiceKeyChoice.L;
            s.P.VoiceTrigger = (int)VoiceTriggerMode.PushToTalk;
            s.Hold(Button.L, 300);
            Assert(s.H.VoiceActive, "L push-to-talk active while held");
            s.Hold(0, 160);
            Assert(!s.H.VoiceActive, "L push-to-talk stops on release");

            // 3. Disconnect / Return to game always stops voice
            s.P.VoiceKey = (int)VoiceKeyChoice.Y;
            s.P.VoiceTrigger = (int)VoiceTriggerMode.Toggle;
            s.Tap(Button.Y);
            Assert(s.H.VoiceActive, "voice started again");
            s.Toggle();
            Assert(!s.C.Desktop && !s.H.VoiceActive, "returning to game stops voice");

            // 4. Voice command parser + dynamic game launch + safe shutdown confirm
            var lib = new GameLibrary(null);
            lib.Add(new GameEntry { Name = "黑神话：悟空", VoiceAlias = "黑神话, 悟空", Target = "steam://rungameid/2358720", Source = "Steam", AutoGameMode = true });
            lib.Add(new GameEntry { Name = "艾尔登法环", VoiceAlias = "法环, 老头环", Target = "steam://rungameid/1245620", Source = "Steam", AutoGameMode = true });

            VoiceMatch m1 = VoiceCommandParser.ParseCommand("切换窗口", lib);
            Assert(m1 != null && m1.Action == VoiceAction.ChooseWindow, "parse switch window");
            VoiceMatch m2 = VoiceCommandParser.ParseCommand("大声一点", lib);
            Assert(m2 != null && m2.Action == VoiceAction.VolumeUp, "parse volume up");
            VoiceMatch m3 = VoiceCommandParser.ParseCommand("开始打字", lib);
            Assert(m3 != null && m3.Action == VoiceAction.StartDictation, "parse start dictation");
            VoiceMatch m4 = VoiceCommandParser.ParseCommand("关闭电脑", lib);
            Assert(m4 != null && m4.Action == VoiceAction.OpenPowerConfirm, "parse safe power confirm");
            VoiceMatch m5 = VoiceCommandParser.ParseCommand("打开黑神话", lib);
            Assert(m5 != null && m5.Action == VoiceAction.LaunchGame && m5.GameName == "黑神话：悟空", "parse voice game alias launch");
            VoiceMatch m6 = VoiceCommandParser.ParseCommand("启动老头环", lib);
            Assert(m6 != null && m6.Action == VoiceAction.LaunchGame && m6.GameName == "艾尔登法环", "parse second game alias launch");
            Assert(VoiceCommandParser.ParseDictationControl("停止打字") == VoiceAction.StopVoice, "dictation control stop");
            Assert(VoiceCommandParser.ParseDictationControl("回车") == VoiceAction.Enter, "dictation control enter");

            // Voice shutdown only opens confirmation page and still requires fresh A hold
            s.Toggle();
            s.C.OpenPowerConfirm();
            Assert(s.C.Page == Page.Power && s.H.Power == 0, "voice power opens confirm page safely");
            s.Hold(Button.A, 2000);
            Assert(s.H.Power == 0, "voice power still ignores un-rearmed A");
            s.Hold(0, 180);
            s.Hold(Button.A, 1700);
            Assert(s.H.Power == 1, "fresh A hold completes shutdown");

            // 5. Game library page navigation & launch auto-returns to game mode
            s.Hold(0, 180);
            s.H.FakeLibraryCount = 0;
            s.Tap(Button.Plus); s.Tap(Button.Down); s.Tap(Button.A);
            Assert(s.C.Page == Page.Library, "menu index 1 opens library");
            s.Tap(Button.A);
            Assert(s.H.OpenedLibrarySettings == 1 && s.C.Page == Page.Closed, "empty library opens library settings");

            s.H.FakeLibraryCount = 3;
            s.Tap(Button.Plus); s.Tap(Button.Down); s.Tap(Button.A);
            s.Tap(Button.Down);
            Assert(s.C.Page == Page.Library && s.C.Selection == 1, "library down selects index 1");
            s.Tap(Button.A);
            Assert(s.H.LaunchedGames == 1 && s.H.LastLaunchedIndex == 1 && !s.C.Desktop, "launching game auto-switches to game mode");

            // 6. GameLibrary persistence roundtrip in temp file (including AutoFullscreen + legacy 9-column compatibility)
            string tempFile = Path.Combine(Path.GetTempPath(), "paddesk_test_" + Guid.NewGuid().ToString("N") + ".tsv");
            try
            {
                var saveLib = new GameLibrary(tempFile);
                var list = lib.Snapshot();
                list[0].AutoFullscreen = true;
                list[1].AutoFullscreen = false;
                saveLib.ReplaceAll(list);
                saveLib.Save();
                var loadLib = new GameLibrary(tempFile);
                loadLib.Load();
                Assert(loadLib.Count == 2 && loadLib.GetAt(0).Name == "黑神话：悟空" && loadLib.GetAt(1).VoiceAlias == "法环, 老头环", "library tsv roundtrip");
                Assert(loadLib.GetAt(0).AutoFullscreen && !loadLib.GetAt(1).AutoFullscreen, "AutoFullscreen persists per game");

                // Legacy 9-column TSV row must default AutoFullscreen = true
                File.WriteAllText(tempFile, "# legacy\nid1\t旧收藏游戏\tsteam://rungameid/100\t\t\t\t\tSteam\t1\n", System.Text.Encoding.UTF8);
                loadLib.Load();
                Assert(loadLib.Count == 1 && loadLib.GetAt(0).AutoFullscreen, "legacy tsv defaults AutoFullscreen to true");
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }

            // 7. Overlay 60fps DIB + backdrop cache frame benchmark
            using (var ov = new OverlayForm())
            {
                ov.SetPreferences(new Preferences());
                ov.SetLibrary(lib);
                double avgMs = ov.BenchmarkMenuFrameMs(45);
                Console.WriteLine("INFO overlay menu frame avg: " + avgMs.ToString("0.00") + " ms");
                Assert(avgMs < 14.0, "overlay menu animation frame too slow: " + avgMs.ToString("0.00") + " ms");
            }
        }

        const string Lib = "SDL3.dll";
        [StructLayout(LayoutKind.Explicit, Size = 136)]
        struct VirtualDesc
        {
            [FieldOffset(0)] public uint size;
            [FieldOffset(4)] public ushort type;
            [FieldOffset(8)] public ushort vid;
            [FieldOffset(10)] public ushort pid;
            [FieldOffset(12)] public ushort axes;
            [FieldOffset(14)] public ushort buttons;
            [FieldOffset(28)] public uint buttonMask;
            [FieldOffset(32)] public uint axisMask;
            [FieldOffset(40)] public IntPtr name;
        }
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern uint SDL_AttachVirtualJoystick(ref VirtualDesc desc);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SDL_OpenJoystick(uint id);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern void SDL_CloseJoystick(IntPtr h);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
        static extern bool SDL_SetJoystickVirtualButton(IntPtr h, int b, [MarshalAs(UnmanagedType.I1)] bool down);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
        static extern bool SDL_SetJoystickVirtualAxis(IntPtr h, int axis, short value);
        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_DetachVirtualJoystick(uint id);

        static void VirtualInput()
        {
            var host = new Recorder(); var c = new Controller(host, new Preferences()); bool online = false;
            long t = 0;
            using (var input = new SdlPad(c.Update, delegate(bool on) { online = on; c.Reset(); }, true))
            {
                IntPtr name = Marshal.StringToHGlobalAnsi("Nintendo Switch Pro Controller (test)");
                var desc = new VirtualDesc {
                    size = 136, type = 1, vid = 0x57e, pid = 0x2009, axes = 6, buttons = 16,
                    buttonMask = 65535, axisMask = 63, name = name
                };
                uint device = SDL_AttachVirtualJoystick(ref desc); Marshal.FreeHGlobal(name);
                Assert(device != 0, "attach virtual SDL pad");
                IntPtr joy = SDL_OpenJoystick(device);
                try
                {
                    Action<int> tick = delegate(int ms) { for (int i = 0; i < ms; i += 10) { t += 10; input.Tick(t); } };
                    SDL_SetJoystickVirtualAxis(joy, 4, short.MinValue); SDL_SetJoystickVirtualAxis(joy, 5, short.MinValue);
                    tick(220); Assert(online, "SDL hotplug");
                    SDL_SetJoystickVirtualButton(joy, 15, true); tick(1100);
                    Assert(c.Desktop, "SDL screenshot maps correctly");
                    SDL_SetJoystickVirtualButton(joy, 15, false); tick(200);
                    SDL_SetJoystickVirtualButton(joy, 2, true); tick(20); SDL_SetJoystickVirtualButton(joy, 2, false); tick(60);
                    Assert(host.VoiceActive, "SDL Y button maps to voice toggle");
                    SDL_SetJoystickVirtualButton(joy, 2, true); tick(20); SDL_SetJoystickVirtualButton(joy, 2, false); tick(60);
                    Assert(!host.VoiceActive, "SDL Y button stops voice");
                    SDL_SetJoystickVirtualButton(joy, 3, true); tick(20); SDL_SetJoystickVirtualButton(joy, 3, false); tick(20);
                    SDL_SetJoystickVirtualAxis(joy, 5, short.MaxValue); tick(50); Assert(host.Held && host.Clicks == 1, "SDL trigger and X");
                    SDL_DetachVirtualJoystick(device); tick(100); Assert(!online && !host.Held && !c.Desktop, "SDL detach mid-drag");
                }
                finally { SDL_CloseJoystick(joy); }
            }
        }

        static void SaveComposited(Bitmap overlayBmp, string path)
        {
            using (Bitmap canvas = new Bitmap(overlayBmp.Width + 48, overlayBmp.Height + 48, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(canvas))
            {
                using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new Rectangle(0, 0, canvas.Width, canvas.Height),
                    Color.FromArgb(255, 22, 28, 46), Color.FromArgb(255, 10, 13, 24), 35f))
                    g.FillRectangle(bg, 0, 0, canvas.Width, canvas.Height);
                g.DrawImage(overlayBmp, 24, 24);
                canvas.Save(path, ImageFormat.Png);
            }
        }

        static void RenderPreviews(string outDir)
        {
            Application.EnableVisualStyles();
            Directory.CreateDirectory(outDir);
            var prefs = new Preferences();
            var lib = new GameLibrary(null);
            lib.Add(new GameEntry { Name = "黑神话：悟空", Source = "Steam", VoiceAlias = "黑神话, 悟空", Target = "steam://rungameid/2358720" });
            lib.Add(new GameEntry { Name = "崩坏：星穹铁道", Source = "本地程序", VoiceAlias = "崩铁, 星铁", Target = @"D:\Games\StarRail\StarRail.exe" });
            lib.Add(new GameEntry { Name = "艾尔登法环", Source = "Steam", VoiceAlias = "法环", Target = "steam://rungameid/1245620" });
            lib.Add(new GameEntry { Name = "女神异闻录5 皇家版", Source = "Steam", VoiceAlias = "P5R", Target = "steam://rungameid/1687950" });

            using (var ov = new OverlayForm())
            {
                ov.SetPreferences(prefs);
                ov.SetLibrary(lib);
                using (Bitmap b = ov.RenderSnapshot(Page.Menu, 1, 0, null, null, 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_menu.png"));
                using (Bitmap b = ov.RenderSnapshot(Page.Library, 1, 0, null, null, 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_library.png"));
                using (Bitmap b = ov.RenderSnapshot(Page.Volume, 0, 0, null, null, 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_volume.png"));
                using (Bitmap b = ov.RenderSnapshot(Page.Power, 0, 62, null, null, 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_power.png"));
                using (Bitmap b = ov.RenderSnapshot(Page.Closed, 0, 0, null, "桌面控制   ＋ 快捷菜单   Y 语音", 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_toast.png"));
                var vc = new VoiceStatus {
                    State = VoiceState.ListeningCommands, Dictation = false, AudioLevel = 68,
                    Headline = "正在聆听语音指令…", Detail = "✦ 已识别：「打开黑神话」→ 启动游戏",
                    Hint = "试试说：切窗口 · 静音 · 开始打字 · 打开游戏库", PushToTalk = false, KeyLabel = "Y"
                };
                using (Bitmap b = ov.RenderSnapshot(Page.Closed, 0, 0, vc, null, 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_voice_cmd.png"));
                var vd = new VoiceStatus {
                    State = VoiceState.ListeningDictation, Dictation = true, AudioLevel = 54,
                    Headline = "正在离线听写打字…", Detail = "「晚上一起打怪猎吗…」",
                    Hint = "说「回车」发送 · 说「指令模式」切回 · 按 X 切模式", PushToTalk = false, KeyLabel = "Y"
                };
                using (Bitmap b = ov.RenderSnapshot(Page.Closed, 0, 0, vd, null, 1.25f))
                    SaveComposited(b, Path.Combine(outDir, "preview_voice_dict.png"));
            }

            using (var sf = new SettingsForm(prefs, lib, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, 0))
            {
                sf.Status("手柄已连接 · 桌面控制");
                sf.StartPosition = FormStartPosition.Manual;
                sf.Location = new Point(-3000, -3000);
                sf.Show();
                for (int tab = 0; tab < 3; tab++)
                {
                    sf.SelectTab(tab);
                    Application.DoEvents();
                    using (Bitmap bmp = new Bitmap(sf.Width, sf.Height))
                    {
                        sf.DrawToBitmap(bmp, new Rectangle(0, 0, sf.Width, sf.Height));
                        bmp.Save(Path.Combine(outDir, "preview_settings_" + tab + ".png"), ImageFormat.Png);
                    }
                }
                sf.Close();
            }
            Console.WriteLine("PASS rendered UI previews to " + outDir);
        }

        sealed class LockedF4GameForm : Form
        {
            readonly Stopwatch bootClock = Stopwatch.StartNew();
            readonly int ignoreBeforeMs;
            bool isFs;
            public LockedF4GameForm(int ignoreBeforeMs)
            {
                this.ignoreBeforeMs = ignoreBeforeMs;
                Text = ignoreBeforeMs > 0 ? "Slow-Boot NW.js F4 Test Game" : "Locked F4 Test Game";
                StartPosition = FormStartPosition.CenterScreen;
                FormBorderStyle = FormBorderStyle.FixedSingle;
                MaximizeBox = false;
                ClientSize = new Size(640, 400);
                MaximumSize = new Size(660, 440);
                BackColor = Color.FromArgb(24, 32, 58);
                KeyPreview = true;
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.F4 && !isFs && bootClock.ElapsedMilliseconds >= ignoreBeforeMs)
                {
                    isFs = true;
                    MaximumSize = Size.Empty;
                    FormBorderStyle = FormBorderStyle.None;
                    Bounds = Screen.FromControl(this).Bounds;
                }
            }
        }

        static void RunFullscreenFixture(string mode)
        {
            Application.EnableVisualStyles();
            Form form;
            if (mode == "locked-f4")
                form = new LockedF4GameForm(0);
            else if (mode == "slow-nw-f4")
                form = new LockedF4GameForm(2200);
            else
                form = new Form
                {
                    Text = "Borderless Test Game",
                    StartPosition = FormStartPosition.CenterScreen,
                    FormBorderStyle = FormBorderStyle.Sizable,
                    ClientSize = new Size(640, 400),
                    BackColor = Color.FromArgb(24, 42, 64)
                };
            using (form)
            using (var timeout = new System.Windows.Forms.Timer { Interval = 12000 })
            {
                timeout.Tick += delegate { form.Close(); };
                timeout.Start();
                form.Shown += delegate { form.Activate(); };
                Application.Run(form);
            }
        }

        static void PumpFor(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                Thread.Sleep(15);
            }
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        static void TestAutoFullscreenLive()
        {
            Application.EnableVisualStyles();
            var prev = WindowsDesktop.GetForegroundWindow();
            var input = new InputWriter(delegate { });
            using (var enforcer = new FullscreenEnforcer(input))
            {
                // Case 1: Resizable windowed game with NO fullscreen hotkey -> true WS_POPUP borderless fullscreen
                RunSingleFullscreenCase(enforcer, "resizable", "Case 1 hotkey-less game -> true WS_POPUP borderless fullscreen", 7500);
                // Case 2: Locked-size game that only goes fullscreen on F4
                RunSingleFullscreenCase(enforcer, "locked-f4", "Case 2 locked-size F4 game -> native F4 true fullscreen", 6500);
                // Case 3: Slow-booting RPG Maker NW.js-like game that ignores F4 for 2.2s while loading JS
                RunSingleFullscreenCase(enforcer, "slow-nw-f4", "Case 3 slow-boot NW.js F4 game -> delayed native F4 true fullscreen", 8500);
            }
            if (prev != IntPtr.Zero) SetForegroundWindow(prev);
        }

        static void RunSingleFullscreenCase(FullscreenEnforcer enforcer, string mode, string label, int timeoutMs)
        {
            var fakeEntry = new GameEntry { Name = label, Target = Application.ExecutablePath, AutoFullscreen = true };
            var ctx = enforcer.CaptureContext(fakeEntry, Screen.PrimaryScreen);
            var psi = new ProcessStartInfo(Application.ExecutablePath, "--fs-fixture " + mode)
            {
                UseShellExecute = false
            };
            using (var child = Process.Start(psi))
            {
                try
                {
                    enforcer.BeginTracking(ctx, child.Id);
                    bool becameFs = false;
                    IntPtr tracked = IntPtr.Zero;
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < timeoutMs)
                    {
                        PumpFor(50);
                        if (enforcer.TrackedWindow != IntPtr.Zero) tracked = enforcer.TrackedWindow;
                        if (tracked != IntPtr.Zero && FullscreenEnforcer.IsWindowFullscreen(tracked))
                        {
                            becameFs = true;
                            break;
                        }
                    }
                    enforcer.Cancel();
                    Assert(becameFs, "FAILED: " + label);
                    Console.WriteLine("PASS " + label);
                }
                finally
                {
                    enforcer.Cancel();
                    try { if (!child.HasExited) { child.CloseMainWindow(); child.WaitForExit(1000); } } catch { }
                    try { if (!child.HasExited) child.Kill(); } catch { }
                }
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length != 0 && args[0] == "--window-fixture") { DesktopTest.RunFixture(); return 0; }
                if (args.Length >= 2 && args[0] == "--fs-fixture") { RunFullscreenFixture(args[1]); return 0; }
                if (args.Length != 0 && args[0] == "--test-fullscreen") { TestAutoFullscreenLive(); return 0; }
                if (args.Length != 0 && args[0] == "--windows") { DesktopTest.Run(); return 0; }
                if (args.Length >= 2 && args[0] == "--render-previews") { RenderPreviews(args[1]); return 0; }
                Routing(); Console.WriteLine("PASS game/desktop, pointer, menu, volume mute, window fallback");
                Reconnect(); Console.WriteLine("PASS alternate chord, disconnect, rearm");
                Shutdown(); Console.WriteLine("PASS power confirmation, cancellation, disconnect, one simulated request");
                VoiceAndLibrary(); Console.WriteLine("PASS voice toggle/PTT, command parser, game aliases, safe power confirm, game library & 60fps overlay");
                VirtualInput(); Console.WriteLine("PASS native SDL3 virtual joystick (including Y voice button) to actions");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
