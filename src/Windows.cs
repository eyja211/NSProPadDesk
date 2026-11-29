using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PadDesk
{
    internal sealed class InputWriter
    {
        [StructLayout(LayoutKind.Sequential)] struct Mouse { public int x, y; public uint data, flags, time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct Keyboard { public ushort vk, scan; public uint flags, time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct Payload
        {
            [FieldOffset(0)] public Mouse mouse;
            [FieldOffset(0)] public Keyboard key;
        }
        [StructLayout(LayoutKind.Sequential)] struct Input { public uint type; public Payload value; }
        [DllImport("user32", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32")] static extern uint MapVirtualKey(uint uCode, uint uMapType);
        readonly HashSet<ushort> keys = new HashSet<ushort>();
        bool left, right, cleanup;
        readonly Action error;
        public InputWriter(Action error) { this.error = error; }

        static Input M(uint flags, int x = 0, int y = 0, int data = 0)
        {
            return new Input { value = new Payload { mouse = new Mouse { flags = flags, x = x, y = y, data = unchecked((uint)data) } } };
        }

        static Input K(ushort vk, bool up)
        {
            bool extended = vk == 0x5b || vk == 0x21 || vk == 0x22 ||
                            (vk >= 0x25 && vk <= 0x28) ||
                            (vk >= 0xad && vk <= 0xb3);
            ushort scan = (ushort)MapVirtualKey(vk, 0);
            return new Input { type = 1, value = new Payload { key = new Keyboard { vk = vk, scan = scan, flags = (up ? 2u : 0u) | (extended ? 1u : 0u) } } };
        }

        static Input U(char ch, bool up)
        {
            return new Input { type = 1, value = new Payload { key = new Keyboard { vk = 0, scan = (ushort)ch, flags = 4u | (up ? 2u : 0u) } } };
        }

        bool Write(params Input[] seq)
        {
            if (seq == null || seq.Length == 0) return true;
            uint sent = SendInput((uint)seq.Length, seq, Marshal.SizeOf(typeof(Input)));
            for (int i = 0; i < sent; i++)
            {
                Input ev = seq[i];
                if (ev.type == 1)
                {
                    if ((ev.value.key.flags & 4u) != 0) continue; // KEYEVENTF_UNICODE does not track VK state
                    if ((ev.value.key.flags & 2u) != 0) keys.Remove(ev.value.key.vk);
                    else keys.Add(ev.value.key.vk);
                }
                else switch (ev.value.mouse.flags)
                {
                    case 2: left = true; break;
                    case 4: left = false; break;
                    case 8: right = true; break;
                    case 16: right = false; break;
                }
            }
            if (sent == seq.Length) return true;
            cleanup = true;
            error();
            return false;
        }

        public void Release()
        {
            if (left) Write(M(4));
            if (right) Write(M(16));
            foreach (ushort key in new List<ushort>(keys)) Write(K(key, true));
            cleanup = left || right || keys.Count != 0;
        }

        public void Retry() { if (cleanup) Release(); }

        public void MouseButton(bool primary, bool down)
        {
            if (cleanup || (primary ? left : right) == down) return;
            Write(M(primary ? (down ? 2u : 4u) : (down ? 8u : 16u)));
        }

        public void Move(int x, int y) { if (!cleanup) Write(M(1, x, y)); }
        public void Wheel(int n) { if (!cleanup) Write(M(0x800, 0, 0, n * 120)); }
        public void DoubleClick() { if (!cleanup && !left && !right) Write(M(2), M(4), M(2), M(4)); }
        public void Key(ushort key) { if (!cleanup) Write(K(key, false), K(key, true)); }
        public void KeyDown(ushort key) { if (!cleanup) Write(K(key, false)); }
        public void KeyUp(ushort key) { if (!cleanup) Write(K(key, true)); }

        public void Shortcut(ushort modifier, ushort key)
        {
            if (cleanup) return;
            Write(K(modifier, false), K(key, false), K(key, true), K(modifier, true));
        }

        public void Shortcut(ushort mod1, ushort mod2, ushort key)
        {
            if (cleanup) return;
            Write(K(mod1, false), K(mod2, false), K(key, false), K(key, true), K(mod2, true), K(mod1, true));
        }

        public void Text(string text)
        {
            if (cleanup || String.IsNullOrEmpty(text)) return;
            List<Input> batch = new List<Input>(64);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    batch.Add(K(0x0d, false));
                    batch.Add(K(0x0d, true));
                }
                else
                {
                    batch.Add(U(ch, false));
                    batch.Add(U(ch, true));
                }
                if (batch.Count >= 64)
                {
                    if (!Write(batch.ToArray())) return;
                    batch.Clear();
                }
            }
            if (batch.Count > 0) Write(batch.ToArray());
        }
    }

    internal sealed class WindowsDesktop : IDesktop, IDisposable
    {
        [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);

        readonly Preferences prefs;
        readonly GameLibrary library;
        public readonly InputWriter Input;
        readonly FullscreenEnforcer fullscreen;
        readonly Stopwatch clock;
        readonly OverlayForm overlay;
        readonly Action<bool> mode;
        readonly Action<string> report;
        readonly Action power;
        readonly Action openLibrarySettings;
        VoiceEngine voice;
        IntPtr target;
        uint pid;
        long returnDeadline, lastInputError = -10000;
        string gameScreen;

        public WindowsDesktop(
            Preferences prefs,
            OverlayForm overlay,
            Stopwatch clock,
            Action<bool> mode,
            Action<string> report,
            Action power,
            GameLibrary library = null,
            Action openLibrarySettings = null)
        {
            this.prefs = prefs;
            this.library = library;
            this.overlay = overlay;
            this.clock = clock;
            this.mode = mode;
            this.report = report;
            this.power = power;
            this.openLibrarySettings = openLibrarySettings;
            Input = new InputWriter(delegate {
                if (clock.ElapsedMilliseconds - lastInputError > 5000)
                {
                    lastInputError = clock.ElapsedMilliseconds;
                    report("Windows 未接收输入，请切回普通权限窗口");
                }
            });
            fullscreen = new FullscreenEnforcer(Input);
        }

        public void Dispose()
        {
            fullscreen.Dispose();
        }

        public void AttachVoice(VoiceEngine engine)
        {
            voice = engine;
        }

        public Screen Display()
        {
            Screen[] screens = Screen.AllScreens;
            foreach (Screen s in screens) if (s.DeviceName == prefs.Display) return s;
            foreach (Screen s in screens) if (s.DeviceName == gameScreen) return s;
            return Screen.FromPoint(Cursor.Position);
        }

        static bool IsShell(IntPtr h)
        {
            if (h == IntPtr.Zero) return true;
            var name = new StringBuilder(120);
            GetClassName(h, name, name.Capacity);
            string cls = name.ToString();
            return cls == "WorkerW" || cls == "Progman" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
        }

        public void EnterDesktop()
        {
            fullscreen.Cancel();
            IntPtr h = GetForegroundWindow();
            target = IsShell(h) ? IntPtr.Zero : h;
            gameScreen = target == IntPtr.Zero ? Screen.FromPoint(Cursor.Position).DeviceName : Screen.FromHandle(h).DeviceName;
            if (target != IntPtr.Zero)
            {
                GetWindowThreadProcessId(target, out pid);
                ShowDesktop();
            }
            Screen display = Display();
            Rectangle r = display.WorkingArea;
            if (!display.Bounds.Contains(Cursor.Position))
                Cursor.Position = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        }

        public void ShowDesktop()
        {
            if (!IsShell(GetForegroundWindow())) Input.Shortcut(0x5b, 0x44);
        }

        bool ValidTarget()
        {
            uint current;
            return IsWindow(target) && GetWindowThreadProcessId(target, out current) != 0 && current == pid;
        }

        public ReturnResult BeginReturn()
        {
            if (target == IntPtr.Zero) return ReturnResult.Done;
            if (!ValidTarget()) return MissingTarget();
            if (IsIconic(target)) ShowWindowAsync(target, 9);
            SetForegroundWindow(target);
            returnDeadline = clock.ElapsedMilliseconds + 650;
            return CheckReturn();
        }

        public ReturnResult CheckReturn()
        {
            if (ValidTarget() && GetForegroundWindow() == target && !IsIconic(target))
            {
                target = IntPtr.Zero;
                return ReturnResult.Done;
            }
            if (ValidTarget() && clock.ElapsedMilliseconds < returnDeadline) return ReturnResult.Pending;
            return MissingTarget();
        }

        ReturnResult MissingTarget()
        {
            target = IntPtr.Zero;
            overlay.Toast(Display(), "原窗口无法恢复，请另选窗口");
            return ReturnResult.Missing;
        }

        public void ChooseWindow() { Input.Shortcut(0x5b, 9); }

        public void Keyboard()
        {
            try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "osk.exe")) { UseShellExecute = true }); }
            catch (Exception ex) { report("屏幕键盘启动失败 · " + ex.Message); }
        }

        public void TriggerWinVoiceTyping()
        {
            Input.Shortcut(0x5b, 0x48); // Win + H
            overlay.Toast(Display(), "已唤起 Win11 语音打字（Win+H）");
        }

        public void TypeText(string text)
        {
            Input.Text(text);
        }

        public void Shutdown() { power(); }
        public void Mode(bool desktop) { mode(desktop); }
        public void Overlay(Page page, int selection, int progress) { overlay.ShowPage(Display(), page, selection, progress); }
        public void Release() { Input.Release(); }
        public void MouseButton(bool left, bool down) { Input.MouseButton(left, down); }
        public void Move(int x, int y) { Input.Move(x, y); }
        public void Scroll(int n) { Input.Wheel(n); }
        public void DoubleClick() { Input.DoubleClick(); }

        static readonly ushort[] VirtualKeys = {
            0x26, // Up
            0x28, // Down
            0x25, // Left
            0x27, // Right
            0x0d, // Enter
            0x1b, // Escape
            0xaf, // VolumeUp
            0xae, // VolumeDown
            0xad, // VolumeMute
            0xb3, // MediaPlayPause
            0xb0, // MediaNext
            0xb1, // MediaPrev
            0x21, // PageUp
            0x22, // PageDown
            0x08, // Backspace
            0x74  // F5
        };

        public void Key(ActionKey key) { Input.Key(VirtualKeys[(int)key]); }

        public void VoiceStart(bool dictationMode)
        {
            if (voice != null) voice.Start(dictationMode);
        }

        public void VoiceStop()
        {
            if (voice != null && voice.Active) voice.Stop(false);
        }

        public void VoiceToggleMode()
        {
            if (voice != null) voice.ToggleMode();
        }

        public bool VoiceActive { get { return voice != null && voice.Active; } }

        public int LibraryCount { get { return library != null ? library.Count : 0; } }

        public bool LaunchGameEntry(GameEntry entry, out string error)
        {
            error = null;
            if (entry == null) { error = "未找到游戏条目"; return false; }
            FullscreenEnforcer.LaunchContext ctx = entry.AutoFullscreen
                ? fullscreen.CaptureContext(entry, Display())
                : null;
            int launchedPid;
            if (!GameLibrary.Launch(entry, out launchedPid, out error)) return false;
            if (ctx != null) fullscreen.BeginTracking(ctx, launchedPid);
            return true;
        }

        public bool LaunchLibraryGame(int index, out bool switchToGameMode)
        {
            switchToGameMode = false;
            if (library == null) return false;
            GameEntry entry = library.GetAt(index);
            if (entry == null) return false;
            string err;
            if (!LaunchGameEntry(entry, out err))
            {
                report("启动失败 · " + err);
                return false;
            }
            switchToGameMode = entry.AutoGameMode;
            overlay.Toast(Display(), entry.AutoFullscreen
                ? "正在启动《" + entry.Name + "》· 自动全屏"
                : "正在启动《" + entry.Name + "》");
            return true;
        }

        public void OpenLibrarySettings()
        {
            if (openLibrarySettings != null) openLibrarySettings();
        }

        public void ExecuteVoiceAction(VoiceMatch match, Controller controller)
        {
            if (match == null) return;
            switch (match.Action)
            {
                case VoiceAction.ChooseWindow: ChooseWindow(); break;
                case VoiceAction.AltTab: Input.Shortcut(0x12, 0x09); break;
                case VoiceAction.ShowDesktop: ShowDesktop(); break;
                case VoiceAction.CloseWindow: Input.Shortcut(0x12, 0x73); break;
                case VoiceAction.MaximizeWindow: Input.Shortcut(0x5b, 0x26); break;
                case VoiceAction.MinimizeWindow: Input.Shortcut(0x5b, 0x28); break;
                case VoiceAction.ReturnToGame:
                    if (controller != null) controller.RequestReturnToGame();
                    break;
                case VoiceAction.OpenLibrary:
                    if (controller != null) controller.OpenLibrary();
                    break;
                case VoiceAction.OpenMenu:
                    if (controller != null) controller.OpenMenu();
                    break;
                case VoiceAction.OpenKeyboard: Keyboard(); break;
                case VoiceAction.OpenPowerConfirm:
                    if (controller != null) controller.OpenPowerConfirm();
                    break;
                case VoiceAction.LaunchGame:
                    if (library != null && !String.IsNullOrEmpty(match.GameName))
                    {
                        GameEntry g = library.FindByVoiceText(match.GameName);
                        if (g != null)
                        {
                            string err;
                            if (LaunchGameEntry(g, out err))
                            {
                                if (voice != null && voice.Active) voice.Stop(false);
                                overlay.Toast(Display(), g.AutoFullscreen
                                    ? "正在启动《" + g.Name + "》· 自动全屏"
                                    : "正在启动《" + g.Name + "》");
                                if (g.AutoGameMode && controller != null) controller.SwitchToGameMode();
                            }
                            else report("启动失败 · " + err);
                        }
                    }
                    break;
                case VoiceAction.VolumeUp:
                    Key(ActionKey.VolumeUp); Key(ActionKey.VolumeUp); Key(ActionKey.VolumeUp);
                    break;
                case VoiceAction.VolumeDown:
                    Key(ActionKey.VolumeDown); Key(ActionKey.VolumeDown); Key(ActionKey.VolumeDown);
                    break;
                case VoiceAction.VolumeMute: Key(ActionKey.VolumeMute); break;
                case VoiceAction.MediaPlayPause: Key(ActionKey.MediaPlayPause); break;
                case VoiceAction.MediaNext: Key(ActionKey.MediaNext); break;
                case VoiceAction.MediaPrev: Key(ActionKey.MediaPrev); break;
                case VoiceAction.CloseTab: Input.Shortcut(0x11, 0x57); break;
                case VoiceAction.NewTab: Input.Shortcut(0x11, 0x54); break;
                case VoiceAction.ReopenTab: Input.Shortcut(0x11, 0x10, 0x54); break;
                case VoiceAction.RefreshPage: Key(ActionKey.F5); break;
                case VoiceAction.BrowserBack: Input.Shortcut(0x12, 0x25); break;
                case VoiceAction.BrowserForward: Input.Shortcut(0x12, 0x27); break;
                case VoiceAction.PageUp: Key(ActionKey.PageUp); break;
                case VoiceAction.PageDown: Key(ActionKey.PageDown); break;
                case VoiceAction.Enter: Key(ActionKey.Enter); break;
                case VoiceAction.Escape: Key(ActionKey.Escape); break;
                case VoiceAction.Copy: Input.Shortcut(0x11, 0x43); break;
                case VoiceAction.Paste: Input.Shortcut(0x11, 0x56); break;
                case VoiceAction.SelectAll: Input.Shortcut(0x11, 0x41); break;
                case VoiceAction.Undo: Input.Shortcut(0x11, 0x5a); break;
                case VoiceAction.Backspace: Key(ActionKey.Backspace); break;
                case VoiceAction.Screenshot: Input.Shortcut(0x5b, 0x10, 0x53); break;
                case VoiceAction.StartDictation:
                    if (voice != null) voice.Start(true);
                    break;
                case VoiceAction.SwitchToCommands:
                    if (voice != null) voice.Start(false);
                    break;
                case VoiceAction.StopVoice:
                    if (voice != null) voice.Stop(false);
                    break;
            }
        }
    }
}
