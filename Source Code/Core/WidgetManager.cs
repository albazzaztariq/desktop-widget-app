using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace DesktopWidgetApp
{
    // Method: owns the whole app. Keeps the saved settings, knows the four kinds of widget, opens and closes their windows, places them,
    //         runs the tray icon (settings, open / close each widget, exit) and the "start with Windows" registry entry.
    //         Closing a widget's window does NOT change whether it opens at startup: that is a separate checkbox in the settings.
    internal static class WidgetManager
    {
        public static AppSettings Settings { get; private set; }
        public static readonly Dictionary<string, WidgetWindow> Open = new Dictionary<string, WidgetWindow>();

        public static readonly List<WidgetDef> Defs = new List<WidgetDef>
        {
            new WidgetDef { Id = "clipboard", Title = "Clipboard History", Description = "Everything you copy, newest first; click one to copy it again.",
                DefaultWidth = 330, DefaultHeight = 430, DefaultBackground = "#1B1F2A", DefaultForeground = "#E8EAF0", Create = () => new ClipboardWidget() },
            new WidgetDef { Id = "rss", Title = "RSS Feed", Description = "Headlines from the feeds you choose.",
                DefaultWidth = 380, DefaultHeight = 470, DefaultBackground = "#1B1F2A", DefaultForeground = "#E8EAF0", Create = () => new RssWidget() },
            new WidgetDef { Id = "notes", Title = "Sticky Notes", Description = "Notes that save as you type.",
                DefaultWidth = 300, DefaultHeight = 320, DefaultBackground = "#1B1F2A", DefaultForeground = "#E8EAF0", Create = () => new NotesWidget() },
            new WidgetDef { Id = "currency", Title = "Currency", Description = "One currency pair: rate now and the change over 1, 6 and 12 months.",
                DefaultWidth = 310, DefaultHeight = 340, DefaultBackground = "#1B1F2A", DefaultForeground = "#E8EAF0", Create = () => new CurrencyWidget() },
        };

        public static WidgetDef Definition(string id) => Defs.First(d => d.Id == id);

        private static System.Windows.Forms.NotifyIcon _tray;
        private static OverallSettingsWindow _settingsWindow;
        private static bool _exitWhenSettingsCloses;
        private static DispatcherTimer _saveTimer;

        // ── start and stop ────────────────────────────────────────────────────────

        public static void Start(bool settingsOnly, EventWaitHandle showSettingsSignal, EventWaitHandle bringToFrontSignal)
        {
            Settings = AppSettings.Load();
            foreach (var d in Defs) Settings.Get(d.Id);                    // make sure every widget has a config
            if (Settings.Widgets.Count == 0 || !System.IO.File.Exists(AppSettings.FilePath)) Settings.Save();
            ApplyStartupRegistration();
            Log.Write($"start (settingsOnly={settingsOnly})");

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); Settings.Save(); };

            ClipboardService.Start();
            CreateTray();

            // a second launch (or the Widget Settings shortcut) raises this event: show the settings window in this running copy
            var waiter = new Thread(() =>
            {
                while (showSettingsSignal.WaitOne())
                    Application.Current.Dispatcher.BeginInvoke(new Action(ShowSettingsWindow));
            }) { IsBackground = true, Name = "show-settings listener" };
            waiter.Start();

            // a plain second launch (the pinned taskbar icon) raises this event: bring every open widget in front of other windows
            var fronter = new Thread(() =>
            {
                while (bringToFrontSignal.WaitOne())
                    Application.Current.Dispatcher.BeginInvoke(new Action(BringAllToFront));
            }) { IsBackground = true, Name = "bring-to-front listener" };
            fronter.Start();

            if (settingsOnly) { _exitWhenSettingsCloses = true; ShowSettingsWindow(); }
            else foreach (var d in Defs) if (Settings.Get(d.Id).Enabled) OpenWidget(d.Id);
        }

        public static void Exit()
        {
            Log.Write("exit");
            foreach (var w in Open.Values.ToList()) w.Close();
            Settings.Save();
            ClipboardService.Stop();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Application.Current.Shutdown();
        }

        // ── widgets ───────────────────────────────────────────────────────────────

        public static bool IsOpen(string id) => Open.ContainsKey(id);

        public static void OpenWidget(string id)
        {
            if (Open.TryGetValue(id, out var existing)) { existing.Activate(); return; }
            var def = Definition(id);
            var win = new WidgetWindow(def, Settings.Get(id));
            Open[id] = win;
            win.Closed += (s, e) => { Open.Remove(id); SaveSettings(); Changed(); };
            win.Show();
            Changed();
        }

        public static void CloseWidget(string id) { if (Open.TryGetValue(id, out var w)) w.Close(); }

        // Puts every open widget above the other windows without moving it. A window is lifted by making it topmost for an instant and then
        // putting it back (unless that widget is set to stay on top), which works even when Windows will not let a background app take focus.
        // If no widget is open yet (all were closed), the ones set to open at startup are opened.
        public static void BringAllToFront()
        {
            if (Open.Count == 0) foreach (var d in Defs) if (Settings.Get(d.Id).Enabled) OpenWidget(d.Id);
            foreach (var w in Open.Values.ToList())
            {
                if (!w.IsVisible) w.Show();
                Native.SetWindowPos(w.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                if (!w.Config.TopMost) Native.SetWindowPos(w.Handle, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            Log.Write("brought widgets to front");
        }

        public static void Toggle(string id) { if (IsOpen(id)) CloseWidget(id); else OpenWidget(id); }

        /// <summary>Raised whenever the set of open widgets or a setting changed, so the tray menu and settings window can refresh.</summary>
        public static event Action StateChanged;
        public static void Changed() { StateChanged?.Invoke(); }

        public static void SaveSettings()
        {
            if (Settings == null || _saveTimer == null) return;
            foreach (var w in Open.Values) w.SaveBounds();
            _saveTimer.Stop(); _saveTimer.Start();               // saved a moment later, so a burst of changes writes the file once
        }

        // Where a widget's window goes: its saved place if that is on a screen, otherwise a spot along the right of the main screen.
        public static RECT PlacementFor(WidgetWindow w)
        {
            var c = w.Config;
            // A saved size is in screen pixels. Before the first placement the size is the default, in device-independent units: scale it.
            bool placed = c.X != int.MinValue && c.Y != int.MinValue;
            double sizeScale = placed ? 1.0 : w.DpiScale;
            int width = (int)Math.Round((c.Width > 0 ? c.Width : w.Def.DefaultWidth) * sizeScale);
            int height = (int)Math.Round((c.Height > 0 ? c.Height : w.Def.DefaultHeight) * sizeScale);
            RECT vs = Native.VirtualScreen();
            if (placed)
            {
                var r = new RECT(c.X, c.Y, c.X + width, c.Y + height);
                bool visible = r.Right > vs.Left + 60 && r.Left < vs.Right - 60 && r.Top >= vs.Top - 5 && r.Top < vs.Bottom - 40;
                if (visible) return r;
            }
            return DefaultSpot(w.Def, w.DpiScale);
        }

        // First-run layout: the widgets stacked top to bottom down the right side of the main screen, starting a new column to the left when
        // a column is full. Nothing overlaps. (Positions and sizes in screen pixels.)
        private static RECT DefaultSpot(WidgetDef target, double scale)
        {
            RECT wa = Native.PrimaryWorkArea();
            int gap = (int)Math.Round(14 * scale);
            int colWidth = (int)Math.Round(Defs.Max(d => d.DefaultWidth) * scale);
            int column = 0, y = wa.Top + gap;
            foreach (var d in Defs)
            {
                int w = (int)Math.Round(d.DefaultWidth * scale), h = (int)Math.Round(d.DefaultHeight * scale);
                if (y > wa.Top + gap && y + h > wa.Bottom - gap) { column++; y = wa.Top + gap; }
                int x = wa.Right - gap - (column + 1) * colWidth - column * gap;
                if (d.Id == target.Id) return new RECT(x, y, x + w, y + h);
                y += h + gap;
            }
            return new RECT(wa.Left + gap, wa.Top + gap, wa.Left + gap + (int)(target.DefaultWidth * scale), wa.Top + gap + (int)(target.DefaultHeight * scale));
        }

        public static void ResetPositions()
        {
            foreach (var d in Defs)
            {
                var c = Settings.Get(d.Id);
                c.X = c.Y = int.MinValue; c.GroupId = null; c.Width = d.DefaultWidth; c.Height = d.DefaultHeight;
            }
            foreach (var w in Open.Values.ToList())
            {
                var c = w.Config;
                RECT r = PlacementFor(w);
                Native.SetWindowPos(w.Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                w.SaveBounds();
            }
            SaveSettings();
        }

        // ── settings window ───────────────────────────────────────────────────────

        public static void ShowSettingsWindow()
        {
            if (_settingsWindow != null) { _settingsWindow.Show(); _settingsWindow.Activate(); return; }
            _settingsWindow = new OverallSettingsWindow();
            _settingsWindow.Closed += (s, e) =>
            {
                _settingsWindow = null;
                if (_exitWhenSettingsCloses && Open.Count == 0) Exit();      // opened only to change settings and nothing else is running
                _exitWhenSettingsCloses = false;
            };
            _settingsWindow.Show();
        }

        // ── start with Windows ────────────────────────────────────────────────────

        public static void ApplyStartupRegistration()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    string exe = Environment.ProcessPath;
                    if (Settings.StartWithWindows) key.SetValue("Desktop Widget App", "\"" + exe + "\" --startup");
                    else key.DeleteValue("Desktop Widget App", false);
                }
            }
            catch (Exception ex) { Log.Write("startup registration failed: " + ex.Message); }
        }

        // ── tray icon ─────────────────────────────────────────────────────────────

        private static void CreateTray()
        {
            Icon icon;
            try { icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); }          // the exe's own embedded icon (newspaper with pencil)
            catch (Exception ex) { Log.Write("tray icon: " + ex.Message); icon = SystemIcons.Application; }
            _tray = new System.Windows.Forms.NotifyIcon { Icon = icon, Text = "Desktop Widget App", Visible = true };
            _tray.DoubleClick += (s, e) => ShowSettingsWindow();
            _tray.MouseUp += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Right) RebuildTrayMenu(); };
            RebuildTrayMenu();
            StateChanged += RebuildTrayMenu;
        }

        private static void RebuildTrayMenu()
        {
            if (_tray == null) return;
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Widget Settings…", null, (s, e) => ShowSettingsWindow());
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            foreach (var d in Defs)
            {
                string id = d.Id;
                var item = new System.Windows.Forms.ToolStripMenuItem(d.Title) { Checked = IsOpen(id), CheckOnClick = false };
                item.Click += (s, e) => Toggle(id);
                menu.Items.Add(item);
            }
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Exit Desktop Widget App", null, (s, e) => Exit());
            TrayStyle.Apply(menu);
            _tray.ContextMenuStrip = menu;
        }
    }
}
