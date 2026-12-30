using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DesktopWidgetApp
{
    // Method: the frame around every widget. A borderless, see-through WPF window with a slim title bar. While the mouse is over the window the
    //         title bar shows a gear (settings) and a cross (close). Windows itself does the dragging and edge-resizing (the window answers the
    //         "what is under the mouse" question with caption / border codes), and this class listens to the move/resize messages so
    //         SnapManager can snap windows to each other and keep snapped windows together while one of them is moved or resized.
    // Inputs: the widget's definition and saved config. Outputs: a window; changes to its Config (position, colours...) that WidgetManager saves.
    internal sealed class WidgetWindow : Window
    {
        public const double HeaderHeight = 28;
        public const double ResizeBorder = 6;       // device-independent pixels (the grab zone along each edge; corners are twice as big)

        public WidgetConfig Config { get; }
        public WidgetDef Def { get; }
        public WidgetContent Widget { get; }
        public IntPtr Handle { get; private set; }

        private readonly Border _chrome = new Border();
        private readonly StackPanel _iconBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        private WidgetSettingsWindow _settings;
        private MenuItem _detachItem;
        private readonly Button _unsnap;

        public WidgetWindow(WidgetDef def, WidgetConfig cfg)
        {
            Def = def; Config = cfg;
            Title = def.Title;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -32000; Top = -32000;    // really placed in SourceInitialized, before it is first drawn
            Width = Math.Max(200, cfg.Width); Height = Math.Max(120, cfg.Height);
            MinWidth = 190; MinHeight = 110;
            UseLayoutRounding = true; SnapsToDevicePixels = true; FontFamily = new FontFamily("Segoe UI");

            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DesktopWidgetApp;component/Theme.xaml", UriKind.Relative) });
            ApplyAppearance();

            // title bar: widget name on the left, gear and close on the right (only visible while the mouse is over the window)
            var title = Ui.Text(def.Title, 11.5, dim: true, weight: FontWeights.SemiBold);
            title.Margin = new Thickness(12, 0, 0, 0); title.VerticalAlignment = VerticalAlignment.Center; title.IsHitTestVisible = false; title.TextWrapping = TextWrapping.NoWrap;
            _iconBar.Margin = new Thickness(0, 0, 6, 0);
            var gear = Ui.Icon("", "Settings", OpenSettings);
            var close = Ui.Icon("", "Close this widget", () => Close());
            _unsnap = Ui.Icon(UnsnapIcon(), "Unsnap from the other widgets", Detach);      // only shown while this widget is snapped to others
            _unsnap.Visibility = Visibility.Collapsed;
            _iconBar.Children.Add(_unsnap); _iconBar.Children.Add(gear); _iconBar.Children.Add(close);
            var header = new Grid { Height = HeaderHeight, Background = Brushes.Transparent };
            header.Children.Add(title); header.Children.Add(_iconBar);

            Widget = def.Create();
            var body = new Border { Margin = new Thickness(10, 0, 10, 10), Child = Widget };
            var dock = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header); dock.Children.Add(body);

            _chrome.CornerRadius = new CornerRadius(10); _chrome.BorderThickness = new Thickness(1); _chrome.Child = dock;
            _chrome.ContextMenu = BuildMenu();
            Content = _chrome;
            ApplyAppearance();

            MouseEnter += (s, e) =>
            {
                _unsnap.Visibility = string.IsNullOrEmpty(Config.GroupId) ? Visibility.Collapsed : Visibility.Visible;
                _iconBar.Opacity = 1;
            };
            MouseLeave += (s, e) => _iconBar.Opacity = 0;
            Activated += (s, e) => SnapManager.RaiseGroup(this);
            Widget.Attach(this);
        }

        // ── look ──────────────────────────────────────────────────────────────────

        /// <summary>Applies the window's saved opacity and colours. The opacity only affects the background; text stays fully solid.</summary>
        public void ApplyAppearance()
        {
            Color bg = ColorUtil.Parse(Config.Background, Color.FromRgb(0x1B, 0x1F, 0x2A));
            Color fg = ColorUtil.Parse(Config.Foreground, Colors.White);
            double op = Math.Max(0.1, Math.Min(1.0, Config.Opacity));
            _chrome.Background = Ui.Solid(bg, (byte)Math.Round(op * 255));
            _chrome.BorderBrush = Ui.Solid(fg, 55);
            Resources["Fg"] = Ui.Solid(fg);
            Resources["FgDim"] = Ui.Solid(fg, 165);
            Resources["Hover"] = Ui.Solid(fg, 38);
            Resources["Line"] = Ui.Solid(fg, 70);
            Resources["Accent"] = Ui.Solid(Color.FromRgb(0x4D, 0x9E, 0xFF));
            Topmost = Config.TopMost;
        }

        // Icon for the unsnap button, drawn as lines: two corner brackets pulling apart (top-left and bottom-right) with short burst strokes
        // between them. Content of the button is a Path in the widget's text colour.
        private static UIElement UnsnapIcon()
        {
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M1,5.5 V1 H5.5  M15,10.5 V15 H10.5  M9.6,6.4 L12,4  M6.4,9.6 L4,12  M8,8 L8.01,8"),
                StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = 16, Height = 16, Stretch = Stretch.None,
            };
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Fg");
            return path;
        }

        private ContextMenu BuildMenu()
        {
            var menu = new ContextMenu();
            var settings = new MenuItem { Header = "Settings…" }; settings.Click += (s, e) => OpenSettings();
            _detachItem = new MenuItem { Header = "Unsnap from group" }; _detachItem.Click += (s, e) => Detach();
            var close = new MenuItem { Header = "Close widget" }; close.Click += (s, e) => Close();
            menu.Items.Add(settings); menu.Items.Add(_detachItem); menu.Items.Add(new Separator()); menu.Items.Add(close);
            menu.Opened += (s, e) => _detachItem.IsEnabled = !string.IsNullOrEmpty(Config.GroupId);
            return menu;
        }

        public void OpenSettings()
        {
            if (_settings != null) { _settings.Activate(); return; }
            _settings = new WidgetSettingsWindow(this);
            _settings.Closed += (s, e) => _settings = null;
            _settings.Show();
        }

        /// <summary>Takes this widget out of its snapped group (it keeps its place; it just no longer moves or resizes with the others).</summary>
        public void Detach() => SnapManager.Unsnap(this);

        // ── position ──────────────────────────────────────────────────────────────

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);   // no Alt+Tab entry
            HwndSource.FromHwnd(Handle).AddHook(WndProc);

            RECT r = WidgetManager.PlacementFor(this);
            Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            SnapManager.Register(this);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            SaveBounds();
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            SnapManager.Unregister(this);
            try { Widget.Shutdown(); } catch (Exception ex) { Log.Write("widget shutdown: " + ex.Message); }
            _settings?.Close();
            base.OnClosed(e);
        }

        public void SaveBounds()
        {
            if (Handle == IntPtr.Zero || !Native.GetWindowRect(Handle, out RECT r)) return;
            Config.X = r.Left; Config.Y = r.Top; Config.Width = r.Width; Config.Height = r.Height;
        }

        public int DpiPercent => (int)(Native.GetDpiForWindow(Handle) == 0 ? 96 : Native.GetDpiForWindow(Handle));
        public double DpiScale => DpiPercent / 96.0;

        // ── what Windows asks the window ──────────────────────────────────────────

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case Native.WM_NCHITTEST:
                    handled = true;
                    return (IntPtr)HitTest(lParam);

                case Native.WM_NCLBUTTONDBLCLK:        // a double click on the title bar must not maximise the widget
                    handled = true; return IntPtr.Zero;

                case Native.WM_NCRBUTTONUP:            // right click on the title bar: our menu instead of the system menu
                    handled = true;
                    _chrome.ContextMenu.PlacementTarget = _chrome; _chrome.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                    _chrome.ContextMenu.IsOpen = true;
                    return IntPtr.Zero;

                case Native.WM_SYSCOMMAND:
                    if (((int)wParam & 0xFFF0) == 0xF030 || ((int)wParam & 0xFFF0) == 0xF020) { handled = true; return IntPtr.Zero; }   // no maximise / minimise
                    break;

                case Native.WM_ENTERSIZEMOVE:
                    SnapManager.Begin(this, (Native.GetKeyState(Native.VK_MENU) & 0x8000) != 0);    // Alt held: this widget alone, detached
                    break;

                case Native.WM_MOVING:
                {
                    var r = Marshal.PtrToStructure<RECT>(lParam);
                    SnapManager.Moving(this, ref r);
                    Marshal.StructureToPtr(r, lParam, false);
                    handled = true; return (IntPtr)1;
                }

                case Native.WM_EXITSIZEMOVE:
                    SnapManager.End(this);
                    break;
            }
            return IntPtr.Zero;
        }

        // Which part of the window is under the mouse: resize edges and corners, the title bar (drags the window), or normal content.
        private int HitTest(IntPtr lParam)
        {
            long l = lParam.ToInt64();
            int sx = (short)(l & 0xFFFF), sy = (short)((l >> 16) & 0xFFFF);
            Native.GetWindowRect(Handle, out RECT r);
            int x = sx - r.Left, y = sy - r.Top, w = r.Width, h = r.Height;
            double scale = DpiScale;
            int edge = (int)Math.Ceiling(ResizeBorder * scale), corner = edge * 2;

            if (x < corner && y < corner) return Native.HTTOPLEFT;
            if (x >= w - corner && y < corner) return Native.HTTOPRIGHT;
            if (x < corner && y >= h - corner) return Native.HTBOTTOMLEFT;
            if (x >= w - corner && y >= h - corner) return Native.HTBOTTOMRIGHT;
            if (x < edge) return Native.HTLEFT;
            if (x >= w - edge) return Native.HTRIGHT;
            if (y < edge) return Native.HTTOP;
            if (y >= h - edge) return Native.HTBOTTOM;

            if (y < HeaderHeight * scale)
            {
                // the gear and close buttons stay clickable; the rest of the title bar drags the window
                var hit = VisualTreeHelper.HitTest(this, new Point(x / scale, y / scale));
                for (DependencyObject d = hit?.VisualHit; d != null; d = VisualTreeHelper.GetParent(d))
                    if (d is System.Windows.Controls.Primitives.ButtonBase) return Native.HTCLIENT;
                return Native.HTCAPTION;
            }
            return Native.HTCLIENT;
        }
    }
}
