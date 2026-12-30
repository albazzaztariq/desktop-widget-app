using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopWidgetApp
{
    // Method: sticky notes. One widget holds as many notes as you like, shown as small numbered tabs along the top ("+" adds one, the bin icon
    //         deletes the open one). The text saves about half a second after you stop typing, to %APPDATA%\Desktop Widget App\notes.json.
    internal sealed class NotesWidget : WidgetContent
    {
        private sealed class Note { public string Text { get; set; } = ""; }
        private sealed class NotesFile { public List<Note> Notes { get; set; } = new List<Note>(); public int Selected { get; set; } }

        private static string FilePath => Path.Combine(AppSettings.Folder, "notes.json");
        private NotesFile _data = new NotesFile();
        private readonly WrapPanel _tabs = new WrapPanel();
        private readonly TextBox _box = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(2), FontSize = 14 };
        private DispatcherTimer _saveTimer;
        private bool _switching;

        protected override void Build()
        {
            Load();
            if (_data.Notes.Count == 0) _data.Notes.Add(new Note());
            _data.Selected = Math.Max(0, Math.Min(_data.Selected, _data.Notes.Count - 1));

            _box.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
            _box.TextChanged += (s, e) =>
            {
                if (_switching) return;
                _data.Notes[_data.Selected].Text = _box.Text;
                _saveTimer.Stop(); _saveTimer.Start();
            };
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); Save(); };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _tabs.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(_tabs, 0); grid.Children.Add(_tabs);
            Grid.SetRow(_box, 1); grid.Children.Add(_box);
            Child = grid;
            RebuildTabs();
            ShowSelected();
        }

        public override void Shutdown() { _saveTimer?.Stop(); Save(); }

        private void RebuildTabs()
        {
            _tabs.Children.Clear();
            for (int i = 0; i < _data.Notes.Count; i++)
            {
                int index = i;
                var tab = Ui.Flat((i + 1).ToString(), () => Select(index));
                tab.Padding = new Thickness(9, 2, 9, 2); tab.Margin = new Thickness(0, 0, 4, 4); tab.MinWidth = 28;
                if (i == _data.Selected) tab.SetResourceReference(Control.BackgroundProperty, "Line");
                string first = (_data.Notes[i].Text ?? "").Trim().Split('\n').FirstOrDefault() ?? "";
                tab.ToolTip = first.Length == 0 ? "Empty note" : (first.Length > 60 ? first.Substring(0, 60) + "…" : first);
                _tabs.Children.Add(tab);
            }
            var add = Ui.Flat("+", () => { _data.Notes.Add(new Note()); Select(_data.Notes.Count - 1); Save(); });
            add.Padding = new Thickness(9, 2, 9, 2); add.Margin = new Thickness(0, 0, 4, 4); add.ToolTip = "New note";
            _tabs.Children.Add(add);
            var del = Ui.Icon("", "Delete this note", DeleteCurrent);
            del.Margin = new Thickness(4, 0, 0, 4); del.Width = 26; del.Height = 22;
            _tabs.Children.Add(del);
        }

        private void Select(int index)
        {
            _data.Selected = Math.Max(0, Math.Min(index, _data.Notes.Count - 1));
            RebuildTabs(); ShowSelected(); Save();
            _box.Focus();
        }

        private void ShowSelected()
        {
            _switching = true;
            _box.Text = _data.Notes[_data.Selected].Text ?? "";
            _box.CaretIndex = _box.Text.Length;
            _switching = false;
        }

        private void DeleteCurrent()
        {
            var note = _data.Notes[_data.Selected];
            if (!string.IsNullOrWhiteSpace(note.Text) &&
                !ConfirmWindow.Ask(Host, "Delete note", "Delete this note?\n\n" + (note.Text.Length > 120 ? note.Text.Substring(0, 120) + "…" : note.Text), "Delete")) return;
            _data.Notes.RemoveAt(_data.Selected);
            if (_data.Notes.Count == 0) _data.Notes.Add(new Note());
            _data.Selected = Math.Max(0, Math.Min(_data.Selected, _data.Notes.Count - 1));
            RebuildTabs(); ShowSelected(); Save();
        }

        private void Load()
        {
            try { if (File.Exists(FilePath)) _data = JsonSerializer.Deserialize<NotesFile>(File.ReadAllText(FilePath)) ?? new NotesFile(); }
            catch (Exception ex) { Log.Write("notes load: " + ex.Message); }
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(AppSettings.Folder);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) { Log.Write("notes save: " + ex.Message); }
        }
    }
}
