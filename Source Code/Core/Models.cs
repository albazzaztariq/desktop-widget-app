using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace DesktopWidgetApp
{
    // Method: what is saved about each widget (where it is, how it looks, its own options) and about the app as a whole (which widgets open
    //         at startup, whether the app starts with Windows). Everything is one JSON file, %APPDATA%\Desktop Widget App\settings.json.
    internal sealed class WidgetConfig
    {
        public string Id { get; set; }
        public bool Enabled { get; set; } = true;               // opens when the app starts
        public int X { get; set; } = int.MinValue;              // window position and size, physical screen pixels (MinValue / 0 = not placed yet)
        public int Y { get; set; } = int.MinValue;
        public int Width { get; set; }
        public int Height { get; set; }
        public double Opacity { get; set; } = 0.85;             // how solid the window background is (0.1 - 1.0); text stays fully solid
        public string Background { get; set; }
        public string Foreground { get; set; }
        public bool TopMost { get; set; }
        public string GroupId { get; set; }                     // widgets with the same id are snapped together
        public Dictionary<string, string> Options { get; set; } = new Dictionary<string, string>();   // each widget's own settings

        public string Opt(string key, string fallback) => Options.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;
        public int OptInt(string key, int fallback) => int.TryParse(Opt(key, ""), out var n) ? n : fallback;
        public bool OptBool(string key, bool fallback) => bool.TryParse(Opt(key, ""), out var b) ? b : fallback;
        public void SetOpt(string key, string value) { Options[key] = value; }
    }

    internal sealed class AppSettings
    {
        public bool StartWithWindows { get; set; } = true;
        public List<WidgetConfig> Widgets { get; set; } = new List<WidgetConfig>();

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktop Widget App");
        public static string FilePath => Path.Combine(Folder, "settings.json");
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json);
                    if (s != null) return s;
                }
            }
            catch (Exception ex) { Log.Write("settings load failed: " + ex.Message); }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                File.Move(tmp, FilePath, true);                 // replace in one step so a crash never leaves half a file
            }
            catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
        }

        public WidgetConfig Get(string id)
        {
            var c = Widgets.Find(w => w.Id == id);
            if (c == null)
            {
                var def = WidgetManager.Definition(id);
                c = new WidgetConfig { Id = id, Background = def.DefaultBackground, Foreground = def.DefaultForeground, Width = def.DefaultWidth, Height = def.DefaultHeight };
                Widgets.Add(c);
            }
            if (string.IsNullOrEmpty(c.Background)) c.Background = WidgetManager.Definition(id).DefaultBackground;
            if (string.IsNullOrEmpty(c.Foreground)) c.Foreground = WidgetManager.Definition(id).DefaultForeground;
            return c;
        }
    }

    // One kind of widget: its name, how to build it, and how it looks until the user changes it.
    internal sealed class WidgetDef
    {
        public string Id, Title, Description, DefaultBackground, DefaultForeground;
        public int DefaultWidth, DefaultHeight;
        public Func<WidgetContent> Create;
    }

    internal static class ColorUtil
    {
        public static Color Parse(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }
        public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    // Plain text log next to the settings, so a silent problem can be looked at afterwards.
    internal static class Log
    {
        private static readonly object Gate = new object();
        public static void Write(string line)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(AppSettings.Folder);
                    string path = Path.Combine(AppSettings.Folder, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > 400_000) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + line + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
