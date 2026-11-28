using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8.1")]
[assembly: System.Reflection.AssemblyTitle("手柄桌面")]
[assembly: System.Reflection.AssemblyDescription("Nintendo Switch Pro Controller 二次元桌面控制台")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

namespace PadDesk
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            bool owner;
            using (var mutex = new Mutex(true, @"Local\NSProPadDesk.1", out owner))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\NSProPadDesk.Open.1"))
            {
                if (!owner) { activate.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try
                {
                    using (var tray = new TrayApp(activate)) Application.Run(tray);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("手柄桌面无法运行。\r\n" + ex.Message, "手柄桌面", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }

    internal sealed class TrayApp : ApplicationContext
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Preferences prefs = new Preferences();
        readonly GameLibrary library = new GameLibrary();
        readonly OverlayForm overlay = new OverlayForm();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 250 };
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly ToolStripMenuItem state = new ToolStripMenuItem { Enabled = false };
        readonly EventWaitHandle activate;
        readonly WindowsDesktop windows;
        readonly Controller controls;
        readonly VoiceEngine voice;
        readonly SdlPad sdl;
        SettingsForm settings;
        bool connected, desktop, locked, suspended, disposed;
        string status;

        public TrayApp(EventWaitHandle activate)
        {
            this.activate = activate;
            bool first = prefs.Load();
            library.Load();
            overlay.SetPreferences(prefs);
            overlay.SetLibrary(library);
            IntPtr dispatchHandle = overlay.Handle;
            if (dispatchHandle == IntPtr.Zero) throw new InvalidOperationException("Overlay handle creation failed");

            windows = new WindowsDesktop(prefs, overlay, clock, Mode, Report, PowerOff, library, delegate { OpenSettings(2); });
            controls = new Controller(windows, prefs);
            voice = new VoiceEngine(
                prefs,
                library,
                Dispatch,
                OnVoiceStatus,
                OnVoiceCommand,
                OnDictatedText,
                windows.TriggerWinVoiceTyping);
            windows.AttachVoice(voice);

            sdl = new SdlPad(delegate(Pad p, long t) { if (!locked && !suspended) controls.Update(p, t); }, Connection);

            menu.Renderer = new Theme.AnimeMenuRenderer();
            menu.ShowImageMargin = false;
            menu.BackColor = Theme.BgCard;
            menu.ForeColor = Theme.TextPrimary;
            menu.Font = new Font("Microsoft YaHei UI", 9.5f);
            menu.Padding = new Padding(4, 6, 4, 6);

            menu.Items.Add(state);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("✦ 控制台与设置…", null, delegate { OpenSettings(0); });
            menu.Items.Add("♪ 语音指令与打字…", null, delegate { OpenSettings(1); });
            menu.Items.Add("★ 管理游戏库…", null, delegate { OpenSettings(2); });
            menu.Items.Add("查看按键图", null, delegate { Guide(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitThread(); });

            tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenSettings(0); };
            tray.Visible = true;
            Refresh();

            SystemEvents.SessionSwitch += SessionChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            Application.ApplicationExit += AppExit;
            timer.Tick += Tick;
            timer.Start();
            if (first)
                tray.ShowBalloonTip(4500, "手柄桌面已待命", "长按方形截图键 1 秒接管桌面，按 Y 键开启语音控制。双击托盘图标打开控制台。", ToolTipIcon.Info);
        }

        void OnVoiceStatus(VoiceStatus st)
        {
            if (disposed) return;
            overlay.ShowVoice(windows.Display(), st);
        }

        void OnVoiceCommand(VoiceMatch match)
        {
            if (disposed || !desktop || locked || suspended) return;
            windows.ExecuteVoiceAction(match, controls);
        }

        void OnDictatedText(string text)
        {
            if (disposed || !desktop || locked || suspended) return;
            windows.TypeText(text);
        }

        void OnSettingsChanged()
        {
            overlay.SetPreferences(prefs);
            voice.ReloadGameGrammar();
            controls.SettingsChanged();
        }

        void OnLibraryChanged()
        {
            overlay.SetLibrary(library);
            voice.ReloadGameGrammar();
            if (controls.Page == Page.Library)
                overlay.ShowPage(windows.Display(), Page.Library, Math.Min(controls.Selection, Math.Max(0, library.Count - 1)), 0);
        }

        void AppExit(object sender, EventArgs e)
        {
            voice.Stop(false);
            voice.StopTest();
            windows.Release();
        }

        void Dispatch(Action a)
        {
            if (disposed) return;
            try { overlay.BeginInvoke((MethodInvoker)delegate { if (!disposed) a(); }); }
            catch (InvalidOperationException) { }
        }

        void SessionChanged(object s, SessionSwitchEventArgs e)
        {
            if (e.Reason != SessionSwitchReason.SessionLock && e.Reason != SessionSwitchReason.SessionUnlock) return;
            Dispatch(delegate {
                locked = e.Reason == SessionSwitchReason.SessionLock;
                voice.Stop(false);
                voice.StopTest();
                controls.Reset();
            });
        }

        void PowerChanged(object s, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Suspend && e.Mode != PowerModes.Resume) return;
            Dispatch(delegate {
                suspended = e.Mode == PowerModes.Suspend;
                voice.Stop(false);
                voice.StopTest();
                controls.Reset();
            });
        }

        void Tick(object sender, EventArgs e)
        {
            windows.Input.Retry();
            sdl.Tick(clock.ElapsedMilliseconds);
            if (activate.WaitOne(0)) OpenSettings(0);
            Refresh();
        }

        void Refresh()
        {
            string label = connected ? (desktop ? "手柄已连接 · 桌面控制" : "手柄已连接 · 游戏模式") :
                (sdl != null && sdl.Status != null ? sdl.Status : "等待蓝牙 Pro Controller");
            if (label == status) return;
            status = label;
            state.Text = "✦ " + label;
            tray.Text = "手柄桌面 · " + label;
            if (settings != null && !settings.IsDisposed) settings.Status(label);
        }

        void Report(string message)
        {
            if (disposed) return;
            overlay.Toast(windows.Display(), message);
            tray.ShowBalloonTip(3200, "手柄桌面", message, ToolTipIcon.Info);
        }

        void Mode(bool enabled)
        {
            bool changed = desktop != enabled;
            desktop = enabled;
            if (!enabled) voice.Stop(false);
            Refresh();
            if (changed && connected && !locked && !suspended && !disposed)
            {
                string vKey = prefs.VoiceKeyLabel;
                string hint = enabled
                    ? (prefs.VoiceButton != Button.None
                        ? "桌面控制   ＋ 快捷菜单   " + vKey + " 语音"
                        : "桌面控制   ＋ 打开快捷菜单")
                    : "已切换至游戏模式";
                overlay.Toast(windows.Display(), hint);
            }
        }

        void Connection(bool online)
        {
            connected = online;
            timer.Interval = online ? 15 : 250;
            controls.Reset();
            Refresh();
            if (online && !disposed && !locked && !suspended)
                overlay.Toast(windows.Display(),
                    prefs.Chord ? "手柄已连接   长按 − 与 ＋ 接管" : "手柄已连接   长按截图键接管");
        }

        void Guide()
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(Application.StartupPath, "按键图.html")) { UseShellExecute = true }); }
            catch (Exception ex) { Report(ex.Message); }
        }

        string LaunchGameFromSettings(GameEntry entry)
        {
            string err;
            return windows.LaunchGameEntry(entry, out err) ? null : (err ?? "未知错误");
        }

        void OpenSettings(int tab)
        {
            if (settings == null || settings.IsDisposed)
            {
                settings = new SettingsForm(
                    prefs,
                    library,
                    OnSettingsChanged,
                    OnLibraryChanged,
                    Guide,
                    voice.StartTest,
                    voice.StopTest,
                    tab,
                    LaunchGameFromSettings);
            }
            else
            {
                settings.RefreshLibraryView();
                settings.SelectTab(tab);
            }
            settings.Status(status);
            settings.Show();
            settings.Activate();
        }

        void PowerOff()
        {
            try
            {
                var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 0")
                { CreateNoWindow = true, UseShellExecute = false };
                var process = new Process { StartInfo = info, EnableRaisingEvents = true };
                process.Exited += delegate {
                    int code = process.ExitCode;
                    process.Dispose();
                    if (code != 0) Dispatch(delegate { Report("Windows 未接受关机请求（" + code + "）"); });
                };
                process.Start();
            }
            catch (Exception ex) { Report("关机请求失败 · " + ex.Message); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                timer.Stop();
                timer.Dispose();
                SystemEvents.SessionSwitch -= SessionChanged;
                SystemEvents.PowerModeChanged -= PowerChanged;
                Application.ApplicationExit -= AppExit;
                voice.Dispose();
                windows.Release();
                windows.Dispose();
                sdl.Dispose();
                windows.Release();
                if (settings != null) settings.Dispose();
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                overlay.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
