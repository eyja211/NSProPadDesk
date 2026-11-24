using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PadDesk
{
    internal enum VoiceKeyChoice { Y = 0, L = 1, R = 2, MenuOnly = 3 }
    internal enum VoiceTriggerMode { Toggle = 0, PushToTalk = 1 }
    internal enum VoiceStartMode { Commands = 0, Dictation = 1 }
    internal enum VoiceDictationEngine { WinTyping = 0, LocalOffline = 1 }
    internal enum VoiceState { Idle, ListeningCommands, ListeningDictation, Processing, Feedback, Error }

    internal sealed class VoiceStatus
    {
        public VoiceState State;
        public bool Dictation;
        public int AudioLevel;
        public string Headline;
        public string Detail;
        public string Hint;
        public bool PushToTalk;
        public string KeyLabel;
    }

    internal sealed class Preferences
    {
        const string Path = @"Software\NSProPadDesk";
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string StartupName = "NSProPadDesk";

        public int Speed = 1250;
        public int DeadPercent = 15;
        public bool Chord;
        public string Display = "";

        public int VoiceKey = (int)VoiceKeyChoice.Y;
        public int VoiceTrigger = (int)VoiceTriggerMode.Toggle;
        public int VoiceDefaultMode = (int)VoiceStartMode.Commands;
        public int VoiceDictation = (int)VoiceDictationEngine.WinTyping;
        public int VoiceSensitivity = 62;

        public double DeadZone { get { return DeadPercent * .01; } }

        public Button VoiceButton
        {
            get
            {
                switch ((VoiceKeyChoice)VoiceKey)
                {
                    case VoiceKeyChoice.Y: return Button.Y;
                    case VoiceKeyChoice.L: return Button.L;
                    case VoiceKeyChoice.R: return Button.R;
                    default: return Button.None;
                }
            }
        }

        public string VoiceKeyLabel
        {
            get
            {
                switch ((VoiceKeyChoice)VoiceKey)
                {
                    case VoiceKeyChoice.Y: return "Y";
                    case VoiceKeyChoice.L: return "L";
                    case VoiceKeyChoice.R: return "R";
                    default: return "＋";
                }
            }
        }

        public bool VoicePushToTalk
        {
            get { return VoiceTrigger == (int)VoiceTriggerMode.PushToTalk && VoiceButton != Button.None; }
        }

        public void ResetDefaults()
        {
            Speed = 1250;
            DeadPercent = 15;
            Chord = false;
            Display = "";
            VoiceKey = (int)VoiceKeyChoice.Y;
            VoiceTrigger = (int)VoiceTriggerMode.Toggle;
            VoiceDefaultMode = (int)VoiceStartMode.Commands;
            VoiceDictation = (int)VoiceDictationEngine.WinTyping;
            VoiceSensitivity = 62;
        }

        static int ReadInt(RegistryKey key, string name, int fallback, int min, int max)
        {
            object val = key.GetValue(name);
            return val is int ? Math.Min(max, Math.Max(min, (int)val)) : fallback;
        }

        public bool Load()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Path))
            {
                Speed = ReadInt(k, "Speed", Speed, 300, 3000);
                DeadPercent = ReadInt(k, "DeadZone", DeadPercent, 6, 40);
                Chord = ReadInt(k, "Chord", 0, 0, 1) == 1;
                Display = k.GetValue("Display") as string ?? "";
                VoiceKey = ReadInt(k, "VoiceKey", VoiceKey, 0, 3);
                VoiceTrigger = ReadInt(k, "VoiceTrigger", VoiceTrigger, 0, 1);
                VoiceDefaultMode = ReadInt(k, "VoiceDefaultMode", VoiceDefaultMode, 0, 1);
                VoiceDictation = ReadInt(k, "VoiceDictation", VoiceDictation, 0, 1);
                VoiceSensitivity = ReadInt(k, "VoiceSensitivity", VoiceSensitivity, 45, 85);
                bool first = k.GetValue("Initialized") == null;
                if (first || AutoStart) SetAutoStart(true);
                k.SetValue("Initialized", 1);
                return first;
            }
        }

        public void Save()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Path))
            {
                k.SetValue("Speed", Speed);
                k.SetValue("DeadZone", DeadPercent);
                k.SetValue("Chord", Chord ? 1 : 0);
                k.SetValue("Display", Display);
                k.SetValue("VoiceKey", VoiceKey);
                k.SetValue("VoiceTrigger", VoiceTrigger);
                k.SetValue("VoiceDefaultMode", VoiceDefaultMode);
                k.SetValue("VoiceDictation", VoiceDictation);
                k.SetValue("VoiceSensitivity", VoiceSensitivity);
            }
        }

        public static bool AutoStart
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Run)) return k != null && k.GetValue(StartupName) != null; }
        }

        public static void SetAutoStart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Run))
            {
                if (on) k.SetValue(StartupName, "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(StartupName, false);
            }
        }
    }
}
