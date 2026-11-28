using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PadDesk
{
    internal sealed class GameEntry
    {
        public string Id;
        public string Name;
        public string Target;
        public string Arguments;
        public string WorkingDir;
        public string IconPath;
        public string VoiceAlias;
        public string Source; // "Steam" / "快捷方式" / "本地程序" / "自定义"
        public bool AutoGameMode;
        public bool AutoFullscreen;

        public GameEntry()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = "";
            Target = "";
            Arguments = "";
            WorkingDir = "";
            IconPath = "";
            VoiceAlias = "";
            Source = "本地程序";
            AutoGameMode = true;
            AutoFullscreen = true;
        }

        public GameEntry Clone()
        {
            return new GameEntry
            {
                Id = Id,
                Name = Name,
                Target = Target,
                Arguments = Arguments,
                WorkingDir = WorkingDir,
                IconPath = IconPath,
                VoiceAlias = VoiceAlias,
                Source = Source,
                AutoGameMode = AutoGameMode,
                AutoFullscreen = AutoFullscreen
            };
        }
    }

    internal sealed class GameLibrary
    {
        readonly List<GameEntry> items = new List<GameEntry>();
        readonly string storePath;

        public GameLibrary() : this(DefaultStorePath()) {}

        public GameLibrary(string storePath)
        {
            this.storePath = storePath;
        }

        public static string DefaultStorePath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "NSProPadDesk"), "games.tsv");
        }

        public int Count { get { return items.Count; } }

        public GameEntry GetAt(int index)
        {
            return index >= 0 && index < items.Count ? items[index] : null;
        }

        public List<GameEntry> Snapshot()
        {
            List<GameEntry> copy = new List<GameEntry>(items.Count);
            for (int i = 0; i < items.Count; i++) copy.Add(items[i].Clone());
            return copy;
        }

        public void ReplaceAll(IEnumerable<GameEntry> entries)
        {
            items.Clear();
            if (entries != null)
            {
                foreach (GameEntry e in entries)
                {
                    if (e == null || String.IsNullOrEmpty(e.Name) || String.IsNullOrEmpty(e.Target)) continue;
                    items.Add(e.Clone());
                }
            }
        }

        public void Add(GameEntry entry)
        {
            if (entry == null || String.IsNullOrEmpty(entry.Name) || String.IsNullOrEmpty(entry.Target)) return;
            items.Add(entry.Clone());
        }

        public GameEntry FindByVoiceText(string spoken)
        {
            if (String.IsNullOrEmpty(spoken)) return null;
            string clean = spoken.Trim();
            for (int i = 0; i < items.Count; i++)
            {
                GameEntry g = items[i];
                if (String.Equals(g.Name, clean, StringComparison.OrdinalIgnoreCase)) return g;
                if (!String.IsNullOrEmpty(g.VoiceAlias))
                {
                    string[] aliases = g.VoiceAlias.Split(new char[] { ',', '，', '/', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int j = 0; j < aliases.Length; j++)
                        if (String.Equals(aliases[j].Trim(), clean, StringComparison.OrdinalIgnoreCase)) return g;
                }
            }
            return null;
        }

        public List<string> AllVoiceNames()
        {
            List<string> names = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
            {
                GameEntry g = items[i];
                AddVoiceCandidate(names, seen, g.Name);
                if (!String.IsNullOrEmpty(g.VoiceAlias))
                {
                    string[] aliases = g.VoiceAlias.Split(new char[] { ',', '，', '/', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int j = 0; j < aliases.Length; j++)
                        AddVoiceCandidate(names, seen, aliases[j]);
                }
            }
            return names;
        }

        static void AddVoiceCandidate(List<string> list, HashSet<string> seen, string raw)
        {
            if (String.IsNullOrEmpty(raw)) return;
            string t = raw.Trim();
            if (t.Length < 1 || t.Length > 40) return;
            if (seen.Add(t)) list.Add(t);
        }

        public void Load()
        {
            items.Clear();
            if (String.IsNullOrEmpty(storePath) || !File.Exists(storePath)) return;
            try
            {
                string[] lines = File.ReadAllLines(storePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (String.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    string[] cols = line.Split('\t');
                    if (cols.Length < 3) continue;
                    GameEntry e = new GameEntry();
                    e.Id = Unescape(cols[0]);
                    e.Name = Unescape(cols[1]);
                    e.Target = Unescape(cols[2]);
                    if (cols.Length > 3) e.Arguments = Unescape(cols[3]);
                    if (cols.Length > 4) e.WorkingDir = Unescape(cols[4]);
                    if (cols.Length > 5) e.IconPath = Unescape(cols[5]);
                    if (cols.Length > 6) e.VoiceAlias = Unescape(cols[6]);
                    if (cols.Length > 7) e.Source = Unescape(cols[7]);
                    if (cols.Length > 8) e.AutoGameMode = cols[8] != "0";
                    if (cols.Length > 9) e.AutoFullscreen = cols[9] != "0";
                    if (!String.IsNullOrEmpty(e.Name) && !String.IsNullOrEmpty(e.Target))
                        items.Add(e);
                }
            }
            catch { }
        }

        public void Save()
        {
            if (String.IsNullOrEmpty(storePath)) return;
            string dir = Path.GetDirectoryName(storePath);
            if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# NSProPadDesk GameLibrary v1");
            for (int i = 0; i < items.Count; i++)
            {
                GameEntry e = items[i];
                sb.Append(Escape(e.Id)).Append('\t')
                  .Append(Escape(e.Name)).Append('\t')
                  .Append(Escape(e.Target)).Append('\t')
                  .Append(Escape(e.Arguments)).Append('\t')
                  .Append(Escape(e.WorkingDir)).Append('\t')
                  .Append(Escape(e.IconPath)).Append('\t')
                  .Append(Escape(e.VoiceAlias)).Append('\t')
                  .Append(Escape(e.Source)).Append('\t')
                  .Append(e.AutoGameMode ? "1" : "0").Append('\t')
                  .Append(e.AutoFullscreen ? "1" : "0")
                  .AppendLine();
            }
            File.WriteAllText(storePath, sb.ToString(), new UTF8Encoding(false));
        }

        static string Escape(string s)
        {
            if (String.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "").Replace("\n", "\\n");
        }

        static string Unescape(string s)
        {
            if (String.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    if (n == 't') sb.Append('\t');
                    else if (n == 'n') sb.Append('\n');
                    else sb.Append(n);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        public static bool Launch(GameEntry entry, out string error)
        {
            int ignoredPid;
            return Launch(entry, out ignoredPid, out error);
        }

        public static bool Launch(GameEntry entry, out int processId, out string error)
        {
            processId = 0;
            error = null;
            if (entry == null || String.IsNullOrEmpty(entry.Target))
            {
                error = "未指定启动目标";
                return false;
            }
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = entry.Target;
                info.UseShellExecute = true;
                if (!String.IsNullOrEmpty(entry.Arguments)) info.Arguments = entry.Arguments;
                if (!String.IsNullOrEmpty(entry.WorkingDir) && Directory.Exists(entry.WorkingDir))
                    info.WorkingDirectory = entry.WorkingDir;
                else if (File.Exists(entry.Target))
                {
                    string d = Path.GetDirectoryName(entry.Target);
                    if (!String.IsNullOrEmpty(d)) info.WorkingDirectory = d;
                }
                Process proc = Process.Start(info);
                if (proc != null)
                {
                    try { processId = proc.Id; }
                    catch { }
                    finally { proc.Dispose(); }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static GameEntry FromFile(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string name = Path.GetFileNameWithoutExtension(path);
            GameEntry entry = new GameEntry();
            entry.Name = name;
            entry.Target = path;
            entry.IconPath = path;
            entry.Source = ext == ".lnk" ? "快捷方式" : ext == ".url" ? "网页/Steam" : "本地程序";
            if (ext == ".url" && File.Exists(path))
            {
                try
                {
                    string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string l = lines[i].Trim();
                        if (l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                        {
                            string u = l.Substring(4).Trim();
                            if (!String.IsNullOrEmpty(u))
                            {
                                entry.Target = u;
                                if (u.StartsWith("steam://", StringComparison.OrdinalIgnoreCase))
                                    entry.Source = "Steam";
                            }
                        }
                        else if (l.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                        {
                            string ic = l.Substring(9).Trim();
                            if (File.Exists(ic)) entry.IconPath = ic;
                        }
                    }
                }
                catch { }
            }
            else if (File.Exists(path))
            {
                string dir = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(dir)) entry.WorkingDir = dir;
            }
            return entry;
        }

        public static string TryResolveSteamInstallDir(string appId)
        {
            if (String.IsNullOrEmpty(appId)) return null;
            string steamPath = FindSteamPath();
            if (String.IsNullOrEmpty(steamPath) || !Directory.Exists(steamPath)) return null;
            List<string> libraries = FindSteamLibraries(steamPath);
            for (int i = 0; i < libraries.Count; i++)
            {
                string appsDir = Path.Combine(libraries[i], "steamapps");
                string manifest = Path.Combine(appsDir, "appmanifest_" + appId + ".acf");
                if (!File.Exists(manifest)) continue;
                try
                {
                    string text = File.ReadAllText(manifest, Encoding.UTF8);
                    string installDir = ExtractVdfValue(text, "installdir");
                    if (!String.IsNullOrEmpty(installDir))
                    {
                        string full = Path.Combine(Path.Combine(appsDir, "common"), installDir);
                        if (Directory.Exists(full)) return full;
                    }
                }
                catch { }
            }
            return null;
        }

        static List<string> FindSteamLibraries(string steamPath)
        {
            List<string> libraries = new List<string>();
            libraries.Add(steamPath);
            string vdf = Path.Combine(Path.Combine(steamPath, "steamapps"), "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    string content = File.ReadAllText(vdf, Encoding.UTF8);
                    MatchCollection matches = Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\"");
                    for (int i = 0; i < matches.Count; i++)
                    {
                        string p = matches[i].Groups[1].Value.Replace("\\\\", "\\");
                        if (Directory.Exists(p) && !libraries.Contains(p)) libraries.Add(p);
                    }
                }
                catch { }
            }
            return libraries;
        }

        public static List<GameEntry> DiscoverSteamGames()
        {
            List<GameEntry> found = new List<GameEntry>();
            HashSet<string> seenAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string steamPath = FindSteamPath();
            if (String.IsNullOrEmpty(steamPath) || !Directory.Exists(steamPath)) return found;

            List<string> libraries = FindSteamLibraries(steamPath);

            string iconCacheDir = Path.Combine(Path.Combine(Path.Combine(steamPath, "appcache"), "librarycache"), "");
            for (int i = 0; i < libraries.Count; i++)
            {
                string appsDir = Path.Combine(libraries[i], "steamapps");
                if (!Directory.Exists(appsDir)) continue;
                string[] manifests;
                try { manifests = Directory.GetFiles(appsDir, "appmanifest_*.acf"); }
                catch { continue; }
                for (int j = 0; j < manifests.Length; j++)
                {
                    try
                    {
                        string text = File.ReadAllText(manifests[j], Encoding.UTF8);
                        string appId = ExtractVdfValue(text, "appid");
                        string name = ExtractVdfValue(text, "name");
                        string installDir = ExtractVdfValue(text, "installdir");
                        if (String.IsNullOrEmpty(appId) || String.IsNullOrEmpty(name)) continue;
                        if (appId == "228980") continue; // Steamworks Common Redistributables
                        if (!seenAppIds.Add(appId)) continue;

                        GameEntry e = new GameEntry();
                        e.Name = name;
                        e.Target = "steam://rungameid/" + appId;
                        e.Source = "Steam";
                        e.AutoGameMode = true;
                        e.IconPath = FindSteamIcon(iconCacheDir, appId, appsDir, installDir);
                        found.Add(e);
                    }
                    catch { }
                }
            }
            found.Sort(delegate(GameEntry a, GameEntry b) { return String.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            return found;
        }

        public static List<GameEntry> DiscoverDesktopShortcuts()
        {
            List<GameEntry> found = new List<GameEntry>();
            string[] dirs = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            };
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int d = 0; d < dirs.Length; d++)
            {
                if (String.IsNullOrEmpty(dirs[d]) || !Directory.Exists(dirs[d])) continue;
                string[] files;
                try { files = Directory.GetFiles(dirs[d]); }
                catch { continue; }
                for (int i = 0; i < files.Length; i++)
                {
                    string ext = Path.GetExtension(files[i]).ToLowerInvariant();
                    if (ext != ".lnk" && ext != ".url") continue;
                    GameEntry e = FromFile(files[i]);
                    if (e != null && seen.Add(e.Name)) found.Add(e);
                }
            }
            found.Sort(delegate(GameEntry a, GameEntry b) { return String.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            return found;
        }

        static string FindSteamPath()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (k != null)
                    {
                        string p = k.GetValue("SteamPath") as string;
                        if (!String.IsNullOrEmpty(p)) return p.Replace('/', '\\');
                    }
                }
            }
            catch { }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
                {
                    if (k != null)
                    {
                        string p = k.GetValue("InstallPath") as string;
                        if (!String.IsNullOrEmpty(p)) return p;
                    }
                }
            }
            catch { }
            return null;
        }

        static string ExtractVdfValue(string text, string key)
        {
            Match m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        static string FindSteamIcon(string libraryCacheDir, string appId, string appsDir, string installDir)
        {
            try
            {
                if (!String.IsNullOrEmpty(libraryCacheDir) && Directory.Exists(libraryCacheDir))
                {
                    string directIcon = Path.Combine(libraryCacheDir, appId + "_icon.jpg");
                    if (File.Exists(directIcon)) return directIcon;
                    string appFolder = Path.Combine(libraryCacheDir, appId);
                    if (Directory.Exists(appFolder))
                    {
                        string[] jpgs = Directory.GetFiles(appFolder, "*.jpg");
                        for (int i = 0; i < jpgs.Length; i++)
                            if (Path.GetFileName(jpgs[i]).IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0) return jpgs[i];
                    }
                }
                if (!String.IsNullOrEmpty(installDir))
                {
                    string gameDir = Path.Combine(Path.Combine(appsDir, "common"), installDir);
                    if (Directory.Exists(gameDir))
                    {
                        string[] exes = Directory.GetFiles(gameDir, "*.exe");
                        for (int i = 0; i < exes.Length; i++)
                        {
                            string fn = Path.GetFileName(exes[i]).ToLowerInvariant();
                            if (fn.Contains("unins") || fn.Contains("crash") || fn.Contains("redist") || fn.Contains("unitycrash")) continue;
                            return exes[i];
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        public static Bitmap TryLoadIconBitmap(GameEntry entry, int size)
        {
            if (entry == null) return null;
            string path = !String.IsNullOrEmpty(entry.IconPath) ? entry.IconPath : entry.Target;
            if (String.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                {
                    using (Image img = Image.FromFile(path))
                        return new Bitmap(img, size, size);
                }
                using (Icon ic = Icon.ExtractAssociatedIcon(path))
                {
                    if (ic == null) return null;
                    using (Bitmap raw = ic.ToBitmap())
                        return new Bitmap(raw, size, size);
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
