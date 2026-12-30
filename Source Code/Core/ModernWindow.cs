using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DesktopWidgetApp
{
    // Method: the frame shared by all of the app's own windows (the two settings windows, the confirmation box, the colour picker): a rounded
    //         dark card with a soft shadow, a slim title row with a close button, no Windows title bar. Drag the title row to move it,
    //         Escape closes it. Everything inside picks up the dark look from ModernTheme.xaml (buttons, switches, sliders, text boxes).
    // Inputs: the title and the width of the card in device-independent units. Subclasses put their content into Body.
    internal class ModernWindow : Window
    {
        public static readonly Brush TextBrush = Frozen(0xE8, 0xEA, 0xF0);
        public static readonly Brush MutedBrush = Frozen(0x9A, 0xA3, 0xB5);
        public static readonly Brush CardBrush = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        public static readonly Brush LineBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

        private readonly ContentControl _body = new ContentControl { IsTabStop = false };
        private const double ShadowMargin = 14;

        // the app icon (newspaper with pencil), loaded once from the embedded "App Icon.ico"
        public static readonly System.Windows.Media.Imaging.BitmapFrame AppIcon = LoadIcon();

        private static System.Windows.Media.Imaging.BitmapFrame LoadIcon()
        {
            try
            {
                var f = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/App Icon.ico", UriKind.Absolute), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                f.Freeze(); return f;
            }
            catch (Exception ex) { Log.Write("icon load: " + ex.Message); return null; }
        }

        private static Brush Frozen(byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromRgb(r, g, b)); br.Freeze(); return br; }

        protected UIElement Body { set { _body.Content = value; } }

        public ModernWindow(string title, double width, bool showInTaskbar = false)
        {
            Title = title;
            Width = width + ShadowMargin * 2; SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = showInTaskbar;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13;
            UseLayoutRounding = true;
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DesktopWidgetApp;component/ModernTheme.xaml", UriKind.Relative) });
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            Icon = AppIcon;                                              // taskbar / Alt+Tab icon
            var titleText = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(44, 0, 0, 0) };
            var titleIcon = new Image { Source = AppIcon, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            RenderOptions.SetBitmapScalingMode(titleIcon, BitmapScalingMode.HighQuality);
            var close = new Button { Content = "", Style = (Style)Resources["IconButton"], Margin = new Thickness(0, 6, 8, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "Close" };
            System.Windows.Automation.AutomationProperties.SetName(close, "Close window");
            close.Click += (s, e) => Close();

            var titleRow = new Grid { Background = Brushes.Transparent, Height = 40 };
            titleRow.Children.Add(titleIcon); titleRow.Children.Add(titleText);
            titleRow.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } } };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(titleRow, 0); Grid.SetRow(_body, 1);
            grid.Children.Add(titleRow); grid.Children.Add(_body);
            grid.Children.Add(close);                                     // sits above the title row, top right

            Content = new Border
            {
                Margin = new Thickness(ShadowMargin), CornerRadius = new CornerRadius(14), Padding = new Thickness(0, 0, 0, 2),
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x30)),
                BorderBrush = LineBrush, BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5, Color = Colors.Black },
                Child = grid,
            };
            Foreground = TextBrush;
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        }

        // ── small builders used by the settings windows ───────────────────────────

        public static TextBlock Muted(string text, double size = 12) =>
            new TextBlock { Text = text, FontSize = size, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap };

        public static TextBlock SectionTitle(string text) =>
            new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = MutedBrush, Margin = new Thickness(2, 16, 0, 6) };

        // a rounded panel that groups related settings
        public static Border Card(UIElement child) =>
            new Border { Background = CardBrush, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Child = child };

        // label on the left, control on the right
        public static Grid Row(string label, UIElement control, string hint = null)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            left.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            if (hint != null) left.Children.Add(Muted(hint, 11.5));
            Grid.SetColumn(control, 1);
            if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(left); g.Children.Add(control);
            return g;
        }
    }

    // A yes / no question in the app's own look (replaces the grey Windows message box).
    internal sealed class ConfirmWindow : ModernWindow
    {
        public bool Yes { get; private set; }

        private ConfirmWindow(string title, string message, string yesText, string noText) : base(title, 380)
        {
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 4, 20, 18) };
            var no = new Button { Content = noText, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            var yes = new Button { Content = yesText, Style = (Style)Resources["AccentButton"], IsDefault = true };
            no.Click += (s, e) => Close();
            yes.Click += (s, e) => { Yes = true; Close(); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 0, 20, 18) };
            buttons.Children.Add(no); buttons.Children.Add(yes);
            var stack = new StackPanel(); stack.Children.Add(text); stack.Children.Add(buttons);
            Body = stack;
        }

        public static bool Ask(Window owner, string title, string message, string yesText = "Yes", string noText = "Cancel")
        {
            var w = new ConfirmWindow(title, message, yesText, noText);
            if (owner != null && owner.IsLoaded) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            w.ShowDialog();
            return w.Yes;
        }
    }

    // Colour chooser: a palette of ready-made colours, red / green / blue sliders and a hex box, with a preview. Returns null when cancelled.
    internal sealed class ColorPickerWindow : ModernWindow
    {
        private static readonly string[] Palette =
        {
            "#1B1F2A", "#2B2B2B", "#3A3F4B", "#5C6370", "#9AA3B5", "#E8EAF0", "#FFFFFF", "#000000",
            "#F6E27A", "#FFD060", "#FF9F43", "#F0554F", "#E8467C", "#B06AF0", "#6C7BF0", "#4D9EFF",
            "#2EC4D6", "#3CC06B", "#9BD84E", "#C8F0A0", "#FFE9B5", "#CFE8FF", "#E7D4FF", "#FFD4DE",
        };

        private readonly Border _preview = new Border { Height = 40, CornerRadius = new CornerRadius(8), BorderBrush = LineBrush, BorderThickness = new Thickness(1) };
        private readonly Slider _r = Channel(), _g = Channel(), _b = Channel();
        private readonly TextBox _hex = new TextBox { Width = 100, MaxLength = 9 };
        private bool _busy;
        private Color _color;
        public Color? Result { get; private set; }

        private static Slider Channel() => new Slider { Minimum = 0, Maximum = 255, SmallChange = 1, LargeChange = 16 };

        private ColorPickerWindow(Color start) : base("Choose a color", 340)
        {
            var stack = new StackPanel { Margin = new Thickness(18, 4, 18, 18) };

            var grid = new UniformGrid { Columns = 8 };
            foreach (string hex in Palette)
            {
                var c = ColorUtil.Parse(hex, Colors.Gray);
                var sw = new Border { Height = 28, Margin = new Thickness(2), CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(c), BorderBrush = LineBrush, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = hex };
                sw.MouseLeftButtonUp += (s, e) => Set(c);
                grid.Children.Add(sw);
            }
            stack.Children.Add(grid);

            stack.Children.Add(SectionTitle("Fine tune"));
            stack.Children.Add(SliderRow("Red", _r)); stack.Children.Add(SliderRow("Green", _g)); stack.Children.Add(SliderRow("Blue", _b));
            foreach (var s in new[] { _r, _g, _b }) s.ValueChanged += (x, e) => { if (!_busy) Set(Color.FromRgb((byte)_r.Value, (byte)_g.Value, (byte)_b.Value)); };

            var hexRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(_hex, Dock.Right);
            hexRow.Children.Add(_hex); hexRow.Children.Add(new TextBlock { Text = "Hex code", VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush });
            _hex.TextChanged += (s, e) =>
            {
                if (_busy) return;
                var c = ColorUtil.Parse(_hex.Text, Colors.Transparent);
                if (c != Colors.Transparent || _hex.Text.StartsWith("#00")) { _busy = true; _color = c; UpdateControls(false); _busy = false; }
            };
            stack.Children.Add(hexRow);
            _preview.Margin = new Thickness(0, 12, 0, 0);
            stack.Children.Add(_preview);

            var cancel = new Button { Content = "Cancel", Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
            var ok = new Button { Content = "Use this color", Style = (Style)Resources["AccentButton"], IsDefault = true };
            cancel.Click += (s, e) => Close();
            ok.Click += (s, e) => { Result = _color; Close(); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            stack.Children.Add(buttons);
            Body = stack;
            Set(start);
        }

        private static UIElement SliderRow(string name, Slider s)
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = new TextBlock { Text = name, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(s, 1); g.Children.Add(l); g.Children.Add(s);
            return g;
        }

        private void Set(Color c) { _busy = true; _color = c; UpdateControls(true); _busy = false; }

        private void UpdateControls(bool includeHex)
        {
            _r.Value = _color.R; _g.Value = _color.G; _b.Value = _color.B;
            if (includeHex) _hex.Text = ColorUtil.ToHex(_color);
            _preview.Background = new SolidColorBrush(_color);
        }

        public static Color? Pick(Color start)
        {
            var w = new ColorPickerWindow(start);
            var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive && x.IsLoaded);
            if (owner != null) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            w.ShowDialog();
            return w.Result;
        }
    }
}
