using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopWidgetApp
{
    // Method: the settings dialog behind a widget's gear icon. Changes apply to the widget live as you make them and are saved when the dialog closes.
    //         Top: window opacity and colours (window and text), always-on-top, open-at-startup. Below that: the widget's own settings, if it has any.
    internal sealed class WidgetSettingsWindow : ModernWindow
    {
        private readonly WidgetWindow _host;
        private readonly WidgetConfig _cfg;
        private TextBox _bgHex, _fgHex;
        private Border _bgSwatch, _fgSwatch;
        private Slider _opacity;
        private TextBlock _opacityText;
        private bool _loading = true;

        public WidgetSettingsWindow(WidgetWindow host) : base(host.Def.Title + " — Settings", 420)
        {
            _host = host; _cfg = host.Config;
            MaxHeight = 800;

            var panel = new StackPanel { Margin = new Thickness(18, 0, 18, 16) };

            // ── look ──
            panel.Children.Add(SectionTitle("Look"));
            var look = new StackPanel();

            _opacity = new Slider { Minimum = 10, Maximum = 100, Value = Math.Round(_cfg.Opacity * 100), TickFrequency = 5, IsSnapToTickEnabled = true, Width = 150 };
            _opacityText = new TextBlock { Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush };
            _opacity.ValueChanged += (s, e) =>
            {
                _opacityText.Text = (int)_opacity.Value + "%";
                if (_loading) return;
                _cfg.Opacity = _opacity.Value / 100.0; _host.ApplyAppearance();
            };
            var opacityBox = new StackPanel { Orientation = Orientation.Horizontal };
            opacityBox.Children.Add(_opacity); opacityBox.Children.Add(_opacityText);
            look.Children.Add(Row("Window opacity", opacityBox, "Lower = more see-through. The text stays solid."));
            look.Children.Add(ColorRow("Window color", c => { _cfg.Background = c; _host.ApplyAppearance(); }, _cfg.Background, out _bgHex, out _bgSwatch));
            look.Children.Add(ColorRow("Text color", c => { _cfg.Foreground = c; _host.ApplyAppearance(); }, _cfg.Foreground, out _fgHex, out _fgSwatch));

            var reset = new Button { Content = "Reset look", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 5, 12, 5) };
            reset.Click += (s, e) =>
            {
                _cfg.Background = _host.Def.DefaultBackground; _cfg.Foreground = _host.Def.DefaultForeground; _cfg.Opacity = 0.85;
                _host.ApplyAppearance(); LoadValues();
            };
            look.Children.Add(reset);
            panel.Children.Add(Card(look));

            // ── behaviour ──
            panel.Children.Add(SectionTitle("Behavior"));
            var behave = new StackPanel();
            var top = new CheckBox { Content = "Keep on top of other windows", IsChecked = _cfg.TopMost, Margin = new Thickness(0, 4, 0, 4) };
            top.Click += (s, e) => { _cfg.TopMost = top.IsChecked == true; _host.ApplyAppearance(); };
            var startup = new CheckBox { Content = "Open this widget when the app starts", IsChecked = _cfg.Enabled, Margin = new Thickness(0, 4, 0, 4) };
            startup.Click += (s, e) => { _cfg.Enabled = startup.IsChecked == true; WidgetManager.Changed(); };
            behave.Children.Add(top); behave.Children.Add(startup);
            panel.Children.Add(Card(behave));

            // ── the widget's own settings ──
            var own = _host.Widget.CreateSettingsPanel();
            if (own != null)
            {
                panel.Children.Add(SectionTitle(host.Def.Title));
                panel.Children.Add(Card(own));
            }

            var close = new Button { Content = "Done", Style = (Style)Resources["AccentButton"], HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Padding = new Thickness(26, 7, 26, 7), IsDefault = true };
            close.Click += (s, e) => Close();
            panel.Children.Add(close);

            Body = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            LoadValues();
            _loading = false;
            Closed += (s, e) => { _host.SaveBounds(); WidgetManager.SaveSettings(); _host.Widget.OnOptionsChanged(); };
        }

        private void LoadValues()
        {
            bool was = _loading; _loading = true;
            _opacity.Value = Math.Round(_cfg.Opacity * 100); _opacityText.Text = (int)_opacity.Value + "%";
            SetColorUi(_bgHex, _bgSwatch, _cfg.Background); SetColorUi(_fgHex, _fgSwatch, _cfg.Foreground);
            _loading = was;
        }

        private static void SetColorUi(TextBox hex, Border swatch, string value)
        {
            hex.Text = value;
            swatch.Background = new SolidColorBrush(ColorUtil.Parse(value, Colors.Gray));
        }

        // swatch (click to open the colour chooser) + hex box
        private UIElement ColorRow(string label, Action<string> apply, string initial, out TextBox hex, out Border swatch)
        {
            var sw = new Border { Width = 30, Height = 26, CornerRadius = new CornerRadius(7), BorderBrush = LineBrush, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = "Choose a color" };
            var box = new TextBox { Width = 88, VerticalContentAlignment = VerticalAlignment.Center };
            SetColorUi(box, sw, initial);
            Action<string> commit = text =>
            {
                var c = ColorUtil.Parse(text, Colors.Transparent);
                if (c == Colors.Transparent && !text.StartsWith("#00")) return;                 // not a colour yet: keep the old one
                sw.Background = new SolidColorBrush(c);
                if (!_loading) apply(ColorUtil.ToHex(c));
            };
            box.LostFocus += (s, e) => { commit(box.Text); box.Text = ColorUtil.ToHex(ColorUtil.Parse(box.Text, Colors.Gray)); };
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) commit(box.Text); };
            sw.MouseLeftButtonUp += (s, e) =>
            {
                var picked = ColorPickerWindow.Pick(ColorUtil.Parse(box.Text, Colors.Gray));
                if (picked == null) return;
                box.Text = ColorUtil.ToHex(picked.Value); commit(box.Text);
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(sw); row.Children.Add(box);
            hex = box; swatch = sw;
            return Row(label, row);
        }
    }
}
