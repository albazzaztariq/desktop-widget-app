using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopWidgetApp
{
    // Method: the overall settings, as one window: whether the app starts with Windows, which widgets open when it starts, and a button to open
    //         or close each widget right now (so a widget closed with its X can come back), plus each widget's own settings.
    //         This is also what the "Widget Settings" shortcut in the app's folder opens.
    internal sealed class OverallSettingsWindow : ModernWindow
    {
        private readonly StackPanel _rows = new StackPanel();

        public OverallSettingsWindow() : base("Desktop Widget App — Settings", 600, showInTaskbar: true)
        {
            var root = new StackPanel { Margin = new Thickness(20, 0, 20, 18) };
            root.Children.Add(new TextBlock { Text = "Desktop Widgets", FontSize = 22, FontWeight = FontWeights.SemiBold });
            var intro = Muted("Closing a widget with its X only closes it for now. Whether it opens next time is set with the switch below.");
            intro.Margin = new Thickness(0, 4, 0, 6);
            root.Children.Add(intro);

            var winStart = new CheckBox { Content = "Start Desktop Widget App when Windows starts", IsChecked = WidgetManager.Settings.StartWithWindows, Margin = new Thickness(0, 4, 0, 4) };
            winStart.Click += (s, e) => { WidgetManager.Settings.StartWithWindows = winStart.IsChecked == true; WidgetManager.ApplyStartupRegistration(); WidgetManager.SaveSettings(); };
            root.Children.Add(SectionTitle("General"));
            root.Children.Add(Card(winStart));

            root.Children.Add(SectionTitle("Widgets"));
            root.Children.Add(Card(_rows));

            var reset = new Button { Content = "Reset widget positions", Margin = new Thickness(0, 0, 8, 0) };
            reset.Click += (s, e) =>
            {
                if (ConfirmWindow.Ask(this, "Reset positions", "Put every widget back in its starting place and take them out of snapped groups?", "Reset"))
                    WidgetManager.ResetPositions();
            };
            var quit = new Button { Content = "Quit Desktop Widget App" };
            quit.Click += (s, e) => WidgetManager.Exit();
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
            tools.Children.Add(reset); tools.Children.Add(quit);
            root.Children.Add(tools);

            Body = root;
            Rebuild();
            WidgetManager.StateChanged += Rebuild;
            Closed += (s, e) => WidgetManager.StateChanged -= Rebuild;
        }

        // one row per widget: switch "opens at startup" + name and description, Open / Close, Settings
        private void Rebuild()
        {
            _rows.Children.Clear();
            for (int i = 0; i < WidgetManager.Defs.Count; i++)
            {
                var def = WidgetManager.Defs[i];
                string id = def.Id;
                var cfg = WidgetManager.Settings.Get(id);
                var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var startup = new CheckBox { IsChecked = cfg.Enabled, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Opens when the app starts" };
                System.Windows.Automation.AutomationProperties.SetName(startup, def.Title + " opens at startup");
                startup.Click += (s, e) => { cfg.Enabled = startup.IsChecked == true; WidgetManager.SaveSettings(); };
                Grid.SetColumn(startup, 0); startup.Margin = new Thickness(0, 0, 14, 0);
                row.Children.Add(startup);

                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                name.Children.Add(new TextBlock { Text = def.Title, FontWeight = FontWeights.SemiBold });
                name.Children.Add(Muted(def.Description, 11.5));
                Grid.SetColumn(name, 1); row.Children.Add(name);

                var toggle = new Button { Content = WidgetManager.IsOpen(id) ? "Close" : "Open now", Width = 84, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 5, 8, 5) };
                System.Windows.Automation.AutomationProperties.SetName(toggle, (WidgetManager.IsOpen(id) ? "Close " : "Open now ") + def.Title);
                toggle.Click += (s, e) => WidgetManager.Toggle(id);
                Grid.SetColumn(toggle, 2); row.Children.Add(toggle);

                var settings = new Button { Content = "Settings", VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 5, 12, 5) };
                System.Windows.Automation.AutomationProperties.SetName(settings, def.Title + " settings");
                settings.Click += (s, e) => { WidgetManager.OpenWidget(id); if (WidgetManager.Open.TryGetValue(id, out var w)) w.OpenSettings(); };
                Grid.SetColumn(settings, 3); row.Children.Add(settings);

                _rows.Children.Add(row);
                if (i < WidgetManager.Defs.Count - 1) _rows.Children.Add(new Separator { Margin = new Thickness(0) });
            }
        }
    }
}
