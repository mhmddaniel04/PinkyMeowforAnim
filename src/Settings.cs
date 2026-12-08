using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PinkKitty
{
    internal enum ChaseMode { Off, Sometimes, Always }

    /// <summary>Everything the control panel can change, plus the kitty's mood/stats. Saved in %APPDATA%\PinkKitty\settings.json.</summary>
    internal sealed class Settings
    {
        public bool Enabled { get; set; } = true;
        public string Name { get; set; } = "Pinky";
        public double Scale { get; set; } = 0;          // 0 = pick automatically from the screen DPI
        public int Speed { get; set; } = 100;           // %
        public int Activity { get; set; } = 5;          // 1 (lazy) .. 10 (hyper)
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public ChaseMode Chase { get; set; } = ChaseMode.Sometimes;
        public bool Wander { get; set; } = true;
        public bool ClimbWindows { get; set; } = true;
        public bool SleepOnTaskbar { get; set; } = true;
        public bool ReactToClicks { get; set; } = true;
        public bool AllowDrag { get; set; } = true;
        public bool Bubbles { get; set; } = true;
        public bool HideInFullscreen { get; set; } = true;
        public bool Ghost { get; set; } = false;
        public bool MultiMonitor { get; set; } = true;
        public bool ShowPanelOnStart { get; set; } = true;
        public bool TrayHintShown { get; set; } = false;

        public double Energy { get; set; } = 85;
        public double Affection { get; set; } = 60;
        public int TimesPetted { get; set; }
        public int TreatsEaten { get; set; }
        public int Clicks { get; set; }

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PinkKitty");
        static string FilePath => Path.Combine(Folder, "settings.json");
        static readonly JsonSerializerOptions Opts = new JsonSerializerOptions { WriteIndented = true };

        public static Settings Load()
        {
            Settings s = null;
            try { if (File.Exists(FilePath)) s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Opts); }
            catch (Exception ex) { Log.Error(ex); }
            s ??= new Settings();
            if (s.Scale <= 0)
            {
                double dpi = Native.SystemDpi() / 96.0;
                s.Scale = Math.Clamp(Math.Round(dpi * 4) / 4, 1, 3);
            }
            s.Speed = Math.Clamp(s.Speed, 50, 200);
            s.Activity = Math.Clamp(s.Activity, 1, 10);
            if (string.IsNullOrWhiteSpace(s.Name)) s.Name = "Pinky";
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) { Log.Error(ex); }
        }
    }

    internal static class Log
    {
        static int count;
        public static void Error(Exception ex)
        {
            try
            {
                if (++count > 200) return;
                Directory.CreateDirectory(Settings.Folder);
                File.AppendAllText(Path.Combine(Settings.Folder, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
            }
            catch { }
        }
    }
}

namespace PinkKitty
{
    internal static class Mth
    {
        /// <summary>Clamp that never throws: if the range is inverted (e.g. a very narrow window) it returns the middle.</summary>
        public static double Clamp(double v, double lo, double hi) => hi < lo ? (lo + hi) / 2 : (v < lo ? lo : v > hi ? hi : v);
    }
}
