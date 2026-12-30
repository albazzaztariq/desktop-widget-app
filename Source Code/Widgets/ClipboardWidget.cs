using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopWidgetApp
{
    internal sealed class ClipItem
    {
        public string Text { get; set; }
        public DateTime Time { get; set; }
        public bool Pinned { get; set; }          // pinned entries stay at the top, survive "Clear all" and the size limit, and are saved across restarts
    }

    // Method: watches the Windows clipboard for new text (AddClipboardFormatListener: Windows sends a message on every change) and keeps a list of
    //         what was copied, newest first. Copying the same text again moves it to the top. Copies that password managers mark as
    //         "exclude from clipboard history" are skipped. The list lives in memory; it is only written to disk (in %LOCALAPPDATA%, not in
    //         OneDrive) if the widget's "Remember history after restart" option is on. Only text is kept.
    internal static class ClipboardService
    {
        public static readonly List<ClipItem> Items = new List<ClipItem>();
        public static event Action Changed;

        private static HwndSource _source;
        private static DispatcherTimer _debounce;
        private static string _ignoreText;                 // text the widget itself just put back on the clipboard

        private static string HistoryFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Desktop Widget App", "clipboard.json");
        private static int Max => Math.Max(5, Math.Min(500, WidgetManager.Settings.Get("clipboard").OptInt("MaxItems", 50)));
        private static bool Persist => WidgetManager.Settings.Get("clipboard").OptBool("Persist", false);

        public static void Start()
        {
            LoadHistory();                                  // the file holds pinned entries (and everything else if "remember" is on)
            var p = new HwndSourceParameters("DesktopWidgetClipboard") { ParentWindow = Native.HWND_MESSAGE, WindowStyle = 0 };
            _source = new HwndSource(p);
            _source.AddHook(Hook);
            Native.AddClipboardFormatListener(_source.Handle);
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); ReadClipboard(); };
        }

        public static void Stop()
        {
            if (_source == null) return;
            Native.RemoveClipboardFormatListener(_source.Handle);
            _source.Dispose(); _source = null;
            SaveHistory();
        }

        private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_CLIPBOARDUPDATE) { _debounce.Stop(); _debounce.Start(); }     // wait a moment: one copy can raise several messages
            return IntPtr.Zero;
        }

        private static void ReadClipboard()
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    var data = Clipboard.GetDataObject();
                    if (data == null) return;
                    if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return;    // password managers set this
                    if (!data.GetDataPresent(DataFormats.UnicodeText)) return;
                    string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                    if (string.IsNullOrWhiteSpace(text)) return;
                    if (text == _ignoreText) { _ignoreText = null; Promote(text); return; }
                    Promote(text);
                    return;
                }
                catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(30); }              // clipboard busy: another program has it open
                catch (Exception ex) { Log.Write("clipboard read: " + ex.Message); return; }
            }
        }

        private static void Promote(string text)
        {
            bool wasPinned = Items.Any(i => i.Text == text && i.Pinned);
            Items.RemoveAll(i => i.Text == text);
            Items.Insert(0, new ClipItem { Text = text, Time = DateTime.Now, Pinned = wasPinned });
            Trim();
            SaveHistory();
            Changed?.Invoke();
        }

        // drops the oldest unpinned entries beyond the limit; pinned ones do not count and are never dropped
        public static void Trim()
        {
            int unpinned = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].Pinned) continue;
                if (++unpinned > Max) { Items.RemoveAt(i); i--; }
            }
        }

        public static void TogglePin(ClipItem item) { item.Pinned = !item.Pinned; SaveHistory(); Changed?.Invoke(); }

        public static void CopyBack(ClipItem item)
        {
            _ignoreText = item.Text;
            try { Clipboard.SetText(item.Text); } catch (Exception ex) { Log.Write("clipboard write: " + ex.Message); }
        }

        public static void Remove(ClipItem item) { Items.Remove(item); SaveHistory(); Changed?.Invoke(); }
        public static void Clear() { Items.RemoveAll(i => !i.Pinned); SaveHistory(); Changed?.Invoke(); }       // pinned entries stay

        public static void LoadHistory()
        {
            try
            {
                if (!File.Exists(HistoryFile)) return;
                var list = JsonSerializer.Deserialize<List<ClipItem>>(File.ReadAllText(HistoryFile));
                if (list != null) { Items.Clear(); Items.AddRange(list); Trim(); }
            }
            catch (Exception ex) { Log.Write("clipboard history load: " + ex.Message); }
        }

        public static void SaveHistory()
        {
            try
            {
                var toSave = Persist ? Items.ToList() : Items.Where(i => i.Pinned).ToList();      // without "remember", only pinned entries are kept on disk
                if (toSave.Count == 0 && !File.Exists(HistoryFile)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile));
                File.WriteAllText(HistoryFile, JsonSerializer.Serialize(toSave));
            }
            catch (Exception ex) { Log.Write("clipboard history save: " + ex.Message); }
        }

        public static void DeleteHistoryFile() { try { if (File.Exists(HistoryFile)) File.Delete(HistoryFile); } catch { } }
    }

    // The widget: a list of clipboard entries. Click an entry to copy it again; the small cross on an entry removes it.
    internal sealed class ClipboardWidget : WidgetContent
    {
        private readonly StackPanel _list = new StackPanel();
        private readonly TextBlock _status = Ui.Text("", 11, dim: true);
        private readonly TextBlock _count = Ui.Text("", 11, dim: true);

        protected override void Build()
        {
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var clear = Ui.Flat("Clear all", ClipboardService.Clear);
            DockPanel.SetDock(clear, Dock.Right);
            bar.Children.Add(clear);
            _count.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(_count);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(bar, 0); grid.Children.Add(bar);
            var scroll = Ui.Scroll(_list); Grid.SetRow(scroll, 1); grid.Children.Add(scroll);
            _status.Margin = new Thickness(0, 6, 0, 0); Grid.SetRow(_status, 2); grid.Children.Add(_status);
            Child = grid;

            ClipboardService.Changed += Refresh;
            Refresh();
        }

        public override void Shutdown() { ClipboardService.Changed -= Refresh; }

        private void Refresh()
        {
            _list.Children.Clear();
            var items = ClipboardService.Items.ToList();
            int pinned = items.Count(i => i.Pinned);
            _count.Text = items.Count == 0 ? "Nothing copied yet" : items.Count + " copied" + (pinned > 0 ? "  ·  " + pinned + " pinned" : "");
            foreach (var item in items.Where(i => i.Pinned).Concat(items.Where(i => !i.Pinned))) _list.Children.Add(Row(item));      // pinned first
        }

        private UIElement Row(ClipItem item)
        {
            string shown = item.Text.Replace("\r\n", " ⏎ ").Replace("\n", " ⏎ ").Replace("\t", " ");
            if (shown.Length > 240) shown = shown.Substring(0, 240) + "…";

            var text = Ui.Text(shown, 12.5);
            text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 52; text.TextTrimming = TextTrimming.CharacterEllipsis;
            var time = Ui.Text(item.Time.ToString(item.Time.Date == DateTime.Today ? "h:mm tt" : "MMM d, h:mm tt"), 10, dim: true);
            var remove = Ui.Icon("", "Remove from history", () => ClipboardService.Remove(item));
            remove.Width = 22; remove.Height = 20; remove.FontSize = 9; remove.Opacity = 0;

            // pin: always visible when pinned (in the accent colour), otherwise shown on hover
            var pin = Ui.Icon(item.Pinned ? "" : "", item.Pinned ? "Unpin" : "Pin to the top", () => ClipboardService.TogglePin(item));
            pin.Width = 22; pin.Height = 20; pin.FontSize = 11;
            if (item.Pinned) pin.SetResourceReference(Control.ForegroundProperty, "Accent"); else pin.Opacity = 0;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            buttons.Children.Add(pin); buttons.Children.Add(remove);

            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel(); left.Children.Add(text); left.Children.Add(time);
            Grid.SetColumn(buttons, 1);
            inner.Children.Add(left); inner.Children.Add(buttons);

            var card = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 5, 4, 5), Margin = new Thickness(0, 0, 0, 3), Background = Brushes.Transparent, Child = inner, Cursor = Cursors.Hand,
                                    ToolTip = item.Text.Length > 600 ? item.Text.Substring(0, 600) + "…" : item.Text };
            card.MouseEnter += (s, e) => { card.SetResourceReference(Border.BackgroundProperty, "Hover"); remove.Opacity = 1; pin.Opacity = 1; };
            card.MouseLeave += (s, e) => { card.Background = Brushes.Transparent; remove.Opacity = 0; pin.Opacity = item.Pinned ? 1 : 0; };
            card.MouseLeftButtonUp += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject d && IsInsideButton(d)) return;
                ClipboardService.CopyBack(item);
                _status.Text = "Copied again";
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                t.Tick += (ts, te) => { t.Stop(); _status.Text = ""; };
                t.Start();
            };
            return card;
        }

        private static bool IsInsideButton(DependencyObject d)
        {
            for (; d != null; d = VisualTreeHelper.GetParent(d)) if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
            return false;
        }

        public override UIElement CreateSettingsPanel()
        {
            var p = new StackPanel();
            var max = new TextBox { Text = Cfg.Opt("MaxItems", "50"), Width = 70, Padding = new Thickness(4, 2, 4, 2), HorizontalAlignment = HorizontalAlignment.Left };
            max.LostFocus += (s, e) =>
            {
                if (int.TryParse(max.Text, out int n)) { n = Math.Max(5, Math.Min(500, n)); Cfg.SetOpt("MaxItems", n.ToString()); max.Text = n.ToString(); ClipboardService.Trim(); Refresh(); }
            };
            p.Children.Add(new TextBlock { Text = "How many copies to keep (5 to 500)", Foreground = ModernWindow.MutedBrush, Margin = new Thickness(0, 0, 0, 2) });
            p.Children.Add(max);

            var persist = new CheckBox { Content = "Remember the history after the app restarts", IsChecked = Cfg.OptBool("Persist", false), Margin = new Thickness(0, 10, 0, 2) };
            persist.Click += (s, e) =>
            {
                Cfg.SetOpt("Persist", (persist.IsChecked == true).ToString());
                ClipboardService.SaveHistory();         // on: everything is written; off: the file shrinks to just the pinned entries
            };
            p.Children.Add(persist);
            p.Children.Add(new TextBlock { Text = "Off by default: what you copy can include passwords. Pinned entries are always kept. Saved in your Local AppData folder (not OneDrive).",Foreground = ModernWindow.MutedBrush, FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
            return p;
        }

        public override void OnOptionsChanged() { ClipboardService.Trim(); Refresh(); }
    }
}
