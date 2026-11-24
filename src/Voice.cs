using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Threading;

namespace PadDesk
{
    internal enum VoiceAction
    {
        None,
        ChooseWindow,
        AltTab,
        ShowDesktop,
        CloseWindow,
        MaximizeWindow,
        MinimizeWindow,
        ReturnToGame,
        OpenLibrary,
        OpenMenu,
        OpenKeyboard,
        OpenPowerConfirm,
        LaunchGame,
        VolumeUp,
        VolumeDown,
        VolumeMute,
        MediaPlayPause,
        MediaNext,
        MediaPrev,
        CloseTab,
        NewTab,
        ReopenTab,
        RefreshPage,
        BrowserBack,
        BrowserForward,
        PageUp,
        PageDown,
        Enter,
        Escape,
        Copy,
        Paste,
        SelectAll,
        Undo,
        Backspace,
        Screenshot,
        StartDictation,
        SwitchToCommands,
        StopVoice
    }

    internal sealed class VoiceMatch
    {
        public VoiceAction Action;
        public string DisplayName;
        public string RawText;
        public string GameName;
    }

    internal static class VoiceCommandParser
    {
        struct CommandSpec
        {
            public VoiceAction Action;
            public string DisplayName;

            public CommandSpec(VoiceAction action, string displayName)
            {
                Action = action;
                DisplayName = displayName;
            }
        }

        static readonly Dictionary<string, CommandSpec> CommandTable = new Dictionary<string, CommandSpec>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<VoiceAction, string> ActionDisplayNames = new Dictionary<VoiceAction, string>();
        static readonly Dictionary<string, VoiceAction> DictationControlTable = new Dictionary<string, VoiceAction>(StringComparer.OrdinalIgnoreCase);
        static readonly List<string> CommandPhraseList = new List<string>();
        static readonly string[] DictationControlList;
        static readonly string[] LaunchPrefixes = new string[] { "打开", "启动", "运行", "开始", "玩" };
        static readonly char[] TrimPunctuation = new char[]
        {
            ' ', '\t', '\r', '\n',
            '。', '，', '、', '！', '？', '；',
            '.', ',', '!', '?', ';'
        };
        static readonly char[] TrimBookMarks = new char[]
        {
            ' ', '\t', '《', '》', '「', '」', '『', '』', '"', '\''
        };

        public static readonly string[][] CommandCatalog = new string[][]
        {
            new string[] { "窗口与桌面", "切换应用 / 切换窗口 / 任务视图", "打开系统任务视图选择窗口" },
            new string[] { "窗口与桌面", "下一个窗口 / 切到上一个", "快速切换至上一个窗口 (Alt+Tab)" },
            new string[] { "窗口与桌面", "显示桌面 / 回到桌面 / 回桌面", "立即回到桌面或恢复窗口" },
            new string[] { "窗口与桌面", "最大化 / 最小化 / 关闭窗口", "调整或关闭当前活动窗口" },
            new string[] { "游戏与手柄", "打开「游戏名」/ 启动「游戏名」/ 玩「游戏名」", "按名称或别名直接启动游戏库中的游戏" },
            new string[] { "游戏与手柄", "游戏库 / 回到游戏 / 打开菜单", "打开游戏库、切回游戏模式或快捷菜单" },
            new string[] { "音量与媒体", "音量增大 / 大声一点 / 音量减小 / 静音", "调节系统音量或切换静音" },
            new string[] { "音量与媒体", "暂停 / 播放 / 下一首 / 上一首", "控制当前音乐或视频播放" },
            new string[] { "浏览器网页", "新建标签 / 关闭标签 / 恢复标签 / 刷新", "管理浏览器标签页并刷新页面" },
            new string[] { "浏览器网页", "后退 / 前进 / 向上翻页 / 向下翻页", "网页前进后退与上下翻页滚动" },
            new string[] { "编辑与输入", "确认 / 返回 / 复制 / 粘贴 / 全选 / 撤销 / 退格", "执行常用编辑与确认快捷键" },
            new string[] { "系统与语音", "截图 / 屏幕键盘 / 关机 / 开始打字 / 指令模式 / 停止语音", "截屏、键盘、关机确认与切换语音模式" }
        };

        static VoiceCommandParser()
        {
            Register(VoiceAction.ChooseWindow, "切换窗口", new string[] { "切换应用", "切换窗口", "换窗口", "任务视图", "打开任务视图", "所有窗口" });
            Register(VoiceAction.AltTab, "上一个窗口", new string[] { "下一个窗口", "切到上一个", "上一个窗口", "切回上个窗口", "切回上一个" });
            Register(VoiceAction.ShowDesktop, "显示桌面", new string[] { "显示桌面", "回到桌面", "回桌面", "看桌面" });
            Register(VoiceAction.CloseWindow, "关闭窗口", new string[] { "关闭窗口", "关掉窗口", "关闭程序", "关掉程序", "退出程序" });
            Register(VoiceAction.MaximizeWindow, "最大化窗口", new string[] { "最大化", "全屏窗口", "窗口最大化", "放大窗口" });
            Register(VoiceAction.MinimizeWindow, "最小化窗口", new string[] { "最小化", "最小化窗口", "收起窗口", "隐藏窗口" });
            Register(VoiceAction.ReturnToGame, "回到游戏", new string[] { "回到游戏", "返回游戏", "退出桌面模式", "切回游戏", "游戏模式" });
            Register(VoiceAction.OpenLibrary, "打开游戏库", new string[] { "游戏库", "打开游戏库", "我的游戏", "打开我的游戏" });
            Register(VoiceAction.OpenMenu, "打开快捷菜单", new string[] { "打开菜单", "快捷菜单", "手柄菜单", "主菜单" });
            Register(VoiceAction.OpenKeyboard, "打开屏幕键盘", new string[] { "屏幕键盘", "打开键盘", "调出键盘", "虚拟键盘" });
            Register(VoiceAction.OpenPowerConfirm, "电源关机确认", new string[] { "关机", "关闭电脑", "电脑关机", "我要关机", "电源菜单" });

            Register(VoiceAction.VolumeUp, "音量增大", new string[] { "音量增大", "大声一点", "声音大点", "调大音量", "增大音量", "音量加", "大点声" });
            Register(VoiceAction.VolumeDown, "音量减小", new string[] { "音量减小", "小声一点", "声音小点", "调小音量", "减小音量", "音量减", "小点声" });
            Register(VoiceAction.VolumeMute, "静音切换", new string[] { "静音", "取消静音", "关声音", "开声音", "关闭声音", "打开声音" });
            Register(VoiceAction.MediaPlayPause, "播放/暂停", new string[] { "暂停", "播放", "播放暂停", "继续播放", "暂停播放" });
            Register(VoiceAction.MediaNext, "下一首", new string[] { "下一首", "切歌", "下一曲", "换一首歌", "下一个视频" });
            Register(VoiceAction.MediaPrev, "上一首", new string[] { "上一首", "上一曲", "前一首", "上一个视频" });

            Register(VoiceAction.CloseTab, "关闭标签页", new string[] { "关闭标签", "关标签页", "关网页", "关闭标签页", "关闭网页", "关掉网页" });
            Register(VoiceAction.NewTab, "新建标签页", new string[] { "新建标签", "新标签页", "新建标签页", "打开新标签", "开新网页" });
            Register(VoiceAction.ReopenTab, "恢复标签页", new string[] { "恢复标签", "撤销关闭", "恢复标签页", "恢复网页", "重新打开标签" });
            Register(VoiceAction.RefreshPage, "刷新页面", new string[] { "刷新", "刷新页面", "刷新网页", "重新加载" });
            Register(VoiceAction.BrowserBack, "后退", new string[] { "后退", "上一页", "返回上一页", "网页后退" });
            Register(VoiceAction.BrowserForward, "前进", new string[] { "前进", "下一页", "网页前进" });
            Register(VoiceAction.PageUp, "向上翻页", new string[] { "向上翻页", "往上滚", "往上翻页", "上翻页", "向上滚动" });
            Register(VoiceAction.PageDown, "向下翻页", new string[] { "向下翻页", "往下滚", "往下翻页", "下翻页", "向下滚动" });

            Register(VoiceAction.Enter, "回车确认", new string[] { "确认", "回车", "发送", "确定", "按回车" });
            Register(VoiceAction.Escape, "返回取消", new string[] { "返回", "取消", "按退出", "退出菜单" });
            Register(VoiceAction.Copy, "复制", new string[] { "复制", "复制内容", "拷贝" });
            Register(VoiceAction.Paste, "粘贴", new string[] { "粘贴", "粘贴内容", "贴上" });
            Register(VoiceAction.SelectAll, "全选", new string[] { "全选", "全部选中", "选中全部" });
            Register(VoiceAction.Undo, "撤销", new string[] { "撤销", "撤回", "撤销操作" });
            Register(VoiceAction.Backspace, "退格删除", new string[] { "删除", "退格", "删掉", "删一个字" });
            Register(VoiceAction.Screenshot, "截图", new string[] { "截图", "截屏", "屏幕截图" });

            Register(VoiceAction.StartDictation, "开始语音打字", new string[] { "开始打字", "语音打字", "听写模式", "输入文字", "语音输入", "打字模式" });
            Register(VoiceAction.SwitchToCommands, "切换指令模式", new string[] { "指令模式", "切换指令", "语音指令", "命令模式" });
            Register(VoiceAction.StopVoice, "停止语音", new string[] { "停止语音", "关闭语音", "结束语音", "闭嘴", "停止监听", "不用了" });

            DictationControlList = new string[]
            {
                "回车", "发送", "换行",
                "退格", "删掉",
                "停止打字", "结束打字", "关闭语音",
                "指令模式", "切换指令"
            };
            DictationControlTable["回车"] = VoiceAction.Enter;
            DictationControlTable["发送"] = VoiceAction.Enter;
            DictationControlTable["换行"] = VoiceAction.Enter;
            DictationControlTable["退格"] = VoiceAction.Backspace;
            DictationControlTable["删掉"] = VoiceAction.Backspace;
            DictationControlTable["停止打字"] = VoiceAction.StopVoice;
            DictationControlTable["结束打字"] = VoiceAction.StopVoice;
            DictationControlTable["关闭语音"] = VoiceAction.StopVoice;
            DictationControlTable["指令模式"] = VoiceAction.SwitchToCommands;
            DictationControlTable["切换指令"] = VoiceAction.SwitchToCommands;
        }

        static void Register(VoiceAction action, string displayName, string[] phrases)
        {
            ActionDisplayNames[action] = displayName;
            CommandSpec spec = new CommandSpec(action, displayName);
            for (int i = 0; i < phrases.Length; i++)
            {
                string p = phrases[i];
                if (String.IsNullOrEmpty(p)) continue;
                if (!CommandTable.ContainsKey(p))
                {
                    CommandTable.Add(p, spec);
                    CommandPhraseList.Add(p);
                }
            }
        }

        public static string[] AllCommandPhrases()
        {
            return CommandPhraseList.ToArray();
        }

        internal static string[] DictationControlPhrases()
        {
            string[] copy = new string[DictationControlList.Length];
            Array.Copy(DictationControlList, copy, DictationControlList.Length);
            return copy;
        }

        internal static string DisplayNameFor(VoiceAction action)
        {
            string name;
            if (ActionDisplayNames.TryGetValue(action, out name)) return name;
            return action.ToString();
        }

        static string CleanText(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            return text.Trim(TrimPunctuation);
        }

        public static VoiceMatch ParseCommand(string text, GameLibrary library)
        {
            if (String.IsNullOrEmpty(text)) return null;
            string clean = CleanText(text);
            if (clean.Length == 0) return null;

            CommandSpec spec;
            if (CommandTable.TryGetValue(clean, out spec))
            {
                return new VoiceMatch
                {
                    Action = spec.Action,
                    DisplayName = spec.DisplayName,
                    RawText = text,
                    GameName = null
                };
            }

            if (library != null)
            {
                GameEntry g = library.FindByVoiceText(clean);
                if (g == null)
                {
                    string strippedOuter = clean.Trim(TrimBookMarks);
                    if (strippedOuter.Length > 0 && strippedOuter.Length != clean.Length)
                        g = library.FindByVoiceText(strippedOuter);
                }
                if (g == null)
                {
                    for (int i = 0; i < LaunchPrefixes.Length; i++)
                    {
                        string prefix = LaunchPrefixes[i];
                        if (clean.StartsWith(prefix, StringComparison.Ordinal) && clean.Length > prefix.Length)
                        {
                            string candidate = clean.Substring(prefix.Length).Trim(TrimBookMarks);
                            if (candidate.Length > 0)
                            {
                                g = library.FindByVoiceText(candidate);
                                if (g != null) break;
                            }
                        }
                    }
                }
                if (g != null)
                {
                    return new VoiceMatch
                    {
                        Action = VoiceAction.LaunchGame,
                        DisplayName = "启动《" + g.Name + "》",
                        RawText = text,
                        GameName = g.Name
                    };
                }
            }

            return null;
        }

        public static VoiceAction ParseDictationControl(string text)
        {
            if (String.IsNullOrEmpty(text)) return VoiceAction.None;
            string clean = CleanText(text);
            if (clean.Length == 0) return VoiceAction.None;
            VoiceAction action;
            return DictationControlTable.TryGetValue(clean, out action) ? action : VoiceAction.None;
        }
    }

    internal sealed class VoiceEngine : IDisposable
    {
        const int InactivityTimeoutMs = 15000;
        const int ActiveAudioThreshold = 12;
        const int GracefulStopTimeoutMs = 750;
        const int AudioThrottleMs = 35;
        const int CommandFeedbackMs = 1350;
        const int LowConfidenceFeedbackMs = 1800;
        const int PostGracefulFeedbackMs = 1000;
        const int InactivityNoticeMs = 1600;
        const int ErrorDisplayMs = 2600;

        readonly Preferences prefs;
        readonly GameLibrary library;
        readonly Action<Action> dispatch;
        readonly Action<VoiceStatus> onStatus;
        readonly Action<VoiceMatch> onCommand;
        readonly Action<string> onDictatedText;
        readonly Action onTriggerWinTyping;
        readonly object sync = new object();
        readonly Stopwatch clock = Stopwatch.StartNew();

        readonly System.Threading.Timer inactivityTimer;
        readonly System.Threading.Timer gracefulTimer;
        readonly System.Threading.Timer feedbackTimer;

        SpeechRecognitionEngine engine;
        Grammar gameGrammar;
        bool active;
        bool dictationMode;
        bool stoppingGracefully;
        bool recognizedDuringGraceful;
        bool disposed;
        int sessionId;
        int inactivitySession;
        int gracefulSession;
        int feedbackSession;
        bool feedbackReturnsToListening;
        long lastAudioEmitMs;
        int lastAudioLevel;
        VoiceState currentState;
        string currentHeadline;
        string currentDetail;

        SpeechRecognitionEngine testEngine;
        Grammar testGameGrammar;
        bool testing;
        int testSessionId;
        Action<int, string, string> testCallback;
        long testLastAudioEmitMs;
        int testLastAudioLevel;
        string testStatus;
        string testLastResult;

        [ThreadStatic]
        static bool inEngineCallback;

        public VoiceEngine(
            Preferences prefs,
            GameLibrary library,
            Action<Action> dispatch,
            Action<VoiceStatus> onStatus,
            Action<VoiceMatch> onCommand,
            Action<string> onDictatedText,
            Action onTriggerWinTyping)
        {
            this.prefs = prefs != null ? prefs : new Preferences();
            this.library = library;
            this.dispatch = dispatch;
            this.onStatus = onStatus;
            this.onCommand = onCommand;
            this.onDictatedText = onDictatedText;
            this.onTriggerWinTyping = onTriggerWinTyping;
            this.currentState = VoiceState.Idle;
            this.currentHeadline = "";
            this.currentDetail = "";
            this.testStatus = "";
            this.testLastResult = "";

            inactivityTimer = new System.Threading.Timer(OnInactivityTimeout, null, Timeout.Infinite, Timeout.Infinite);
            gracefulTimer = new System.Threading.Timer(OnGracefulTimeout, null, Timeout.Infinite, Timeout.Infinite);
            feedbackTimer = new System.Threading.Timer(OnFeedbackTimeout, null, Timeout.Infinite, Timeout.Infinite);
        }

        public bool Active
        {
            get
            {
                lock (sync) { return active; }
            }
        }

        public bool IsDictationMode
        {
            get
            {
                lock (sync) { return dictationMode; }
            }
        }

        public void Start(bool startDictation)
        {
            lock (sync)
            {
                if (disposed) return;
            }

            StopTest();

            if (startDictation && prefs.VoiceDictation == (int)VoiceDictationEngine.WinTyping)
            {
                SpeechRecognitionEngine released;
                VoiceStatus idleStatus;
                int mySession;
                lock (sync)
                {
                    if (disposed) return;
                    released = ResetMainStateLocked(out mySession);
                    idleStatus = BuildIdleStatusLocked();
                }

                DispatchStatus(idleStatus, mySession);

                if (inEngineCallback && released != null)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        DisposeEngineQuietly(released);
                        TriggerWinTyping();
                    });
                }
                else
                {
                    DisposeEngineQuietly(released);
                    TriggerWinTyping();
                }
                return;
            }

            SpeechRecognitionEngine oldEngine;
            int targetSession;
            lock (sync)
            {
                if (disposed) return;
                oldEngine = ResetMainStateLocked(out targetSession);
            }
            ReleaseEngine(oldEngine);

            string errorDetail;
            SpeechRecognitionEngine newEngine = CreateEngine(startDictation, out errorDetail);
            if (newEngine == null)
            {
                EmitErrorStatus(errorDetail, targetSession);
                return;
            }

            Grammar newGameGrammar = null;
            try
            {
                CultureInfo culture = newEngine.RecognizerInfo != null ? newEngine.RecognizerInfo.Culture : null;
                if (startDictation)
                {
                    DictationGrammar dg = new DictationGrammar();
                    dg.Name = "Dictation";
                    newEngine.LoadGrammar(dg);

                    Grammar ctrlGrammar = BuildPhraseGrammar("DictationControls", VoiceCommandParser.DictationControlPhrases(), culture);
                    ctrlGrammar.Priority = 10;
                    newEngine.LoadGrammar(ctrlGrammar);
                }
                else
                {
                    Grammar cmdGrammar = BuildPhraseGrammar("Commands", VoiceCommandParser.AllCommandPhrases(), culture);
                    newEngine.LoadGrammar(cmdGrammar);
                    newGameGrammar = LoadGameGrammarSafe(newEngine, culture);
                }
            }
            catch (Exception ex)
            {
                DisposeEngineQuietly(newEngine);
                EmitErrorStatus(FriendlyError(ex), targetSession);
                return;
            }

            HookMainEvents(newEngine);

            VoiceStatus initialStatus = null;
            bool aborted = false;
            lock (sync)
            {
                if (disposed || sessionId != targetSession)
                {
                    UnhookMainEvents(newEngine);
                    aborted = true;
                }
                else
                {
                    engine = newEngine;
                    gameGrammar = newGameGrammar;
                    active = true;
                    dictationMode = startDictation;
                    stoppingGracefully = false;
                    recognizedDuringGraceful = false;
                    lastAudioEmitMs = 0;
                    lastAudioLevel = 0;
                    currentState = startDictation ? VoiceState.ListeningDictation : VoiceState.ListeningCommands;
                    currentHeadline = DefaultHeadline(startDictation);
                    currentDetail = DefaultDetail(startDictation);
                    if (!prefs.VoicePushToTalk)
                    {
                        inactivitySession = targetSession;
                        ArmTimerLocked(inactivityTimer, InactivityTimeoutMs);
                    }
                    initialStatus = BuildStatusLocked();
                }
            }
            if (aborted)
            {
                DisposeEngineQuietly(newEngine);
                return;
            }

            try
            {
                newEngine.RecognizeAsync(RecognizeMode.Multiple);
            }
            catch (Exception ex)
            {
                bool stillOwner = false;
                lock (sync)
                {
                    if (!disposed && engine == newEngine && sessionId == targetSession)
                    {
                        stillOwner = true;
                        UnhookMainEvents(newEngine);
                        engine = null;
                        gameGrammar = null;
                        active = false;
                        dictationMode = false;
                        StopTimerLocked(inactivityTimer);
                    }
                }
                if (stillOwner)
                {
                    DisposeEngineQuietly(newEngine);
                    EmitErrorStatus(FriendlyError(ex), targetSession);
                }
                return;
            }

            DispatchStatus(initialStatus, targetSession);
        }

        public void Stop(bool graceful)
        {
            if (graceful)
            {
                SpeechRecognitionEngine engToStop = null;
                VoiceStatus processingStatus = null;
                int mySession = 0;
                bool fallthroughImmediate = false;

                lock (sync)
                {
                    if (disposed) return;
                    if (!active) return;
                    if (stoppingGracefully)
                    {
                        fallthroughImmediate = true;
                    }
                    else
                    {
                        stoppingGracefully = true;
                        recognizedDuringGraceful = false;
                        StopTimerLocked(inactivityTimer);
                        StopTimerLocked(feedbackTimer);
                        gracefulSession = sessionId;
                        ArmTimerLocked(gracefulTimer, GracefulStopTimeoutMs);
                        currentState = VoiceState.Processing;
                        currentHeadline = "识别中…";
                        currentDetail = "正在完成最后一句识别…";
                        lastAudioLevel = 0;
                        engToStop = engine;
                        mySession = sessionId;
                        processingStatus = BuildStatusLocked();
                    }
                }

                if (!fallthroughImmediate)
                {
                    DispatchStatus(processingStatus, mySession);
                    if (engToStop != null)
                    {
                        try
                        {
                            engToStop.RecognizeAsyncStop();
                            return;
                        }
                        catch
                        {
                            // Fall through to immediate cancellation if engine cannot stop gracefully.
                        }
                    }
                    else
                    {
                        // No engine attached; fall through to clean idle state.
                    }
                }
            }

            SpeechRecognitionEngine oldEngine;
            VoiceStatus idleStatus;
            int newSession;
            lock (sync)
            {
                if (disposed) return;
                oldEngine = ResetMainStateLocked(out newSession);
                idleStatus = BuildIdleStatusLocked();
            }

            ReleaseEngine(oldEngine);
            DispatchStatus(idleStatus, newSession);
        }

        public void ToggleMode()
        {
            bool currentlyDictation;
            lock (sync)
            {
                if (disposed || !active) return;
                currentlyDictation = dictationMode;
            }
            Start(!currentlyDictation);
        }

        public void ReloadGameGrammar()
        {
            SpeechRecognitionEngine mainEng = null;
            Grammar oldMainGame = null;
            CultureInfo mainCulture = null;
            int mainSession = 0;

            SpeechRecognitionEngine tstEng = null;
            Grammar oldTestGame = null;
            CultureInfo testCulture = null;
            int tstSession = 0;

            lock (sync)
            {
                if (disposed) return;
                if (active && !dictationMode && !stoppingGracefully && engine != null)
                {
                    mainEng = engine;
                    oldMainGame = gameGrammar;
                    mainCulture = engine.RecognizerInfo != null ? engine.RecognizerInfo.Culture : null;
                    mainSession = sessionId;
                }
                if (testing && testEngine != null)
                {
                    tstEng = testEngine;
                    oldTestGame = testGameGrammar;
                    testCulture = testEngine.RecognizerInfo != null ? testEngine.RecognizerInfo.Culture : null;
                    tstSession = testSessionId;
                }
            }

            if (mainEng != null)
            {
                bool needRestart = false;
                Grammar replacement = null;
                try
                {
                    if (oldMainGame != null)
                    {
                        try { mainEng.UnloadGrammar(oldMainGame); }
                        catch { }
                    }
                    replacement = LoadGameGrammarSafe(mainEng, mainCulture);
                }
                catch
                {
                    needRestart = true;
                }

                bool shouldRestartNow = false;
                lock (sync)
                {
                    if (!disposed && engine == mainEng && sessionId == mainSession && active && !dictationMode && !stoppingGracefully)
                    {
                        if (needRestart) shouldRestartNow = true;
                        else gameGrammar = replacement;
                    }
                }
                if (shouldRestartNow) Start(false);
            }

            if (tstEng != null)
            {
                Grammar replacement = null;
                try
                {
                    if (oldTestGame != null)
                    {
                        try { tstEng.UnloadGrammar(oldTestGame); }
                        catch { }
                    }
                    replacement = LoadGameGrammarSafe(tstEng, testCulture);
                }
                catch { }

                lock (sync)
                {
                    if (!disposed && testEngine == tstEng && testSessionId == tstSession && testing)
                        testGameGrammar = replacement;
                }
            }
        }

        public void StartTest(Action<int, string, string> onTestEvent)
        {
            lock (sync)
            {
                if (disposed) return;
            }

            Stop(false);
            StopTest();

            int myTestSession;
            lock (sync)
            {
                if (disposed) return;
                testSessionId++;
                myTestSession = testSessionId;
                testing = true;
                testCallback = onTestEvent;
                testLastAudioEmitMs = 0;
                testLastAudioLevel = 0;
                testStatus = "正在初始化麦克风…";
                testLastResult = "";
            }

            string errorDetail;
            SpeechRecognitionEngine eng = CreateEngine(false, out errorDetail);
            if (eng == null)
            {
                lock (sync)
                {
                    if (testSessionId == myTestSession) testing = false;
                }
                DispatchTestEvent(myTestSession, onTestEvent, 0, "麦克风不可用：" + errorDetail, "", true);
                return;
            }

            Grammar loadedGameGrammar = null;
            try
            {
                CultureInfo culture = eng.RecognizerInfo != null ? eng.RecognizerInfo.Culture : null;
                Grammar cmdGrammar = BuildPhraseGrammar("TestCommands", VoiceCommandParser.AllCommandPhrases(), culture);
                eng.LoadGrammar(cmdGrammar);
                loadedGameGrammar = LoadGameGrammarSafe(eng, culture);
            }
            catch (Exception ex)
            {
                DisposeEngineQuietly(eng);
                lock (sync)
                {
                    if (testSessionId == myTestSession) testing = false;
                }
                DispatchTestEvent(myTestSession, onTestEvent, 0, "测试启动失败：" + FriendlyError(ex), "", true);
                return;
            }

            HookTestEvents(eng);

            string readyMsg = "正在聆听… 试着说「音量增大」「显示桌面」或游戏名";
            bool aborted = false;
            lock (sync)
            {
                if (disposed || testSessionId != myTestSession || !testing)
                {
                    UnhookTestEvents(eng);
                    aborted = true;
                }
                else
                {
                    testEngine = eng;
                    testGameGrammar = loadedGameGrammar;
                    testStatus = readyMsg;
                }
            }
            if (aborted)
            {
                DisposeEngineQuietly(eng);
                return;
            }

            try
            {
                eng.RecognizeAsync(RecognizeMode.Multiple);
            }
            catch (Exception ex)
            {
                bool stillOwner = false;
                lock (sync)
                {
                    if (!disposed && testEngine == eng && testSessionId == myTestSession)
                    {
                        stillOwner = true;
                        UnhookTestEvents(eng);
                        testEngine = null;
                        testGameGrammar = null;
                        testing = false;
                    }
                }
                if (stillOwner)
                {
                    DisposeEngineQuietly(eng);
                    DispatchTestEvent(myTestSession, onTestEvent, 0, "麦克风不可用：" + FriendlyError(ex), "", true);
                }
                return;
            }

            DispatchTestEvent(myTestSession, onTestEvent, 0, readyMsg, "", false);
        }

        public void StopTest()
        {
            SpeechRecognitionEngine oldTest;
            lock (sync)
            {
                testSessionId++;
                testing = false;
                testCallback = null;
                testLastAudioLevel = 0;
                testStatus = "";
                testLastResult = "";
                oldTest = DetachTestEngineLocked();
            }
            ReleaseEngine(oldTest);
        }

        public void Dispose()
        {
            SpeechRecognitionEngine oldMain;
            SpeechRecognitionEngine oldTest;
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                sessionId++;
                testSessionId++;
                active = false;
                dictationMode = false;
                stoppingGracefully = false;
                recognizedDuringGraceful = false;
                testing = false;
                testCallback = null;
                currentState = VoiceState.Idle;
                StopTimerLocked(inactivityTimer);
                StopTimerLocked(gracefulTimer);
                StopTimerLocked(feedbackTimer);
                oldMain = DetachMainEngineLocked();
                oldTest = DetachTestEngineLocked();
            }

            DisposeTimerQuietly(inactivityTimer);
            DisposeTimerQuietly(gracefulTimer);
            DisposeTimerQuietly(feedbackTimer);
            ReleaseEngine(oldMain);
            ReleaseEngine(oldTest);
        }

        SpeechRecognitionEngine ResetMainStateLocked(out int newSession)
        {
            sessionId++;
            newSession = sessionId;
            active = false;
            dictationMode = false;
            stoppingGracefully = false;
            recognizedDuringGraceful = false;
            StopTimerLocked(inactivityTimer);
            StopTimerLocked(gracefulTimer);
            StopTimerLocked(feedbackTimer);
            currentState = VoiceState.Idle;
            currentHeadline = "";
            currentDetail = "";
            lastAudioLevel = 0;
            return DetachMainEngineLocked();
        }

        SpeechRecognitionEngine DetachMainEngineLocked()
        {
            SpeechRecognitionEngine old = engine;
            engine = null;
            gameGrammar = null;
            if (old != null) UnhookMainEvents(old);
            return old;
        }

        SpeechRecognitionEngine DetachTestEngineLocked()
        {
            SpeechRecognitionEngine old = testEngine;
            testEngine = null;
            testGameGrammar = null;
            if (old != null) UnhookTestEvents(old);
            return old;
        }

        void HookMainEvents(SpeechRecognitionEngine eng)
        {
            eng.AudioLevelUpdated += OnAudioLevelUpdated;
            eng.SpeechHypothesized += OnSpeechHypothesized;
            eng.SpeechRecognized += OnSpeechRecognized;
            eng.SpeechRecognitionRejected += OnSpeechRecognitionRejected;
            eng.RecognizeCompleted += OnRecognizeCompleted;
        }

        void UnhookMainEvents(SpeechRecognitionEngine eng)
        {
            eng.AudioLevelUpdated -= OnAudioLevelUpdated;
            eng.SpeechHypothesized -= OnSpeechHypothesized;
            eng.SpeechRecognized -= OnSpeechRecognized;
            eng.SpeechRecognitionRejected -= OnSpeechRecognitionRejected;
            eng.RecognizeCompleted -= OnRecognizeCompleted;
        }

        void HookTestEvents(SpeechRecognitionEngine eng)
        {
            eng.AudioLevelUpdated += OnTestAudioLevelUpdated;
            eng.SpeechHypothesized += OnTestSpeechHypothesized;
            eng.SpeechRecognized += OnTestSpeechRecognized;
            eng.SpeechRecognitionRejected += OnTestSpeechRecognitionRejected;
            eng.RecognizeCompleted += OnTestRecognizeCompleted;
        }

        void UnhookTestEvents(SpeechRecognitionEngine eng)
        {
            eng.AudioLevelUpdated -= OnTestAudioLevelUpdated;
            eng.SpeechHypothesized -= OnTestSpeechHypothesized;
            eng.SpeechRecognized -= OnTestSpeechRecognized;
            eng.SpeechRecognitionRejected -= OnTestSpeechRecognitionRejected;
            eng.RecognizeCompleted -= OnTestRecognizeCompleted;
        }

        static SpeechRecognitionEngine CreateEngine(bool forDictation, out string errorDetail)
        {
            errorDetail = null;
            RecognizerInfo info;
            try
            {
                info = SelectRecognizer();
            }
            catch (Exception ex)
            {
                errorDetail = FriendlyError(ex);
                return null;
            }

            if (info == null)
            {
                errorDetail = "未检测到 Windows 语音识别引擎，请在系统设置中安装中文语音包";
                return null;
            }

            SpeechRecognitionEngine eng = null;
            try
            {
                eng = new SpeechRecognitionEngine(info);
                eng.InitialSilenceTimeout = TimeSpan.Zero;
                eng.BabbleTimeout = TimeSpan.Zero;
                eng.EndSilenceTimeout = TimeSpan.FromMilliseconds(forDictation ? 700 : 420);
                eng.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(forDictation ? 950 : 650);
                eng.SetInputToDefaultAudioDevice();
                return eng;
            }
            catch (Exception ex)
            {
                DisposeEngineQuietly(eng);
                errorDetail = FriendlyError(ex);
                return null;
            }
        }

        static RecognizerInfo SelectRecognizer()
        {
            ReadOnlyCollection<RecognizerInfo> installed = SpeechRecognitionEngine.InstalledRecognizers();
            if (installed == null || installed.Count == 0) return null;

            for (int i = 0; i < installed.Count; i++)
            {
                if (String.Equals(installed[i].Id, "MS-2052-80-DESK", StringComparison.OrdinalIgnoreCase))
                    return installed[i];
            }
            for (int i = 0; i < installed.Count; i++)
            {
                CultureInfo c = installed[i].Culture;
                if (c != null && String.Equals(c.Name, "zh-CN", StringComparison.OrdinalIgnoreCase))
                    return installed[i];
            }
            for (int i = 0; i < installed.Count; i++)
            {
                CultureInfo c = installed[i].Culture;
                if (c != null && String.Equals(c.Name, "zh-TW", StringComparison.OrdinalIgnoreCase))
                    return installed[i];
            }
            for (int i = 0; i < installed.Count; i++)
            {
                CultureInfo c = installed[i].Culture;
                if (c != null && String.Equals(c.TwoLetterISOLanguageName, "zh", StringComparison.OrdinalIgnoreCase))
                    return installed[i];
            }
            return installed[0];
        }

        static Grammar BuildPhraseGrammar(string name, string[] phrases, CultureInfo culture)
        {
            Choices choices = new Choices(phrases);
            GrammarBuilder gb = new GrammarBuilder(choices);
            if (culture != null) gb.Culture = culture;
            Grammar g = new Grammar(gb);
            g.Name = name;
            return g;
        }

        Grammar LoadGameGrammarSafe(SpeechRecognitionEngine targetEngine, CultureInfo culture)
        {
            if (library == null || targetEngine == null) return null;
            List<string> rawNames = library.AllVoiceNames();
            if (rawNames == null || rawNames.Count == 0) return null;

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] fixedPhrases = VoiceCommandParser.AllCommandPhrases();
            for (int i = 0; i < fixedPhrases.Length; i++) seen.Add(fixedPhrases[i]);

            List<string> phrases = new List<string>();
            for (int i = 0; i < rawNames.Count; i++)
            {
                string name = CleanSpeakableName(rawNames[i]);
                if (name == null) continue;
                AddUniquePhrase(phrases, seen, name);
                AddUniquePhrase(phrases, seen, "打开" + name);
                AddUniquePhrase(phrases, seen, "启动" + name);
                AddUniquePhrase(phrases, seen, "玩" + name);
            }
            if (phrases.Count == 0) return null;

            try
            {
                Grammar batch = BuildPhraseGrammar("Games", phrases.ToArray(), culture);
                targetEngine.LoadGrammar(batch);
                return batch;
            }
            catch
            {
                // One malformed or unsupported title must not break the rest of the game library.
            }

            List<string> valid = new List<string>();
            for (int i = 0; i < phrases.Count; i++)
            {
                string phrase = phrases[i];
                try
                {
                    Grammar probe = BuildPhraseGrammar("GameProbe", new string[] { phrase }, culture);
                    targetEngine.LoadGrammar(probe);
                    targetEngine.UnloadGrammar(probe);
                    valid.Add(phrase);
                }
                catch { }
            }
            if (valid.Count == 0) return null;

            try
            {
                Grammar fallback = BuildPhraseGrammar("Games", valid.ToArray(), culture);
                targetEngine.LoadGrammar(fallback);
                return fallback;
            }
            catch
            {
                return null;
            }
        }

        static void AddUniquePhrase(List<string> phrases, HashSet<string> seen, string phrase)
        {
            if (String.IsNullOrEmpty(phrase)) return;
            if (seen.Add(phrase)) phrases.Add(phrase);
        }

        static string CleanSpeakableName(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return null;
            string t = raw.Trim();
            if (t.Length == 0 || t.Length > 40) return null;
            bool hasAlnum = false;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (char.IsControl(c)) return null;
                if (char.IsLetterOrDigit(c)) hasAlnum = true;
            }
            return hasAlnum ? t : null;
        }

        void OnAudioLevelUpdated(object sender, AudioLevelUpdatedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                int level = Math.Max(0, Math.Min(100, e.AudioLevel));
                VoiceStatus status = null;
                int mySession = 0;
                lock (sync)
                {
                    if (disposed || sender != engine || !active || stoppingGracefully) return;
                    if (level > ActiveAudioThreshold && !prefs.VoicePushToTalk)
                    {
                        inactivitySession = sessionId;
                        ArmTimerLocked(inactivityTimer, InactivityTimeoutMs);
                    }
                    long now = clock.ElapsedMilliseconds;
                    if (now - lastAudioEmitMs < AudioThrottleMs) return;
                    lastAudioEmitMs = now;
                    lastAudioLevel = level;
                    mySession = sessionId;
                    status = BuildStatusLocked();
                }
                DispatchStatus(status, mySession);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnSpeechHypothesized(object sender, SpeechHypothesizedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                if (e == null || e.Result == null || String.IsNullOrEmpty(e.Result.Text)) return;
                string text = e.Result.Text.Trim();
                if (text.Length == 0) return;

                VoiceStatus status = null;
                int mySession = 0;
                lock (sync)
                {
                    if (disposed || sender != engine || !active || stoppingGracefully) return;
                    mySession = sessionId;
                    if (!prefs.VoicePushToTalk)
                    {
                        inactivitySession = mySession;
                        ArmTimerLocked(inactivityTimer, InactivityTimeoutMs);
                    }
                    StopTimerLocked(feedbackTimer);
                    currentState = dictationMode ? VoiceState.ListeningDictation : VoiceState.ListeningCommands;
                    currentHeadline = DefaultHeadline(dictationMode);
                    currentDetail = "「" + text + "…」";
                    status = BuildStatusLocked();
                }
                DispatchStatus(status, mySession);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnSpeechRecognized(object sender, SpeechRecognizedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                if (e == null || e.Result == null || String.IsNullOrEmpty(e.Result.Text)) return;
                string trimmed = e.Result.Text.Trim();
                if (trimmed.Length == 0) return;

                float confidence = e.Result.Confidence;
                int mySession = 0;
                VoiceStatus feedbackStatus = null;
                VoiceMatch matchedCommand = null;
                string dictatedOut = null;

                lock (sync)
                {
                    if (disposed || sender != engine || !active) return;
                    mySession = sessionId;
                    if (!stoppingGracefully && !prefs.VoicePushToTalk)
                    {
                        inactivitySession = mySession;
                        ArmTimerLocked(inactivityTimer, InactivityTimeoutMs);
                    }

                    if (!dictationMode)
                    {
                        float threshold = prefs.VoiceSensitivity / 100.0f;
                        if (confidence < threshold)
                        {
                            if (stoppingGracefully) recognizedDuringGraceful = true;
                            SetFeedbackLocked("未听清", "未听清「" + trimmed + "」，请重试", mySession, LowConfidenceFeedbackMs, !stoppingGracefully);
                            feedbackStatus = BuildStatusLocked();
                        }
                        else
                        {
                            VoiceMatch match = VoiceCommandParser.ParseCommand(trimmed, library);
                            if (match == null)
                            {
                                if (stoppingGracefully) recognizedDuringGraceful = true;
                                SetFeedbackLocked("未听清", "未听清「" + trimmed + "」，请重试", mySession, LowConfidenceFeedbackMs, !stoppingGracefully);
                                feedbackStatus = BuildStatusLocked();
                            }
                            else
                            {
                                if (stoppingGracefully) recognizedDuringGraceful = true;
                                matchedCommand = match;
                                SetFeedbackLocked("✓ " + match.DisplayName, "「" + trimmed + "」", mySession, CommandFeedbackMs, !stoppingGracefully);
                                feedbackStatus = BuildStatusLocked();
                            }
                        }
                    }
                    else
                    {
                        float threshold = Math.Max(0.32f, (prefs.VoiceSensitivity - 20) / 100.0f);
                        if (confidence < threshold)
                        {
                            if (stoppingGracefully) recognizedDuringGraceful = true;
                            SetFeedbackLocked("未听清", "未听清「" + trimmed + "」，请重试", mySession, LowConfidenceFeedbackMs, !stoppingGracefully);
                            feedbackStatus = BuildStatusLocked();
                        }
                        else
                        {
                            VoiceAction ctrl = VoiceCommandParser.ParseDictationControl(trimmed);
                            if (ctrl != VoiceAction.None)
                            {
                                if (stoppingGracefully) recognizedDuringGraceful = true;
                                matchedCommand = new VoiceMatch
                                {
                                    Action = ctrl,
                                    DisplayName = VoiceCommandParser.DisplayNameFor(ctrl),
                                    RawText = trimmed,
                                    GameName = null
                                };
                                SetFeedbackLocked("✓ " + matchedCommand.DisplayName, "「" + trimmed + "」", mySession, CommandFeedbackMs, !stoppingGracefully);
                                feedbackStatus = BuildStatusLocked();
                            }
                            else
                            {
                                if (stoppingGracefully) recognizedDuringGraceful = true;
                                dictatedOut = trimmed;
                                SetFeedbackLocked("离线听写", "✦ 已输入：" + trimmed, mySession, CommandFeedbackMs, !stoppingGracefully);
                                feedbackStatus = BuildStatusLocked();
                            }
                        }
                    }
                }

                if (feedbackStatus != null) DispatchStatus(feedbackStatus, mySession);
                if (matchedCommand != null) DispatchCommand(matchedCommand, mySession);
                else if (dictatedOut != null) DispatchDictatedText(dictatedOut, mySession);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnSpeechRecognitionRejected(object sender, SpeechRecognitionRejectedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                if (e == null || e.Result == null || String.IsNullOrEmpty(e.Result.Text)) return;
                string text = e.Result.Text.Trim();
                if (text.Length == 0) return;

                VoiceStatus status = null;
                int mySession = 0;
                lock (sync)
                {
                    if (disposed || sender != engine || !active) return;
                    mySession = sessionId;
                    if (!stoppingGracefully && !prefs.VoicePushToTalk)
                    {
                        inactivitySession = mySession;
                        ArmTimerLocked(inactivityTimer, InactivityTimeoutMs);
                    }
                    if (stoppingGracefully) recognizedDuringGraceful = true;
                    SetFeedbackLocked("未听清", "未听清「" + text + "」，请重试", mySession, LowConfidenceFeedbackMs, !stoppingGracefully);
                    status = BuildStatusLocked();
                }
                DispatchStatus(status, mySession);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnRecognizeCompleted(object sender, RecognizeCompletedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                SpeechRecognitionEngine oldEngine = null;
                VoiceStatus statusToEmit = null;
                int emitSession = 0;

                lock (sync)
                {
                    if (disposed || sender != engine) return;
                    bool wasGraceful = stoppingGracefully;
                    bool hadGracefulRecognition = recognizedDuringGraceful;
                    int mySession = sessionId;

                    StopTimerLocked(inactivityTimer);
                    StopTimerLocked(gracefulTimer);
                    oldEngine = DetachMainEngineLocked();
                    active = false;
                    dictationMode = false;
                    stoppingGracefully = false;
                    recognizedDuringGraceful = false;
                    lastAudioLevel = 0;

                    if (wasGraceful)
                    {
                        if (hadGracefulRecognition)
                        {
                            feedbackSession = mySession;
                            feedbackReturnsToListening = false;
                            ArmTimerLocked(feedbackTimer, PostGracefulFeedbackMs);
                        }
                        else
                        {
                            sessionId++;
                            emitSession = sessionId;
                            currentState = VoiceState.Idle;
                            currentHeadline = "";
                            currentDetail = "";
                            statusToEmit = BuildIdleStatusLocked();
                        }
                    }
                    else if (e != null && e.Error != null)
                    {
                        sessionId++;
                        emitSession = sessionId;
                        currentState = VoiceState.Error;
                        currentHeadline = "麦克风不可用";
                        currentDetail = FriendlyError(e.Error);
                        feedbackSession = emitSession;
                        feedbackReturnsToListening = false;
                        ArmTimerLocked(feedbackTimer, ErrorDisplayMs);
                        statusToEmit = BuildStatusLocked();
                    }
                    else if (e == null || !e.Cancelled)
                    {
                        sessionId++;
                        emitSession = sessionId;
                        currentState = VoiceState.Idle;
                        currentHeadline = "";
                        currentDetail = "";
                        statusToEmit = BuildIdleStatusLocked();
                    }
                }

                if (oldEngine != null) ReleaseEngineOnThreadPool(oldEngine);
                if (statusToEmit != null) DispatchStatus(statusToEmit, emitSession);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnInactivityTimeout(object state)
        {
            SpeechRecognitionEngine oldEngine = null;
            VoiceStatus noticeStatus = null;
            int mySession = 0;

            lock (sync)
            {
                if (disposed || !active || stoppingGracefully || prefs.VoicePushToTalk || inactivitySession != sessionId)
                    return;

                bool wasDictation = dictationMode;
                sessionId++;
                mySession = sessionId;
                active = false;
                dictationMode = false;
                stoppingGracefully = false;
                recognizedDuringGraceful = false;
                StopTimerLocked(inactivityTimer);
                StopTimerLocked(gracefulTimer);
                oldEngine = DetachMainEngineLocked();
                lastAudioLevel = 0;
                currentState = VoiceState.Feedback;
                currentHeadline = "语音已自动关闭";
                currentDetail = "15 秒无语音输入，已停止收音";
                feedbackSession = mySession;
                feedbackReturnsToListening = false;
                ArmTimerLocked(feedbackTimer, InactivityNoticeMs);

                noticeStatus = BuildStatusLocked();
                noticeStatus.Dictation = wasDictation;
                noticeStatus.Hint = "";
            }

            ReleaseEngine(oldEngine);
            DispatchStatus(noticeStatus, mySession);
        }

        void OnGracefulTimeout(object state)
        {
            SpeechRecognitionEngine oldEngine = null;
            VoiceStatus idleStatus = null;
            int newSession = 0;

            lock (sync)
            {
                if (disposed || !active || !stoppingGracefully || gracefulSession != sessionId)
                    return;
                oldEngine = ResetMainStateLocked(out newSession);
                idleStatus = BuildIdleStatusLocked();
            }

            ReleaseEngine(oldEngine);
            DispatchStatus(idleStatus, newSession);
        }

        void OnFeedbackTimeout(object state)
        {
            VoiceStatus nextStatus = null;
            int emitSession = 0;

            lock (sync)
            {
                if (disposed || feedbackSession != sessionId) return;
                if (active && !stoppingGracefully && feedbackReturnsToListening)
                {
                    emitSession = sessionId;
                    currentState = dictationMode ? VoiceState.ListeningDictation : VoiceState.ListeningCommands;
                    currentHeadline = DefaultHeadline(dictationMode);
                    currentDetail = DefaultDetail(dictationMode);
                    nextStatus = BuildStatusLocked();
                }
                else if (!active)
                {
                    sessionId++;
                    emitSession = sessionId;
                    currentState = VoiceState.Idle;
                    currentHeadline = "";
                    currentDetail = "";
                    lastAudioLevel = 0;
                    nextStatus = BuildIdleStatusLocked();
                }
            }

            if (nextStatus != null) DispatchStatus(nextStatus, emitSession);
        }

        void OnTestAudioLevelUpdated(object sender, AudioLevelUpdatedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                int level = Math.Max(0, Math.Min(100, e.AudioLevel));
                Action<int, string, string> cb = null;
                int myTestSession = 0;
                string statusText = null;
                string resultText = null;

                lock (sync)
                {
                    if (disposed || sender != testEngine || !testing) return;
                    long now = clock.ElapsedMilliseconds;
                    if (now - testLastAudioEmitMs < AudioThrottleMs) return;
                    testLastAudioEmitMs = now;
                    testLastAudioLevel = level;
                    myTestSession = testSessionId;
                    cb = testCallback;
                    statusText = testStatus;
                    resultText = testLastResult;
                }

                DispatchTestEvent(myTestSession, cb, level, statusText, resultText, false);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnTestSpeechHypothesized(object sender, SpeechHypothesizedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                if (e == null || e.Result == null || String.IsNullOrEmpty(e.Result.Text)) return;
                string text = e.Result.Text.Trim();
                if (text.Length == 0) return;

                Action<int, string, string> cb = null;
                int myTestSession = 0;
                int level = 0;
                string statusText = "听写预览：「" + text + "…」";
                string resultText = null;

                lock (sync)
                {
                    if (disposed || sender != testEngine || !testing) return;
                    testStatus = statusText;
                    myTestSession = testSessionId;
                    cb = testCallback;
                    level = testLastAudioLevel;
                    resultText = testLastResult;
                }

                DispatchTestEvent(myTestSession, cb, level, statusText, resultText, false);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnTestSpeechRecognized(object sender, SpeechRecognizedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                if (e == null || e.Result == null || String.IsNullOrEmpty(e.Result.Text)) return;
                string text = e.Result.Text.Trim();
                if (text.Length == 0) return;

                int pct = (int)Math.Round(e.Result.Confidence * 100.0);
                float threshold = prefs.VoiceSensitivity / 100.0f;
                VoiceMatch match = VoiceCommandParser.ParseCommand(text, library);

                string statusText;
                string resultText;
                if (match != null && e.Result.Confidence >= threshold)
                {
                    statusText = "识别通过（已达灵敏度 " + prefs.VoiceSensitivity + "% 阈值）";
                    resultText = "✓ 「" + text + "」→ " + match.DisplayName + "（置信度 " + pct + "%）";
                }
                else if (match != null)
                {
                    statusText = "置信度偏低（低于当前阈值 " + prefs.VoiceSensitivity + "%，可适当调低）";
                    resultText = "○ 「" + text + "」→ " + match.DisplayName + "（置信度 " + pct + "%）";
                }
                else
                {
                    statusText = "未匹配到指令或游戏";
                    resultText = "「" + text + "」（置信度 " + pct + "%）";
                }

                Action<int, string, string> cb = null;
                int myTestSession = 0;
                int level = 0;

                lock (sync)
                {
                    if (disposed || sender != testEngine || !testing) return;
                    testStatus = statusText;
                    testLastResult = resultText;
                    myTestSession = testSessionId;
                    cb = testCallback;
                    level = testLastAudioLevel;
                }

                DispatchTestEvent(myTestSession, cb, level, statusText, resultText, false);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnTestSpeechRecognitionRejected(object sender, SpeechRecognitionRejectedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                string raw = (e != null && e.Result != null && !String.IsNullOrEmpty(e.Result.Text)) ? e.Result.Text.Trim() : "";
                string statusText = raw.Length > 0 ? "未听清「" + raw + "」，请靠近麦克风重试" : "未听清，请重试";

                Action<int, string, string> cb = null;
                int myTestSession = 0;
                int level = 0;
                string resultText = null;

                lock (sync)
                {
                    if (disposed || sender != testEngine || !testing) return;
                    testStatus = statusText;
                    myTestSession = testSessionId;
                    cb = testCallback;
                    level = testLastAudioLevel;
                    resultText = testLastResult;
                }

                DispatchTestEvent(myTestSession, cb, level, statusText, resultText, false);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void OnTestRecognizeCompleted(object sender, RecognizeCompletedEventArgs e)
        {
            bool prev = inEngineCallback;
            inEngineCallback = true;
            try
            {
                SpeechRecognitionEngine oldTest = null;
                Action<int, string, string> cb = null;
                int myTestSession = 0;
                string errorStatus = null;
                string lastRes = null;

                lock (sync)
                {
                    if (disposed || sender != testEngine) return;
                    oldTest = DetachTestEngineLocked();
                    testing = false;
                    myTestSession = testSessionId;
                    cb = testCallback;
                    lastRes = testLastResult;
                    if (e != null && e.Error != null)
                        errorStatus = "测试中断：" + FriendlyError(e.Error);
                }

                if (oldTest != null) ReleaseEngineOnThreadPool(oldTest);
                if (errorStatus != null) DispatchTestEvent(myTestSession, cb, 0, errorStatus, lastRes, true);
            }
            finally
            {
                inEngineCallback = prev;
            }
        }

        void SetFeedbackLocked(string headline, string detail, int mySession, int durationMs, bool returnToListening)
        {
            currentState = VoiceState.Feedback;
            currentHeadline = headline;
            currentDetail = detail;
            feedbackSession = mySession;
            feedbackReturnsToListening = returnToListening;
            ArmTimerLocked(feedbackTimer, durationMs);
        }

        void EmitErrorStatus(string detail, int expectedSession)
        {
            VoiceStatus status = null;
            int emitSession = 0;
            lock (sync)
            {
                if (disposed || sessionId != expectedSession) return;
                sessionId++;
                emitSession = sessionId;
                active = false;
                dictationMode = false;
                stoppingGracefully = false;
                recognizedDuringGraceful = false;
                lastAudioLevel = 0;
                currentState = VoiceState.Error;
                currentHeadline = "麦克风不可用";
                currentDetail = String.IsNullOrEmpty(detail) ? "无法打开默认麦克风" : detail;
                feedbackSession = emitSession;
                feedbackReturnsToListening = false;
                ArmTimerLocked(feedbackTimer, ErrorDisplayMs);
                status = BuildStatusLocked();
            }
            DispatchStatus(status, emitSession);
        }

        VoiceStatus BuildStatusLocked()
        {
            VoiceStatus s = new VoiceStatus();
            s.State = currentState;
            s.Dictation = dictationMode;
            s.AudioLevel = lastAudioLevel;
            s.Headline = currentHeadline != null ? currentHeadline : "";
            s.Detail = currentDetail != null ? currentDetail : "";
            s.Hint = BuildHintLocked();
            s.PushToTalk = prefs.VoicePushToTalk;
            s.KeyLabel = prefs.VoiceKeyLabel;
            return s;
        }

        VoiceStatus BuildIdleStatusLocked()
        {
            VoiceStatus s = new VoiceStatus();
            s.State = VoiceState.Idle;
            s.Dictation = false;
            s.AudioLevel = 0;
            s.Headline = "";
            s.Detail = "";
            s.Hint = "";
            s.PushToTalk = prefs.VoicePushToTalk;
            s.KeyLabel = prefs.VoiceKeyLabel;
            return s;
        }

        string BuildHintLocked()
        {
            if (!active || currentState == VoiceState.Idle || currentState == VoiceState.Error) return "";
            if (stoppingGracefully || currentState == VoiceState.Processing) return "松开后等待识别完成…";
            string toggleTarget = dictationMode ? "切换指令" : "切换打字";
            if (prefs.VoicePushToTalk)
                return "松开 " + prefs.VoiceKeyLabel + " 结束  ·  X " + toggleTarget + "  ·  B 取消";
            if (prefs.VoiceButton != Button.None)
                return "X " + toggleTarget + "  ·  B 或 " + prefs.VoiceKeyLabel + " 结束";
            return "X " + toggleTarget + "  ·  B 结束";
        }

        static string DefaultHeadline(bool isDictation)
        {
            return isDictation ? "离线听写 · 聆听中" : "语音指令 · 聆听中";
        }

        static string DefaultDetail(bool isDictation)
        {
            return isDictation
                ? "请说话输入文字（说「回车」「退格」「停止打字」控制）"
                : "请说出指令或游戏名（如「显示桌面」「音量增大」）";
        }

        void RunOnUi(Action action)
        {
            if (action == null) return;
            if (dispatch != null)
            {
                try { dispatch(action); }
                catch { }
            }
            else
            {
                try { action(); }
                catch { }
            }
        }

        void TriggerWinTyping()
        {
            RunOnUi(delegate
            {
                lock (sync) { if (disposed) return; }
                if (onTriggerWinTyping != null) onTriggerWinTyping();
            });
        }

        void DispatchStatus(VoiceStatus status, int expectedSession)
        {
            if (status == null || onStatus == null) return;
            RunOnUi(delegate
            {
                lock (sync)
                {
                    if (disposed || sessionId != expectedSession) return;
                }
                onStatus(status);
            });
        }

        void DispatchCommand(VoiceMatch match, int expectedSession)
        {
            if (match == null) return;
            RunOnUi(delegate
            {
                int beforeSession;
                bool wasDictation;
                lock (sync)
                {
                    if (disposed || sessionId != expectedSession) return;
                    beforeSession = sessionId;
                    wasDictation = dictationMode;
                }

                if (onCommand != null) onCommand(match);

                bool stillSameSession;
                lock (sync)
                {
                    stillSameSession = !disposed && sessionId == beforeSession;
                }

                if (stillSameSession)
                {
                    if (match.Action == VoiceAction.StopVoice) Stop(false);
                    else if (match.Action == VoiceAction.StartDictation && !wasDictation) Start(true);
                    else if (match.Action == VoiceAction.SwitchToCommands && wasDictation) Start(false);
                }
            });
        }

        void DispatchDictatedText(string text, int expectedSession)
        {
            if (String.IsNullOrEmpty(text) || onDictatedText == null) return;
            RunOnUi(delegate
            {
                lock (sync)
                {
                    if (disposed || sessionId != expectedSession) return;
                }
                onDictatedText(text);
            });
        }

        void DispatchTestEvent(int expectedTestSession, Action<int, string, string> cb, int level, string statusText, string resultText, bool allowWhenStopped)
        {
            if (cb == null) return;
            string s = statusText != null ? statusText : "";
            string r = resultText != null ? resultText : "";
            RunOnUi(delegate
            {
                lock (sync)
                {
                    if (disposed || testSessionId != expectedTestSession) return;
                    if (!allowWhenStopped && !testing) return;
                }
                cb(level, s, r);
            });
        }

        static void ArmTimerLocked(System.Threading.Timer timer, int dueMs)
        {
            if (timer == null) return;
            try { timer.Change(dueMs, Timeout.Infinite); }
            catch (ObjectDisposedException) { }
        }

        static void StopTimerLocked(System.Threading.Timer timer)
        {
            if (timer == null) return;
            try { timer.Change(Timeout.Infinite, Timeout.Infinite); }
            catch (ObjectDisposedException) { }
        }

        static void DisposeTimerQuietly(System.Threading.Timer timer)
        {
            if (timer == null) return;
            try { timer.Dispose(); }
            catch { }
        }

        static void ReleaseEngine(SpeechRecognitionEngine eng)
        {
            if (eng == null) return;
            if (inEngineCallback) ReleaseEngineOnThreadPool(eng);
            else DisposeEngineQuietly(eng);
        }

        static void ReleaseEngineOnThreadPool(SpeechRecognitionEngine eng)
        {
            if (eng == null) return;
            try { eng.RecognizeAsyncCancel(); }
            catch { }
            ThreadPool.QueueUserWorkItem(delegate { DisposeEngineQuietly(eng); });
        }

        static void DisposeEngineQuietly(SpeechRecognitionEngine eng)
        {
            if (eng == null) return;
            try { eng.RecognizeAsyncCancel(); }
            catch { }
            try { eng.SetInputToNull(); }
            catch { }
            try { eng.Dispose(); }
            catch { }
        }

        static string FriendlyError(Exception ex)
        {
            if (ex == null) return "未检测到可用的麦克风设备，请检查系统录音设置";
            string msg = ex.Message != null ? ex.Message : "";
            COMException com = ex as COMException;
            if (com != null)
            {
                uint hr = unchecked((uint)com.ErrorCode);
                if (hr == 0x80045005u) return "麦克风正被其他程序独占，请关闭后重试";
                if (hr == 0x80045039u || hr == 0x8004503Au) return "未检测到可用的麦克风设备，请检查系统录音设置与权限";
            }
            string lower = msg.ToLowerInvariant();
            if (lower.Contains("audio") || lower.Contains("device") || lower.Contains("microphone") ||
                lower.Contains("wave") || lower.Contains("driver") || lower.Contains("音频") || lower.Contains("麦克风"))
                return "未检测到可用的麦克风设备，请检查系统录音设置与权限";
            if (lower.Contains("recognizer") || lower.Contains("language") || lower.Contains("culture") || lower.Contains("识别"))
                return "系统语音识别引擎不可用，请检查 Windows 中文语音包";
            if (msg.Length > 72) msg = msg.Substring(0, 72) + "…";
            return msg.Length > 0 ? msg : "无法启动麦克风，请检查录音设备与隐私权限";
        }
    }
}
