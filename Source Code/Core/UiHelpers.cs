using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopWidgetApp
{
    // Small builders so the widgets (which are written in code, not XAML) stay short. Everything takes its colours from the widget window's
    // theme brushes by name ("Fg", "FgDim", ...), so it re-colours itself when the window's colours change.
    internal static class Ui
    {
        public static TextBlock Text(string text, double size = 12, bool dim = false, FontWeight? weight = null)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, dim ? "FgDim" : "Fg");
            return t;
        }

        public static Button Flat(string text, Action click)
        {
            var b = new Button { Content = text };
            b.SetResourceReference(FrameworkElement.StyleProperty, "FlatButton");
            b.Click += (s, e) => click();
            return b;
        }

        public static Button Icon(object glyph, string tip, Action click)          // glyph: an icon-font character, or any element (a drawn icon)
        {
            var b = new Button { Content = glyph, ToolTip = tip };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);          // the glyph is not readable text: name the button for screen readers and tests
            b.SetResourceReference(FrameworkElement.StyleProperty, "IconButton");
            b.Click += (s, e) => click();
            return b;
        }

        public static ScrollViewer Scroll(UIElement child) =>
            new ScrollViewer { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        public static Brush Solid(Color c, byte alpha = 255) => new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
    }
}
