using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PadDesk
{
    internal sealed class OverlayForm : Form
    {
        public static readonly string[] Items =
        {
            "切换应用", "游戏库", "显示桌面", "语音输入", "屏幕键盘", "系统音量", "关闭电脑"
        };

        enum VisualMode { None, Modal, Toast, Voice }

        struct RenderState
        {
            public VisualMode Mode;
            public Page Page;
            public int Selected;
            public float SmoothSelect;
            public int LibraryScroll;
            public float SmoothLibraryScroll;
            public int Progress;
            public string ToastText;
            public VoiceStatus Voice;
            public float AudioLevel;
            public float[] EqBars;
            public float Phase;
            public int VolumePercent;
            public bool VolumeMuted;
            public bool VolumeValid;
        }

        struct KeyHint
        {
            public string Key;
            public string Text;
            public Color Accent;
            public KeyHint(string key, string text, Color accent)
            {
                Key = key;
                Text = text;
                Accent = accent;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint
        {
            public int X;
            public int Y;
            public NativePoint(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeSize
        {
            public int Width;
            public int Height;
            public NativeSize(int w, int h) { Width = w; Height = h; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BlendFunction
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfoHeader
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        const byte AC_SRC_OVER = 0x00;
        const byte AC_SRC_ALPHA = 0x01;
        const int ULW_ALPHA = 0x00000002;
        const float ShadowPad = 14f;
        const int VisibleLibraryRows = 5;
        const int EqBarCount = 16;
        const int HighFpsIntervalMs = 14;
        const int IdleFpsIntervalMs = 50;

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr h, int command);
        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr m, int kind, out uint x, out uint y);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref NativePoint pptDst,
            ref NativeSize psize,
            IntPtr hdcSrc,
            ref NativePoint pptSrc,
            int crKey,
            ref BlendFunction pblend,
            int dwFlags);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
        [DllImport("winmm.dll")]
        static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")]
        static extern uint timeEndPeriod(uint period);

        readonly Timer toastTimer = new Timer { Interval = 2200 };
        readonly Timer animTimer = new Timer { Interval = HighFpsIntervalMs };
        readonly Stopwatch animClock = Stopwatch.StartNew();

        readonly Font fontTitle = new Font("Microsoft YaHei UI", 22f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontTag = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontItem = new Font("Microsoft YaHei UI", 17.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontItemNormal = new Font("Microsoft YaHei UI", 16.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font fontSub = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font fontBadge = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontKey = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontKeyLabel = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        readonly Font fontHero = new Font("Microsoft YaHei UI", 36f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontToast = new Font("Microsoft YaHei UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontVoiceHead = new Font("Microsoft YaHei UI", 16.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        readonly Font fontVoiceDetail = new Font("Microsoft YaHei UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);

        readonly Image mascotIdle;
        readonly Image mascotListen;
        readonly Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.Ordinal);
        readonly float[] eqBars = new float[EqBarCount];

        GameLibrary library;
        Preferences prefs;
        Page page = Page.Closed;
        VisualMode currentMode = VisualMode.None;
        VoiceStatus voiceStatus;
        Screen activeScreen;
        Screen voiceScreen;
        string toast = "";
        int selected;
        int progress;
        int libraryScroll;
        float smoothSelect;
        float smoothSelectVel;
        float smoothLibraryScroll;
        float smoothScrollVel;
        float smoothAudioLevel;
        float pulsePhase;
        float scale = 1f;
        int winX, winY, winW, winH;
        bool visible;
        bool highResTimerActive;
        long lastAnimMs;
        long lastVolumePollMs;
        int cachedVolume = -1;
        bool cachedMuted;
        bool cachedVolumeValid;

        // Persistent zero-copy 32bpp premultiplied ARGB DIB surface for UpdateLayeredWindow
        IntPtr surfaceDc;
        IntPtr surfaceBmp;
        IntPtr surfaceOldBmp;
        IntPtr surfaceBits;
        Bitmap surfaceBitmap;
        int surfaceW, surfaceH;

        // Pre-rendered static backdrop cache (glass card, radial aurora glows, shadow, avatar, footer)
        Bitmap backdropCache;
        string backdropKey;

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = Size.Empty;
            MaximumSize = Size.Empty;

            mascotIdle = Theme.LoadEmbeddedImage("PadDesk.mascot_idle.png");
            mascotListen = Theme.LoadEmbeddedImage("PadDesk.mascot_listen.png");

            toastTimer.Tick += OnToastTick;
            animTimer.Tick += OnAnimTick;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x08000000; // WS_DISABLED
                cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) // WM_NCHITTEST
            {
                m.Result = new IntPtr(-1); // HTTRANSPARENT
                return;
            }
            if (m.Msg == 0x21) // WM_MOUSEACTIVATE
            {
                m.Result = new IntPtr(3); // MA_NOACTIVATE
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Layered window pixels are supplied exclusively via UpdateLayeredWindow.
        }

        public void SetLibrary(GameLibrary library)
        {
            this.library = library;
            ClearIconCache();
            if (visible && currentMode == VisualMode.Modal && (page == Page.Menu || page == Page.Library))
            {
                EnsureLibrarySelectionBounds();
                PushLiveFrame();
            }
        }

        public void SetPreferences(Preferences prefs)
        {
            this.prefs = prefs;
            InvalidateBackdropCache();
            if (visible && (currentMode == VisualMode.Modal && page == Page.Menu || currentMode == VisualMode.Voice))
                PushLiveFrame();
        }

        public void ShowPage(Screen screen, Page next, int selection, int percent)
        {
            toastTimer.Stop();
            bool pageChanged = next != page;
            int prevSelected = selected;
            page = next;

            if (page == Page.Menu)
                selected = Math.Max(0, Math.Min(Items.Length - 1, selection));
            else if (page == Page.Library)
            {
                int count = library != null ? library.Count : 0;
                selected = count > 0 ? Math.Max(0, Math.Min(count - 1, selection)) : 0;
            }
            else
                selected = Math.Max(0, selection);

            progress = Math.Max(0, Math.Min(100, percent));

            if (pageChanged)
            {
                smoothSelect = selected;
                smoothSelectVel = 0f;
            }
            else if (selected != prevSelected)
            {
                // Nudge immediately by one micro-step so highlight begins gliding on the very press frame (0ms lag).
                StepSpring(ref smoothSelect, ref smoothSelectVel, selected, 28f, 0.012f);
            }

            if (page == Page.Library)
            {
                if (pageChanged)
                {
                    libraryScroll = 0;
                    EnsureLibrarySelectionBounds();
                    smoothLibraryScroll = libraryScroll;
                    smoothScrollVel = 0f;
                }
                else
                {
                    EnsureLibrarySelectionBounds();
                    if (Math.Abs(libraryScroll - smoothLibraryScroll) > 0.002f)
                        StepSpring(ref smoothLibraryScroll, ref smoothScrollVel, libraryScroll, 24f, 0.012f);
                }
            }

            if (page == Page.Closed)
            {
                if (IsVoiceVisibleState(voiceStatus))
                {
                    Text = "手柄桌面 · 语音助手";
                    ShowVisual(screen ?? voiceScreen ?? activeScreen, VisualMode.Voice);
                }
                else
                {
                    currentMode = VisualMode.None;
                    HidePanel();
                }
                return;
            }

            if (page == Page.Volume || (page == Page.Menu && pageChanged))
            {
                RefreshVolume();
                lastVolumePollMs = animClock.ElapsedMilliseconds;
            }

            if (page == Page.Menu)
                Text = "手柄桌面 · " + Items[selected];
            else if (page == Page.Library)
                Text = "手柄桌面 · 游戏库";
            else if (page == Page.Volume)
                Text = "手柄桌面 · 系统音量";
            else
                Text = "手柄桌面 · 关机确认";

            ShowVisual(screen ?? activeScreen, VisualMode.Modal);
        }

        public void ShowVoice(Screen screen, VoiceStatus status)
        {
            bool wasActive = IsVoiceVisibleState(voiceStatus);
            voiceStatus = status;
            if (screen != null) voiceScreen = screen;

            if (page != Page.Closed) return;

            bool nowActive = IsVoiceVisibleState(status);
            if (!nowActive)
            {
                if (!toastTimer.Enabled)
                {
                    currentMode = VisualMode.None;
                    HidePanel();
                }
                return;
            }

            if (!wasActive)
            {
                toastTimer.Stop();
                smoothAudioLevel = status.AudioLevel;
                for (int i = 0; i < EqBarCount; i++) eqBars[i] = 0.12f;
            }
            else if (toastTimer.Enabled)
            {
                // A toast was explicitly raised while voice is active; let it finish, then OnToastTick restores Voice Dock.
                return;
            }

            Text = "手柄桌面 · 语音助手";
            ShowVisual(screen ?? voiceScreen ?? activeScreen, VisualMode.Voice);
        }

        public void Toast(Screen screen, string message)
        {
            if (page != Page.Closed) return;
            toast = message ?? "";
            Text = "手柄桌面 · " + toast;
            toastTimer.Stop();
            toastTimer.Start();
            ShowVisual(screen ?? activeScreen, VisualMode.Toast);
        }

        public Bitmap RenderSnapshot(Page previewPage, int previewSelection, int previewProgress, VoiceStatus previewVoice, string previewToast, float dpiScale)
        {
            float useScale = dpiScale <= 0f ? 1f : Math.Max(0.5f, Math.Min(3f, dpiScale));
            RenderState state = new RenderState();
            state.Phase = 1.15f;
            state.EqBars = new float[EqBarCount];

            int vol;
            bool muted;
            state.VolumeValid = AudioVolume.TryRead(out vol, out muted);
            state.VolumePercent = state.VolumeValid ? vol : 68;
            state.VolumeMuted = state.VolumeValid && muted;

            if (previewPage != Page.Closed)
            {
                state.Mode = VisualMode.Modal;
                state.Page = previewPage;
                if (previewPage == Page.Menu)
                    state.Selected = Math.Max(0, Math.Min(Items.Length - 1, previewSelection));
                else if (previewPage == Page.Library)
                {
                    int count = library != null ? library.Count : 0;
                    state.Selected = count > 0 ? Math.Max(0, Math.Min(count - 1, previewSelection)) : 0;
                    state.LibraryScroll = ComputeScrollWindow(state.Selected, count, 0);
                    state.SmoothLibraryScroll = state.LibraryScroll;
                }
                else
                    state.Selected = Math.Max(0, previewSelection);

                state.SmoothSelect = state.Selected;
                state.Progress = Math.Max(0, Math.Min(100, previewProgress));
            }
            else if (IsVoiceVisibleState(previewVoice))
            {
                state.Mode = VisualMode.Voice;
                state.Page = Page.Closed;
                state.Voice = previewVoice;
                state.AudioLevel = Math.Max(0f, Math.Min(100f, previewVoice.AudioLevel));
                FillSnapshotEqBars(state.EqBars, state.AudioLevel, state.Phase, previewVoice.State);
            }
            else
            {
                state.Mode = VisualMode.Toast;
                state.Page = Page.Closed;
                state.ToastText = previewToast ?? "";
            }

            int designW, designH;
            GetDesignSize(state.Mode, state.Page, out designW, out designH);
            int pxW = Math.Max(1, (int)Math.Ceiling(designW * useScale));
            int pxH = Math.Max(1, (int)Math.Ceiling(designH * useScale));
            return RenderBitmap(state, designW, designH, pxW, pxH);
        }

        internal double BenchmarkMenuFrameMs(int frames)
        {
            if (frames <= 0) return 0;
            RenderState s = new RenderState();
            s.Mode = VisualMode.Modal;
            s.Page = Page.Menu;
            s.Selected = 2;
            s.SmoothSelect = 1.4f;
            s.Phase = 1.1f;
            s.VolumeValid = true;
            s.VolumePercent = 72;
            int dw, dh;
            GetDesignSize(VisualMode.Modal, Page.Menu, out dw, out dh);
            int pxW = (int)Math.Ceiling(dw * 1.25f);
            int pxH = (int)Math.Ceiling(dh * 1.25f);
            EnsureLayeredSurface(pxW, pxH);
            // Warm up backdrop cache once (same as live Menu open)
            RenderIntoTarget(surfaceBitmap, s, dw, dh, pxW, pxH, true);
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++)
            {
                s.SmoothSelect = 0.2f + (i % 50) * 0.08f;
                s.Phase += 0.05f;
                RenderIntoTarget(surfaceBitmap, s, dw, dh, pxW, pxH, true);
            }
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds / frames;
        }

        static bool IsVoiceVisibleState(VoiceStatus status)
        {
            return status != null && status.State != VoiceState.Idle;
        }

        static void StepSpring(ref float value, ref float velocity, float target, float omega, float dt)
        {
            float diff = value - target;
            float exp = (float)Math.Exp(-omega * dt);
            float next = target + (diff + (velocity + omega * diff) * dt) * exp;
            velocity = (velocity - (velocity + omega * diff) * omega * dt) * exp;
            value = next;
            if (Math.Abs(value - target) < 0.002f && Math.Abs(velocity) < 0.01f)
            {
                value = target;
                velocity = 0f;
            }
        }

        bool IsMotionActive()
        {
            if (Math.Abs(selected - smoothSelect) > 0.002f || Math.Abs(smoothSelectVel) > 0.01f) return true;
            if (page == Page.Library && (Math.Abs(libraryScroll - smoothLibraryScroll) > 0.002f || Math.Abs(smoothScrollVel) > 0.01f)) return true;
            return false;
        }

        void EnsureHighResTimer(bool enable)
        {
            if (enable == highResTimerActive) return;
            try
            {
                if (enable) timeBeginPeriod(1);
                else timeEndPeriod(1);
                highResTimerActive = enable;
            }
            catch { }
        }

        void UpdateTimerCadence()
        {
            if (!visible)
            {
                animTimer.Stop();
                EnsureHighResTimer(false);
                return;
            }
            bool needsHighFps = IsMotionActive() ||
                                currentMode == VisualMode.Voice ||
                                (currentMode == VisualMode.Modal && page == Page.Power);
            int targetInterval = needsHighFps ? HighFpsIntervalMs : IdleFpsIntervalMs;
            EnsureHighResTimer(needsHighFps);
            if (animTimer.Interval != targetInterval) animTimer.Interval = targetInterval;
            if (!animTimer.Enabled)
            {
                lastAnimMs = animClock.ElapsedMilliseconds;
                animTimer.Start();
            }
        }

        void OnToastTick(object sender, EventArgs e)
        {
            toastTimer.Stop();
            if (page != Page.Closed) return;
            if (IsVoiceVisibleState(voiceStatus))
            {
                Text = "手柄桌面 · 语音助手";
                ShowVisual(voiceScreen ?? activeScreen, VisualMode.Voice);
            }
            else
            {
                currentMode = VisualMode.None;
                HidePanel();
            }
        }

        void OnAnimTick(object sender, EventArgs e)
        {
            if (!visible || IsDisposed || !IsHandleCreated)
            {
                animTimer.Stop();
                EnsureHighResTimer(false);
                return;
            }

            long nowMs = animClock.ElapsedMilliseconds;
            float dt = lastAnimMs > 0 ? (nowMs - lastAnimMs) / 1000f : 0.016f;
            lastAnimMs = nowMs;
            if (dt < 0.001f) dt = 0.001f;
            if (dt > 0.05f) dt = 0.05f;

            pulsePhase += dt * 3.3f;
            if (pulsePhase > 628.3185f) pulsePhase -= 628.3185f;

            if (Math.Abs(selected - smoothSelect) > 0.002f || Math.Abs(smoothSelectVel) > 0.01f)
                StepSpring(ref smoothSelect, ref smoothSelectVel, selected, 28f, dt);

            if (page == Page.Library && (Math.Abs(libraryScroll - smoothLibraryScroll) > 0.002f || Math.Abs(smoothScrollVel) > 0.01f))
                StepSpring(ref smoothLibraryScroll, ref smoothScrollVel, libraryScroll, 24f, dt);

            if (currentMode == VisualMode.Voice && voiceStatus != null)
            {
                bool activeMic = voiceStatus.State == VoiceState.ListeningCommands ||
                                 voiceStatus.State == VoiceState.ListeningDictation;
                float targetLevel = activeMic ? Math.Max(0f, Math.Min(100f, voiceStatus.AudioLevel)) : 0f;
                float levelK = targetLevel > smoothAudioLevel ? 22f : 8f;
                smoothAudioLevel += (targetLevel - smoothAudioLevel) * (1f - (float)Math.Exp(-levelK * dt));
                if (Math.Abs(smoothAudioLevel - targetLevel) < 0.2f) smoothAudioLevel = targetLevel;

                for (int i = 0; i < EqBarCount; i++)
                {
                    float targetBar = ComputeEqBarTarget(i, smoothAudioLevel, pulsePhase, voiceStatus.State);
                    float barK = targetBar > eqBars[i] ? 24f : 10f;
                    eqBars[i] += (targetBar - eqBars[i]) * (1f - (float)Math.Exp(-barK * dt));
                }
            }

            if (currentMode == VisualMode.Modal && (page == Page.Volume || page == Page.Menu))
            {
                long periodMs = page == Page.Volume ? 250 : 1400;
                if (nowMs - lastVolumePollMs >= periodMs && !IsMotionActive())
                {
                    lastVolumePollMs = nowMs;
                    RefreshVolume();
                }
            }

            PushLiveFrame();
            UpdateTimerCadence();
        }

        void RefreshVolume()
        {
            int vol;
            bool muted;
            cachedVolumeValid = AudioVolume.TryRead(out vol, out muted);
            if (cachedVolumeValid)
            {
                cachedVolume = vol;
                cachedMuted = muted;
            }
        }

        void EnsureLibrarySelectionBounds()
        {
            int count = library != null ? library.Count : 0;
            if (count <= 0)
            {
                selected = 0;
                libraryScroll = 0;
                return;
            }
            selected = Math.Max(0, Math.Min(count - 1, selected));
            libraryScroll = ComputeScrollWindow(selected, count, libraryScroll);
        }

        static int ComputeScrollWindow(int sel, int count, int currentScroll)
        {
            if (count <= VisibleLibraryRows) return 0;
            int scroll = Math.Max(0, Math.Min(count - VisibleLibraryRows, currentScroll));
            if (sel < scroll) scroll = sel;
            if (sel >= scroll + VisibleLibraryRows) scroll = sel - VisibleLibraryRows + 1;
            return Math.Max(0, Math.Min(count - VisibleLibraryRows, scroll));
        }

        static void GetDesignSize(VisualMode mode, Page p, out int w, out int h)
        {
            if (mode == VisualMode.Toast) { w = 500; h = 86; return; }
            if (mode == VisualMode.Voice) { w = 560; h = 144; return; }
            switch (p)
            {
                case Page.Menu: w = 520; h = 584; return;
                case Page.Library: w = 540; h = 520; return;
                case Page.Power: w = 500; h = 288; return;
                default: w = 500; h = 268; return;
            }
        }

        void HidePanel()
        {
            visible = false;
            animTimer.Stop();
            EnsureHighResTimer(false);
            if (IsHandleCreated) ShowWindow(Handle, 0);
        }

        void ShowVisual(Screen screen, VisualMode mode)
        {
            Screen targetScreen = screen ?? Screen.PrimaryScreen;
            activeScreen = targetScreen;
            bool wasVisible = visible;
            int prevX = winX, prevY = winY, prevW = winW, prevH = winH;
            currentMode = mode;

            Rectangle area = targetScreen != null ? targetScreen.WorkingArea : new Rectangle(0, 0, 1920, 1080);
            int designW, designH;
            GetDesignSize(mode, page, out designW, out designH);

            float dpi = QueryMonitorDpi(area);
            float maxScaleW = Math.Max(0.25f, (area.Width - 12f) / designW);
            float maxScaleH = Math.Max(0.25f, (area.Height - 12f) / designH);
            scale = Math.Max(0.35f, Math.Min(dpi, Math.Min(maxScaleW, maxScaleH)));

            int w = Math.Max(1, Math.Min(area.Width, (int)Math.Ceiling(designW * scale)));
            int h = Math.Max(1, Math.Min(area.Height, (int)Math.Ceiling(designH * scale)));

            int x = area.Left + (area.Width - w) / 2;
            int y;
            if (mode == VisualMode.Toast)
                y = area.Top + (int)(16f * scale);
            else if (mode == VisualMode.Voice)
                y = area.Bottom - h - (int)(14f * scale);
            else
                y = area.Top + (area.Height - h) / 2;

            // Strictly guarantee overlay.Bounds stays inside screen.WorkingArea.
            if (x < area.Left) x = area.Left;
            if (y < area.Top) y = area.Top;
            if (x + w > area.Right) x = Math.Max(area.Left, area.Right - w);
            if (y + h > area.Bottom) y = Math.Max(area.Top, area.Bottom - h);

            winX = x;
            winY = y;
            winW = w;
            winH = h;
            visible = true;

            IntPtr hwnd = Handle;
            PushLiveFrame();
            if (!wasVisible || prevX != winX || prevY != winY || prevW != winW || prevH != winH)
            {
                // WinForms Show() can activate a top-level form on first display; use SWP_NOACTIVATE | SWP_SHOWWINDOW.
                SetWindowPos(hwnd, new IntPtr(-1), winX, winY, winW, winH, 0x10 | 0x40);
            }
            lastAnimMs = animClock.ElapsedMilliseconds;
            UpdateTimerCadence();
        }

        static float QueryMonitorDpi(Rectangle area)
        {
            try
            {
                IntPtr mon = MonitorFromPoint(new Point(area.Left + area.Width / 2, area.Top + area.Height / 2), 2);
                uint dx, dy;
                if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx > 0)
                    return dx / 96f;
            }
            catch { }
            return 1f;
        }

        RenderState BuildLiveState()
        {
            RenderState s = new RenderState();
            s.Mode = currentMode;
            s.Page = page;
            s.Selected = selected;
            s.SmoothSelect = smoothSelect;
            s.LibraryScroll = libraryScroll;
            s.SmoothLibraryScroll = smoothLibraryScroll;
            s.Progress = progress;
            s.ToastText = toast;
            s.Voice = voiceStatus;
            s.AudioLevel = smoothAudioLevel;
            s.EqBars = eqBars;
            s.Phase = pulsePhase;
            s.VolumePercent = cachedVolume;
            s.VolumeMuted = cachedMuted;
            s.VolumeValid = cachedVolumeValid;
            return s;
        }

        void EnsureLayeredSurface(int w, int h)
        {
            if (surfaceBitmap != null && surfaceW == w && surfaceH == h) return;
            DisposeLayeredSurface();

            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                surfaceDc = CreateCompatibleDC(screenDc);
                BitmapInfoHeader bmi = new BitmapInfoHeader();
                bmi.biSize = (uint)Marshal.SizeOf(typeof(BitmapInfoHeader));
                bmi.biWidth = w;
                bmi.biHeight = -h; // top-down DIB matches GDI+ Bitmap memory layout directly
                bmi.biPlanes = 1;
                bmi.biBitCount = 32;
                bmi.biCompression = 0; // BI_RGB

                surfaceBmp = CreateDIBSection(surfaceDc, ref bmi, 0, out surfaceBits, IntPtr.Zero, 0);
                if (surfaceBmp == IntPtr.Zero || surfaceBits == IntPtr.Zero)
                    throw new InvalidOperationException("CreateDIBSection failed");

                surfaceOldBmp = SelectObject(surfaceDc, surfaceBmp);
                surfaceBitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, surfaceBits);
                surfaceW = w;
                surfaceH = h;
            }
            catch
            {
                DisposeLayeredSurface();
                throw;
            }
            finally
            {
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        void DisposeLayeredSurface()
        {
            if (surfaceBitmap != null) { surfaceBitmap.Dispose(); surfaceBitmap = null; }
            if (surfaceDc != IntPtr.Zero)
            {
                if (surfaceOldBmp != IntPtr.Zero) { SelectObject(surfaceDc, surfaceOldBmp); surfaceOldBmp = IntPtr.Zero; }
                if (surfaceBmp != IntPtr.Zero) { DeleteObject(surfaceBmp); surfaceBmp = IntPtr.Zero; }
                DeleteDC(surfaceDc);
                surfaceDc = IntPtr.Zero;
            }
            else if (surfaceBmp != IntPtr.Zero)
            {
                DeleteObject(surfaceBmp);
                surfaceBmp = IntPtr.Zero;
            }
            surfaceBits = IntPtr.Zero;
            surfaceW = 0;
            surfaceH = 0;
        }

        void InvalidateBackdropCache()
        {
            if (backdropCache != null) { backdropCache.Dispose(); backdropCache = null; }
            backdropKey = null;
        }

        string BuildBackdropKey(RenderState s, int pxW, int pxH)
        {
            if (s.Mode == VisualMode.Modal)
            {
                if (s.Page == Page.Menu)
                {
                    string vKey = prefs != null ? prefs.VoiceKeyLabel : "Y";
                    return "Menu|" + pxW + "x" + pxH + "|" + vKey;
                }
                if (s.Page == Page.Library)
                    return "Lib|" + pxW + "x" + pxH;
                if (s.Page == Page.Volume)
                    return "Vol|" + pxW + "x" + pxH + "|" + (s.VolumeValid && s.VolumeMuted ? "M" : "A");
                return "Pwr|" + pxW + "x" + pxH;
            }
            if (s.Mode == VisualMode.Toast)
                return "Toast|" + pxW + "x" + pxH;
            VoiceStatus vs = s.Voice;
            bool isErr = vs != null && vs.State == VoiceState.Error;
            bool isDict = vs != null && (vs.Dictation || vs.State == VoiceState.ListeningDictation);
            return "Voice|" + pxW + "x" + pxH + "|" + (isErr ? "E" : (isDict ? "D" : "C"));
        }

        Bitmap EnsureBackdropCache(RenderState s, int designW, int designH, int pxW, int pxH)
        {
            string key = BuildBackdropKey(s, pxW, pxH);
            if (backdropCache != null && backdropKey == key) return backdropCache;

            InvalidateBackdropCache();
            Bitmap cache = new Bitmap(pxW, pxH, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(cache))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(pxW / (float)designW, pxH / (float)designH);

                if (s.Mode == VisualMode.Toast)
                    DrawToastBackdrop(g, designW, designH);
                else if (s.Mode == VisualMode.Voice)
                    DrawVoiceBackdrop(g, s, designW, designH);
                else
                {
                    switch (s.Page)
                    {
                        case Page.Menu: DrawMenuBackdrop(g, designW, designH); break;
                        case Page.Library: DrawLibraryBackdrop(g, designW, designH); break;
                        case Page.Power: DrawPowerBackdrop(g, designW, designH); break;
                        default: DrawVolumeBackdrop(g, s, designW, designH); break;
                    }
                }
            }
            backdropCache = cache;
            backdropKey = key;
            return backdropCache;
        }

        void PushLiveFrame()
        {
            if (!visible || IsDisposed || !IsHandleCreated || winW <= 0 || winH <= 0) return;

            int designW, designH;
            GetDesignSize(currentMode, page, out designW, out designH);
            RenderState state = BuildLiveState();

            EnsureLayeredSurface(winW, winH);
            RenderIntoTarget(surfaceBitmap, state, designW, designH, winW, winH, true);

            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                NativeSize size = new NativeSize(winW, winH);
                NativePoint pointSource = new NativePoint(0, 0);
                NativePoint topPos = new NativePoint(winX, winY);
                BlendFunction blend = new BlendFunction();
                blend.BlendOp = AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = AC_SRC_ALPHA;
                UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, surfaceDc, ref pointSource, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        Bitmap RenderBitmap(RenderState s, int designW, int designH, int pxW, int pxH)
        {
            Bitmap bmp = new Bitmap(pxW, pxH, PixelFormat.Format32bppPArgb);
            RenderIntoTarget(bmp, s, designW, designH, pxW, pxH, false);
            return bmp;
        }

        void RenderIntoTarget(Bitmap target, RenderState s, int designW, int designH, int pxW, int pxH, bool useBackdropCache)
        {
            Bitmap cached = useBackdropCache ? EnsureBackdropCache(s, designW, designH, pxW, pxH) : null;
            using (Graphics g = Graphics.FromImage(target))
            {
                if (cached != null)
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImageUnscaled(cached, 0, 0);
                    g.CompositingMode = CompositingMode.SourceOver;
                }
                else
                {
                    g.Clear(Color.Transparent);
                }

                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(pxW / (float)designW, pxH / (float)designH);

                if (s.Mode == VisualMode.Toast)
                    DrawToastPanel(g, s, designW, designH, cached == null);
                else if (s.Mode == VisualMode.Voice)
                    DrawVoiceDock(g, s, designW, designH, cached == null);
                else
                {
                    switch (s.Page)
                    {
                        case Page.Menu: DrawMenuPage(g, s, designW, designH, cached == null); break;
                        case Page.Library: DrawLibraryPage(g, s, designW, designH, cached == null); break;
                        case Page.Power: DrawPowerPage(g, s, designW, designH, cached == null); break;
                        default: DrawVolumePage(g, s, designW, designH, cached == null); break;
                    }
                }
            }
        }

        // =====================================================================
        // Shared Anime Astral-Tech Glass Surface & Primitives
        // =====================================================================

        static void DrawGlassCard(Graphics g, float designW, float designH, float radius,
            Color rimStart, Color rimMid, Color rimEnd, bool drawOuterBrackets)
        {
            RectangleF card = new RectangleF(ShadowPad, ShadowPad, designW - ShadowPad * 2f, designH - ShadowPad * 2f);

            // 1. Multi-layer soft ambient drop shadow
            float[] spreads = { 10.5f, 7.5f, 4.8f, 2.4f };
            float[] offsets = { 3.5f, 2.5f, 1.6f, 0.8f };
            int[] alphas = { 16, 26, 40, 62 };
            for (int i = 0; i < spreads.Length; i++)
            {
                float sp = spreads[i];
                RectangleF sr = new RectangleF(card.X - sp, card.Y - sp + offsets[i], card.Width + sp * 2f, card.Height + sp * 2f);
                using (GraphicsPath spath = Theme.RoundedRect(sr, radius + sp * 0.65f))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(alphas[i], 4, 6, 18)))
                    g.FillPath(sb, spath);
            }

            // Soft dual-tone neon aura halo around card edge
            RectangleF glowRect = new RectangleF(card.X - 2.2f, card.Y - 2.2f, card.Width + 4.4f, card.Height + 4.4f);
            using (GraphicsPath glowPath = Theme.RoundedRect(glowRect, radius + 2f))
            using (LinearGradientBrush glowBrush = CreateThreeStopBrush(glowRect,
                Color.FromArgb(46, rimStart), Color.FromArgb(30, rimMid), Color.FromArgb(42, rimEnd), 32f))
            using (Pen glowPen = new Pen(glowBrush, 4f))
                g.DrawPath(glowPen, glowPath);

            // 2. Deep translucent midnight-indigo glass body
            using (GraphicsPath cardPath = Theme.RoundedRect(card, radius))
            {
                using (LinearGradientBrush bg = new LinearGradientBrush(card, Theme.GlassTop, Theme.GlassBottom, LinearGradientMode.Vertical))
                    g.FillPath(bg, cardPath);

                // 3. Clipped interior anime lighting & diagonal speed-ribbons
                GraphicsState saved = g.Save();
                try
                {
                    g.SetClip(cardPath, CombineMode.Intersect);

                    // Smooth radial top-left sakura/accent aurora glow (zero rectangular seams)
                    DrawRadialGlow(g, card.X + 46f, card.Y + 18f,
                        card.Width * 0.56f, Math.Min(175f, card.Height * 0.90f),
                        Color.FromArgb(34, rimStart));

                    // Smooth radial bottom-right starlight cyan aurora glow
                    DrawRadialGlow(g, card.Right - 36f, card.Bottom - 12f,
                        card.Width * 0.50f, Math.Min(155f, card.Height * 0.85f),
                        Color.FromArgb(26, rimEnd));

                    // Subtle diagonal anime speed-ribbons dissolving cleanly to 0 alpha
                    float ribbonH = Math.Min(126f, card.Height);
                    float slant = ribbonH * 0.52f;
                    float rx1 = card.Right - 146f;
                    PointF[] ribbon1 =
                    {
                        new PointF(rx1, card.Y),
                        new PointF(rx1 + 42f, card.Y),
                        new PointF(rx1 + 42f - slant, card.Y + ribbonH),
                        new PointF(rx1 - slant, card.Y + ribbonH)
                    };
                    using (LinearGradientBrush rb1 = CreateFadeRibbonBrush(
                        new PointF(rx1, card.Y - 1f), new PointF(rx1, card.Y + ribbonH + 1f),
                        Color.FromArgb(16, rimStart), Color.FromArgb(7, rimEnd)))
                        g.FillPolygon(rb1, ribbon1);

                    float rx2 = rx1 + 54f;
                    PointF[] ribbon2 =
                    {
                        new PointF(rx2, card.Y),
                        new PointF(rx2 + 14f, card.Y),
                        new PointF(rx2 + 14f - slant, card.Y + ribbonH),
                        new PointF(rx2 - slant, card.Y + ribbonH)
                    };
                    using (LinearGradientBrush rb2 = CreateFadeRibbonBrush(
                        new PointF(rx2, card.Y - 1f), new PointF(rx2, card.Y + ribbonH + 1f),
                        Color.FromArgb(18, rimEnd), Color.FromArgb(7, rimEnd)))
                        g.FillPolygon(rb2, ribbon2);

                    // Top subtle glass specular edge highlight
                    using (LinearGradientBrush spec = CreateFadeLineBrush(card.X + 20f, card.Right - 20f, Color.FromArgb(52, 255, 255, 255)))
                    using (Pen specPen = new Pen(spec, 1f))
                        g.DrawLine(specPen, card.X + 20f, card.Y + 1.2f, card.Right - 20f, card.Y + 1.2f);
                }
                finally
                {
                    g.Restore(saved);
                }

                // Inner faint specular bevel
                RectangleF innerRim = new RectangleF(card.X + 1.1f, card.Y + 1.1f, card.Width - 2.2f, card.Height - 2.2f);
                using (GraphicsPath innerPath = Theme.RoundedRect(innerRim, Math.Max(4f, radius - 1f)))
                using (Pen innerPen = new Pen(Color.FromArgb(24, 255, 255, 255), 0.9f))
                    g.DrawPath(innerPen, innerPath);

                // 4. Dual-tone luminous 1.45px outer gradient border
                using (LinearGradientBrush borderBrush = CreateThreeStopBrush(card,
                    Color.FromArgb(225, rimStart), Color.FromArgb(190, rimMid), Color.FromArgb(225, rimEnd), 34f))
                using (Pen borderPen = new Pen(borderBrush, 1.45f))
                    g.DrawPath(borderPen, cardPath);
            }

            // 5. Crisp anime HUD corner L-brackets floating gently outside the glass corners
            if (drawOuterBrackets)
            {
                RectangleF brRect = new RectangleF(card.X - 3.5f, card.Y - 3.5f, card.Width + 7f, card.Height + 7f);
                Theme.DrawCornerBrackets(g, brRect, 12f, 1.8f,
                    Color.FromArgb(220, rimStart), Color.FromArgb(220, rimEnd));
            }
        }

        static void DrawRadialGlow(Graphics g, float cx, float cy, float rx, float ry, Color centerColor)
        {
            if (rx <= 1f || ry <= 1f || centerColor.A == 0) return;
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
                using (PathGradientBrush pgb = new PathGradientBrush(path))
                {
                    pgb.CenterPoint = new PointF(cx, cy);
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, centerColor) };
                    g.FillPath(pgb, path);
                }
            }
        }

        static LinearGradientBrush CreateFadeRibbonBrush(PointF p0, PointF p1, Color topColor, Color midColor)
        {
            LinearGradientBrush b = new LinearGradientBrush(p0, p1, topColor, Color.FromArgb(0, midColor));
            ColorBlend cb = new ColorBlend(3);
            cb.Colors = new Color[] { topColor, midColor, Color.FromArgb(0, midColor) };
            cb.Positions = new float[] { 0f, 0.58f, 1f };
            b.InterpolationColors = cb;
            return b;
        }

        static LinearGradientBrush CreateThreeStopBrush(RectangleF rect, Color c0, Color c1, Color c2, float angle)
        {
            LinearGradientBrush b = new LinearGradientBrush(rect, c0, c2, angle);
            ColorBlend cb = new ColorBlend(3);
            cb.Colors = new Color[] { c0, c1, c2 };
            cb.Positions = new float[] { 0f, 0.5f, 1f };
            b.InterpolationColors = cb;
            return b;
        }

        static LinearGradientBrush CreateFadeLineBrush(float x0, float x1, Color midColor)
        {
            RectangleF r = new RectangleF(x0, 0f, Math.Max(2f, x1 - x0), 2f);
            LinearGradientBrush b = new LinearGradientBrush(r, Color.Transparent, Color.Transparent, LinearGradientMode.Horizontal);
            ColorBlend cb = new ColorBlend(4);
            cb.Colors = new Color[] { Color.FromArgb(0, midColor), midColor, midColor, Color.FromArgb(0, midColor) };
            cb.Positions = new float[] { 0f, 0.16f, 0.84f, 1f };
            b.InterpolationColors = cb;
            return b;
        }

        static void DrawDivider(Graphics g, float x, float y, float w, Color accent)
        {
            using (LinearGradientBrush b = CreateFadeLineBrush(x, x + w, Color.FromArgb(88, accent)))
            using (Pen p = new Pen(b, 1f))
                g.DrawLine(p, x, y, x + w, y);
        }

        static void DrawStarCluster(Graphics g, float cx, float cy, float phase, Color c1, Color c2)
        {
            float p1 = 0.72f + 0.28f * (float)Math.Sin(phase * 1.4f);
            float p2 = 0.65f + 0.35f * (float)Math.Sin(phase * 1.8f + 1.7f);
            Theme.DrawFourPointStar(g, cx, cy, 5.5f + p1 * 1.6f, Color.FromArgb((int)(165 + 85 * p1), c1));
            Theme.DrawFourPointStar(g, cx - 13f, cy + 10f, 3.0f + p2 * 1.1f, Color.FromArgb((int)(135 + 95 * p2), c2));
            Theme.DrawFourPointStar(g, cx + 10f, cy + 13f, 2.2f + p1 * 0.7f, Color.FromArgb((int)(110 + 90 * p1), Theme.Violet));
        }

        static void DrawTextLine(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
        {
            if (String.IsNullOrEmpty(text)) return;
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, rect, sf);
            }
        }

        static void DrawTypoText(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment align)
        {
            if (String.IsNullOrEmpty(text)) return;
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                g.DrawString(text, font, brush, rect, sf);
            }
        }

        static float MeasurePill(Graphics g, string text, Font font, float padX)
        {
            SizeF sz = g.MeasureString(text ?? "", font, 300, StringFormat.GenericTypographic);
            return Math.Max(28f, sz.Width + padX * 2f);
        }

        static float DrawPill(Graphics g, string text, Font font, float x, float y, float h,
            Color bgLeft, Color bgRight, Color borderColor, Color textColor, float padX)
        {
            float w = MeasurePill(g, text, font, padX);
            RectangleF rect = new RectangleF(x, y, w, h);
            using (GraphicsPath path = Theme.RoundedRect(rect, h * 0.48f))
            using (LinearGradientBrush fill = new LinearGradientBrush(rect, bgLeft, bgRight, LinearGradientMode.Horizontal))
            using (Pen border = new Pen(borderColor, 1.1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            DrawTextLine(g, text, font, textColor, new RectangleF(x, y + 0.5f, w, h), StringAlignment.Center);
            return w;
        }

        void DrawFooterBar(Graphics g, RectangleF area, KeyHint[] hints)
        {
            const float keyH = 21f;
            const float keyToLabel = 6f;
            const float itemGap = 15f;

            float[] keyWidths = new float[hints.Length];
            float[] labelWidths = new float[hints.Length];
            float totalW = 0f;
            using (StringFormat mfmt = new StringFormat(StringFormat.GenericTypographic))
            {
                mfmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                for (int i = 0; i < hints.Length; i++)
                {
                    keyWidths[i] = Theme.MeasureKeycap(g, hints[i].Key, fontKey, keyH);
                    SizeF lsz = g.MeasureString(hints[i].Text, fontKeyLabel, 300, mfmt);
                    labelWidths[i] = lsz.Width + 2f;
                    totalW += keyWidths[i] + keyToLabel + labelWidths[i];
                    if (i < hints.Length - 1) totalW += itemGap;
                }
            }

            float curX = area.X + Math.Max(0f, (area.Width - totalW) / 2f);
            float keyY = area.Y + (area.Height - keyH) / 2f;

            for (int i = 0; i < hints.Length; i++)
            {
                Theme.DrawKeycap(g, hints[i].Key, fontKey, curX, keyY, keyH, hints[i].Accent);
                curX += keyWidths[i] + keyToLabel;
                DrawTypoText(g, hints[i].Text, fontKeyLabel, Theme.TextSecondary,
                    new RectangleF(curX, area.Y, labelWidths[i] + 6f, area.Height), StringAlignment.Near);
                curX += labelWidths[i];

                if (i < hints.Length - 1)
                {
                    float dotX = curX + itemGap * 0.5f;
                    float dotY = area.Y + area.Height * 0.5f;
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(115, Theme.TextMuted)))
                        g.FillEllipse(dot, dotX - 1.5f, dotY - 1.5f, 3f, 3f);
                    curX += itemGap;
                }
            }
        }

        static void DrawAvatarWithAura(Graphics g, Image img, RectangleF rect, Color ringStart, Color ringEnd, float auraIntensity, float phase)
        {
            float cx = rect.X + rect.Width * 0.5f;
            float cy = rect.Y + rect.Height * 0.5f;
            float baseR = rect.Width * 0.5f;
            float wave = 0.5f + 0.5f * (float)Math.Sin(phase * 1.6f);

            // Soft feathered radial glow behind avatar
            float glowR = baseR + 10f + auraIntensity * 6f + wave * 2f;
            DrawRadialGlow(g, cx, cy, glowR, glowR, Color.FromArgb((int)(46 + auraIntensity * 64), ringStart));

            float auraR1 = baseR + 3.2f + auraIntensity * 2.6f + wave * 1.2f;
            using (Pen p1 = new Pen(Color.FromArgb((int)(46 + auraIntensity * 72), ringStart), 1.8f))
                g.DrawEllipse(p1, cx - auraR1, cy - auraR1, auraR1 * 2f, auraR1 * 2f);

            if (auraIntensity > 0.25f)
            {
                float auraR2 = baseR + 6.8f + auraIntensity * 3.2f + wave * 1.6f;
                using (Pen p2 = new Pen(Color.FromArgb((int)(20 + auraIntensity * 38), ringEnd), 1.2f))
                    g.DrawEllipse(p2, cx - auraR2, cy - auraR2, auraR2 * 2f, auraR2 * 2f);
            }

            Theme.DrawCircularAvatar(g, img, rect, ringStart, ringEnd);
        }

        // =====================================================================
        // 1. Quick Menu (Page.Menu) — 520 x 584
        // =====================================================================

        void DrawMenuBackdrop(Graphics g, int w, int h)
        {
            DrawGlassCard(g, w, h, 18f, Theme.Sakura, Theme.Violet, Theme.Cyan, true);

            // Header (static elements baked once into backdropCache)
            DrawAvatarWithAura(g, mascotIdle, new RectangleF(34f, 30f, 48f, 48f), Theme.Sakura, Theme.Cyan, 0.15f, 1.15f);
            DrawTextLine(g, "桌面控制台", fontTitle, Theme.TextPrimary, new RectangleF(94f, 28f, 250f, 30f), StringAlignment.Near);
            DrawPill(g, "✦ ASTRAL PAD · 桌面模式", fontTag, 94f, 60f, 19f,
                Color.FromArgb(145, 58, 36, 86), Color.FromArgb(145, 24, 52, 86),
                Color.FromArgb(130, Theme.Sakura), Theme.SakuraSoft, 9f);
            DrawDivider(g, 34f, 90f, 452f, Theme.Violet);

            // 7 resting item cards
            const float listTop = 102f;
            const float rowH = 50f;
            const float rowGap = 8f;
            const float stride = rowH + rowGap;
            const float cardX = 34f;
            const float cardW = 452f;

            for (int i = 0; i < Items.Length; i++)
            {
                float ry = listTop + i * stride;
                RectangleF rowRect = new RectangleF(cardX, ry, cardW, rowH);
                using (GraphicsPath rp = Theme.RoundedRect(rowRect, 12f))
                using (SolidBrush bg = new SolidBrush(Theme.ItemRest))
                using (Pen border = new Pen(Theme.BorderSubtle, 1f))
                {
                    g.FillPath(bg, rp);
                    g.DrawPath(border, rp);
                }
            }

            // Footer
            string voiceKey = prefs != null ? prefs.VoiceKeyLabel : "Y";
            DrawDivider(g, 34f, 514f, 452f, Theme.Cyan);
            DrawFooterBar(g, new RectangleF(24f, 520f, w - 48f, 38f), new KeyHint[]
            {
                new KeyHint("↑↓", "选择", Theme.Cyan),
                new KeyHint("A", "确认", Theme.Sakura),
                new KeyHint(voiceKey, "语音", Theme.Mint),
                new KeyHint("B", "返回", Theme.Violet)
            });
        }

        void DrawMenuPage(Graphics g, RenderState s, int w, int h, bool includeBackdrop)
        {
            if (includeBackdrop) DrawMenuBackdrop(g, w, h);

            DrawStarCluster(g, 468f, 44f, s.Phase, Theme.SakuraSoft, Theme.Cyan);

            const float listTop = 102f;
            const float rowH = 50f;
            const float rowGap = 8f;
            const float stride = rowH + rowGap;
            const float cardX = 34f;
            const float cardW = 452f;

            // Smooth gliding selection highlight
            float clampedSel = Math.Max(0f, Math.Min(Items.Length - 1f, s.SmoothSelect));
            float selY = listTop + clampedSel * stride;
            bool powerHover = clampedSel > 5.45f;
            DrawSelectionHighlight(g, new RectangleF(cardX, selY, cardW, rowH), 12f, powerHover, s.Phase);

            // Item contents (vector icons, smoothly cross-faded labels, live status pills)
            string voiceKey = prefs != null ? prefs.VoiceKeyLabel : "Y";
            int gameCount = library != null ? library.Count : 0;

            for (int i = 0; i < Items.Length; i++)
            {
                float ry = listTop + i * stride;
                float dist = Math.Abs(i - clampedSel);
                float activeWeight = Math.Max(0f, 1f - dist);
                bool active = activeWeight > 0.52f;

                DrawMenuIcon(g, i, new RectangleF(52f, ry + 11f, 28f, 28f), active, s.VolumeMuted);

                Color restColor = i == 6 ? Color.FromArgb(238, 200, 212) : Theme.TextSecondary;
                Color labelColor = LerpColor(restColor, Theme.TextPrimary, activeWeight);
                DrawTextLine(g, Items[i], active ? fontItem : fontItemNormal, labelColor,
                    new RectangleF(92f, ry, 210f, rowH), StringAlignment.Near);

                // Right live badges
                float badgeRight = cardX + cardW - 14f;
                if (i == 1)
                {
                    string badgeText = gameCount > 0 ? String.Format("{0} 款游戏", gameCount) : "去添加";
                    Color b1 = gameCount > 0 ? Color.FromArgb(170, 26, 54, 88) : Color.FromArgb(165, 64, 34, 68);
                    Color b2 = gameCount > 0 ? Color.FromArgb(170, 44, 38, 86) : Color.FromArgb(165, 48, 30, 68);
                    Color bd = gameCount > 0 ? Color.FromArgb(155, Theme.Cyan) : Color.FromArgb(155, Theme.Sakura);
                    Color tx = gameCount > 0 ? Theme.Cyan : Theme.SakuraSoft;
                    float bw = MeasurePill(g, badgeText, fontBadge, 10f);
                    DrawPill(g, badgeText, fontBadge, badgeRight - bw, ry + 13f, 24f, b1, b2, bd, tx, 10f);
                    badgeRight -= bw + 10f;
                }
                else if (i == 3)
                {
                    string badgeText = "[" + voiceKey + "] 快捷";
                    float bw = MeasurePill(g, badgeText, fontBadge, 10f);
                    DrawPill(g, badgeText, fontBadge, badgeRight - bw, ry + 13f, 24f,
                        Color.FromArgb(165, 22, 58, 76), Color.FromArgb(165, 36, 44, 86),
                        Color.FromArgb(155, Theme.Mint), Theme.Mint, 10f);
                    badgeRight -= bw + 10f;
                }
                else if (i == 5)
                {
                    string badgeText = s.VolumeValid ? (s.VolumeMuted ? "静音" : s.VolumePercent + "%") : "调节";
                    bool isMuted = s.VolumeValid && s.VolumeMuted;
                    Color b1 = isMuted ? Color.FromArgb(180, 76, 26, 44) : Color.FromArgb(165, 24, 54, 86);
                    Color b2 = isMuted ? Color.FromArgb(180, 56, 20, 38) : Color.FromArgb(165, 34, 42, 82);
                    Color bd = isMuted ? Color.FromArgb(185, Theme.Coral) : Color.FromArgb(160, Theme.Cyan);
                    Color tx = isMuted ? Theme.Coral : Theme.Cyan;
                    float bw = MeasurePill(g, badgeText, fontBadge, 10f);
                    DrawPill(g, badgeText, fontBadge, badgeRight - bw, ry + 13f, 24f, b1, b2, bd, tx, 10f);
                    badgeRight -= bw + 10f;
                }
                else if (i == 6)
                {
                    string badgeText = "长按确认";
                    float bw = MeasurePill(g, badgeText, fontBadge, 10f);
                    DrawPill(g, badgeText, fontBadge, badgeRight - bw, ry + 13f, 24f,
                        Color.FromArgb(170, 74, 24, 44), Color.FromArgb(170, 54, 22, 46),
                        Color.FromArgb(165, Theme.Coral), Color.FromArgb(255, 168, 186), 10f);
                    badgeRight -= bw + 10f;
                }

                if (activeWeight > 0.15f)
                {
                    float starScale = (5.4f + 1.1f * (float)Math.Sin(s.Phase * 2.1f)) * activeWeight;
                    Color starCol = i == 6 ? Theme.Coral : Theme.SakuraSoft;
                    Theme.DrawFourPointStar(g, badgeRight - 6f, ry + rowH * 0.5f, starScale,
                        Color.FromArgb((int)(255 * activeWeight), starCol));
                }
            }
        }

        static void DrawSelectionHighlight(Graphics g, RectangleF rect, float radius, bool danger, float phase)
        {
            Color left = danger ? Color.FromArgb(236, 92, 30, 56) : Theme.ItemSelectLeft;
            Color right = danger ? Color.FromArgb(236, 56, 26, 62) : Theme.ItemSelectRight;
            Color b0 = danger ? Theme.Coral : Theme.Sakura;
            Color b1 = danger ? Theme.Sakura : Theme.Violet;
            Color b2 = danger ? Theme.Amber : Theme.Cyan;

            // Subtle outer glow around active card
            RectangleF glowR = new RectangleF(rect.X - 1.5f, rect.Y - 1.5f, rect.Width + 3f, rect.Height + 3f);
            using (GraphicsPath gp = Theme.RoundedRect(glowR, radius + 1.5f))
            using (LinearGradientBrush gb = new LinearGradientBrush(glowR,
                Color.FromArgb(42, b0), Color.FromArgb(36, b2), LinearGradientMode.Horizontal))
            using (Pen pen = new Pen(gb, 3f))
                g.DrawPath(pen, gp);

            using (GraphicsPath path = Theme.RoundedRect(rect, radius))
            using (LinearGradientBrush fill = new LinearGradientBrush(rect, left, right, LinearGradientMode.Horizontal))
            using (LinearGradientBrush rim = CreateThreeStopBrush(rect,
                Color.FromArgb(230, b0), Color.FromArgb(195, b1), Color.FromArgb(225, b2), 0f))
            using (Pen rimPen = new Pen(rim, 1.6f))
            {
                g.FillPath(fill, path);
                g.DrawPath(rimPen, path);
            }

            // Left glowing neon indicator bar
            float pulse = 0.8f + 0.2f * (float)Math.Sin(phase * 2.2f);
            RectangleF barGlow = new RectangleF(rect.X + 4.5f, rect.Y + 8f, 7f, rect.Height - 16f);
            using (GraphicsPath bgp = Theme.RoundedRect(barGlow, 3.5f))
            using (SolidBrush bgb = new SolidBrush(Color.FromArgb((int)(68 * pulse), b0)))
                g.FillPath(bgb, bgp);

            RectangleF bar = new RectangleF(rect.X + 6f, rect.Y + 10f, 3.8f, rect.Height - 20f);
            using (GraphicsPath bp = Theme.RoundedRect(bar, 1.9f))
            using (LinearGradientBrush bb = new LinearGradientBrush(bar, b0, b2, LinearGradientMode.Vertical))
                g.FillPath(bb, bp);
        }

        static void DrawMenuIcon(Graphics g, int index, RectangleF box, bool active, bool muted)
        {
            float cx = box.X + box.Width * 0.5f;
            float cy = box.Y + box.Height * 0.5f;
            Color primary = index == 6 ? Theme.Coral : (active ? Theme.Cyan : Theme.TextSecondary);
            Color secondary = index == 6 ? Theme.SakuraSoft : (active ? Theme.SakuraSoft : Theme.Violet);

            using (Pen pMain = new Pen(primary, 1.85f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (Pen pSec = new Pen(secondary, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (SolidBrush fillSoft = new SolidBrush(Color.FromArgb(active ? 55 : 28, primary)))
            {
                switch (index)
                {
                    case 0: // 切换应用: overlapping rounded windows
                    {
                        RectangleF backWin = new RectangleF(cx - 9f, cy - 8.5f, 13f, 10.5f);
                        RectangleF frontWin = new RectangleF(cx - 3.5f, cy - 2f, 13f, 10.5f);
                        using (GraphicsPath bp = Theme.RoundedRect(backWin, 2.5f))
                        {
                            g.FillPath(fillSoft, bp);
                            g.DrawPath(pSec, bp);
                        }
                        using (GraphicsPath fp = Theme.RoundedRect(frontWin, 2.5f))
                        using (SolidBrush dark = new SolidBrush(Color.FromArgb(230, 20, 28, 52)))
                        {
                            g.FillPath(dark, fp);
                            g.DrawPath(pMain, fp);
                        }
                        g.DrawLine(pMain, frontWin.X + 2.5f, frontWin.Y + 3.2f, frontWin.Right - 2.5f, frontWin.Y + 3.2f);
                        break;
                    }
                    case 1: // 游戏库: anime gamepad emblem
                    {
                        RectangleF pad = new RectangleF(cx - 10.5f, cy - 6.5f, 21f, 13.5f);
                        using (GraphicsPath pp = Theme.RoundedRect(pad, 5.5f))
                        {
                            g.FillPath(fillSoft, pp);
                            g.DrawPath(pMain, pp);
                        }
                        // D-pad cross
                        g.DrawLine(pMain, cx - 6.8f, cy + 0.3f, cx - 2.2f, cy + 0.3f);
                        g.DrawLine(pMain, cx - 4.5f, cy - 2f, cx - 4.5f, cy + 2.6f);
                        // Face buttons
                        using (SolidBrush b1 = new SolidBrush(Theme.Sakura))
                        using (SolidBrush b2 = new SolidBrush(Theme.Cyan))
                        {
                            g.FillEllipse(b1, cx + 3.4f, cy - 3.0f, 3.1f, 3.1f);
                            g.FillEllipse(b2, cx + 6.0f, cy + 0.4f, 3.1f, 3.1f);
                        }
                        if (active)
                            Theme.DrawFourPointStar(g, cx + 9.5f, cy - 9.5f, 3.2f, Theme.SakuraSoft);
                        break;
                    }
                    case 2: // 显示桌面: sleek widescreen monitor
                    {
                        RectangleF screen = new RectangleF(cx - 10f, cy - 8.5f, 20f, 13f);
                        using (GraphicsPath sp = Theme.RoundedRect(screen, 2.8f))
                        {
                            g.FillPath(fillSoft, sp);
                            g.DrawPath(pMain, sp);
                        }
                        g.DrawLine(pSec, cx - 5.5f, cy - 4.5f, cx - 2f, cy - 1f);
                        g.DrawLine(pMain, cx, cy + 4.5f, cx, cy + 8.2f);
                        g.DrawLine(pMain, cx - 5f, cy + 8.5f, cx + 5f, cy + 8.5f);
                        break;
                    }
                    case 3: // 语音输入: microphone + sound arc
                    {
                        RectangleF capsule = new RectangleF(cx - 4.2f, cy - 9.5f, 6.8f, 11f);
                        using (GraphicsPath cp = Theme.RoundedRect(capsule, 3.4f))
                        {
                            g.FillPath(fillSoft, cp);
                            g.DrawPath(pMain, cp);
                        }
                        g.DrawArc(pMain, cx - 7f, cy - 5.5f, 12.4f, 10.5f, 0f, 180f);
                        g.DrawLine(pMain, cx - 0.8f, cy + 5f, cx - 0.8f, cy + 8.8f);
                        g.DrawLine(pMain, cx - 4.2f, cy + 8.8f, cx + 2.6f, cy + 8.8f);
                        g.DrawArc(pSec, cx + 2.5f, cy - 6.5f, 7.5f, 10f, -45f, 90f);
                        break;
                    }
                    case 4: // 屏幕键盘: compact key grid
                    {
                        RectangleF kb = new RectangleF(cx - 10.5f, cy - 7f, 21f, 14f);
                        using (GraphicsPath kp = Theme.RoundedRect(kb, 3f))
                        {
                            g.FillPath(fillSoft, kp);
                            g.DrawPath(pMain, kp);
                        }
                        using (SolidBrush keyBrush = new SolidBrush(primary))
                        using (SolidBrush spBrush = new SolidBrush(secondary))
                        {
                            for (int col = 0; col < 4; col++)
                            {
                                float kx = cx - 7.5f + col * 4.2f;
                                g.FillRectangle(keyBrush, kx, cy - 4f, 2.6f, 2.2f);
                                g.FillRectangle(keyBrush, kx, cy - 0.6f, 2.6f, 2.2f);
                            }
                            g.FillRectangle(spBrush, cx - 5f, cy + 2.8f, 10f, 2f);
                        }
                        break;
                    }
                    case 5: // 系统音量: speaker + arcs or mute X
                    {
                        PointF[] cone =
                        {
                            new PointF(cx - 9.5f, cy - 3.2f),
                            new PointF(cx - 5.5f, cy - 3.2f),
                            new PointF(cx - 1.2f, cy - 7.5f),
                            new PointF(cx - 1.2f, cy + 7.5f),
                            new PointF(cx - 5.5f, cy + 3.2f),
                            new PointF(cx - 9.5f, cy + 3.2f)
                        };
                        g.FillPolygon(fillSoft, cone);
                        g.DrawPolygon(pMain, cone);
                        if (muted)
                        {
                            using (Pen mp = new Pen(Theme.Coral, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            {
                                g.DrawLine(mp, cx + 2.8f, cy - 3.5f, cx + 8.8f, cy + 3.5f);
                                g.DrawLine(mp, cx + 8.8f, cy - 3.5f, cx + 2.8f, cy + 3.5f);
                            }
                        }
                        else
                        {
                            g.DrawArc(pSec, cx - 1f, cy - 4.5f, 6.5f, 9f, -50f, 100f);
                            g.DrawArc(pMain, cx - 0.5f, cy - 7.8f, 10.5f, 15.6f, -50f, 100f);
                        }
                        break;
                    }
                    default: // 6 关闭电脑: power emblem
                    {
                        g.DrawArc(pMain, cx - 8f, cy - 7f, 16f, 16f, -55f, 290f);
                        g.DrawLine(pSec, cx, cy - 9.8f, cx, cy - 1.2f);
                        break;
                    }
                }
            }
        }

        // =====================================================================
        // 2. Game Library (Page.Library) — 540 x 520
        // =====================================================================

        void DrawLibraryBackdrop(Graphics g, int w, int h)
        {
            DrawGlassCard(g, w, h, 18f, Theme.Sakura, Theme.Violet, Theme.Cyan, true);
            DrawAvatarWithAura(g, mascotIdle, new RectangleF(34f, 30f, 48f, 48f), Theme.Cyan, Theme.Sakura, 0.18f, 1.15f);
            DrawTextLine(g, "我的游戏库", fontTitle, Theme.TextPrimary, new RectangleF(94f, 28f, 240f, 30f), StringAlignment.Near);
            DrawPill(g, "✦ STARLIGHT LAUNCHER", fontTag, 94f, 60f, 19f,
                Color.FromArgb(145, 24, 52, 86), Color.FromArgb(145, 52, 36, 86),
                Color.FromArgb(135, Theme.Cyan), Theme.Cyan, 9f);
            DrawDivider(g, 34f, 90f, 472f, Theme.Cyan);
            DrawDivider(g, 34f, 448f, 472f, Theme.Violet);
            DrawFooterBar(g, new RectangleF(20f, 456f, w - 40f, 38f), new KeyHint[]
            {
                new KeyHint("↑↓", "选择", Theme.Cyan),
                new KeyHint("A", "启动游戏", Theme.Sakura),
                new KeyHint("X", "管理游戏库", Theme.Mint),
                new KeyHint("B", "返回", Theme.Violet)
            });
        }

        void DrawLibraryPage(Graphics g, RenderState s, int w, int h, bool includeBackdrop)
        {
            if (includeBackdrop) DrawLibraryBackdrop(g, w, h);

            int count = library != null ? library.Count : 0;

            string counterText = count > 0 ? String.Format("{0} / {1}", s.Selected + 1, count) : "未添加";
            float cw = MeasurePill(g, counterText, fontBadge, 12f);
            DrawPill(g, counterText, fontBadge, 506f - cw, 40f, 26f,
                count > 0 ? Color.FromArgb(185, 28, 56, 94) : Color.FromArgb(175, 68, 32, 64),
                count > 0 ? Color.FromArgb(185, 54, 38, 92) : Color.FromArgb(175, 48, 28, 66),
                count > 0 ? Color.FromArgb(180, Theme.Cyan) : Color.FromArgb(165, Theme.Sakura),
                count > 0 ? Theme.Cyan : Theme.SakuraSoft, 12f);

            if (count <= 0)
            {
                DrawEmptyLibraryState(g, s.Phase);
            }
            else
            {
                const float listTop = 106f;
                const float rowH = 58f;
                const float rowGap = 9f;
                const float stride = rowH + rowGap;
                bool hasScroll = count > VisibleLibraryRows;
                float cardX = 34f;
                float cardW = hasScroll ? 462f : 472f;
                float scrollPos = Math.Max(0f, Math.Min(Math.Max(0, count - VisibleLibraryRows), s.SmoothLibraryScroll));
                int firstIdx = Math.Max(0, (int)Math.Floor(scrollPos));
                int lastIdx = Math.Min(count - 1, (int)Math.Ceiling(scrollPos + VisibleLibraryRows));

                RectangleF viewport = new RectangleF(cardX - 4f, listTop - 4f, cardW + 8f, VisibleLibraryRows * stride - rowGap + 8f);
                GraphicsState saved = g.Save();
                try
                {
                    g.SetClip(viewport, CombineMode.Intersect);

                    // Resting cards
                    for (int idx = firstIdx; idx <= lastIdx; idx++)
                    {
                        float ry = listTop + (idx - scrollPos) * stride;
                        RectangleF rr = new RectangleF(cardX, ry, cardW, rowH);
                        using (GraphicsPath rp = Theme.RoundedRect(rr, 13f))
                        using (SolidBrush bg = new SolidBrush(Theme.ItemRest))
                        using (Pen bd = new Pen(Theme.BorderSubtle, 1f))
                        {
                            g.FillPath(bg, rp);
                            g.DrawPath(bd, rp);
                        }
                    }

                    // Gliding highlight within visible window
                    float clampedSel = Math.Max(0f, Math.Min(count - 1f, s.SmoothSelect));
                    float highlightY = listTop + (clampedSel - scrollPos) * stride;
                    DrawSelectionHighlight(g, new RectangleF(cardX, highlightY, cardW, rowH), 13f, false, s.Phase);

                    // Rows content
                    for (int idx = firstIdx; idx <= lastIdx; idx++)
                    {
                        GameEntry entry = library.GetAt(idx);
                        if (entry == null) continue;
                        float ry = listTop + (idx - scrollPos) * stride;
                        float activeWeight = Math.Max(0f, 1f - Math.Abs(idx - clampedSel));
                        bool active = activeWeight > 0.52f;

                        // Icon box (36x36)
                        RectangleF iconBox = new RectangleF(cardX + 14f, ry + 11f, 36f, 36f);
                        DrawGameIconSlot(g, entry, iconBox, active);

                        // Launch badge on right
                        float rightLimit = cardX + cardW - 14f;
                        if (active)
                        {
                            string launchText = "启动 ▸";
                            float lw = MeasurePill(g, launchText, fontBadge, 11f);
                            DrawPill(g, launchText, fontBadge, rightLimit - lw, ry + 17f, 24f,
                                Color.FromArgb(220, 255, 118, 178), Color.FromArgb(220, 96, 206, 248),
                                Color.FromArgb(215, 255, 255, 255), Color.FromArgb(255, 16, 20, 40), 11f);
                            rightLimit -= lw + 10f;
                        }
                        else
                        {
                            DrawTextLine(g, "▸", fontSub, Theme.TextMuted,
                                new RectangleF(rightLimit - 16f, ry, 16f, rowH), StringAlignment.Far);
                            rightLimit -= 20f;
                        }

                        // Title line
                        float textX = cardX + 62f;
                        float textW = Math.Max(40f, rightLimit - textX);
                        DrawTextLine(g, entry.Name, active ? fontItem : fontItemNormal,
                            LerpColor(Color.FromArgb(225, 232, 250), Theme.TextPrimary, activeWeight),
                            new RectangleF(textX, ry + 7f, textW, 24f), StringAlignment.Near);

                        // Source pill + Voice alias hint
                        string src = String.IsNullOrEmpty(entry.Source) ? "本地程序" : entry.Source;
                        Color srcAccent = ResolveSourceColor(src);
                        float srcW = DrawPill(g, src, fontTag, textX, ry + 33f, 18f,
                            Color.FromArgb(140, srcAccent.R / 4, srcAccent.G / 4, srcAccent.B / 4 + 28),
                            Color.FromArgb(140, 22, 28, 56),
                            Color.FromArgb(155, srcAccent), srcAccent, 8f);

                        if (!String.IsNullOrEmpty(entry.VoiceAlias))
                        {
                            string aliasLabel = "♪ 可说「" + entry.VoiceAlias.Trim() + "」";
                            float ax = textX + srcW + 8f;
                            float aw = rightLimit - ax;
                            if (aw > 36f)
                            {
                                DrawTextLine(g, aliasLabel, fontSub, active ? Theme.SakuraSoft : Theme.TextMuted,
                                    new RectangleF(ax, ry + 32f, aw, 20f), StringAlignment.Near);
                            }
                        }
                    }
                }
                finally
                {
                    g.Restore(saved);
                }

                // Vertical scroll track indicator
                if (hasScroll)
                {
                    RectangleF track = new RectangleF(504f, listTop + 2f, 4.5f, VisibleLibraryRows * stride - rowGap - 4f);
                    using (GraphicsPath tp = Theme.RoundedRect(track, 2.2f))
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(75, 130, 155, 220)))
                        g.FillPath(tb, tp);

                    float ratio = VisibleLibraryRows / (float)count;
                    float thumbH = Math.Max(28f, track.Height * ratio);
                    float progressRatio = scrollPos / (float)(count - VisibleLibraryRows);
                    float thumbY = track.Y + (track.Height - thumbH) * progressRatio;
                    RectangleF thumb = new RectangleF(track.X, thumbY, track.Width, thumbH);
                    using (GraphicsPath thp = Theme.RoundedRect(thumb, 2.2f))
                    using (LinearGradientBrush thb = new LinearGradientBrush(thumb, Theme.Sakura, Theme.Cyan, LinearGradientMode.Vertical))
                        g.FillPath(thb, thp);
                }
            }
        }

        void DrawEmptyLibraryState(Graphics g, float phase)
        {
            RectangleF box = new RectangleF(48f, 132f, 444f, 276f);
            using (GraphicsPath path = Theme.RoundedRect(box, 16f))
            using (LinearGradientBrush fill = new LinearGradientBrush(box,
                Color.FromArgb(160, 24, 30, 58), Color.FromArgb(170, 18, 22, 44), LinearGradientMode.Vertical))
            using (Pen border = new Pen(Color.FromArgb(110, Theme.Violet), 1.3f) { DashStyle = DashStyle.Dash })
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            // Starlight constellation centerpiece with smooth radial OLED bloom
            float cx = box.X + box.Width * 0.5f;
            float cy = box.Y + 76f;
            float glowPulse = 0.78f + 0.22f * (float)Math.Sin(phase * 1.6f);
            DrawRadialGlow(g, cx, cy, 48f, 48f, Color.FromArgb((int)(68 * glowPulse), Theme.Sakura));
            DrawRadialGlow(g, cx + 10f, cy - 6f, 30f, 30f, Color.FromArgb((int)(52 * glowPulse), Theme.Cyan));

            Theme.DrawFourPointStar(g, cx, cy, 17f + glowPulse * 2f, Theme.SakuraSoft);
            Theme.DrawFourPointStar(g, cx - 32f, cy - 12f, 7f, Theme.Cyan);
            Theme.DrawFourPointStar(g, cx + 34f, cy + 10f, 6f, Theme.Violet);
            Theme.DrawFourPointStar(g, cx + 22f, cy - 22f, 4f, Theme.Mint);

            DrawTextLine(g, "✦ 游戏库还是空的", fontTitle, Theme.TextPrimary,
                new RectangleF(box.X + 20f, box.Y + 122f, box.Width - 40f, 30f), StringAlignment.Center);

            DrawTextLine(g, "按 [A] 或 [X] 打开设置", fontItemNormal, Theme.TextSecondary,
                new RectangleF(box.X + 20f, box.Y + 160f, box.Width - 40f, 24f), StringAlignment.Center);

            DrawTextLine(g, "一键导入 Steam 或本地游戏", fontItemNormal, Theme.TextSecondary,
                new RectangleF(box.X + 20f, box.Y + 186f, box.Width - 40f, 24f), StringAlignment.Center);

            string tipText = "支持语音直呼游戏名快速启动";
            float tipW = MeasurePill(g, tipText, fontSub, 14f);
            DrawPill(g, tipText, fontSub, cx - tipW * 0.5f, box.Y + 226f, 26f,
                Color.FromArgb(140, 34, 42, 78), Color.FromArgb(140, 44, 34, 76),
                Color.FromArgb(115, Theme.Cyan), Theme.Cyan, 14f);
        }

        static Color ResolveSourceColor(string source)
        {
            if (String.IsNullOrEmpty(source)) return Theme.SakuraSoft;
            if (source.IndexOf("Steam", StringComparison.OrdinalIgnoreCase) >= 0) return Theme.Cyan;
            if (source.IndexOf("快捷", StringComparison.OrdinalIgnoreCase) >= 0) return Theme.Violet;
            if (source.IndexOf("本地", StringComparison.OrdinalIgnoreCase) >= 0) return Theme.SakuraSoft;
            return Theme.Amber;
        }

        void DrawGameIconSlot(Graphics g, GameEntry entry, RectangleF box, bool active)
        {
            Bitmap iconBmp = GetCachedGameIcon(entry);
            using (GraphicsPath clip = Theme.RoundedRect(box, 9f))
            {
                GraphicsState saved = g.Save();
                try
                {
                    g.SetClip(clip, CombineMode.Intersect);
                    if (iconBmp != null)
                    {
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(225, 16, 22, 42)))
                            g.FillRectangle(bg, box);
                        g.DrawImage(iconBmp, box);
                    }
                    else
                    {
                        DrawGameFallbackIcon(g, box, entry.Source);
                    }
                }
                finally
                {
                    g.Restore(saved);
                }

                Color rimColor = active ? Color.FromArgb(205, Theme.Cyan) : Color.FromArgb(110, 165, 190, 255);
                using (Pen rim = new Pen(rimColor, active ? 1.4f : 1f))
                    g.DrawPath(rim, clip);
            }
        }

        static void DrawGameFallbackIcon(Graphics g, RectangleF box, string source)
        {
            Color accent = ResolveSourceColor(source);
            using (LinearGradientBrush bg = new LinearGradientBrush(box,
                Color.FromArgb(230, 38, 32, 74), Color.FromArgb(230, 20, 40, 72), 45f))
                g.FillRectangle(bg, box);

            float cx = box.X + box.Width * 0.5f;
            float cy = box.Y + box.Height * 0.52f;
            RectangleF pad = new RectangleF(cx - 10f, cy - 6f, 20f, 12.5f);
            using (GraphicsPath pp = Theme.RoundedRect(pad, 5f))
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(65, accent)))
            using (Pen pen = new Pen(accent, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.FillPath(fill, pp);
                g.DrawPath(pen, pp);
                g.DrawLine(pen, cx - 6f, cy + 0.2f, cx - 2.4f, cy + 0.2f);
                g.DrawLine(pen, cx - 4.2f, cy - 1.6f, cx - 4.2f, cy + 2f);
            }
            using (SolidBrush d1 = new SolidBrush(Theme.Sakura))
            using (SolidBrush d2 = new SolidBrush(Theme.Cyan))
            {
                g.FillEllipse(d1, cx + 2.8f, cy - 2.4f, 2.8f, 2.8f);
                g.FillEllipse(d2, cx + 5.2f, cy + 0.6f, 2.8f, 2.8f);
            }
            Theme.DrawFourPointStar(g, box.Right - 7f, box.Y + 7f, 3.6f, Theme.SakuraSoft);
        }

        Bitmap GetCachedGameIcon(GameEntry entry)
        {
            if (entry == null) return null;
            string key = (entry.Id ?? "") + "|" + (entry.IconPath ?? "") + "|" + (entry.Target ?? "");
            Bitmap cached;
            if (iconCache.TryGetValue(key, out cached)) return cached;
            if (iconCache.Count >= 64) ClearIconCache();
            Bitmap loaded = GameLibrary.TryLoadIconBitmap(entry, 48);
            iconCache[key] = loaded;
            return loaded;
        }

        void ClearIconCache()
        {
            foreach (KeyValuePair<string, Bitmap> kv in iconCache)
            {
                if (kv.Value != null) kv.Value.Dispose();
            }
            iconCache.Clear();
        }

        // =====================================================================
        // 3. System Volume (Page.Volume) — 500 x 268
        // =====================================================================

        void DrawVolumeBackdrop(Graphics g, RenderState s, int w, int h)
        {
            bool muted = s.VolumeValid && s.VolumeMuted;
            DrawGlassCard(g, w, h, 18f,
                muted ? Theme.Coral : Theme.Sakura,
                Theme.Violet,
                muted ? Theme.Sakura : Theme.Cyan, true);
            DrawDivider(g, 36f, 76f, 428f, muted ? Theme.Coral : Theme.Cyan);
            DrawDivider(g, 36f, 202f, 428f, Theme.Violet);
            DrawFooterBar(g, new RectangleF(24f, 209f, w - 48f, 36f), new KeyHint[]
            {
                new KeyHint("←→", "调节", Theme.Cyan),
                new KeyHint("A", "静音开关", Theme.Sakura),
                new KeyHint("B", "返回", Theme.Violet)
            });
        }

        void DrawVolumePage(Graphics g, RenderState s, int w, int h, bool includeBackdrop)
        {
            bool muted = s.VolumeValid && s.VolumeMuted;
            int vol = s.VolumeValid ? Math.Max(0, Math.Min(100, s.VolumePercent)) : 50;

            if (includeBackdrop) DrawVolumeBackdrop(g, s, w, h);

            // Header
            Theme.DrawFourPointStar(g, 43f, 41f, 6.2f, muted ? Theme.Coral : Theme.SakuraSoft);
            DrawTextLine(g, "系统音量", fontTitle, Theme.TextPrimary, new RectangleF(56f, 26f, 200f, 30f), StringAlignment.Near);
            DrawTextLine(g, "AUDIO CONTROL", fontTag, muted ? Theme.Coral : Theme.Cyan, new RectangleF(57f, 54f, 180f, 16f), StringAlignment.Near);

            string statusTag = muted ? "MUTE" : (s.VolumeValid ? "LIVE AUDIO" : "AUDIO");
            float sw = MeasurePill(g, statusTag, fontTag, 10f);
            DrawPill(g, statusTag, fontTag, 464f - sw, 36f, 22f,
                muted ? Color.FromArgb(180, 82, 24, 44) : Color.FromArgb(165, 22, 54, 86),
                muted ? Color.FromArgb(180, 56, 20, 40) : Color.FromArgb(165, 42, 36, 86),
                muted ? Color.FromArgb(185, Theme.Coral) : Color.FromArgb(160, Theme.Cyan),
                muted ? Theme.Coral : Theme.Cyan, 10f);

            // Speaker icon + Hero readout
            DrawLargeSpeakerIcon(g, 68f, 118f, vol, muted);

            string heroText = muted ? "已静音" : (s.VolumeValid ? vol + "%" : "调节中");
            Color heroColor = muted ? Theme.Coral : Theme.TextPrimary;
            // Subtle glow duplicate behind hero digits
            DrawTextLine(g, heroText, fontHero, Color.FromArgb(55, muted ? Theme.Coral : Theme.Cyan),
                new RectangleF(114f, 93f, 230f, 52f), StringAlignment.Near);
            DrawTextLine(g, heroText, fontHero, heroColor,
                new RectangleF(112f, 91f, 230f, 52f), StringAlignment.Near);

            string descTag = muted ? "音频已关闭" : (vol == 0 ? "静音阈值" : vol < 35 ? "轻柔模式" : vol < 75 ? "舒适均衡" : "澎湃输出");
            float dw = MeasurePill(g, descTag, fontSub, 11f);
            DrawPill(g, descTag, fontSub, 462f - dw, 106f, 24f,
                Color.FromArgb(150, 26, 34, 64), Color.FromArgb(150, 36, 32, 68),
                Color.FromArgb(115, muted ? Theme.Coral : Theme.Violet),
                muted ? Color.FromArgb(255, 175, 192) : Theme.TextSecondary, 11f);

            // Glowing Slider Track
            RectangleF track = new RectangleF(42f, 166f, 416f, 12f);
            using (GraphicsPath tp = Theme.RoundedRect(track, 6f))
            using (SolidBrush tbg = new SolidBrush(Color.FromArgb(215, 13, 17, 34)))
            using (Pen tbd = new Pen(Color.FromArgb(92, 140, 170, 245), 1f))
            {
                g.FillPath(tbg, tp);
                g.DrawPath(tbd, tp);
            }

            // Subtle scale ticks beneath track
            using (Pen tickPen = new Pen(Color.FromArgb(75, Theme.TextMuted), 1f))
            {
                for (int t = 0; t <= 4; t++)
                {
                    float tx = track.X + track.Width * (t * 0.25f);
                    g.DrawLine(tickPen, tx, track.Bottom + 4f, tx, track.Bottom + 7.5f);
                }
            }

            float ratio = muted ? 0f : (vol / 100f);
            float fillW = Math.Max(0f, track.Width * ratio);
            if (fillW > 3f)
            {
                RectangleF fillRect = new RectangleF(track.X, track.Y, fillW, track.Height);
                RectangleF glowRect = new RectangleF(track.X - 1f, track.Y - 2f, fillW + 2f, track.Height + 4f);
                using (GraphicsPath gp = Theme.RoundedRect(glowRect, 8f))
                using (LinearGradientBrush gb = new LinearGradientBrush(glowRect,
                    Color.FromArgb(62, Theme.Sakura), Color.FromArgb(62, Theme.Cyan), LinearGradientMode.Horizontal))
                    g.FillPath(gb, gp);

                using (GraphicsPath fp = Theme.RoundedRect(fillRect, 6f))
                using (LinearGradientBrush fb = CreateThreeStopBrush(track, Theme.Sakura, Theme.Violet, Theme.Cyan, 0f))
                    g.FillPath(fb, fp);
            }

            // Glowing white-rimmed thumb orb
            float thumbX = track.X + fillW;
            float thumbY = track.Y + track.Height * 0.5f;
            Color orbColor = muted ? Theme.Coral : Theme.Cyan;
            DrawRadialGlow(g, thumbX, thumbY, 17f, 17f, Color.FromArgb(125, orbColor));
            using (SolidBrush orbFill = new SolidBrush(muted ? Color.FromArgb(240, 95, 34, 54) : Color.FromArgb(245, 36, 48, 92)))
            using (Pen orbRim = new Pen(Color.White, 2.4f))
            {
                g.FillEllipse(orbFill, thumbX - 8f, thumbY - 8f, 16f, 16f);
                g.DrawEllipse(orbRim, thumbX - 8f, thumbY - 8f, 16f, 16f);
            }
            using (SolidBrush coreDot = new SolidBrush(muted ? Theme.Coral : Theme.SakuraSoft))
                g.FillEllipse(coreDot, thumbX - 3f, thumbY - 3f, 6f, 6f);
        }

        static void DrawLargeSpeakerIcon(Graphics g, float cx, float cy, int vol, bool muted)
        {
            Color bodyColor = muted ? Theme.Coral : Theme.Cyan;
            PointF[] cone =
            {
                new PointF(cx - 17f, cy - 6f),
                new PointF(cx - 9f, cy - 6f),
                new PointF(cx - 1f, cy - 14f),
                new PointF(cx - 1f, cy + 14f),
                new PointF(cx - 9f, cy + 6f),
                new PointF(cx - 17f, cy + 6f)
            };
            using (LinearGradientBrush fill = new LinearGradientBrush(
                new RectangleF(cx - 18f, cy - 15f, 18f, 30f),
                Color.FromArgb(95, bodyColor), Color.FromArgb(45, Theme.Sakura), 45f))
            using (Pen pen = new Pen(bodyColor, 2.2f) { LineJoin = LineJoin.Round })
            {
                g.FillPolygon(fill, cone);
                g.DrawPolygon(pen, cone);
            }

            if (muted)
            {
                using (Pen xp = new Pen(Theme.Coral, 2.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(xp, cx + 6f, cy - 6.5f, cx + 18f, cy + 6.5f);
                    g.DrawLine(xp, cx + 18f, cy - 6.5f, cx + 6f, cy + 6.5f);
                }
            }
            else
            {
                DrawWaveArc(g, cx - 1f, cy, 8f, vol > 0, Theme.Mint);
                DrawWaveArc(g, cx - 1f, cy, 13.5f, vol >= 35, Theme.Cyan);
                DrawWaveArc(g, cx - 1f, cy, 19f, vol >= 70, Theme.SakuraSoft);
            }
        }

        static void DrawWaveArc(Graphics g, float originX, float cy, float radius, bool lit, Color color)
        {
            Color c = lit ? color : Color.FromArgb(52, Theme.TextMuted);
            using (Pen p = new Pen(c, lit ? 2.4f : 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(p, originX - radius * 0.55f, cy - radius, radius * 1.55f, radius * 2f, -48f, 96f);
        }

        // =====================================================================
        // 4. Power Confirmation (Page.Power) — 500 x 288
        // =====================================================================

        void DrawPowerBackdrop(Graphics g, int w, int h)
        {
            DrawGlassCard(g, w, h, 18f, Theme.Coral, Theme.Sakura, Theme.Amber, true);
            DrawTextLine(g, "关闭电脑", fontTitle, Theme.TextPrimary, new RectangleF(36f, 25f, 112f, 30f), StringAlignment.Near);
            DrawPill(g, "POWER SEQUENCE", fontTag, 140f, 31f, 19f,
                Color.FromArgb(180, 86, 24, 46), Color.FromArgb(180, 62, 22, 48),
                Color.FromArgb(180, Theme.Coral), Color.FromArgb(255, 178, 192), 9f);
            DrawDivider(g, 36f, 64f, 428f, Theme.Coral);
            DrawDivider(g, 36f, 216f, 428f, Theme.Coral);
            DrawFooterBar(g, new RectangleF(24f, 224f, w - 48f, 36f), new KeyHint[]
            {
                new KeyHint("A", "长按确认", Theme.Coral),
                new KeyHint("B", "取消返回", Theme.Cyan)
            });
        }

        void DrawPowerPage(Graphics g, RenderState s, int w, int h, bool includeBackdrop)
        {
            if (includeBackdrop) DrawPowerBackdrop(g, w, h);

            float pStar = 0.7f + 0.3f * (float)Math.Sin(s.Phase * 2.3f);
            Theme.DrawFourPointStar(g, 458f, 40f, 5.5f + pStar * 1.5f, Color.FromArgb((int)(175 + 75 * pStar), Theme.Coral));

            // Centered radial progress ring (68px diameter)
            const float ringSize = 68f;
            float cx = w * 0.5f;
            float cy = 110f;
            RectangleF ringRect = new RectangleF(cx - ringSize * 0.5f, cy - ringSize * 0.5f, ringSize, ringSize);

            float intensity = 0.28f + 0.72f * (s.Progress / 100f);
            float pulse = 0.85f + 0.15f * (float)Math.Sin(s.Phase * 2.4f);
            DrawRadialGlow(g, cx, cy, 50f, 50f, Color.FromArgb((int)(92 * intensity * pulse), Theme.Coral));

            using (SolidBrush well = new SolidBrush(Color.FromArgb(225, 22, 16, 36)))
                g.FillEllipse(well, ringRect);

            using (Pen trackPen = new Pen(Color.FromArgb(72, Theme.Coral), 5.5f))
                g.DrawEllipse(trackPen, ringRect);

            if (s.Progress > 0)
            {
                float sweep = 360f * (s.Progress / 100f);
                using (LinearGradientBrush arcBrush = new LinearGradientBrush(ringRect, Theme.Coral, Theme.Amber, 45f))
                using (Pen arcPen = new Pen(arcBrush, 5.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(arcPen, ringRect, -90f, sweep);
            }

            // Crisp power emblem inside ring
            Color iconColor = s.Progress > 0 ? Color.White : Theme.Coral;
            using (Pen pRing = new Pen(iconColor, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (Pen pStem = new Pen(s.Progress > 0 ? Theme.Amber : Theme.SakuraSoft, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(pRing, cx - 11f, cy - 9.5f, 22f, 22f, -55f, 290f);
                g.DrawLine(pStem, cx, cy - 13.5f, cx, cy - 1.5f);
            }

            // Dynamic prompt text
            string prompt = s.Progress == 0
                ? "松开 [A] 后，再长按 1.5 秒关闭电脑"
                : String.Format("正在确认关机… {0}%", s.Progress);
            DrawTextLine(g, prompt, s.Progress > 0 ? fontItem : fontItemNormal,
                s.Progress > 0 ? Theme.SakuraSoft : Theme.TextPrimary,
                new RectangleF(34f, 152f, w - 68f, 26f), StringAlignment.Center);

            // Sleek glowing horizontal progress bar
            RectangleF track = new RectangleF(54f, 189f, 392f, 10f);
            using (GraphicsPath tp = Theme.RoundedRect(track, 5f))
            using (SolidBrush tbg = new SolidBrush(Color.FromArgb(215, 22, 16, 34)))
            using (Pen tbd = new Pen(Color.FromArgb(90, Theme.Coral), 1f))
            {
                g.FillPath(tbg, tp);
                g.DrawPath(tbd, tp);
            }

            float barW = track.Width * (s.Progress / 100f);
            if (barW > 3f)
            {
                RectangleF fillR = new RectangleF(track.X, track.Y, barW, track.Height);
                RectangleF glowR = new RectangleF(track.X - 1f, track.Y - 2f, barW + 2f, track.Height + 4f);
                using (GraphicsPath gp = Theme.RoundedRect(glowR, 7f))
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(65, Theme.Coral)))
                    g.FillPath(gb, gp);

                using (GraphicsPath fp = Theme.RoundedRect(fillR, 5f))
                using (LinearGradientBrush fb = CreateThreeStopBrush(track, Theme.Coral, Theme.Sakura, Theme.Amber, 0f))
                    g.FillPath(fb, fp);

                // Leading spark dot
                using (SolidBrush sp = new SolidBrush(Color.White))
                    g.FillEllipse(sp, track.X + barW - 4.5f, track.Y + 1.5f, 7f, 7f);
            }
        }

        // =====================================================================
        // 5. Top Floating Toast Pill — 500 x 86
        // =====================================================================

        void DrawToastBackdrop(Graphics g, int w, int h)
        {
            DrawGlassCard(g, w, h, 16f, Theme.Sakura, Theme.Violet, Theme.Cyan, false);

            // Subtle mini corner brackets on capsule ends
            RectangleF card = new RectangleF(ShadowPad, ShadowPad, w - ShadowPad * 2f, h - ShadowPad * 2f);
            RectangleF br = new RectangleF(card.X - 2.5f, card.Y - 2.5f, card.Width + 5f, card.Height + 5f);
            Theme.DrawCornerBrackets(g, br, 9f, 1.5f, Color.FromArgb(200, Theme.Sakura), Color.FromArgb(200, Theme.Cyan));

            // Left glowing neon accent bar
            RectangleF barGlow = new RectangleF(24.5f, 24f, 7f, 38f);
            using (GraphicsPath bgp = Theme.RoundedRect(barGlow, 3.5f))
            using (SolidBrush bgb = new SolidBrush(Color.FromArgb(60, Theme.Sakura)))
                g.FillPath(bgb, bgp);

            RectangleF bar = new RectangleF(26f, 26f, 4f, 34f);
            using (GraphicsPath bp = Theme.RoundedRect(bar, 2f))
            using (LinearGradientBrush bb = new LinearGradientBrush(bar, Theme.Sakura, Theme.Cyan, LinearGradientMode.Vertical))
                g.FillPath(bb, bp);

            // Right decorative telemetry dots
            Color[] dots = { Theme.Cyan, Theme.Violet, Theme.SakuraSoft };
            int[] alphas = { 215, 165, 115 };
            for (int i = 0; i < 3; i++)
            {
                using (SolidBrush db = new SolidBrush(Color.FromArgb(alphas[i], dots[i])))
                    g.FillEllipse(db, 452f + i * 9f, 40.5f, 5f, 5f);
            }
        }

        void DrawToastPanel(Graphics g, RenderState s, int w, int h, bool includeBackdrop)
        {
            if (includeBackdrop) DrawToastBackdrop(g, w, h);

            // Animated starlight emblem
            float pulse = 0.72f + 0.28f * (float)Math.Sin(s.Phase * 2.2f);
            DrawRadialGlow(g, 50f, 43f, 18f, 18f, Color.FromArgb((int)(88 * pulse), Theme.Cyan));
            Theme.DrawFourPointStar(g, 50f, 43f, 7.2f + pulse * 1.4f, Theme.SakuraSoft);
            Theme.DrawFourPointStar(g, 58f, 35f, 3.0f, Theme.Cyan);

            // Toast message
            DrawTextLine(g, s.ToastText ?? "", fontToast, Theme.TextPrimary,
                new RectangleF(70f, 14f, 372f, 58f), StringAlignment.Near);
        }

        // =====================================================================
        // 6. Bottom Anime Voice Dock — 560 x 144
        // =====================================================================

        void DrawVoiceBackdrop(Graphics g, RenderState s, int w, int h)
        {
            VoiceStatus vs = s.Voice ?? new VoiceStatus();
            bool isDictation = vs.Dictation || vs.State == VoiceState.ListeningDictation;
            bool isError = vs.State == VoiceState.Error;
            Color rimStart = isError ? Theme.Coral : (isDictation ? Theme.Sakura : Theme.Cyan);
            Color rimMid = isError ? Theme.Sakura : Theme.Violet;
            Color rimEnd = isError ? Theme.Amber : (isDictation ? Theme.SakuraSoft : Theme.Mint);
            DrawGlassCard(g, w, h, 18f, rimStart, rimMid, rimEnd, true);
            DrawDivider(g, 104f, 92f, 426f, rimStart);
        }

        void DrawVoiceDock(Graphics g, RenderState s, int w, int h, bool includeBackdrop)
        {
            VoiceStatus vs = s.Voice ?? new VoiceStatus();
            bool isListening = vs.State == VoiceState.ListeningCommands || vs.State == VoiceState.ListeningDictation;
            bool isDictation = vs.Dictation || vs.State == VoiceState.ListeningDictation;
            bool isError = vs.State == VoiceState.Error;
            bool isFeedback = vs.State == VoiceState.Feedback;

            Color rimStart = isError ? Theme.Coral : (isDictation ? Theme.Sakura : Theme.Cyan);
            Color rimMid = isError ? Theme.Sakura : Theme.Violet;
            Color rimEnd = isError ? Theme.Amber : (isDictation ? Theme.SakuraSoft : Theme.Mint);

            if (includeBackdrop) DrawVoiceBackdrop(g, s, w, h);

            // Circular navigator avatar (mascotListen while actively listening, mascotIdle otherwise)
            Image avatar = isListening ? (mascotListen ?? mascotIdle) : mascotIdle;
            float auraBoost = isListening ? (0.35f + 0.65f * (s.AudioLevel / 100f)) : 0.18f;
            RectangleF avatarRect = new RectangleF(32f, 45f, 54f, 54f);
            DrawAvatarWithAura(g, avatar, avatarRect, rimStart, rimEnd, auraBoost, s.Phase);

            // Live status indicator dot on bottom-right of avatar
            Color dotColor = isError ? Theme.Coral : (isFeedback ? Theme.Mint : (isDictation ? Theme.Sakura : Theme.Mint));
            using (SolidBrush collar = new SolidBrush(Color.FromArgb(245, 14, 18, 36)))
            using (SolidBrush dot = new SolidBrush(dotColor))
            {
                g.FillEllipse(collar, 73f, 86f, 15f, 15f);
                g.FillEllipse(dot, 76f, 89f, 9f, 9f);
            }

            // Top Row: mode badge pill + live Headline
            string modeLabel = isError ? "! 语音提示" : (isDictation ? "♪ 离线听写" : "✦ 指令模式");
            Color pillL = isError ? Color.FromArgb(190, 88, 24, 44)
                        : (isDictation ? Color.FromArgb(185, 86, 30, 74) : Color.FromArgb(185, 18, 66, 84));
            Color pillR = isError ? Color.FromArgb(190, 56, 20, 40)
                        : (isDictation ? Color.FromArgb(185, 56, 34, 88) : Color.FromArgb(185, 28, 48, 86));
            Color pillText = isError ? Theme.Coral : (isDictation ? Theme.SakuraSoft : Theme.Mint);
            float modeW = DrawPill(g, modeLabel, fontBadge, 104f, 25f, 22f, pillL, pillR,
                Color.FromArgb(180, rimStart), pillText, 10f);

            string headline = !String.IsNullOrEmpty(vs.Headline)
                ? vs.Headline
                : (isDictation ? "正在听写文字…" : "正在聆听指令…");
            DrawTextLine(g, headline, fontVoiceHead, isError ? Color.FromArgb(255, 186, 198) : Theme.TextPrimary,
                new RectangleF(104f + modeW + 10f, 23f, 530f - (104f + modeW + 10f), 26f), StringAlignment.Near);

            // Middle Row: 16-bar animated audio equalizer waveform + live Detail
            DrawEqualizer(g, new RectangleF(104f, 55f, 118f, 30f), s.EqBars, isDictation, isError, isFeedback);

            string detail = !String.IsNullOrEmpty(vs.Detail)
                ? vs.Detail
                : (isDictation ? "请清晰说出要输入的文字…" : "可说「打开游戏库」「音量大一点」或游戏名…");
            Color detailColor = isError ? Color.FromArgb(255, 152, 168)
                              : (isFeedback ? Theme.Mint : Theme.TextSecondary);
            DrawTextLine(g, detail, fontVoiceDetail, detailColor,
                new RectangleF(232f, 54f, 298f, 32f), StringAlignment.Near);

            // Bottom Row: compact Hint or console keycap pills
            DrawVoiceBottomRow(g, vs, new RectangleF(104f, 97f, 426f, 24f));
        }

        static void DrawEqualizer(Graphics g, RectangleF area, float[] bars, bool isDictation, bool isError, bool isFeedback)
        {
            float barW = 4.6f;
            float gap = (area.Width - EqBarCount * barW) / (EqBarCount - 1);
            float centerY = area.Y + area.Height * 0.5f;

            for (int i = 0; i < EqBarCount; i++)
            {
                float v = (bars != null && i < bars.Length) ? bars[i] : 0.15f;
                v = Math.Max(0.10f, Math.Min(1f, v));
                float bh = Math.Max(4f, area.Height * v);
                float bx = area.X + i * (barW + gap);
                float by = centerY - bh * 0.5f;

                float t = i / (float)(EqBarCount - 1);
                Color c;
                if (isError)
                    c = LerpColor(Theme.Coral, Theme.Amber, t);
                else if (isFeedback)
                    c = LerpColor(Theme.Mint, Theme.Cyan, t);
                else if (isDictation)
                    c = LerpColor(Theme.Sakura, Theme.Violet, t);
                else
                    c = LerpColor(Theme.Cyan, Theme.Mint, t);

                RectangleF br = new RectangleF(bx, by, barW, bh);
                using (GraphicsPath bp = Theme.RoundedRect(br, barW * 0.5f))
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(228, c)))
                    g.FillPath(bb, bp);
            }
        }

        void DrawVoiceBottomRow(Graphics g, VoiceStatus vs, RectangleF area)
        {
            if (!String.IsNullOrEmpty(vs.Hint))
            {
                if (vs.Hint.IndexOf('[') >= 0 && vs.Hint.IndexOf(']') > vs.Hint.IndexOf('['))
                {
                    DrawInlineBracketHint(g, vs.Hint, area);
                    return;
                }
                Theme.DrawFourPointStar(g, area.X + 5f, area.Y + area.Height * 0.5f, 3.6f, Theme.Cyan);
                DrawTextLine(g, vs.Hint, fontKeyLabel, Theme.TextSecondary,
                    new RectangleF(area.X + 14f, area.Y, area.Width - 14f, area.Height), StringAlignment.Near);
                return;
            }

            string keyLabel = !String.IsNullOrEmpty(vs.KeyLabel)
                ? vs.KeyLabel
                : (prefs != null ? prefs.VoiceKeyLabel : "Y");

            float curX = area.X;
            const float keyH = 19f;
            float keyY = area.Y + (area.Height - keyH) * 0.5f;

            if (vs.PushToTalk)
            {
                curX = DrawPlainSegment(g, "松开", curX, area.Y, area.Height, Theme.TextSecondary) + 5f;
                curX += Theme.DrawKeycap(g, keyLabel, fontKey, curX, keyY, keyH, Theme.Sakura) + 5f;
                curX = DrawPlainSegment(g, "结束", curX, area.Y, area.Height, Theme.TextSecondary) + 14f;
                curX += Theme.DrawKeycap(g, "X", fontKey, curX, keyY, keyH, Theme.Cyan) + 5f;
                DrawPlainSegment(g, "切换打字/指令", curX, area.Y, area.Height, Theme.TextSecondary);
            }
            else
            {
                curX += Theme.DrawKeycap(g, "X", fontKey, curX, keyY, keyH, Theme.Cyan) + 5f;
                curX = DrawPlainSegment(g, "切换打字/指令", curX, area.Y, area.Height, Theme.TextSecondary) + 14f;
                string endKey = keyLabel == "B" ? "B" : (keyLabel + "/B");
                curX += Theme.DrawKeycap(g, endKey, fontKey, curX, keyY, keyH, Theme.Sakura) + 5f;
                DrawPlainSegment(g, "结束语音", curX, area.Y, area.Height, Theme.TextSecondary);
            }
        }

        void DrawInlineBracketHint(Graphics g, string hint, RectangleF area)
        {
            float curX = area.X;
            float maxX = area.Right;
            const float keyH = 19f;
            float keyY = area.Y + (area.Height - keyH) * 0.5f;
            int idx = 0;
            int keyIndex = 0;
            Color[] palette = { Theme.Cyan, Theme.Sakura, Theme.Mint, Theme.Violet };

            while (idx < hint.Length && curX < maxX - 16f)
            {
                int open = hint.IndexOf('[', idx);
                if (open < 0)
                {
                    string tail = hint.Substring(idx).TrimStart();
                    if (tail.Length > 0)
                        DrawTextLine(g, tail, fontKeyLabel, Theme.TextSecondary,
                            new RectangleF(curX, area.Y, maxX - curX, area.Height), StringAlignment.Near);
                    break;
                }
                if (open > idx)
                {
                    string plain = hint.Substring(idx, open - idx).Trim();
                    if (plain.Length > 0)
                        curX = DrawPlainSegment(g, plain, curX, area.Y, area.Height, Theme.TextSecondary) + 6f;
                }
                int close = hint.IndexOf(']', open + 1);
                if (close < 0)
                {
                    DrawTextLine(g, hint.Substring(open), fontKeyLabel, Theme.TextSecondary,
                        new RectangleF(curX, area.Y, maxX - curX, area.Height), StringAlignment.Near);
                    break;
                }
                string token = hint.Substring(open + 1, close - open - 1).Trim();
                if (token.Length > 0)
                {
                    float kw = Theme.MeasureKeycap(g, token, fontKey, keyH);
                    if (curX + kw > maxX) break;
                    Theme.DrawKeycap(g, token, fontKey, curX, keyY, keyH, palette[keyIndex % palette.Length]);
                    curX += kw + 6f;
                    keyIndex++;
                }
                idx = close + 1;
            }
        }

        float DrawPlainSegment(Graphics g, string text, float x, float y, float h, Color color)
        {
            if (String.IsNullOrEmpty(text)) return x;
            using (StringFormat mfmt = new StringFormat(StringFormat.GenericTypographic))
            {
                mfmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                SizeF sz = g.MeasureString(text, fontKeyLabel, 300, mfmt);
                DrawTypoText(g, text, fontKeyLabel, color, new RectangleF(x, y, sz.Width + 8f, h), StringAlignment.Near);
                return x + sz.Width + 2f;
            }
        }

        static float ComputeEqBarTarget(int index, float audioLevel, float phase, VoiceState state)
        {
            float norm = (index - (EqBarCount - 1) * 0.5f) / ((EqBarCount - 1) * 0.5f);
            float envelope = 0.42f + 0.58f * (float)Math.Cos(norm * Math.PI * 0.48);

            if (state == VoiceState.Processing)
            {
                float wave = 0.5f + 0.5f * (float)Math.Sin(phase * 3.2f - index * 0.55f);
                return 0.16f + 0.44f * wave * envelope;
            }
            if (state == VoiceState.Feedback)
            {
                float wave = 0.5f + 0.5f * (float)Math.Sin(phase * 1.6f + index * 0.45f);
                return 0.18f + 0.28f * wave * envelope;
            }
            if (state == VoiceState.Error)
            {
                return 0.16f + 0.08f * (float)Math.Sin(phase * 1.4f + index * 0.4f);
            }

            float level = Math.Max(0f, Math.Min(1f, audioLevel / 100f));
            float h1 = 0.5f + 0.5f * (float)Math.Sin(phase * 2.7f + index * 0.72f);
            float h2 = 0.5f + 0.5f * (float)Math.Sin(phase * 4.1f - index * 1.15f);
            float organic = 0.62f * h1 + 0.38f * h2;
            float idle = (0.14f + 0.18f * (0.5f + 0.5f * (float)Math.Sin(phase * 1.35f + index * 0.48f))) * envelope;
            float active = (0.18f + 0.82f * level * (0.35f + 0.65f * organic)) * envelope;
            return Math.Max(idle, Math.Min(1f, active));
        }

        static void FillSnapshotEqBars(float[] dest, float audioLevel, float phase, VoiceState state)
        {
            for (int i = 0; i < dest.Length; i++)
                dest[i] = ComputeEqBarTarget(i, audioLevel, phase, state);
        }

        static Color LerpColor(Color a, Color b, float t)
        {
            float c = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * c),
                (int)(a.G + (b.G - a.G) * c),
                (int)(a.B + (b.B - a.B) * c));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                toastTimer.Stop();
                toastTimer.Dispose();
                animTimer.Stop();
                animTimer.Dispose();
                EnsureHighResTimer(false);
                DisposeLayeredSurface();
                InvalidateBackdropCache();

                fontTitle.Dispose();
                fontTag.Dispose();
                fontItem.Dispose();
                fontItemNormal.Dispose();
                fontSub.Dispose();
                fontBadge.Dispose();
                fontKey.Dispose();
                fontKeyLabel.Dispose();
                fontHero.Dispose();
                fontToast.Dispose();
                fontVoiceHead.Dispose();
                fontVoiceDetail.Dispose();

                if (mascotIdle != null) mascotIdle.Dispose();
                if (mascotListen != null) mascotListen.Dispose();
                ClearIconCache();
            }
            base.Dispose(disposing);
        }
    }
}
