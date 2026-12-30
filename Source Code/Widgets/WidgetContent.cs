using System.Windows;
using System.Windows.Controls;

namespace DesktopWidgetApp
{
    // Method: the base of every widget. A widget is only the content shown inside a WidgetWindow; the window supplies the frame, the title
    //         bar with the gear and close icons, dragging, resizing, snapping and the colours. Widgets are built in code.
    internal abstract class WidgetContent : Border
    {
        protected WidgetWindow Host { get; private set; }
        protected WidgetConfig Cfg => Host.Config;

        public void Attach(WidgetWindow host)
        {
            Host = host;
            Build();
        }

        protected abstract void Build();

        /// <summary>This widget's own settings (feed address, currency pair, ...), shown under the colour settings. Null = none.</summary>
        public virtual UIElement CreateSettingsPanel() => null;

        /// <summary>Called after the user changed one of the widget's own options.</summary>
        public virtual void OnOptionsChanged() { }

        public virtual void Shutdown() { }
    }
}
