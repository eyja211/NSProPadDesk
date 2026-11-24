using System;

namespace PadDesk
{
    // SDL button positions. Face names here follow the lettering on a Switch Pro.
    [Flags]
    internal enum Button
    {
        None = 0,
        B = 1,
        A = 2,
        Y = 4,
        X = 8,
        Minus = 16,
        Plus = 64,
        L = 1 << 9,
        R = 1 << 10,
        Up = 1 << 11, Down = 1 << 12, Left = 1 << 13, Right = 1 << 14,
        Capture = 1 << 15, ZL = 1 << 24, ZR = 1 << 25
    }

    internal struct Pad
    {
        public Button Keys;
        public double X, Y, Scroll;
        public bool Has(Button key) { return (Keys & key) == key; }
    }

    internal enum Page { Closed, Menu, Library, Volume, Power }

    internal enum ActionKey
    {
        Up, Down, Left, Right, Enter, Escape,
        VolumeUp, VolumeDown, VolumeMute,
        MediaPlayPause, MediaNext, MediaPrev,
        PageUp, PageDown, Backspace, F5
    }

    internal enum ReturnResult { Pending, Done, Missing }

    internal interface IDesktop
    {
        void EnterDesktop();
        ReturnResult BeginReturn();
        ReturnResult CheckReturn();
        void ChooseWindow();
        void ShowDesktop();
        void Keyboard();
        void Shutdown();
        void Mode(bool desktop);
        void Overlay(Page page, int selection, int progress);
        void Release();
        void MouseButton(bool left, bool down);
        void Move(int x, int y);
        void Scroll(int notches);
        void DoubleClick();
        void Key(ActionKey key);
        void VoiceStart(bool dictationMode);
        void VoiceStop();
        void VoiceToggleMode();
        bool VoiceActive { get; }
        int LibraryCount { get; }
        bool LaunchLibraryGame(int index, out bool switchToGameMode);
        void OpenLibrarySettings();
    }

    internal sealed class Controller
    {
        public const int MenuCount = 7;
        readonly IDesktop host;
        readonly Preferences prefs;
        public bool Desktop { get; private set; }
        public Page Page { get; private set; }
        public int Selection { get; private set; }
        bool armed, consumed, plusReady, chordUsed, returning, confirmReady, pttHolding;
        long neutralSince = -1, gestureSince = -1, confirmSince = -1, last = -1, repeatAt;
        int shownProgress;
        Button previous, repeat;
        double remainderX, remainderY, remainderScroll;

        public Controller(IDesktop host, Preferences prefs) { this.host = host; this.prefs = prefs; }

        public void Reset()
        {
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            Desktop = false;
            returning = false;
            SetPage(Page.Closed);
            RequireNeutral();
            last = -1;
            host.Mode(false);
        }

        public void SettingsChanged()
        {
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            SetPage(Page.Closed);
            RequireNeutral();
        }

        public void OpenPowerConfirm()
        {
            if (!Desktop || returning) return;
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            SetPage(Page.Power);
            RequireNeutral();
        }

        public void OpenMenu()
        {
            if (!Desktop || returning) return;
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            SetPage(Page.Menu);
            RequireNeutral();
        }

        public void OpenLibrary()
        {
            if (!Desktop || returning) return;
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            SetPage(Page.Library);
            RequireNeutral();
        }

        public void RequestReturnToGame()
        {
            if (!Desktop || returning) return;
            Toggle();
        }

        public void SwitchToGameMode()
        {
            if (!Desktop) return;
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            SetPage(Page.Closed);
            returning = false;
            Desktop = false;
            host.Mode(false);
            RequireNeutral();
        }

        void RequireNeutral()
        {
            armed = false;
            neutralSince = gestureSince = confirmSince = -1;
            previous = repeat = Button.None;
            consumed = plusReady = chordUsed = pttHolding = false;
            remainderX = remainderY = remainderScroll = 0;
        }

        void SetPage(Page page)
        {
            Page = page;
            Selection = 0;
            repeat = Button.None;
            confirmSince = -1;
            confirmReady = false;
            shownProgress = 0;
            host.Overlay(page, Selection, 0);
        }

        void CompleteReturn(ReturnResult result)
        {
            returning = result == ReturnResult.Pending;
            if (returning) return;
            Desktop = result == ReturnResult.Missing;
            host.Mode(Desktop);
            if (Desktop) host.ChooseWindow();
            RequireNeutral();
        }

        void Toggle()
        {
            pttHolding = false;
            host.VoiceStop();
            host.Release();
            SetPage(Page.Closed);
            RequireNeutral();
            if (Desktop) { CompleteReturn(host.BeginReturn()); return; }
            host.EnterDesktop();
            Desktop = true;
            host.Mode(true);
        }

        public void Update(Pad pad, long now)
        {
            long delta = last < 0 ? 0 : now - last;
            last = now;
            if (delta > 500)
            {
                if (pttHolding) { pttHolding = false; host.VoiceStop(); }
                host.Release();
                RequireNeutral();
                if (Page == Page.Power) SetPage(Page.Closed);
            }
            if (returning) { CompleteReturn(host.CheckReturn()); return; }
            if (!armed)
            {
                if (pad.Keys != 0 || Math.Sqrt(pad.X * pad.X + pad.Y * pad.Y) > prefs.DeadZone ||
                    Math.Abs(pad.Scroll) > prefs.DeadZone) neutralSince = -1;
                else if (neutralSince < 0) neutralSince = now;
                else if (now - neutralSince >= 120) armed = true;
                return;
            }

            Button pressed = pad.Keys & ~previous;
            Button released = previous & ~pad.Keys;
            previous = pad.Keys;
            Button gesture = prefs.Chord ? Button.Plus | Button.Minus : Button.Capture;
            if (pad.Has(gesture))
            {
                if (prefs.Chord) { chordUsed = true; plusReady = false; }
                if (gestureSince < 0) gestureSince = now;
                if (!consumed && now - gestureSince >= 1000)
                {
                    consumed = true;
                    Toggle();
                    return;
                }
            }
            else gestureSince = -1;

            if (!Desktop) return;
            if ((pressed & Button.Plus) != 0 && !chordUsed) plusReady = true;
            if ((released & Button.Plus) != 0)
            {
                if (plusReady && !chordUsed)
                {
                    pttHolding = false;
                    host.VoiceStop();
                    host.Release();
                    SetPage(Page == Page.Closed ? Page.Menu : Page.Closed);
                    RequireNeutral();
                    return;
                }
                plusReady = false;
            }
            if ((pad.Keys & (Button.Plus | Button.Minus)) == 0) chordUsed = false;

            if (Page != Page.Closed)
            {
                if ((pressed & Button.B) != 0)
                {
                    SetPage(Page == Page.Menu ? Page.Closed : Page.Menu);
                    RequireNeutral();
                    return;
                }
                if (Page == Page.Power)
                {
                    if (!pad.Has(Button.A))
                    {
                        confirmReady = true;
                        confirmSince = -1;
                        DrawProgress(0);
                    }
                    else if (confirmReady)
                    {
                        if (confirmSince < 0) confirmSince = now;
                        int progress = (int)Math.Min(100, (now - confirmSince) / 15);
                        if (progress == 100)
                        {
                            SetPage(Page.Closed);
                            RequireNeutral();
                            host.Shutdown();
                        }
                        else DrawProgress(progress);
                    }
                    return;
                }
                if (Page == Page.Volume && (pressed & Button.A) != 0)
                {
                    host.Key(ActionKey.VolumeMute);
                    host.Overlay(Page.Volume, 0, 0);
                    return;
                }
                if (Page == Page.Library)
                {
                    if ((pressed & Button.X) != 0)
                    {
                        SetPage(Page.Closed);
                        RequireNeutral();
                        host.OpenLibrarySettings();
                        return;
                    }
                    Navigate(pad, pressed, now);
                    if ((pressed & Button.A) != 0) SelectLibraryGame();
                    return;
                }
                Navigate(pad, pressed, now);
                if ((pressed & Button.A) != 0 && Page == Page.Menu) SelectMenu();
                return;
            }

            Button voiceBtn = prefs.VoiceButton;
            if (voiceBtn != Button.None)
            {
                if (prefs.VoicePushToTalk)
                {
                    if ((pressed & voiceBtn) != 0 && !host.VoiceActive)
                    {
                        pttHolding = true;
                        host.VoiceStart(prefs.VoiceDefaultMode == (int)VoiceStartMode.Dictation);
                    }
                    else if ((released & voiceBtn) != 0 && pttHolding)
                    {
                        pttHolding = false;
                        host.VoiceStop();
                    }
                }
                else if ((pressed & voiceBtn) != 0)
                {
                    if (host.VoiceActive) host.VoiceStop();
                    else host.VoiceStart(prefs.VoiceDefaultMode == (int)VoiceStartMode.Dictation);
                }
            }

            if ((released & Button.ZR) != 0) host.MouseButton(true, false);
            if ((released & Button.ZL) != 0) host.MouseButton(false, false);
            if ((pressed & Button.ZR) != 0) host.MouseButton(true, true);
            if ((pressed & Button.ZL) != 0) host.MouseButton(false, true);

            if (host.VoiceActive)
            {
                if ((pressed & Button.B) != 0) { pttHolding = false; host.VoiceStop(); }
                else if ((pressed & Button.X) != 0 && (pad.Keys & (Button.ZR | Button.ZL)) == 0) host.VoiceToggleMode();
                else if ((pressed & Button.A) != 0) host.Key(ActionKey.Enter);
            }
            else
            {
                if ((pressed & Button.X) != 0 && (pad.Keys & (Button.ZR | Button.ZL)) == 0) host.DoubleClick();
                if ((pressed & Button.A) != 0) host.Key(ActionKey.Enter);
                if ((pressed & Button.B) != 0) host.Key(ActionKey.Escape);
            }
            Navigate(pad, pressed, now);
            Motion(pad, Math.Min(40, delta) / 1000.0);
        }

        void DrawProgress(int progress)
        {
            if (progress == shownProgress) return;
            shownProgress = progress;
            host.Overlay(Page, Selection, progress);
        }

        void SelectMenu()
        {
            int choice = Selection;
            if (choice == 1) { SetPage(Page.Library); return; }
            if (choice == 5) { SetPage(Page.Volume); return; }
            if (choice == 6) { SetPage(Page.Power); return; }
            SetPage(Page.Closed);
            RequireNeutral();
            if (choice == 0) host.ChooseWindow();
            else if (choice == 2) host.ShowDesktop();
            else if (choice == 3) host.VoiceStart(prefs.VoiceDefaultMode == (int)VoiceStartMode.Dictation);
            else host.Keyboard();
        }

        void SelectLibraryGame()
        {
            int count = host.LibraryCount;
            if (count <= 0)
            {
                SetPage(Page.Closed);
                RequireNeutral();
                host.OpenLibrarySettings();
                return;
            }
            int idx = Math.Max(0, Math.Min(count - 1, Selection));
            bool switchToGame;
            bool ok = host.LaunchLibraryGame(idx, out switchToGame);
            SetPage(Page.Closed);
            if (ok && switchToGame)
            {
                Desktop = false;
                host.Mode(false);
            }
            RequireNeutral();
        }

        void Navigate(Pad pad, Button pressed, long now)
        {
            const Button arrows = Button.Up | Button.Down | Button.Left | Button.Right;
            Button dir = pressed & arrows;
            if (dir == 0)
            {
                if (repeat == 0 || !pad.Has(repeat) || now < repeatAt) return;
                dir = repeat;
                repeatAt = now + 110;
            }
            else
            {
                dir = (Button)((int)dir & -(int)dir);
                repeat = dir;
                repeatAt = now + 380;
            }
            if (Page == Page.Menu)
            {
                if (dir != Button.Up && dir != Button.Down) return;
                Selection = (Selection + (dir == Button.Down ? 1 : MenuCount - 1)) % MenuCount;
                host.Overlay(Page, Selection, 0);
            }
            else if (Page == Page.Library)
            {
                int count = host.LibraryCount;
                if (count <= 0 || (dir != Button.Up && dir != Button.Down)) return;
                Selection = (Selection + (dir == Button.Down ? 1 : count - 1)) % count;
                host.Overlay(Page, Selection, 0);
            }
            else if (Page == Page.Volume)
            {
                host.Key(dir == Button.Left || dir == Button.Down ? ActionKey.VolumeDown : ActionKey.VolumeUp);
                host.Overlay(Page.Volume, 0, 0);
            }
            else host.Key(dir == Button.Up ? ActionKey.Up : dir == Button.Down ? ActionKey.Down :
                          dir == Button.Left ? ActionKey.Left : ActionKey.Right);
        }

        double Curve(double length)
        {
            double scaled = Math.Max(0, Math.Min(1, (length - prefs.DeadZone) / (1 - prefs.DeadZone)));
            return scaled * (0.12 + 0.88 * scaled);
        }

        void Motion(Pad pad, double dt)
        {
            double length = Math.Sqrt(pad.X * pad.X + pad.Y * pad.Y);
            if (length <= prefs.DeadZone) remainderX = remainderY = 0;
            else
            {
                double distance = prefs.Speed * Curve(length) * dt / length;
                remainderX += pad.X * distance;
                remainderY += pad.Y * distance;
                int x = (int)remainderX, y = (int)remainderY;
                if (x != 0 || y != 0) { host.Move(x, y); remainderX -= x; remainderY -= y; }
            }
            if (Math.Abs(pad.Scroll) <= prefs.DeadZone) remainderScroll = 0;
            else
            {
                remainderScroll -= Math.Sign(pad.Scroll) * Curve(Math.Abs(pad.Scroll)) * dt * 14;
                int steps = (int)remainderScroll;
                if (steps != 0) { host.Scroll(steps); remainderScroll -= steps; }
            }
        }
    }
}
