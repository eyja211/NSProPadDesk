using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PadDesk
{
    internal sealed class SettingsForm : Form
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        const int EM_SETCUEBANNER = 0x1501;

        readonly Preferences prefs;
        readonly GameLibrary library;
        readonly Action changed;
        readonly Action libraryChanged;
        readonly Action guide;
        readonly Action<Action<int, string, string>> startVoiceTest;
        readonly Action stopVoiceTest;
        readonly Func<GameEntry, string> customLauncher;

        readonly float dpiScale;
        readonly Icon windowIcon;
        readonly Image mascotIdle;
        readonly Font baseFont;
        readonly Font titleFont;
        readonly Font subtitleFont;
        readonly Font boldFont;
        readonly Font smallFont;
        readonly Font badgeFont;

        readonly HeroHeaderPanel heroHeader;
        readonly AnimeTabBar tabBar;
        readonly Panel contentHost;
        readonly Panel tabControlPanel;
        readonly Panel tabVoicePanel;
        readonly Panel tabLibraryPanel;

        // Tab 0 controls
        readonly AnimeComboBox triggerCombo;
        readonly AnimeComboBox screenCombo;
        readonly AnimeSlider speedSlider;
        readonly AnimeSlider deadSlider;
        readonly AnimeSwitch startupSwitch;

        // Tab 1 controls
        readonly AnimeComboBox voiceKeyCombo;
        readonly AnimeComboBox voiceTriggerCombo;
        readonly AnimeComboBox voiceModeCombo;
        readonly AnimeComboBox voiceDictationCombo;
        readonly AnimeSlider voiceSensitivitySlider;
        readonly AnimeButton voiceTestButton;
        readonly AnimeLevelMeter voiceLevelMeter;
        readonly Label voiceStateLabel;
        readonly Label voiceRecognizedLabel;
        bool voiceTesting;

        // Tab 2 controls
        readonly AnimeButton addGameButton;
        readonly AnimeButton scanGameButton;
        readonly AnimeButton editGameButton;
        readonly AnimeButton moveUpButton;
        readonly AnimeButton moveDownButton;
        readonly AnimeButton launchGameButton;
        readonly AnimeButton removeGameButton;
        readonly DarkListBox gameListBox;
        readonly EmptyLibraryOverlay emptyLibraryOverlay;
        readonly Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        List<GameEntry> libraryEntries = new List<GameEntry>();

        // Footer controls
        readonly Label footerFeedbackLabel;
        readonly AnimeButton guideButton;
        readonly AnimeButton resetButton;
        readonly AnimeButton saveButton;

        int currentTab;

        sealed class DisplayChoice
        {
            public string Id;
            public string Name;
            public override string ToString() { return Name; }
        }

        public SettingsForm(
            Preferences prefs,
            GameLibrary library,
            Action changed,
            Action libraryChanged,
            Action guide,
            Action<Action<int, string, string>> startVoiceTest,
            Action stopVoiceTest)
            : this(prefs, library, changed, libraryChanged, guide, startVoiceTest, stopVoiceTest, 0)
        {
        }

        public SettingsForm(
            Preferences prefs,
            GameLibrary library,
            Action changed,
            Action libraryChanged,
            Action guide,
            Action<Action<int, string, string>> startVoiceTest,
            Action stopVoiceTest,
            int initialTab,
            Func<GameEntry, string> customLauncher = null)
        {
            this.prefs = prefs;
            this.library = library;
            this.changed = changed;
            this.libraryChanged = libraryChanged;
            this.guide = guide;
            this.startVoiceTest = startVoiceTest;
            this.stopVoiceTest = stopVoiceTest;
            this.customLauncher = customLauncher;

            SuspendLayout();

            using (Graphics g = CreateGraphics())
                dpiScale = g.DpiY / 96f;

            Text = "手柄桌面 · 星穹控制台";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.BgDeep;
            ForeColor = Theme.TextPrimary;
            baseFont = new Font("Microsoft YaHei UI", 9.5f);
            Font = baseFont;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(680, 624);

            try { windowIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Icon = windowIcon; }
            catch { }

            mascotIdle = Theme.LoadEmbeddedImage("PadDesk.mascot_idle.png");
            titleFont = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
            subtitleFont = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Regular);
            boldFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            smallFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            badgeFont = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);

            // 1. Hero Header
            heroHeader = new HeroHeaderPanel(mascotIdle, titleFont, subtitleFont, badgeFont);
            heroHeader.Dock = DockStyle.Top;
            heroHeader.Height = 82;

            // 2. Segmented Tab Bar
            tabBar = new AnimeTabBar(new string[] { "✦ 操控与显示", "♪ 语音与口令", "★ 游戏库" }, boldFont);
            tabBar.Dock = DockStyle.Top;
            tabBar.Height = 52;
            tabBar.TabSelected += delegate(object s, int idx) { SelectTab(idx); };

            // 3. Footer Action Bar
            FooterPanel footer = new FooterPanel();
            footer.Dock = DockStyle.Bottom;
            footer.Size = new Size(680, 62);

            guideButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
            guideButton.Text = "查看按键图";
            guideButton.Click += delegate { if (this.guide != null) this.guide(); };

            resetButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
            resetButton.Text = "恢复默认";
            resetButton.Click += delegate { ResetToDefaults(); };

            footerFeedbackLabel = new Label();
            footerFeedbackLabel.AutoSize = false;
            footerFeedbackLabel.TextAlign = ContentAlignment.MiddleCenter;
            footerFeedbackLabel.Font = smallFont;
            footerFeedbackLabel.ForeColor = Theme.Mint;
            footerFeedbackLabel.BackColor = Color.Transparent;

            saveButton = new AnimeButton(AnimeButtonStyle.Primary, boldFont);
            saveButton.Text = "✦ 保存设置";
            saveButton.Click += delegate { SaveAndClose(); };

            footer.Controls.Add(guideButton);
            footer.Controls.Add(resetButton);
            footer.Controls.Add(footerFeedbackLabel);
            footer.Controls.Add(saveButton);
            Action layoutFooter = delegate
            {
                if (!footer.IsHandleCreated && footer.ClientSize.Width <= 0) return;
                float s = dpiScale > 0.5f ? dpiScale : 1f;
                int w = footer.ClientSize.Width;
                int h = footer.ClientSize.Height;
                int pad = (int)Math.Round(18 * s);
                int gap = (int)Math.Round(8 * s);
                int btnH = Math.Min(h - 10, (int)Math.Round(36 * s));
                int y = Math.Max(4, (h - btnH) / 2);
                int guideW = (int)Math.Round(108 * s);
                int resetW = (int)Math.Round(94 * s);
                int saveW = (int)Math.Round(132 * s);
                guideButton.Bounds = new Rectangle(pad, y, guideW, btnH);
                resetButton.Bounds = new Rectangle(guideButton.Right + gap, y, resetW, btnH);
                saveButton.Bounds = new Rectangle(Math.Max(resetButton.Right + gap, w - pad - saveW), y, saveW, btnH);
                int fbX = resetButton.Right + gap;
                int fbW = Math.Max(20, saveButton.Left - gap - fbX);
                footerFeedbackLabel.Bounds = new Rectangle(fbX, y, fbW, btnH);
            };
            footer.Layout += delegate { layoutFooter(); };
            footer.SizeChanged += delegate { layoutFooter(); };
            Shown += delegate { layoutFooter(); };

            // 4. Content Host
            contentHost = new Panel();
            contentHost.Dock = DockStyle.Fill;
            contentHost.BackColor = Theme.BgDeep;
            contentHost.Padding = new Padding(18, 4, 18, 4);

            // === TAB 0: 操控与显示 ===
            tabControlPanel = new Panel();
            tabControlPanel.Dock = DockStyle.Fill;
            tabControlPanel.BackColor = Theme.BgDeep;

            AnimeCard cardDisplay = new AnimeCard("✦ 切换与显示", Theme.Cyan, boldFont);
            cardDisplay.Bounds = new Rectangle(0, 6, 644, 126);

            Label lblTrigger = CreateFieldLabel("模式切换手势", 16, 44, 128);
            triggerCombo = new AnimeComboBox(dpiScale);
            triggerCombo.Bounds = new Rectangle(152, 41, 474, 30);
            triggerCombo.Items.AddRange(new object[] { "方形截图键 · 长按 1 秒", "− 与 ＋ 同时长按 1 秒" });

            Label lblScreen = CreateFieldLabel("菜单显示器", 16, 84, 128);
            screenCombo = new AnimeComboBox(dpiScale);
            screenCombo.Bounds = new Rectangle(152, 81, 474, 30);
            PopulateDisplays(this.prefs != null ? this.prefs.Display : "");

            cardDisplay.Controls.Add(lblTrigger);
            cardDisplay.Controls.Add(triggerCombo);
            cardDisplay.Controls.Add(lblScreen);
            cardDisplay.Controls.Add(screenCombo);

            AnimeCard cardFeel = new AnimeCard("✦ 摇杆与指针手感", Theme.Sakura, boldFont);
            cardFeel.Bounds = new Rectangle(0, 144, 644, 142);

            Label lblSpeed = CreateFieldLabel("指针速度", 16, 48, 128);
            speedSlider = new AnimeSlider(300, 3000, 50, boldFont);
            speedSlider.Bounds = new Rectangle(152, 40, 474, 38);
            speedSlider.ValueFormatter = delegate(int v) { return v.ToString() + " px/s"; };

            Label lblDead = CreateFieldLabel("摇杆死区", 16, 98, 128);
            deadSlider = new AnimeSlider(6, 40, 1, boldFont);
            deadSlider.Bounds = new Rectangle(152, 90, 474, 38);
            deadSlider.ValueFormatter = delegate(int v) { return v.ToString() + "%"; };

            cardFeel.Controls.Add(lblSpeed);
            cardFeel.Controls.Add(speedSlider);
            cardFeel.Controls.Add(lblDead);
            cardFeel.Controls.Add(deadSlider);

            AnimeCard cardSystem = new AnimeCard("✦ 系统集成", Theme.Violet, boldFont);
            cardSystem.Bounds = new Rectangle(0, 298, 644, 108);

            startupSwitch = new AnimeSwitch(boldFont, smallFont);
            startupSwitch.Bounds = new Rectangle(16, 42, 610, 48);
            startupSwitch.LabelText = "登录 Windows 后自动待命";
            startupSwitch.SubText = "开机静默驻留系统托盘，长按切换手势随时接管桌面";

            cardSystem.Controls.Add(startupSwitch);

            tabControlPanel.Controls.Add(cardDisplay);
            tabControlPanel.Controls.Add(cardFeel);
            tabControlPanel.Controls.Add(cardSystem);

            // === TAB 1: 语音与口令 ===
            tabVoicePanel = new Panel();
            tabVoicePanel.Dock = DockStyle.Fill;
            tabVoicePanel.BackColor = Theme.BgDeep;
            tabVoicePanel.Visible = false;

            AnimeCard cardVoiceCfg = new AnimeCard("♪ 触发与引擎配置", Theme.Sakura, boldFont);
            cardVoiceCfg.Bounds = new Rectangle(0, 4, 644, 192);

            Label lblVKey = CreateFieldLabel("语音快捷键", 14, 39, 82);
            voiceKeyCombo = new AnimeComboBox(dpiScale);
            voiceKeyCombo.Bounds = new Rectangle(100, 36, 178, 28);
            voiceKeyCombo.Items.AddRange(new object[]
            {
                "Y 键（推荐）",
                "L 肩键",
                "R 肩键",
                "仅从 ＋ 菜单打开"
            });

            Label lblVTrig = CreateFieldLabel("按键方式", 292, 39, 70);
            voiceTriggerCombo = new AnimeComboBox(dpiScale);
            voiceTriggerCombo.Bounds = new Rectangle(366, 36, 264, 28);
            voiceTriggerCombo.Items.AddRange(new object[]
            {
                "短按开关（15秒无声自动停）",
                "按住说话（松手结束）"
            });

            Label lblVMode = CreateFieldLabel("默认模式", 14, 75, 82);
            voiceModeCombo = new AnimeComboBox(dpiScale);
            voiceModeCombo.Bounds = new Rectangle(100, 72, 530, 28);
            voiceModeCombo.Items.AddRange(new object[]
            {
                "语音指令控制（说「开始打字」可转打字）",
                "直接进入语音打字"
            });

            Label lblVDict = CreateFieldLabel("打字引擎", 14, 111, 82);
            voiceDictationCombo = new AnimeComboBox(dpiScale);
            voiceDictationCombo.Bounds = new Rectangle(100, 108, 530, 28);
            voiceDictationCombo.Items.AddRange(new object[]
            {
                "Win11 原生语音打字 Win+H（推荐）",
                "内置本地离线听写（纯离线直接上屏）"
            });

            Label lblVSens = CreateFieldLabel("识别灵敏度", 14, 151, 82);
            voiceSensitivitySlider = new AnimeSlider(45, 85, 1, boldFont);
            voiceSensitivitySlider.Bounds = new Rectangle(100, 144, 530, 36);
            voiceSensitivitySlider.ValueFormatter = delegate(int v)
            {
                string tier = v <= 55 ? "宽松" : (v >= 72 ? "严格" : "标准");
                return tier + " · " + v.ToString() + "%";
            };

            cardVoiceCfg.Controls.Add(lblVKey);
            cardVoiceCfg.Controls.Add(voiceKeyCombo);
            cardVoiceCfg.Controls.Add(lblVTrig);
            cardVoiceCfg.Controls.Add(voiceTriggerCombo);
            cardVoiceCfg.Controls.Add(lblVMode);
            cardVoiceCfg.Controls.Add(voiceModeCombo);
            cardVoiceCfg.Controls.Add(lblVDict);
            cardVoiceCfg.Controls.Add(voiceDictationCombo);
            cardVoiceCfg.Controls.Add(lblVSens);
            cardVoiceCfg.Controls.Add(voiceSensitivitySlider);

            AnimeCard cardVoiceTest = new AnimeCard("♪ 麦克风实测与常用口令", Theme.Cyan, boldFont);
            cardVoiceTest.Bounds = new Rectangle(0, 204, 644, 214);

            voiceTestButton = new AnimeButton(AnimeButtonStyle.AccentCyan, boldFont);
            voiceTestButton.Text = "♪ 开始测试语音";
            voiceTestButton.Bounds = new Rectangle(14, 38, 134, 34);
            voiceTestButton.Click += delegate { ToggleVoiceTest(); };

            voiceLevelMeter = new AnimeLevelMeter();
            voiceLevelMeter.Bounds = new Rectangle(160, 38, 470, 12);

            voiceStateLabel = new Label();
            voiceStateLabel.Bounds = new Rectangle(160, 54, 176, 20);
            voiceStateLabel.Font = smallFont;
            voiceStateLabel.ForeColor = Theme.Cyan;
            voiceStateLabel.BackColor = Color.Transparent;
            voiceStateLabel.Text = "状态：未开启测试";

            voiceRecognizedLabel = new Label();
            voiceRecognizedLabel.Bounds = new Rectangle(340, 54, 290, 20);
            voiceRecognizedLabel.Font = smallFont;
            voiceRecognizedLabel.ForeColor = Theme.TextSecondary;
            voiceRecognizedLabel.BackColor = Color.Transparent;
            voiceRecognizedLabel.AutoEllipsis = true;
            voiceRecognizedLabel.Text = "点击左侧按钮，试说「回到桌面」「音量加大」";

            VoiceCheatsheetView cheatsheet = new VoiceCheatsheetView(GetVoiceCatalog(), boldFont, smallFont, badgeFont);
            cheatsheet.Bounds = new Rectangle(14, 82, 616, 120);

            cardVoiceTest.Controls.Add(voiceTestButton);
            cardVoiceTest.Controls.Add(voiceLevelMeter);
            cardVoiceTest.Controls.Add(voiceStateLabel);
            cardVoiceTest.Controls.Add(voiceRecognizedLabel);
            cardVoiceTest.Controls.Add(cheatsheet);

            tabVoicePanel.Controls.Add(cardVoiceCfg);
            tabVoicePanel.Controls.Add(cardVoiceTest);

            // === TAB 2: 游戏库 ===
            tabLibraryPanel = new Panel();
            tabLibraryPanel.Dock = DockStyle.Fill;
            tabLibraryPanel.BackColor = Theme.BgDeep;
            tabLibraryPanel.Visible = false;

            addGameButton = new AnimeButton(AnimeButtonStyle.AccentCyan, boldFont);
            addGameButton.Text = "＋ 添加本地游戏";
            addGameButton.Bounds = new Rectangle(0, 6, 126, 34);
            addGameButton.Click += delegate { AddLocalGames(); };

            scanGameButton = new AnimeButton(AnimeButtonStyle.Primary, boldFont);
            scanGameButton.Text = "✦ 扫描 Steam / 桌面";
            scanGameButton.Bounds = new Rectangle(132, 6, 152, 34);
            scanGameButton.Click += delegate { ScanAndImportGames(); };

            editGameButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
            editGameButton.Text = "编辑";
            editGameButton.Bounds = new Rectangle(294, 6, 64, 34);
            editGameButton.Click += delegate { EditSelectedGame(); };

            moveUpButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
            moveUpButton.Text = "上移";
            moveUpButton.Bounds = new Rectangle(364, 6, 60, 34);
            moveUpButton.Click += delegate { MoveSelectedGame(-1); };

            moveDownButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
            moveDownButton.Text = "下移";
            moveDownButton.Bounds = new Rectangle(430, 6, 60, 34);
            moveDownButton.Click += delegate { MoveSelectedGame(1); };

            launchGameButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
            launchGameButton.Text = "试启动";
            launchGameButton.Bounds = new Rectangle(496, 6, 72, 34);
            launchGameButton.Click += delegate { LaunchSelectedGame(); };

            removeGameButton = new AnimeButton(AnimeButtonStyle.Danger, boldFont);
            removeGameButton.Text = "移除";
            removeGameButton.Bounds = new Rectangle(574, 6, 70, 34);
            removeGameButton.Click += delegate { RemoveSelectedGame(); };

            AnimeCard listCard = new AnimeCard("", Theme.Cyan, boldFont);
            listCard.Bounds = new Rectangle(0, 48, 644, 338);
            listCard.Padding = new Padding(6);

            gameListBox = new DarkListBox();
            gameListBox.Dock = DockStyle.Fill;
            gameListBox.BorderStyle = BorderStyle.None;
            gameListBox.BackColor = Theme.BgInput;
            gameListBox.ForeColor = Theme.TextPrimary;
            gameListBox.DrawMode = DrawMode.OwnerDrawFixed;
            gameListBox.IntegralHeight = false;
            gameListBox.ItemHeight = Math.Max(48, (int)Math.Round(56 * dpiScale));
            gameListBox.DrawItem += DrawGameListItem;
            gameListBox.SelectedIndexChanged += delegate { UpdateLibraryButtons(); };
            gameListBox.DoubleClick += delegate { EditSelectedGame(); };

            emptyLibraryOverlay = new EmptyLibraryOverlay(boldFont, smallFont);
            emptyLibraryOverlay.Dock = DockStyle.Fill;
            emptyLibraryOverlay.Visible = false;

            listCard.Controls.Add(gameListBox);
            listCard.Controls.Add(emptyLibraryOverlay);
            emptyLibraryOverlay.BringToFront();

            Label libraryTip = new Label();
            libraryTip.Bounds = new Rectangle(2, 392, 640, 26);
            libraryTip.Font = smallFont;
            libraryTip.ForeColor = Theme.TextSecondary;
            libraryTip.BackColor = Color.Transparent;
            libraryTip.TextAlign = ContentAlignment.MiddleLeft;
            libraryTip.Text = "✦ 提示：在桌面按 ＋ 进入「游戏库」即可用手柄选游戏启动，或按语音键直接说「打开 + 游戏名 / 别名」！";

            tabLibraryPanel.Controls.Add(addGameButton);
            tabLibraryPanel.Controls.Add(scanGameButton);
            tabLibraryPanel.Controls.Add(editGameButton);
            tabLibraryPanel.Controls.Add(moveUpButton);
            tabLibraryPanel.Controls.Add(moveDownButton);
            tabLibraryPanel.Controls.Add(launchGameButton);
            tabLibraryPanel.Controls.Add(removeGameButton);
            tabLibraryPanel.Controls.Add(listCard);
            tabLibraryPanel.Controls.Add(libraryTip);

            contentHost.Controls.Add(tabControlPanel);
            contentHost.Controls.Add(tabVoicePanel);
            contentHost.Controls.Add(tabLibraryPanel);

            // Dock order: Fill first, then Top/Bottom
            Controls.Add(contentHost);
            Controls.Add(tabBar);
            Controls.Add(heroHeader);
            Controls.Add(footer);

            AcceptButton = saveButton;

            LoadPreferencesToUi();
            RefreshLibraryView();
            SelectTab(initialTab);

            ResumeLayout(false);
            PerformLayout();
        }

        static string[][] GetVoiceCatalog()
        {
            string[][] catalog = VoiceCommandParser.CommandCatalog;
            if (catalog != null && catalog.Length > 0) return catalog;
            return new string[][]
            {
                new string[] { "窗口桌面", "回到桌面 / 切换应用", "一键显示桌面或打开应用切换器" },
                new string[] { "语音打字", "开始打字 / 结束打字", "在指令模式与语音听写之间切换" },
                new string[] { "游戏启动", "打开 + 游戏名或别名", "直接启动游戏库中收藏的游戏" }
            };
        }

        Label CreateFieldLabel(string text, int x, int y, int width)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Bounds = new Rectangle(x, y, width, 24);
            lbl.ForeColor = Theme.TextSecondary;
            lbl.BackColor = Color.Transparent;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            return lbl;
        }

        void PopulateDisplays(string savedDisplay)
        {
            screenCombo.Items.Clear();
            screenCombo.Items.Add(new DisplayChoice { Id = "", Name = "自动 · 跟随游戏所在屏幕" });
            screenCombo.SelectedIndex = 0;
            foreach (Screen s in Screen.AllScreens)
            {
                DisplayChoice choice = new DisplayChoice
                {
                    Id = s.DeviceName,
                    Name = s.DeviceName.Replace(@"\\.\DISPLAY", "显示器 ") +
                        "   " + s.Bounds.Width + " × " + s.Bounds.Height + (s.Primary ? "（主屏）" : "")
                };
                int index = screenCombo.Items.Add(choice);
                if (savedDisplay == s.DeviceName) screenCombo.SelectedIndex = index;
            }
            if (screenCombo.SelectedIndex == 0 && !String.IsNullOrEmpty(savedDisplay))
            {
                screenCombo.SelectedIndex = screenCombo.Items.Add(new DisplayChoice
                {
                    Id = savedDisplay,
                    Name = savedDisplay + "（未连接）"
                });
            }
        }

        void LoadPreferencesToUi()
        {
            if (prefs == null) return;
            triggerCombo.SelectedIndex = prefs.Chord ? 1 : 0;
            PopulateDisplays(prefs.Display);
            speedSlider.Value = prefs.Speed;
            deadSlider.Value = prefs.DeadPercent;
            startupSwitch.Checked = Preferences.AutoStart;

            SelectComboIndex(voiceKeyCombo, prefs.VoiceKey);
            SelectComboIndex(voiceTriggerCombo, prefs.VoiceTrigger);
            SelectComboIndex(voiceModeCombo, prefs.VoiceDefaultMode);
            SelectComboIndex(voiceDictationCombo, prefs.VoiceDictation);
            voiceSensitivitySlider.Value = prefs.VoiceSensitivity;
        }

        static void SelectComboIndex(ComboBox cb, int idx)
        {
            if (cb.Items.Count == 0) return;
            if (idx < 0) idx = 0;
            if (idx >= cb.Items.Count) idx = cb.Items.Count - 1;
            cb.SelectedIndex = idx;
        }

        void ResetToDefaults()
        {
            Preferences tmp = new Preferences();
            tmp.ResetDefaults();

            triggerCombo.SelectedIndex = tmp.Chord ? 1 : 0;
            PopulateDisplays(tmp.Display);
            speedSlider.Value = tmp.Speed;
            deadSlider.Value = tmp.DeadPercent;
            startupSwitch.Checked = true;

            SelectComboIndex(voiceKeyCombo, tmp.VoiceKey);
            SelectComboIndex(voiceTriggerCombo, tmp.VoiceTrigger);
            SelectComboIndex(voiceModeCombo, tmp.VoiceDefaultMode);
            SelectComboIndex(voiceDictationCombo, tmp.VoiceDictation);
            voiceSensitivitySlider.Value = tmp.VoiceSensitivity;

            footerFeedbackLabel.ForeColor = Theme.Cyan;
            footerFeedbackLabel.Text = "✦ 已恢复默认参数，点击保存即可生效";
        }

        void SaveAndClose()
        {
            try
            {
                Preferences.SetAutoStart(startupSwitch.Checked);
                if (prefs != null)
                {
                    prefs.Speed = speedSlider.Value;
                    prefs.DeadPercent = deadSlider.Value;
                    prefs.Chord = triggerCombo.SelectedIndex == 1;
                    DisplayChoice dc = screenCombo.SelectedItem as DisplayChoice;
                    prefs.Display = dc != null ? dc.Id : "";

                    prefs.VoiceKey = Math.Max(0, voiceKeyCombo.SelectedIndex);
                    prefs.VoiceTrigger = Math.Max(0, voiceTriggerCombo.SelectedIndex);
                    prefs.VoiceDefaultMode = Math.Max(0, voiceModeCombo.SelectedIndex);
                    prefs.VoiceDictation = Math.Max(0, voiceDictationCombo.SelectedIndex);
                    prefs.VoiceSensitivity = voiceSensitivitySlider.Value;

                    prefs.Save();
                }
                StopVoiceTestIfRunning();
                if (changed != null) changed();
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public void Status(string status)
        {
            if (IsDisposed) return;
            if (IsHandleCreated && InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(Status), new object[] { status }); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                return;
            }
            heroHeader.SetStatus(status ?? "等待手柄连接");
        }

        public void SelectTab(int tabIndex)
        {
            if (tabIndex < 0) tabIndex = 0;
            if (tabIndex > 2) tabIndex = 2;
            if (currentTab == 1 && tabIndex != 1)
                StopVoiceTestIfRunning();

            currentTab = tabIndex;
            tabBar.SelectedIndex = tabIndex;
            tabControlPanel.Visible = tabIndex == 0;
            tabVoicePanel.Visible = tabIndex == 1;
            tabLibraryPanel.Visible = tabIndex == 2;
            if (tabIndex == 2) UpdateLibraryButtons();
        }

        public void RefreshLibraryView()
        {
            if (IsDisposed) return;
            if (IsHandleCreated && InvokeRequired)
            {
                try { BeginInvoke(new Action(RefreshLibraryView)); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                return;
            }

            int prevIndex = gameListBox.SelectedIndex;
            libraryEntries = library != null ? library.Snapshot() : new List<GameEntry>();

            ClearIconCache();
            gameListBox.BeginUpdate();
            try
            {
                gameListBox.Items.Clear();
                for (int i = 0; i < libraryEntries.Count; i++)
                    gameListBox.Items.Add(libraryEntries[i]);

                if (libraryEntries.Count > 0)
                {
                    if (prevIndex >= 0 && prevIndex < libraryEntries.Count)
                        gameListBox.SelectedIndex = prevIndex;
                    else
                        gameListBox.SelectedIndex = 0;
                }
            }
            finally
            {
                gameListBox.EndUpdate();
            }

            emptyLibraryOverlay.Visible = libraryEntries.Count == 0;
            UpdateLibraryButtons();
        }

        void UpdateLibraryButtons()
        {
            int idx = gameListBox.SelectedIndex;
            bool hasSel = idx >= 0 && idx < libraryEntries.Count;
            editGameButton.Enabled = hasSel;
            launchGameButton.Enabled = hasSel;
            removeGameButton.Enabled = hasSel;
            moveUpButton.Enabled = hasSel && idx > 0;
            moveDownButton.Enabled = hasSel && idx < libraryEntries.Count - 1;
        }

        void CommitLibrary(int selectIndex, string feedback)
        {
            if (library != null)
            {
                library.ReplaceAll(libraryEntries);
                try { library.Save(); }
                catch (Exception ex) { MessageBox.Show(this, "保存游戏库失败：" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
            RefreshLibraryView();
            if (selectIndex >= 0 && selectIndex < gameListBox.Items.Count)
                gameListBox.SelectedIndex = selectIndex;
            if (libraryChanged != null) libraryChanged();
            if (!String.IsNullOrEmpty(feedback))
            {
                footerFeedbackLabel.ForeColor = Theme.Mint;
                footerFeedbackLabel.Text = feedback;
            }
        }

        void AddLocalGames()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "添加本地游戏或快捷方式";
                ofd.Filter = "游戏与快捷方式 (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|所有文件 (*.*)|*.*";
                ofd.Multiselect = true;
                ofd.DereferenceLinks = false;
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                int added = 0;
                int lastIndex = libraryEntries.Count - 1;
                for (int i = 0; i < ofd.FileNames.Length; i++)
                {
                    GameEntry entry = GameLibrary.FromFile(ofd.FileNames[i]);
                    if (entry == null) continue;
                    if (IsDuplicateGame(libraryEntries, entry)) continue;
                    libraryEntries.Add(entry);
                    lastIndex = libraryEntries.Count - 1;
                    added++;
                }

                if (added > 0)
                    CommitLibrary(lastIndex, "✦ 已添加 " + added.ToString() + " 款游戏到游戏库");
                else
                {
                    footerFeedbackLabel.ForeColor = Theme.Amber;
                    footerFeedbackLabel.Text = "所选条目已在游戏库中";
                }
            }
        }

        void ScanAndImportGames()
        {
            using (ImportGamesDialog dlg = new ImportGamesDialog(libraryEntries, dpiScale, baseFont, boldFont, smallFont, badgeFont))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                List<GameEntry> chosen = dlg.SelectedGames;
                if (chosen.Count == 0) return;

                int firstNew = libraryEntries.Count;
                int added = 0;
                for (int i = 0; i < chosen.Count; i++)
                {
                    if (IsDuplicateGame(libraryEntries, chosen[i])) continue;
                    libraryEntries.Add(chosen[i].Clone());
                    added++;
                }

                if (added > 0)
                    CommitLibrary(firstNew, "✦ 已导入 " + added.ToString() + " 款游戏");
            }
        }

        void EditSelectedGame()
        {
            int idx = gameListBox.SelectedIndex;
            if (idx < 0 || idx >= libraryEntries.Count) return;

            using (EditGameDialog dlg = new EditGameDialog(libraryEntries[idx], baseFont, boldFont, smallFont, badgeFont))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                libraryEntries[idx] = dlg.EditedEntry;
                CommitLibrary(idx, "✦ 已更新「" + dlg.EditedEntry.Name + "」");
            }
        }

        void MoveSelectedGame(int delta)
        {
            int idx = gameListBox.SelectedIndex;
            int next = idx + delta;
            if (idx < 0 || idx >= libraryEntries.Count || next < 0 || next >= libraryEntries.Count) return;
            GameEntry tmp = libraryEntries[idx];
            libraryEntries[idx] = libraryEntries[next];
            libraryEntries[next] = tmp;
            CommitLibrary(next, null);
        }

        void LaunchSelectedGame()
        {
            int idx = gameListBox.SelectedIndex;
            if (idx < 0 || idx >= libraryEntries.Count) return;
            GameEntry entry = libraryEntries[idx];
            string err;
            bool ok;
            if (customLauncher != null)
            {
                err = customLauncher(entry);
                ok = String.IsNullOrEmpty(err);
            }
            else
            {
                ok = GameLibrary.Launch(entry, out err);
            }
            if (!ok)
            {
                MessageBox.Show(this, "启动「" + entry.Name + "」失败：\r\n" + (err ?? "未知错误"),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                footerFeedbackLabel.ForeColor = Theme.Mint;
                footerFeedbackLabel.Text = entry.AutoFullscreen
                    ? "✦ 正在试启动「" + entry.Name + "」（自动全屏）"
                    : "✦ 正在试启动「" + entry.Name + "」";
            }
        }

        void RemoveSelectedGame()
        {
            int idx = gameListBox.SelectedIndex;
            if (idx < 0 || idx >= libraryEntries.Count) return;
            string name = libraryEntries[idx].Name;
            libraryEntries.RemoveAt(idx);
            int nextSel = Math.Min(idx, libraryEntries.Count - 1);
            CommitLibrary(nextSel, "已移除「" + name + "」");
        }

        internal static bool IsDuplicateGame(List<GameEntry> existing, GameEntry candidate)
        {
            if (existing == null || candidate == null) return false;
            string candTarget = (candidate.Target ?? "").Trim();
            string candName = (candidate.Name ?? "").Trim();
            for (int i = 0; i < existing.Count; i++)
            {
                GameEntry e = existing[i];
                if (!String.IsNullOrEmpty(candTarget) &&
                    String.Equals((e.Target ?? "").Trim(), candTarget, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!String.IsNullOrEmpty(candName) &&
                    String.Equals((e.Name ?? "").Trim(), candName, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(e.Source ?? "", candidate.Source ?? "", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        void ToggleVoiceTest()
        {
            if (voiceTesting)
            {
                StopVoiceTestIfRunning();
                return;
            }
            if (startVoiceTest == null)
            {
                voiceStateLabel.ForeColor = Theme.Amber;
                voiceStateLabel.Text = "状态：语音测试未接入";
                return;
            }
            voiceTesting = true;
            voiceTestButton.ButtonStyle = AnimeButtonStyle.Danger;
            voiceTestButton.Text = "■ 停止测试";
            voiceStateLabel.ForeColor = Theme.Mint;
            voiceStateLabel.Text = "状态：正在监听麦克风…";
            voiceRecognizedLabel.ForeColor = Theme.TextPrimary;
            voiceRecognizedLabel.Text = "请对着麦克风说话以查看音量与识别结果";
            voiceLevelMeter.Level = 0;
            try
            {
                startVoiceTest(OnVoiceTestUpdate);
            }
            catch (Exception ex)
            {
                voiceTesting = false;
                voiceTestButton.ButtonStyle = AnimeButtonStyle.AccentCyan;
                voiceTestButton.Text = "♪ 开始测试语音";
                voiceStateLabel.ForeColor = Theme.Coral;
                voiceStateLabel.Text = "状态：启动失败";
                voiceRecognizedLabel.Text = ex.Message;
            }
        }

        void StopVoiceTestIfRunning()
        {
            if (!voiceTesting) return;
            voiceTesting = false;
            try
            {
                if (stopVoiceTest != null) stopVoiceTest();
            }
            catch { }

            if (!IsDisposed)
            {
                voiceTestButton.ButtonStyle = AnimeButtonStyle.AccentCyan;
                voiceTestButton.Text = "♪ 开始测试语音";
                voiceLevelMeter.Level = 0;
                voiceStateLabel.ForeColor = Theme.Cyan;
                voiceStateLabel.Text = "状态：测试已停止";
            }
        }

        void OnVoiceTestUpdate(int level, string stateText, string recognizedText)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<int, string, string>(OnVoiceTestUpdate), new object[] { level, stateText, recognizedText }); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                return;
            }
            if (!voiceTesting) return;

            voiceLevelMeter.Level = Math.Max(0, Math.Min(100, level));
            if (!String.IsNullOrEmpty(stateText))
            {
                voiceStateLabel.ForeColor = stateText.IndexOf("错误") >= 0 || stateText.IndexOf("失败") >= 0
                    ? Theme.Coral : Theme.Mint;
                voiceStateLabel.Text = "状态：" + stateText;
            }
            if (recognizedText != null)
            {
                voiceRecognizedLabel.ForeColor = recognizedText.Length > 0 ? Theme.SakuraSoft : Theme.TextSecondary;
                voiceRecognizedLabel.Text = recognizedText.Length > 0 ? "识别：「" + recognizedText + "」" : "等待语音输入…";
            }
        }

        Bitmap GetCachedGameIcon(GameEntry entry)
        {
            if (entry == null) return null;
            string key = (entry.Id ?? "") + "|" + (entry.IconPath ?? "") + "|" + (entry.Target ?? "");
            Bitmap bmp;
            if (iconCache.TryGetValue(key, out bmp)) return bmp;
            int px = Math.Max(28, (int)Math.Round(32 * dpiScale));
            bmp = GameLibrary.TryLoadIconBitmap(entry, px);
            iconCache[key] = bmp;
            return bmp;
        }

        void ClearIconCache()
        {
            foreach (KeyValuePair<string, Bitmap> kv in iconCache)
                if (kv.Value != null) kv.Value.Dispose();
            iconCache.Clear();
        }

        void DrawGameListItem(object sender, DrawItemEventArgs e)
        {
            if (e.Bounds.Width <= 4 || e.Bounds.Height <= 4) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                g.FillRectangle(bg, e.Bounds);

            if (e.Index < 0 || e.Index >= gameListBox.Items.Count) return;
            GameEntry entry = gameListBox.Items[e.Index] as GameEntry;
            if (entry == null) return;

            float s = g.DpiY / 96f;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

            RectangleF card = new RectangleF(
                e.Bounds.X + 4f * s,
                e.Bounds.Y + 3f * s,
                e.Bounds.Width - 8f * s,
                e.Bounds.Height - 6f * s);

            using (GraphicsPath path = Theme.RoundedRect(card, 9f * s))
            {
                if (selected)
                {
                    using (LinearGradientBrush fill = new LinearGradientBrush(card, Theme.ItemSelectLeft, Theme.ItemSelectRight, LinearGradientMode.Horizontal))
                        g.FillPath(fill, path);
                    using (LinearGradientBrush rimBrush = new LinearGradientBrush(card, Theme.Sakura, Theme.Cyan, LinearGradientMode.Horizontal))
                    using (Pen pen = new Pen(rimBrush, 1.3f))
                        g.DrawPath(pen, path);
                    using (SolidBrush bar = new SolidBrush(Theme.Sakura))
                    using (GraphicsPath barPath = Theme.RoundedRect(new RectangleF(card.X + 3f * s, card.Y + 8f * s, 3f * s, card.Height - 16f * s), 1.5f * s))
                        g.FillPath(bar, barPath);
                }
                else
                {
                    Color rowBg = (e.Index % 2 == 0) ? Theme.BgCard : Color.FromArgb(24, 31, 56);
                    using (SolidBrush fill = new SolidBrush(rowBg))
                        g.FillPath(fill, path);
                    using (Pen pen = new Pen(Color.FromArgb(44, 152, 178, 255), 1f))
                        g.DrawPath(pen, path);
                }
            }

            // Icon slot
            float iconBoxSize = 36f * s;
            float iconX = card.X + 12f * s;
            float iconY = card.Y + (card.Height - iconBoxSize) / 2f;
            RectangleF iconBox = new RectangleF(iconX, iconY, iconBoxSize, iconBoxSize);
            using (GraphicsPath ip = Theme.RoundedRect(iconBox, 7f * s))
            using (SolidBrush ib = new SolidBrush(Color.FromArgb(200, 14, 19, 36)))
            using (Pen ipen = new Pen(Color.FromArgb(70, 152, 178, 255), 1f))
            {
                g.FillPath(ib, ip);
                g.DrawPath(ipen, ip);
            }

            Bitmap iconBmp = GetCachedGameIcon(entry);
            if (iconBmp != null)
            {
                float pad = 3f * s;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(iconBmp, iconBox.X + pad, iconBox.Y + pad, iconBox.Width - pad * 2f, iconBox.Height - pad * 2f);
            }
            else
            {
                Theme.DrawFourPointStar(g, iconBox.X + iconBox.Width / 2f, iconBox.Y + iconBox.Height / 2f, 9f * s, SourceAccent(entry.Source));
            }

            // Right badges (Source + AutoFullscreen + AutoGameMode)
            float rightEdge = card.Right - 10f * s;
            float topRowY = card.Y + 7f * s;
            float badgeH = 18f * s;

            if (entry.AutoGameMode)
            {
                float autoW = DrawPillBadgeRight(g, "自动回游戏", badgeFont, rightEdge, topRowY, badgeH, Theme.Mint);
                rightEdge -= autoW + 6f * s;
            }
            if (entry.AutoFullscreen)
            {
                float fsW = DrawPillBadgeRight(g, "自动全屏", badgeFont, rightEdge, topRowY, badgeH, Theme.Violet);
                rightEdge -= fsW + 6f * s;
            }
            string srcLabel = String.IsNullOrEmpty(entry.Source) ? "本地程序" : entry.Source;
            float srcW = DrawPillBadgeRight(g, srcLabel, badgeFont, rightEdge, topRowY, badgeH, SourceAccent(srcLabel));
            rightEdge -= srcW + 8f * s;

            // Game Name
            float textX = iconBox.Right + 11f * s;
            float nameW = Math.Max(40f, rightEdge - textX);
            RectangleF nameRect = new RectangleF(textX, card.Y + 6f * s, nameW, 21f * s);
            using (SolidBrush nb = new SolidBrush(Theme.TextPrimary))
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(entry.Name, boldFont, nb, nameRect, sf);

            // Second line: VoiceAlias or Target
            float subY = card.Y + 28f * s;
            float subW = Math.Max(60f, card.Right - 12f * s - textX);
            RectangleF subRect = new RectangleF(textX, subY, subW, 18f * s);
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisPath, FormatFlags = StringFormatFlags.NoWrap })
            {
                if (!String.IsNullOrEmpty(entry.VoiceAlias))
                {
                    string aliasText = "♪ 语音别名：" + entry.VoiceAlias;
                    string combined = aliasText + "   ·   " + (entry.Target ?? "");
                    using (SolidBrush ab = new SolidBrush(Theme.SakuraSoft))
                        g.DrawString(combined, smallFont, ab, subRect, sf);
                }
                else
                {
                    using (SolidBrush tb = new SolidBrush(Theme.TextMuted))
                        g.DrawString(entry.Target ?? "", smallFont, tb, subRect, sf);
                }
            }
        }

        internal static Color SourceAccent(string source)
        {
            if (String.IsNullOrEmpty(source)) return Theme.Sakura;
            if (source.IndexOf("Steam", StringComparison.OrdinalIgnoreCase) >= 0) return Theme.Cyan;
            if (source.IndexOf("快捷方式", StringComparison.OrdinalIgnoreCase) >= 0) return Theme.Violet;
            return Theme.Sakura;
        }

        internal static float DrawPillBadgeRight(Graphics g, string text, Font font, float rightX, float y, float h, Color accent)
        {
            SizeF sz = g.MeasureString(text, font, 200, StringFormat.GenericTypographic);
            float w = sz.Width + 14f;
            RectangleF rect = new RectangleF(rightX - w, y, w, h);
            using (GraphicsPath p = Theme.RoundedRect(rect, h / 2f))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(34, accent.R, accent.G, accent.B)))
            using (Pen pen = new Pen(Color.FromArgb(145, accent.R, accent.G, accent.B), 1f))
            using (SolidBrush fg = new SolidBrush(accent))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(bg, p);
                g.DrawPath(pen, p);
                g.DrawString(text, font, fg, new RectangleF(rect.X, rect.Y + 0.5f, rect.Width, rect.Height), sf);
            }
            return w;
        }

        internal static void ApplyDarkScrollbars(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); }
            catch { }
        }

        internal static void SetPlaceholder(TextBox tb, string hint)
        {
            if (tb == null || !tb.IsHandleCreated || String.IsNullOrEmpty(hint)) return;
            try { SendMessage(tb.Handle, EM_SETCUEBANNER, (IntPtr)1, hint); }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(Handle);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopVoiceTestIfRunning();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopVoiceTestIfRunning();
                ClearIconCache();
                if (mascotIdle != null) mascotIdle.Dispose();
                if (windowIcon != null) windowIcon.Dispose();
                if (baseFont != null) baseFont.Dispose();
                if (titleFont != null) titleFont.Dispose();
                if (subtitleFont != null) subtitleFont.Dispose();
                if (boldFont != null) boldFont.Dispose();
                if (smallFont != null) smallFont.Dispose();
                if (badgeFont != null) badgeFont.Dispose();
            }
            base.Dispose(disposing);
        }

        // =====================================================================
        // CUSTOM ANIME ASTRAL-TECH CONTROLS
        // =====================================================================

        sealed class HeroHeaderPanel : Control
        {
            readonly Image avatar;
            readonly Font titleFont;
            readonly Font subtitleFont;
            readonly Font statusFont;
            string statusText = "等待手柄连接";

            public HeroHeaderPanel(Image avatar, Font titleFont, Font subtitleFont, Font statusFont)
            {
                this.avatar = avatar;
                this.titleFont = titleFont;
                this.subtitleFont = subtitleFont;
                this.statusFont = statusFont;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            public void SetStatus(string text)
            {
                statusText = String.IsNullOrEmpty(text) ? "等待手柄连接" : text;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;
                RectangleF bounds = new RectangleF(0, 0, Width, Height);

                // Indigo -> Deep Astral Violet gradient backdrop
                using (LinearGradientBrush bg = new LinearGradientBrush(bounds,
                    Color.FromArgb(18, 22, 46), Color.FromArgb(26, 22, 54), 12f))
                {
                    g.FillRectangle(bg, bounds);
                }

                // Ambient sakura & cyan glow orbs
                DrawGlowOrb(g, 52f * s, Height * 0.52f, 66f * s, Theme.Sakura, 34);
                DrawGlowOrb(g, Width - 88f * s, Height * 0.45f, 88f * s, Theme.Cyan, 28);

                // Subtle astral corner brackets
                Theme.DrawCornerBrackets(g, new RectangleF(8f * s, 7f * s, Width - 16f * s, Height - 15f * s),
                    10f * s, 1.3f, Color.FromArgb(110, 255, 132, 186), Color.FromArgb(110, 110, 231, 255));

                // Decorative four-point stars
                Theme.DrawFourPointStar(g, Width * 0.56f, 17f * s, 5.5f * s, Color.FromArgb(135, 110, 231, 255));
                Theme.DrawFourPointStar(g, Width * 0.60f, 62f * s, 3.8f * s, Color.FromArgb(130, 255, 132, 186));
                Theme.DrawFourPointStar(g, Width * 0.46f, 65f * s, 3.2f * s, Color.FromArgb(110, 168, 139, 250));

                // Circular glowing avatar
                float avSize = 54f * s;
                RectangleF avRect = new RectangleF(20f * s, (Height - avSize) / 2f - 1f * s, avSize, avSize);
                using (Pen halo = new Pen(Color.FromArgb(55, 255, 132, 186), 5f * s))
                    g.DrawEllipse(halo, avRect.X - 1f * s, avRect.Y - 1f * s, avRect.Width + 2f * s, avRect.Height + 2f * s);
                Theme.DrawCircularAvatar(g, avatar, avRect, Theme.Sakura, Theme.Cyan);

                // Title & subtitle
                float tx = avRect.Right + 14f * s;
                Theme.DrawFourPointStar(g, tx + 8f * s, 28f * s, 7.5f * s, Theme.Sakura);
                using (SolidBrush titleBrush = new SolidBrush(Theme.TextPrimary))
                using (SolidBrush subBrush = new SolidBrush(Theme.TextSecondary))
                {
                    g.DrawString("手柄桌面 · 星穹控制台", titleFont, titleBrush, tx + 21f * s, 15f * s);
                    g.DrawString("NS Pro Controller · 星穹桌面遥控伴侣", subtitleFont, subBrush, tx + 2f * s, 47f * s);
                }

                // Right Live Status Pill
                bool connected = statusText.IndexOf("已连接") >= 0;
                Color dotColor = connected ? Theme.Mint : Theme.Amber;
                float pillH = 29f * s;
                SizeF textSz = g.MeasureString(statusText, statusFont, (int)(220 * s), StringFormat.GenericTypographic);
                float pillW = Math.Min(238f * s, Math.Max(118f * s, textSz.Width + 36f * s));
                RectangleF pillRect = new RectangleF(Width - 20f * s - pillW, (Height - pillH) / 2f, pillW, pillH);

                using (GraphicsPath pillPath = Theme.RoundedRect(pillRect, pillH / 2f))
                using (SolidBrush pillFill = new SolidBrush(Color.FromArgb(205, 13, 18, 36)))
                using (Pen pillBorder = new Pen(Color.FromArgb(145, dotColor.R, dotColor.G, dotColor.B), 1.25f))
                {
                    g.FillPath(pillFill, pillPath);
                    g.DrawPath(pillBorder, pillPath);
                }

                float dotCx = pillRect.X + 14f * s;
                float dotCy = pillRect.Y + pillRect.Height / 2f;
                using (SolidBrush dotHalo = new SolidBrush(Color.FromArgb(65, dotColor.R, dotColor.G, dotColor.B)))
                    g.FillEllipse(dotHalo, dotCx - 6.5f * s, dotCy - 6.5f * s, 13f * s, 13f * s);
                using (SolidBrush dotCore = new SolidBrush(dotColor))
                    g.FillEllipse(dotCore, dotCx - 3.6f * s, dotCy - 3.6f * s, 7.2f * s, 7.2f * s);

                RectangleF statusRect = new RectangleF(dotCx + 8f * s, pillRect.Y, pillRect.Right - (dotCx + 14f * s), pillRect.Height);
                using (SolidBrush sb = new SolidBrush(Theme.TextPrimary))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(statusText, statusFont, sb, statusRect, sf);

                // Bottom luminous sakura -> violet -> cyan accent line
                RectangleF lineRect = new RectangleF(0, Height - 2f * s, Width, 2f * s);
                using (LinearGradientBrush lineBrush = new LinearGradientBrush(lineRect, Theme.Sakura, Theme.Cyan, LinearGradientMode.Horizontal))
                {
                    ColorBlend cb = new ColorBlend(3);
                    cb.Colors = new Color[] { Theme.Sakura, Theme.Violet, Theme.Cyan };
                    cb.Positions = new float[] { 0f, 0.52f, 1f };
                    lineBrush.InterpolationColors = cb;
                    g.FillRectangle(lineBrush, lineRect);
                }
            }

            static void DrawGlowOrb(Graphics g, float cx, float cy, float radius, Color color, int alpha)
            {
                RectangleF r = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(r);
                    using (PathGradientBrush b = new PathGradientBrush(p))
                    {
                        b.CenterColor = Color.FromArgb(alpha, color.R, color.G, color.B);
                        b.SurroundColors = new Color[] { Color.FromArgb(0, color.R, color.G, color.B) };
                        g.FillPath(b, p);
                    }
                }
            }
        }

        sealed class FooterPanel : Panel
        {
            public FooterPanel()
            {
                BackColor = Color.FromArgb(16, 21, 39);
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                using (Pen p = new Pen(Theme.BorderSubtle, 1f))
                    e.Graphics.DrawLine(p, 0, 0, Width, 0);
            }
        }

        sealed class AnimeTabBar : Control
        {
            readonly string[] labels;
            readonly Font labelFont;
            int selectedIndex;
            int hoverIndex = -1;

            public event EventHandler<int> TabSelected;

            public int SelectedIndex
            {
                get { return selectedIndex; }
                set
                {
                    if (value < 0 || value >= labels.Length) return;
                    if (selectedIndex != value) { selectedIndex = value; Invalidate(); }
                }
            }

            public AnimeTabBar(string[] labels, Font labelFont)
            {
                this.labels = labels;
                this.labelFont = labelFont;
                Cursor = Cursors.Hand;
                BackColor = Theme.BgDeep;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            }

            RectangleF TrayRect(float s)
            {
                return new RectangleF(18f * s, 8f * s, Width - 36f * s, Height - 14f * s);
            }

            RectangleF TabRect(int idx, float s)
            {
                RectangleF tray = TrayRect(s);
                float pad = 4f * s;
                float gap = 5f * s;
                float innerW = tray.Width - pad * 2f - gap * (labels.Length - 1);
                float tabW = innerW / labels.Length;
                return new RectangleF(tray.X + pad + idx * (tabW + gap), tray.Y + pad, tabW, tray.Height - pad * 2f);
            }

            int HitTab(Point pt)
            {
                using (Graphics g = CreateGraphics())
                {
                    float s = g.DpiY / 96f;
                    for (int i = 0; i < labels.Length; i++)
                        if (TabRect(i, s).Contains(pt)) return i;
                }
                return -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int hit = HitTab(e.Location);
                if (hit != hoverIndex) { hoverIndex = hit; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                int hit = HitTab(e.Location);
                if (hit >= 0 && hit != selectedIndex)
                {
                    selectedIndex = hit;
                    Invalidate();
                    if (TabSelected != null) TabSelected(this, hit);
                }
            }

            protected override bool IsInputKey(Keys keyData)
            {
                if (keyData == Keys.Left || keyData == Keys.Right) return true;
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                int next = selectedIndex;
                if (e.KeyCode == Keys.Left) next = (selectedIndex + labels.Length - 1) % labels.Length;
                else if (e.KeyCode == Keys.Right) next = (selectedIndex + 1) % labels.Length;
                if (next != selectedIndex)
                {
                    selectedIndex = next;
                    Invalidate();
                    if (TabSelected != null) TabSelected(this, next);
                    e.Handled = true;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 60 || Height <= 24) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;

                using (SolidBrush bg = new SolidBrush(Theme.BgDeep))
                    g.FillRectangle(bg, ClientRectangle);

                RectangleF tray = TrayRect(s);
                using (GraphicsPath tp = Theme.RoundedRect(tray, tray.Height / 2f))
                using (SolidBrush tb = new SolidBrush(Theme.BgCard))
                using (Pen tpen = new Pen(Theme.BorderSubtle, 1f))
                {
                    g.FillPath(tb, tp);
                    g.DrawPath(tpen, tp);
                }

                for (int i = 0; i < labels.Length; i++)
                {
                    RectangleF tr = TabRect(i, s);
                    bool active = i == selectedIndex;
                    bool hover = i == hoverIndex;
                    using (GraphicsPath p = Theme.RoundedRect(tr, tr.Height / 2f))
                    {
                        if (active)
                        {
                            using (LinearGradientBrush fill = new LinearGradientBrush(tr,
                                Color.FromArgb(80, 42, 108), Color.FromArgb(28, 66, 108), LinearGradientMode.Horizontal))
                                g.FillPath(fill, p);
                            using (LinearGradientBrush rim = new LinearGradientBrush(tr, Theme.Sakura, Theme.Cyan, LinearGradientMode.Horizontal))
                            using (Pen pen = new Pen(rim, 1.4f))
                                g.DrawPath(pen, p);
                        }
                        else if (hover)
                        {
                            using (SolidBrush fill = new SolidBrush(Theme.BgHover))
                                g.FillPath(fill, p);
                        }
                    }

                    Color fgColor = active ? Theme.TextPrimary : (hover ? Theme.TextPrimary : Theme.TextSecondary);
                    using (SolidBrush fg = new SolidBrush(fgColor))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(labels[i], labelFont, fg, tr, sf);
                }
            }
        }

        sealed class AnimeCard : Panel
        {
            readonly string cardTitle;
            readonly Color accentColor;
            readonly Font titleFont;

            public AnimeCard(string cardTitle, Color accentColor, Font titleFont)
            {
                this.cardTitle = cardTitle ?? "";
                this.accentColor = accentColor;
                this.titleFont = titleFont;
                BackColor = Theme.BgCard;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;

                using (SolidBrush parentBg = new SolidBrush(Theme.BgDeep))
                    g.FillRectangle(parentBg, ClientRectangle);

                RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                using (GraphicsPath path = Theme.RoundedRect(rect, 11f * s))
                using (SolidBrush fill = new SolidBrush(Theme.BgCard))
                using (Pen border = new Pen(Theme.BorderSubtle, 1f))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(border, path);
                }

                if (cardTitle.Length > 0)
                {
                    using (SolidBrush accentBar = new SolidBrush(accentColor))
                    using (GraphicsPath barPath = Theme.RoundedRect(new RectangleF(10f * s, 11f * s, 3f * s, 15f * s), 1.5f * s))
                        g.FillPath(accentBar, barPath);

                    using (SolidBrush tb = new SolidBrush(Theme.TextPrimary))
                        g.DrawString(cardTitle, titleFont, tb, 18f * s, 9f * s);

                    using (Pen sep = new Pen(Color.FromArgb(40, 152, 178, 255), 1f))
                        g.DrawLine(sep, 14f * s, 32f * s, Width - 14f * s, 32f * s);
                }
            }
        }

        sealed class AnimeSlider : Control
        {
            readonly Font valueFont;
            readonly int min;
            readonly int max;
            readonly int step;
            int val;
            bool dragging;
            bool hovering;

            public Func<int, string> ValueFormatter;
            public event EventHandler ValueChanged;

            public int Value
            {
                get { return val; }
                set
                {
                    int clamped = SnapAndClamp(value);
                    if (val != clamped)
                    {
                        val = clamped;
                        Invalidate();
                        if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                    }
                }
            }

            public AnimeSlider(int min, int max, int step, Font valueFont)
            {
                this.min = min;
                this.max = max;
                this.step = Math.Max(1, step);
                this.val = min;
                this.valueFont = valueFont;
                Cursor = Cursors.Hand;
                BackColor = Theme.BgCard;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            }

            int SnapAndClamp(int raw)
            {
                if (raw < min) return min;
                if (raw > max) return max;
                int offset = raw - min;
                int snapped = min + ((offset + step / 2) / step) * step;
                if (snapped < min) snapped = min;
                if (snapped > max) snapped = max;
                return snapped;
            }

            void GetTrackBounds(float s, out float left, out float right, out RectangleF pillRect)
            {
                float pillW = 98f * s;
                float pillH = 24f * s;
                pillRect = new RectangleF(Width - pillW, (Height - pillH) / 2f, pillW, pillH);
                left = 10f * s;
                right = pillRect.X - 16f * s;
                if (right <= left + 20f) right = left + 20f;
            }

            void SetFromX(int x)
            {
                using (Graphics g = CreateGraphics())
                {
                    float s = g.DpiY / 96f;
                    float left, right;
                    RectangleF pill;
                    GetTrackBounds(s, out left, out right, out pill);
                    float ratio = (x - left) / (right - left);
                    if (ratio < 0f) ratio = 0f;
                    if (ratio > 1f) ratio = 1f;
                    Value = min + (int)Math.Round(ratio * (max - min));
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Focus();
                dragging = true;
                SetFromX(e.X);
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (dragging) SetFromX(e.X);
                else if (!hovering) { hovering = true; Invalidate(); }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (dragging) { dragging = false; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (hovering) { hovering = false; Invalidate(); }
            }

            protected override bool IsInputKey(Keys keyData)
            {
                if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End)
                    return true;
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Left) { Value = val - step; e.Handled = true; }
                else if (e.KeyCode == Keys.Right) { Value = val + step; e.Handled = true; }
                else if (e.KeyCode == Keys.Home) { Value = min; e.Handled = true; }
                else if (e.KeyCode == Keys.End) { Value = max; e.Handled = true; }
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;

                using (SolidBrush bg = new SolidBrush(Theme.BgCard))
                    g.FillRectangle(bg, ClientRectangle);

                float left, right;
                RectangleF pillRect;
                GetTrackBounds(s, out left, out right, out pillRect);

                float ratio = max > min ? (float)(val - min) / (float)(max - min) : 0f;
                float thumbX = left + ratio * (right - left);
                float cy = Height / 2f;
                float trackH = 6f * s;

                // Track background
                RectangleF trackRect = new RectangleF(left, cy - trackH / 2f, right - left, trackH);
                using (GraphicsPath tp = Theme.RoundedRect(trackRect, trackH / 2f))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(34, 44, 78)))
                    g.FillPath(tb, tp);

                // Active gradient fill
                float fillW = Math.Max(trackH, thumbX - left);
                RectangleF fillRect = new RectangleF(left, cy - trackH / 2f, fillW, trackH);
                using (GraphicsPath fp = Theme.RoundedRect(fillRect, trackH / 2f))
                using (LinearGradientBrush fb = new LinearGradientBrush(trackRect, Theme.Sakura, Theme.Cyan, LinearGradientMode.Horizontal))
                {
                    ColorBlend cb = new ColorBlend(3);
                    cb.Colors = new Color[] { Theme.Sakura, Theme.Violet, Theme.Cyan };
                    cb.Positions = new float[] { 0f, 0.5f, 1f };
                    fb.InterpolationColors = cb;
                    g.FillPath(fb, fp);
                }

                // Glowing thumb orb
                float r = (dragging || hovering || Focused ? 8.5f : 7.2f) * s;
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(dragging ? 95 : 55, 255, 132, 186)))
                    g.FillEllipse(halo, thumbX - r * 1.55f, cy - r * 1.55f, r * 3.1f, r * 3.1f);
                using (SolidBrush core = new SolidBrush(Color.FromArgb(245, 248, 255)))
                    g.FillEllipse(core, thumbX - r, cy - r, r * 2f, r * 2f);
                using (Pen rim = new Pen(dragging ? Theme.Cyan : Theme.Sakura, 2f))
                    g.DrawEllipse(rim, thumbX - r, cy - r, r * 2f, r * 2f);

                // Right value pill
                string label = ValueFormatter != null ? ValueFormatter(val) : val.ToString();
                using (GraphicsPath pp = Theme.RoundedRect(pillRect, pillRect.Height / 2f))
                using (SolidBrush pb = new SolidBrush(Theme.BgInput))
                using (Pen ppen = new Pen(Focused || dragging ? Theme.Cyan : Theme.BorderSubtle, 1.1f))
                using (SolidBrush fg = new SolidBrush(Theme.Cyan))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(pb, pp);
                    g.DrawPath(ppen, pp);
                    g.DrawString(label, valueFont, fg, pillRect, sf);
                }
            }
        }

        sealed class AnimeSwitch : Control
        {
            readonly Font titleFont;
            readonly Font subFont;
            bool isChecked;
            bool hovering;

            public string LabelText = "";
            public string SubText = "";
            public event EventHandler CheckedChanged;

            public bool Checked
            {
                get { return isChecked; }
                set
                {
                    if (isChecked != value)
                    {
                        isChecked = value;
                        Invalidate();
                        if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                    }
                }
            }

            public AnimeSwitch(Font titleFont, Font subFont)
            {
                this.titleFont = titleFont;
                this.subFont = subFont;
                Cursor = Cursors.Hand;
                BackColor = Theme.BgCard;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left) { Focus(); Checked = !Checked; }
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Checked = !Checked; e.Handled = true; }
            }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;

                using (SolidBrush bg = new SolidBrush(BackColor))
                    g.FillRectangle(bg, ClientRectangle);

                float pillW = 46f * s;
                float pillH = 24f * s;
                RectangleF pill = new RectangleF(2f * s, (Height - pillH) / 2f, pillW, pillH);

                using (GraphicsPath p = Theme.RoundedRect(pill, pillH / 2f))
                {
                    if (isChecked)
                    {
                        using (LinearGradientBrush fill = new LinearGradientBrush(pill, Theme.Mint, Theme.Cyan, LinearGradientMode.Horizontal))
                            g.FillPath(fill, p);
                    }
                    else
                    {
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(34, 42, 74)))
                            g.FillPath(fill, p);
                        using (Pen pen = new Pen(hovering || Focused ? Theme.BorderBright : Theme.BorderSubtle, 1.2f))
                            g.DrawPath(pen, p);
                    }
                }

                float pad = 3f * s;
                float knobD = pillH - pad * 2f;
                float knobX = isChecked ? (pill.Right - pad - knobD) : (pill.X + pad);
                RectangleF knob = new RectangleF(knobX, pill.Y + pad, knobD, knobD);
                using (SolidBrush kb = new SolidBrush(isChecked ? Color.FromArgb(250, 252, 255) : Theme.TextSecondary))
                    g.FillEllipse(kb, knob);

                float tx = pill.Right + 14f * s;
                if (String.IsNullOrEmpty(SubText))
                {
                    using (SolidBrush tb = new SolidBrush(Theme.TextPrimary))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                        g.DrawString(LabelText, titleFont, tb, new RectangleF(tx, 0, Width - tx, Height), sf);
                }
                else
                {
                    using (SolidBrush tb = new SolidBrush(Theme.TextPrimary))
                    using (SolidBrush sb = new SolidBrush(Theme.TextMuted))
                    {
                        g.DrawString(LabelText, titleFont, tb, tx, Height * 0.5f - 18f * s);
                        g.DrawString(SubText, subFont, sb, tx, Height * 0.5f + 2f * s);
                    }
                }
            }
        }

        internal enum AnimeButtonStyle { Primary, Secondary, AccentCyan, Danger }

        sealed class AnimeButton : Control, IButtonControl
        {
            readonly Font buttonFont;
            AnimeButtonStyle style;
            DialogResult dialogResult;
            bool isDefault;
            bool hovering;
            bool pressed;

            public AnimeButtonStyle ButtonStyle
            {
                get { return style; }
                set { if (style != value) { style = value; Invalidate(); } }
            }

            public DialogResult DialogResult
            {
                get { return dialogResult; }
                set { dialogResult = value; }
            }

            public AnimeButton(AnimeButtonStyle style, Font buttonFont)
            {
                this.style = style;
                this.buttonFont = buttonFont;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            }

            public void NotifyDefault(bool value)
            {
                if (isDefault != value) { isDefault = value; Invalidate(); }
            }

            public void PerformClick()
            {
                if (Enabled) OnClick(EventArgs.Empty);
            }

            protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
            protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; pressed = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left && Enabled) { Focus(); pressed = true; Invalidate(); }
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (pressed) { pressed = false; Invalidate(); }
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { PerformClick(); e.Handled = true; }
            }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;

                Color parentColor = Parent != null ? Parent.BackColor : Theme.BgDeep;
                using (SolidBrush pbg = new SolidBrush(parentColor))
                    g.FillRectangle(pbg, ClientRectangle);

                RectangleF rect = new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f);
                using (GraphicsPath path = Theme.RoundedRect(rect, 9f * s))
                {
                    Color textColor = Theme.TextPrimary;
                    if (!Enabled)
                    {
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(24, 29, 48)))
                            g.FillPath(b, path);
                        using (Pen p = new Pen(Color.FromArgb(40, 124, 139, 178), 1f))
                            g.DrawPath(p, path);
                        textColor = Theme.TextMuted;
                    }
                    else if (style == AnimeButtonStyle.Primary)
                    {
                        Color c1 = pressed ? Color.FromArgb(196, 82, 138) : (hovering ? Color.FromArgb(255, 146, 198) : Color.FromArgb(232, 102, 166));
                        Color c2 = pressed ? Color.FromArgb(116, 94, 206) : (hovering ? Color.FromArgb(178, 148, 255) : Color.FromArgb(148, 118, 240));
                        Color c3 = pressed ? Color.FromArgb(60, 170, 212) : (hovering ? Color.FromArgb(132, 238, 255) : Color.FromArgb(88, 204, 242));
                        using (LinearGradientBrush fill = new LinearGradientBrush(rect, c1, c3, LinearGradientMode.Horizontal))
                        {
                            ColorBlend cb = new ColorBlend(3);
                            cb.Colors = new Color[] { c1, c2, c3 };
                            cb.Positions = new float[] { 0f, 0.52f, 1f };
                            fill.InterpolationColors = cb;
                            g.FillPath(fill, path);
                        }
                        using (Pen p = new Pen(Color.FromArgb(hovering || isDefault ? 200 : 120, 255, 224, 242), 1.2f))
                            g.DrawPath(p, path);
                    }
                    else if (style == AnimeButtonStyle.AccentCyan)
                    {
                        Color c1 = pressed ? Color.FromArgb(22, 46, 72) : (hovering ? Color.FromArgb(34, 76, 108) : Color.FromArgb(24, 54, 84));
                        Color c2 = pressed ? Color.FromArgb(20, 40, 66) : (hovering ? Color.FromArgb(28, 62, 96) : Color.FromArgb(20, 44, 72));
                        using (LinearGradientBrush fill = new LinearGradientBrush(rect, c1, c2, LinearGradientMode.Vertical))
                            g.FillPath(fill, path);
                        using (Pen p = new Pen(Color.FromArgb(hovering ? 220 : 150, Theme.Cyan.R, Theme.Cyan.G, Theme.Cyan.B), 1.2f))
                            g.DrawPath(p, path);
                        textColor = Theme.Cyan;
                    }
                    else if (style == AnimeButtonStyle.Danger)
                    {
                        Color c1 = pressed ? Color.FromArgb(62, 24, 42) : (hovering ? Color.FromArgb(92, 36, 62) : Color.FromArgb(66, 26, 48));
                        Color c2 = pressed ? Color.FromArgb(52, 20, 38) : (hovering ? Color.FromArgb(76, 28, 52) : Color.FromArgb(54, 22, 40));
                        using (LinearGradientBrush fill = new LinearGradientBrush(rect, c1, c2, LinearGradientMode.Vertical))
                            g.FillPath(fill, path);
                        using (Pen p = new Pen(Color.FromArgb(hovering ? 220 : 150, Theme.Coral.R, Theme.Coral.G, Theme.Coral.B), 1.2f))
                            g.DrawPath(p, path);
                        textColor = Theme.Coral;
                    }
                    else
                    {
                        Color bg = pressed ? Theme.BgInput : (hovering ? Theme.BgHover : Theme.BgCardAlt);
                        using (SolidBrush fill = new SolidBrush(bg))
                            g.FillPath(fill, path);
                        using (Pen p = new Pen(hovering || Focused ? Theme.BorderBright : Theme.BorderSubtle, 1.1f))
                            g.DrawPath(p, path);
                    }

                    using (SolidBrush fg = new SolidBrush(textColor))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(Text, buttonFont, fg, rect, sf);
                }
            }
        }

        sealed class AnimeComboBox : ComboBox
        {
            const int WM_PAINT = 0x000F;
            const int WM_PRINT = 0x0317;
            const int WM_PRINTCLIENT = 0x0318;
            bool hovering;

            public AnimeComboBox(float dpiScale)
            {
                DropDownStyle = ComboBoxStyle.DropDownList;
                DrawMode = DrawMode.OwnerDrawFixed;
                FlatStyle = FlatStyle.Flat;
                BackColor = Theme.BgInput;
                ForeColor = Theme.TextPrimary;
                ItemHeight = Math.Max(20, (int)Math.Round(22 * dpiScale));
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
                Graphics g = e.Graphics;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                bool isEdit = (e.State & DrawItemState.ComboBoxEdit) == DrawItemState.ComboBoxEdit;
                bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

                if (isEdit)
                {
                    using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                        g.FillRectangle(bg, e.Bounds);
                }
                else if (selected)
                {
                    using (LinearGradientBrush bg = new LinearGradientBrush(e.Bounds, Theme.ItemSelectLeft, Theme.ItemSelectRight, LinearGradientMode.Horizontal))
                        g.FillRectangle(bg, e.Bounds);
                    using (SolidBrush bar = new SolidBrush(Theme.Sakura))
                        g.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 2, 3, e.Bounds.Height - 4);
                }
                else
                {
                    using (SolidBrush bg = new SolidBrush(Theme.BgCard))
                        g.FillRectangle(bg, e.Bounds);
                }

                if (e.Index >= 0 && e.Index < Items.Count)
                {
                    string text = GetItemText(Items[e.Index]);
                    Color fg = (isEdit || selected) ? Theme.TextPrimary : Theme.TextSecondary;
                    Rectangle textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 14), e.Bounds.Height);
                    using (SolidBrush brush = new SolidBrush(fg))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(text, e.Font ?? Font, brush, textRect, sf);
                }
            }

            void PaintChrome(Graphics g)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float s = g.DpiY / 96f;
                int btnW = Math.Max((int)Math.Round(26 * s), SystemInformation.VerticalScrollBarWidth + 6);
                Rectangle arrowBg = new Rectangle(Width - btnW, 1, btnW - 1, Height - 2);

                // Mask out the entire native light 2-3px frame and arrow chrome
                using (Pen mask = new Pen(Theme.BgInput, 4f))
                    g.DrawRectangle(mask, 1, 1, Width - 3, Height - 3);
                using (SolidBrush ab = new SolidBrush(hovering || DroppedDown ? Theme.BgHover : Theme.BgCardAlt))
                    g.FillRectangle(ab, arrowBg);
                using (Pen sep = new Pen(Color.FromArgb(48, 152, 178, 255), 1f))
                    g.DrawLine(sep, arrowBg.X, 4, arrowBg.X, Height - 5);

                // Clean outer card match + crisp anime border
                Color borderColor = (Focused || DroppedDown) ? Theme.Sakura : (hovering ? Theme.Cyan : Theme.BorderSubtle);
                using (Pen outer = new Pen(Theme.BgCard, 1f))
                    g.DrawRectangle(outer, 0, 0, Width - 1, Height - 1);
                using (GraphicsPath rp = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 6f * s))
                using (Pen inner = new Pen(borderColor, 1.2f))
                    g.DrawPath(inner, rp);

                // Crisp anime chevron arrow
                float cx = arrowBg.X + arrowBg.Width / 2f;
                float cy = arrowBg.Y + arrowBg.Height / 2f;
                float half = 4f * s;
                using (Pen chev = new Pen(Focused || DroppedDown ? Theme.Sakura : Theme.Cyan, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(chev, new PointF[]
                    {
                        new PointF(cx - half, cy - half * 0.4f),
                        new PointF(cx, cy + half * 0.55f),
                        new PointF(cx + half, cy - half * 0.4f)
                    });
                }
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (Width <= 4 || Height <= 4) return;
                if (m.Msg == WM_PAINT)
                {
                    using (Graphics g = Graphics.FromHwnd(Handle))
                        PaintChrome(g);
                }
                else if ((m.Msg == WM_PRINT || m.Msg == WM_PRINTCLIENT) && m.WParam != IntPtr.Zero)
                {
                    using (Graphics g = Graphics.FromHdc(m.WParam))
                        PaintChrome(g);
                }
            }
        }

        sealed class AnimeLevelMeter : Control
        {
            int level;

            public int Level
            {
                get { return level; }
                set
                {
                    int c = Math.Max(0, Math.Min(100, value));
                    if (level != c) { level = c; Invalidate(); }
                }
            }

            public AnimeLevelMeter()
            {
                BackColor = Theme.BgCard;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                float r = rect.Height / 2f;

                using (SolidBrush pbg = new SolidBrush(Theme.BgCard))
                    g.FillRectangle(pbg, ClientRectangle);

                using (GraphicsPath bgPath = Theme.RoundedRect(rect, r))
                using (SolidBrush track = new SolidBrush(Theme.BgInput))
                using (Pen border = new Pen(Theme.BorderSubtle, 1f))
                {
                    g.FillPath(track, bgPath);
                    if (level > 0)
                    {
                        float fillW = Math.Max(rect.Height, rect.Width * (level / 100f));
                        RectangleF fillRect = new RectangleF(rect.X, rect.Y, Math.Min(rect.Width, fillW), rect.Height);
                        using (GraphicsPath fp = Theme.RoundedRect(fillRect, r))
                        using (LinearGradientBrush grad = new LinearGradientBrush(rect, Theme.Mint, Theme.Sakura, LinearGradientMode.Horizontal))
                        {
                            ColorBlend cb = new ColorBlend(3);
                            cb.Colors = new Color[] { Theme.Mint, Theme.Cyan, Theme.Sakura };
                            cb.Positions = new float[] { 0f, 0.58f, 1f };
                            grad.InterpolationColors = cb;
                            g.FillPath(grad, fp);
                        }
                    }
                    g.DrawPath(border, bgPath);
                }
            }
        }

        sealed class VoiceCheatsheetView : Panel
        {
            readonly Panel scrollHost;
            readonly CheatsheetCanvas canvas;

            public VoiceCheatsheetView(string[][] catalog, Font boldFont, Font smallFont, Font badgeFont)
            {
                BackColor = Theme.BgCard;
                Padding = new Padding(2);
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

                scrollHost = new Panel();
                scrollHost.Dock = DockStyle.Fill;
                scrollHost.AutoScroll = true;
                scrollHost.BackColor = Theme.BgInput;
                scrollHost.HandleCreated += delegate { ApplyDarkScrollbars(scrollHost.Handle); };

                canvas = new CheatsheetCanvas(catalog, boldFont, smallFont, badgeFont);
                canvas.Location = new Point(0, 0);
                scrollHost.Controls.Add(canvas);
                scrollHost.Resize += delegate { ResizeCanvas(); };
                Controls.Add(scrollHost);
            }

            protected override void OnLayout(LayoutEventArgs levent)
            {
                base.OnLayout(levent);
                ResizeCanvas();
            }

            void ResizeCanvas()
            {
                if (scrollHost == null || canvas == null) return;
                int w = Math.Max(200, scrollHost.ClientSize.Width);
                canvas.UpdateLayoutWidth(w);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (Width <= 4 || Height <= 4) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                using (GraphicsPath p = Theme.RoundedRect(r, 8f))
                using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                using (Pen pen = new Pen(Theme.BorderSubtle, 1f))
                {
                    g.FillPath(bg, p);
                    g.DrawPath(pen, p);
                }
            }

            sealed class CheatsheetCanvas : Control
            {
                readonly string[][] rows;
                readonly Font phraseFont;
                readonly Font effectFont;
                readonly Font badgeFont;
                int rowHeight = 28;

                public CheatsheetCanvas(string[][] rows, Font phraseFont, Font effectFont, Font badgeFont)
                {
                    this.rows = rows ?? new string[0][];
                    this.phraseFont = phraseFont;
                    this.effectFont = effectFont;
                    this.badgeFont = badgeFont;
                    BackColor = Theme.BgInput;
                    SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                             ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                }

                public void UpdateLayoutWidth(int width)
                {
                    using (Graphics g = CreateGraphics())
                    {
                        float s = g.DpiY / 96f;
                        rowHeight = Math.Max(26, (int)Math.Round(30 * s));
                    }
                    int totalH = Math.Max(60, rows.Length * rowHeight + 8);
                    if (Width != width || Height != totalH)
                        Size = new Size(width, totalH);
                    Invalidate();
                }

                static Color CategoryColor(string cat)
                {
                    if (String.IsNullOrEmpty(cat)) return Theme.Cyan;
                    if (cat.IndexOf("打字") >= 0 || cat.IndexOf("输入") >= 0) return Theme.Sakura;
                    if (cat.IndexOf("游戏") >= 0) return Theme.Mint;
                    if (cat.IndexOf("窗口") >= 0 || cat.IndexOf("桌面") >= 0) return Theme.Cyan;
                    if (cat.IndexOf("音量") >= 0 || cat.IndexOf("媒体") >= 0) return Theme.Violet;
                    if (cat.IndexOf("鼠标") >= 0 || cat.IndexOf("点击") >= 0) return Theme.Amber;
                    return Theme.SakuraSoft;
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    if (Width <= 4 || Height <= 4) return;
                    Graphics g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                    float s = g.DpiY / 96f;

                    using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                        g.FillRectangle(bg, ClientRectangle);

                    float catColW = 78f * s;
                    float phraseColX = 12f * s + catColW + 8f * s;
                    float phraseColW = Math.Max(140f * s, (Width - phraseColX - 14f * s) * 0.53f);
                    float effectColX = phraseColX + phraseColW + 8f * s;
                    float effectColW = Math.Max(100f * s, Width - effectColX - 10f * s);

                    using (StringFormat leftCenter = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (SolidBrush phraseBrush = new SolidBrush(Theme.TextPrimary))
                    using (SolidBrush effectBrush = new SolidBrush(Theme.TextSecondary))
                    {
                        for (int i = 0; i < rows.Length; i++)
                        {
                            string[] row = rows[i];
                            if (row == null || row.Length < 3) continue;
                            float y = 4f * s + i * rowHeight;

                            if (i % 2 == 1)
                            {
                                using (SolidBrush stripe = new SolidBrush(Color.FromArgb(22, 29, 54)))
                                    g.FillRectangle(stripe, 4f * s, y, Width - 8f * s, rowHeight);
                            }

                            Color accent = CategoryColor(row[0]);
                            RectangleF pill = new RectangleF(10f * s, y + (rowHeight - 19f * s) / 2f, catColW, 19f * s);
                            using (GraphicsPath pp = Theme.RoundedRect(pill, pill.Height / 2f))
                            using (SolidBrush pb = new SolidBrush(Color.FromArgb(30, accent.R, accent.G, accent.B)))
                            using (Pen ppen = new Pen(Color.FromArgb(135, accent.R, accent.G, accent.B), 1f))
                            using (SolidBrush fg = new SolidBrush(accent))
                            {
                                g.FillPath(pb, pp);
                                g.DrawPath(ppen, pp);
                                g.DrawString(row[0], badgeFont, fg, pill, center);
                            }

                            g.DrawString(row[1], phraseFont, phraseBrush, new RectangleF(phraseColX, y, phraseColW, rowHeight), leftCenter);
                            g.DrawString(row[2], effectFont, effectBrush, new RectangleF(effectColX, y, effectColW, rowHeight), leftCenter);
                        }
                    }
                }
            }
        }

        sealed class DarkListBox : ListBox
        {
            public DarkListBox()
            {
                DoubleBuffered = true;
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                ApplyDarkScrollbars(Handle);
            }
        }

        sealed class EmptyLibraryOverlay : Control
        {
            readonly Font titleFont;
            readonly Font subFont;

            public EmptyLibraryOverlay(Font titleFont, Font subFont)
            {
                this.titleFont = titleFont;
                this.subFont = subFont;
                BackColor = Theme.BgInput;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                float s = g.DpiY / 96f;

                using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                    g.FillRectangle(bg, ClientRectangle);

                float cx = Width / 2f;
                float cy = Height / 2f - 28f * s;
                Theme.DrawFourPointStar(g, cx, cy, 18f * s, Theme.Sakura);
                Theme.DrawFourPointStar(g, cx + 22f * s, cy - 12f * s, 7f * s, Theme.Cyan);
                Theme.DrawFourPointStar(g, cx - 22f * s, cy + 10f * s, 5.5f * s, Theme.Violet);

                using (SolidBrush tb = new SolidBrush(Theme.TextPrimary))
                using (SolidBrush sb = new SolidBrush(Theme.TextSecondary))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("星穹游戏库还是空的 ✦", titleFont, tb, new RectangleF(20, cy + 28f * s, Width - 40, 26f * s), sf);
                    g.DrawString("点击上方「✦ 扫描 Steam / 桌面」一键发现游戏，或「＋ 添加本地游戏」手动添加",
                        subFont, sb, new RectangleF(20, cy + 56f * s, Width - 40, 24f * s), sf);
                }
            }
        }

        sealed class AnimeTextBox : Control
        {
            readonly TextBox inner;
            readonly string placeholder;
            bool focused;

            public event EventHandler InputChanged;

            public override string Text
            {
                get { return inner.Text; }
                set { inner.Text = value ?? ""; }
            }

            public AnimeTextBox(string placeholder)
            {
                this.placeholder = placeholder;
                BackColor = Theme.BgCard;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

                inner = new TextBox();
                inner.BorderStyle = BorderStyle.None;
                inner.BackColor = Theme.BgInput;
                inner.ForeColor = Theme.TextPrimary;
                inner.GotFocus += delegate { focused = true; Invalidate(); };
                inner.LostFocus += delegate { focused = false; Invalidate(); };
                inner.TextChanged += delegate { if (InputChanged != null) InputChanged(this, EventArgs.Empty); };
                inner.HandleCreated += delegate { SetPlaceholder(inner, this.placeholder); };
                Controls.Add(inner);
            }

            protected override void OnLayout(LayoutEventArgs levent)
            {
                base.OnLayout(levent);
                int padX = 10;
                int h = inner.PreferredHeight;
                inner.Bounds = new Rectangle(padX, Math.Max(4, (Height - h) / 2), Math.Max(20, Width - padX * 2), h);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                inner.Focus();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float s = g.DpiY / 96f;
                Color parentBg = Parent != null ? Parent.BackColor : Theme.BgCard;
                using (SolidBrush pb = new SolidBrush(parentBg))
                    g.FillRectangle(pb, ClientRectangle);

                RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                using (GraphicsPath p = Theme.RoundedRect(rect, 8f * s))
                using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                using (Pen pen = new Pen(focused ? Theme.Cyan : Theme.BorderSubtle, focused ? 1.3f : 1f))
                {
                    g.FillPath(bg, p);
                    g.DrawPath(pen, p);
                }
            }
        }

        // =====================================================================
        // MODAL DIALOG 1: SCAN & IMPORT STEAM / DESKTOP GAMES
        // =====================================================================

        sealed class ImportGamesDialog : Form
        {
            sealed class CandidateItem
            {
                public GameEntry Entry;
                public bool AlreadyInLibrary;
                public bool Checked;
            }

            readonly List<CandidateItem> allCandidates = new List<CandidateItem>();
            readonly List<CandidateItem> visibleCandidates = new List<CandidateItem>();
            readonly Font boldFont;
            readonly Font smallFont;
            readonly Font badgeFont;
            readonly Label summaryLabel;
            readonly AnimeTextBox searchBox;
            readonly DarkListBox listBox;
            readonly AnimeButton importButton;

            public List<GameEntry> SelectedGames
            {
                get
                {
                    List<GameEntry> list = new List<GameEntry>();
                    for (int i = 0; i < allCandidates.Count; i++)
                        if (allCandidates[i].Checked && !allCandidates[i].AlreadyInLibrary)
                            list.Add(allCandidates[i].Entry.Clone());
                    return list;
                }
            }

            public ImportGamesDialog(List<GameEntry> existing, float dpiScale, Font baseFont, Font boldFont, Font smallFont, Font badgeFont)
            {
                this.boldFont = boldFont;
                this.smallFont = smallFont;
                this.badgeFont = badgeFont;

                SuspendLayout();
                Text = "✦ 扫描 Steam 与桌面游戏";
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = Theme.BgDeep;
                ForeColor = Theme.TextPrimary;
                Font = baseFont;
                AutoScaleDimensions = new SizeF(96F, 96F);
                AutoScaleMode = AutoScaleMode.Dpi;
                ClientSize = new Size(580, 492);

                // Discover games
                List<GameEntry> discovered = new List<GameEntry>();
                List<GameEntry> steamGames = GameLibrary.DiscoverSteamGames();
                for (int i = 0; i < steamGames.Count; i++) discovered.Add(steamGames[i]);
                List<GameEntry> desktopGames = GameLibrary.DiscoverDesktopShortcuts();
                for (int i = 0; i < desktopGames.Count; i++)
                    if (!IsDuplicateGame(discovered, desktopGames[i]))
                        discovered.Add(desktopGames[i]);

                for (int i = 0; i < discovered.Count; i++)
                {
                    allCandidates.Add(new CandidateItem
                    {
                        Entry = discovered[i],
                        AlreadyInLibrary = IsDuplicateGame(existing, discovered[i]),
                        Checked = false
                    });
                }

                Label heading = new Label();
                heading.Text = "✦ 发现 Steam / 桌面快捷方式";
                heading.Font = boldFont;
                heading.ForeColor = Theme.TextPrimary;
                heading.Bounds = new Rectangle(18, 14, 300, 24);

                summaryLabel = new Label();
                summaryLabel.Font = smallFont;
                summaryLabel.ForeColor = Theme.Cyan;
                summaryLabel.TextAlign = ContentAlignment.MiddleRight;
                summaryLabel.Bounds = new Rectangle(322, 14, 240, 24);

                searchBox = new AnimeTextBox("输入游戏名称快速筛选…");
                searchBox.BackColor = Theme.BgDeep;
                searchBox.Bounds = new Rectangle(18, 48, 290, 32);
                searchBox.InputChanged += delegate { ApplyFilter(); };

                AnimeButton btnSelectSteam = new AnimeButton(AnimeButtonStyle.AccentCyan, smallFont);
                btnSelectSteam.Text = "全选 Steam";
                btnSelectSteam.Bounds = new Rectangle(316, 48, 86, 32);
                btnSelectSteam.Click += delegate { SelectMatching(true, true); };

                AnimeButton btnSelectAll = new AnimeButton(AnimeButtonStyle.Secondary, smallFont);
                btnSelectAll.Text = "全选当前";
                btnSelectAll.Bounds = new Rectangle(408, 48, 76, 32);
                btnSelectAll.Click += delegate { SelectMatching(true, false); };

                AnimeButton btnClear = new AnimeButton(AnimeButtonStyle.Secondary, smallFont);
                btnClear.Text = "清空";
                btnClear.Bounds = new Rectangle(490, 48, 72, 32);
                btnClear.Click += delegate { SelectMatching(false, false); };

                AnimeCard listCard = new AnimeCard("", Theme.Cyan, boldFont);
                listCard.Bounds = new Rectangle(18, 90, 544, 330);
                listCard.Padding = new Padding(6);

                listBox = new DarkListBox();
                listBox.Dock = DockStyle.Fill;
                listBox.BorderStyle = BorderStyle.None;
                listBox.BackColor = Theme.BgInput;
                listBox.ForeColor = Theme.TextPrimary;
                listBox.DrawMode = DrawMode.OwnerDrawFixed;
                listBox.IntegralHeight = false;
                listBox.ItemHeight = Math.Max(40, (int)Math.Round(46 * dpiScale));
                listBox.DrawItem += DrawCandidateItem;
                listBox.MouseDown += OnListMouseDown;
                listBox.KeyDown += OnListKeyDown;
                listCard.Controls.Add(listBox);

                Label hintLabel = new Label();
                hintLabel.Text = allCandidates.Count == 0
                    ? "未在 Steam 或桌面发现可导入项"
                    : "点击列表项勾选，已在库中的重复项将自动跳过";
                hintLabel.Font = smallFont;
                hintLabel.ForeColor = Theme.TextMuted;
                hintLabel.Bounds = new Rectangle(18, 440, 310, 26);
                hintLabel.TextAlign = ContentAlignment.MiddleLeft;

                AnimeButton cancelButton = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
                cancelButton.Text = "取消";
                cancelButton.DialogResult = DialogResult.Cancel;
                cancelButton.Bounds = new Rectangle(356, 436, 86, 36);
                cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

                importButton = new AnimeButton(AnimeButtonStyle.Primary, boldFont);
                importButton.Text = "✦ 导入所选";
                importButton.DialogResult = DialogResult.OK;
                importButton.Bounds = new Rectangle(450, 436, 112, 36);
                importButton.Click += delegate { DialogResult = DialogResult.OK; Close(); };

                Controls.Add(heading);
                Controls.Add(summaryLabel);
                Controls.Add(searchBox);
                Controls.Add(btnSelectSteam);
                Controls.Add(btnSelectAll);
                Controls.Add(btnClear);
                Controls.Add(listCard);
                Controls.Add(hintLabel);
                Controls.Add(cancelButton);
                Controls.Add(importButton);

                AcceptButton = importButton;
                CancelButton = cancelButton;

                ApplyFilter();
                ResumeLayout(false);
                PerformLayout();
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Theme.EnableDarkTitleBar(Handle);
            }

            void ApplyFilter()
            {
                string query = (searchBox.Text ?? "").Trim();
                visibleCandidates.Clear();
                for (int i = 0; i < allCandidates.Count; i++)
                {
                    CandidateItem c = allCandidates[i];
                    if (query.Length == 0 ||
                        c.Entry.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (c.Entry.Source != null && c.Entry.Source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        visibleCandidates.Add(c);
                    }
                }

                listBox.BeginUpdate();
                try
                {
                    listBox.Items.Clear();
                    for (int i = 0; i < visibleCandidates.Count; i++)
                        listBox.Items.Add(visibleCandidates[i]);
                }
                finally
                {
                    listBox.EndUpdate();
                }
                UpdateSummary();
            }

            void SelectMatching(bool check, bool steamOnly)
            {
                for (int i = 0; i < visibleCandidates.Count; i++)
                {
                    CandidateItem c = visibleCandidates[i];
                    if (c.AlreadyInLibrary) continue;
                    if (steamOnly && !String.Equals(c.Entry.Source, "Steam", StringComparison.OrdinalIgnoreCase)) continue;
                    c.Checked = check;
                }
                listBox.Invalidate();
                UpdateSummary();
            }

            void ToggleAt(int index)
            {
                if (index < 0 || index >= visibleCandidates.Count) return;
                CandidateItem c = visibleCandidates[index];
                if (c.AlreadyInLibrary) return;
                c.Checked = !c.Checked;
                listBox.Invalidate(listBox.GetItemRectangle(index));
                UpdateSummary();
            }

            void OnListMouseDown(object sender, MouseEventArgs e)
            {
                int idx = listBox.IndexFromPoint(e.Location);
                if (idx >= 0) ToggleAt(idx);
            }

            void OnListKeyDown(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space && listBox.SelectedIndex >= 0)
                {
                    ToggleAt(listBox.SelectedIndex);
                    e.Handled = true;
                }
            }

            void UpdateSummary()
            {
                int checkedCount = 0;
                for (int i = 0; i < allCandidates.Count; i++)
                    if (allCandidates[i].Checked && !allCandidates[i].AlreadyInLibrary)
                        checkedCount++;
                summaryLabel.Text = "发现 " + allCandidates.Count.ToString() + " 项 · 已选 " + checkedCount.ToString() + " 项";
                importButton.Enabled = checkedCount > 0;
                importButton.Text = checkedCount > 0 ? "✦ 导入 (" + checkedCount.ToString() + ")" : "✦ 导入所选";
            }

            void DrawCandidateItem(object sender, DrawItemEventArgs e)
            {
                if (e.Bounds.Width <= 4 || e.Bounds.Height <= 4) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                using (SolidBrush bg = new SolidBrush(Theme.BgInput))
                    g.FillRectangle(bg, e.Bounds);

                if (e.Index < 0 || e.Index >= listBox.Items.Count) return;
                CandidateItem item = listBox.Items[e.Index] as CandidateItem;
                if (item == null) return;

                float s = g.DpiY / 96f;
                RectangleF card = new RectangleF(e.Bounds.X + 3f * s, e.Bounds.Y + 2f * s, e.Bounds.Width - 6f * s, e.Bounds.Height - 4f * s);
                using (GraphicsPath path = Theme.RoundedRect(card, 7f * s))
                {
                    if (item.Checked && !item.AlreadyInLibrary)
                    {
                        using (LinearGradientBrush fill = new LinearGradientBrush(card, Theme.ItemSelectLeft, Theme.ItemSelectRight, LinearGradientMode.Horizontal))
                            g.FillPath(fill, path);
                        using (Pen pen = new Pen(Color.FromArgb(145, Theme.Cyan.R, Theme.Cyan.G, Theme.Cyan.B), 1.1f))
                            g.DrawPath(pen, path);
                    }
                    else
                    {
                        using (SolidBrush fill = new SolidBrush(e.Index % 2 == 0 ? Theme.BgCard : Color.FromArgb(24, 31, 56)))
                            g.FillPath(fill, path);
                    }
                }

                // Custom checkbox
                float boxSize = 18f * s;
                RectangleF box = new RectangleF(card.X + 10f * s, card.Y + (card.Height - boxSize) / 2f, boxSize, boxSize);
                using (GraphicsPath bp = Theme.RoundedRect(box, 5f * s))
                {
                    if (item.AlreadyInLibrary)
                    {
                        using (SolidBrush fill = new SolidBrush(Color.FromArgb(35, 94, 242, 214)))
                            g.FillPath(fill, bp);
                        using (Pen pen = new Pen(Color.FromArgb(90, 94, 242, 214), 1.1f))
                            g.DrawPath(pen, bp);
                        DrawCheckMark(g, box, Color.FromArgb(140, 94, 242, 214));
                    }
                    else if (item.Checked)
                    {
                        using (LinearGradientBrush fill = new LinearGradientBrush(box, Theme.Mint, Theme.Cyan, 45f))
                            g.FillPath(fill, bp);
                        DrawCheckMark(g, box, Theme.BgDeep);
                    }
                    else
                    {
                        using (SolidBrush fill = new SolidBrush(Theme.BgInput))
                            g.FillPath(fill, bp);
                        using (Pen pen = new Pen(Theme.BorderSubtle, 1.2f))
                            g.DrawPath(pen, bp);
                    }
                }

                // Right badges
                float rightEdge = card.Right - 10f * s;
                float badgeY = card.Y + 6f * s;
                float badgeH = 17f * s;
                if (item.AlreadyInLibrary)
                {
                    float dupW = DrawPillBadgeRight(g, "已在库中", badgeFont, rightEdge, badgeY, badgeH, Theme.Mint);
                    rightEdge -= dupW + 6f * s;
                }
                string src = String.IsNullOrEmpty(item.Entry.Source) ? "本地程序" : item.Entry.Source;
                float srcW = DrawPillBadgeRight(g, src, badgeFont, rightEdge, badgeY, badgeH, SourceAccent(src));
                rightEdge -= srcW + 8f * s;

                float tx = box.Right + 10f * s;
                using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    using (SolidBrush nb = new SolidBrush(item.AlreadyInLibrary ? Theme.TextMuted : Theme.TextPrimary))
                        g.DrawString(item.Entry.Name, boldFont, nb, new RectangleF(tx, card.Y + 4f * s, Math.Max(40f, rightEdge - tx), 20f * s), sf);
                    using (SolidBrush tb = new SolidBrush(Theme.TextMuted))
                        g.DrawString(item.Entry.Target ?? "", smallFont, tb, new RectangleF(tx, card.Y + 23f * s, Math.Max(40f, card.Right - 10f * s - tx), 16f * s), sf);
                }
            }

            static void DrawCheckMark(Graphics g, RectangleF box, Color color)
            {
                using (Pen p = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
                        new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.72f),
                        new PointF(box.X + box.Width * 0.78f, box.Y + box.Height * 0.30f)
                    });
                }
            }
        }

        // =====================================================================
        // MODAL DIALOG 2: EDIT GAME ENTRY
        // =====================================================================

        sealed class EditGameDialog : Form
        {
            readonly GameEntry working;
            readonly AnimeTextBox nameBox;
            readonly AnimeTextBox targetBox;
            readonly AnimeTextBox argsBox;
            readonly AnimeTextBox aliasBox;
            readonly AnimeSwitch autoGameSwitch;
            readonly AnimeSwitch autoFullscreenSwitch;

            public GameEntry EditedEntry { get { return working; } }

            public EditGameDialog(GameEntry original, Font baseFont, Font boldFont, Font smallFont, Font badgeFont)
            {
                working = original != null ? original.Clone() : new GameEntry();

                SuspendLayout();
                Text = "✦ 编辑游戏条目";
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = Theme.BgDeep;
                ForeColor = Theme.TextPrimary;
                Font = baseFont;
                AutoScaleDimensions = new SizeF(96F, 96F);
                AutoScaleMode = AutoScaleMode.Dpi;
                ClientSize = new Size(520, 470);

                AnimeCard card = new AnimeCard("✦ 游戏信息与语音别名", Theme.Sakura, boldFont);
                card.Bounds = new Rectangle(18, 14, 484, 388);

                Label lblName = MakeLabel("游戏名称", 16, 44, 86);
                nameBox = new AnimeTextBox("显示在手柄菜单中的游戏名称");
                nameBox.Bounds = new Rectangle(106, 40, 360, 32);
                nameBox.Text = working.Name;

                Label lblTarget = MakeLabel("启动目标", 16, 88, 86);
                targetBox = new AnimeTextBox("可执行文件路径或 steam:// 协议链接");
                targetBox.Bounds = new Rectangle(106, 84, 276, 32);
                targetBox.Text = working.Target;

                AnimeButton browseBtn = new AnimeButton(AnimeButtonStyle.Secondary, smallFont);
                browseBtn.Text = "浏览…";
                browseBtn.Bounds = new Rectangle(388, 84, 78, 32);
                browseBtn.Click += delegate { BrowseTarget(); };

                Label lblArgs = MakeLabel("启动参数", 16, 132, 86);
                argsBox = new AnimeTextBox("可选，如 -windowed");
                argsBox.Bounds = new Rectangle(106, 128, 360, 32);
                argsBox.Text = working.Arguments;

                Label lblAlias = MakeLabel("语音别名", 16, 176, 86);
                aliasBox = new AnimeTextBox("如：怪猎, 法环");
                aliasBox.Bounds = new Rectangle(106, 172, 360, 32);
                aliasBox.Text = working.VoiceAlias;

                Label lblAliasHint = new Label();
                lblAliasHint.Text = "语音别名（如：怪猎, 法环，可用逗号分隔），说出「打开 + 别名」即可启动";
                lblAliasHint.Font = smallFont;
                lblAliasHint.ForeColor = Theme.TextMuted;
                lblAliasHint.BackColor = Color.Transparent;
                lblAliasHint.Bounds = new Rectangle(106, 208, 360, 34);

                autoGameSwitch = new AnimeSwitch(boldFont, smallFont);
                autoGameSwitch.Bounds = new Rectangle(16, 256, 450, 50);
                autoGameSwitch.LabelText = "启动后自动切回游戏模式";
                autoGameSwitch.SubText = "启动该游戏后自动归还手柄给游戏，无需手动长按切换";
                autoGameSwitch.Checked = working.AutoGameMode;

                autoFullscreenSwitch = new AnimeSwitch(boldFont, smallFont);
                autoFullscreenSwitch.Bounds = new Rectangle(16, 314, 450, 50);
                autoFullscreenSwitch.LabelText = "启动后自动全屏";
                autoFullscreenSwitch.SubText = "自动识别引擎优先原生全屏（F4 / Alt+Enter / F11），无热键游戏再转真无边框";
                autoFullscreenSwitch.Checked = working.AutoFullscreen;

                card.Controls.Add(lblName);
                card.Controls.Add(nameBox);
                card.Controls.Add(lblTarget);
                card.Controls.Add(targetBox);
                card.Controls.Add(browseBtn);
                card.Controls.Add(lblArgs);
                card.Controls.Add(argsBox);
                card.Controls.Add(lblAlias);
                card.Controls.Add(aliasBox);
                card.Controls.Add(lblAliasHint);
                card.Controls.Add(autoGameSwitch);
                card.Controls.Add(autoFullscreenSwitch);

                Label srcNote = new Label();
                srcNote.Text = "来源：" + (String.IsNullOrEmpty(working.Source) ? "本地程序" : working.Source);
                srcNote.Font = badgeFont;
                srcNote.ForeColor = SourceAccent(working.Source);
                srcNote.Bounds = new Rectangle(20, 422, 200, 24);
                srcNote.TextAlign = ContentAlignment.MiddleLeft;

                AnimeButton cancelBtn = new AnimeButton(AnimeButtonStyle.Secondary, boldFont);
                cancelBtn.Text = "取消";
                cancelBtn.DialogResult = DialogResult.Cancel;
                cancelBtn.Bounds = new Rectangle(296, 416, 86, 36);
                cancelBtn.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

                AnimeButton okBtn = new AnimeButton(AnimeButtonStyle.Primary, boldFont);
                okBtn.Text = "✦ 确认保存";
                okBtn.Bounds = new Rectangle(390, 416, 112, 36);
                okBtn.Click += delegate { CommitAndClose(); };

                Controls.Add(card);
                Controls.Add(srcNote);
                Controls.Add(cancelBtn);
                Controls.Add(okBtn);

                AcceptButton = okBtn;
                CancelButton = cancelBtn;

                ResumeLayout(false);
                PerformLayout();
            }

            static Label MakeLabel(string text, int x, int y, int w)
            {
                Label l = new Label();
                l.Text = text;
                l.Bounds = new Rectangle(x, y, w, 24);
                l.ForeColor = Theme.TextSecondary;
                l.BackColor = Color.Transparent;
                l.TextAlign = ContentAlignment.MiddleLeft;
                return l;
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Theme.EnableDarkTitleBar(Handle);
            }

            void BrowseTarget()
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "选择游戏启动目标";
                    ofd.Filter = "游戏与快捷方式 (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|所有文件 (*.*)|*.*";
                    ofd.DereferenceLinks = false;
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    GameEntry parsed = GameLibrary.FromFile(ofd.FileName);
                    if (parsed == null) return;
                    targetBox.Text = parsed.Target;
                    if (String.IsNullOrEmpty(nameBox.Text.Trim())) nameBox.Text = parsed.Name;
                    working.IconPath = parsed.IconPath;
                    working.WorkingDir = parsed.WorkingDir;
                    working.Source = parsed.Source;
                }
            }

            void CommitAndClose()
            {
                string name = (nameBox.Text ?? "").Trim();
                string target = (targetBox.Text ?? "").Trim();
                if (name.Length == 0 || target.Length == 0)
                {
                    MessageBox.Show(this, "请填写游戏名称与启动目标。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                working.Name = name;
                working.Target = target;
                working.Arguments = (argsBox.Text ?? "").Trim();
                working.VoiceAlias = (aliasBox.Text ?? "").Trim();
                working.AutoGameMode = autoGameSwitch.Checked;
                working.AutoFullscreen = autoFullscreenSwitch.Checked;
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }
}
