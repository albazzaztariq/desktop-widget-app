using System;
using System.Linq;
using System.Threading;
using System.Windows;

namespace DesktopWidgetApp
{
    // Method: entry point. Only one copy runs. Launching again (or the "Widget Settings" shortcut, which passes --settings) does not start a
    //         second app: it signals the running one to show its settings window. With --settings and nothing running, the app starts with
    //         ONLY the settings window and quits when that is closed (unless a widget was opened from it).
    //         --startup is what Windows passes at login; it just opens the widgets that are set to start.
    //         Launching the exe again with no option (e.g. the icon pinned to the taskbar) brings all open widgets to the front.
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool settingsOnly = args.Contains("--settings");
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "DesktopWidgetApp.ShowSettings");
            var front = new EventWaitHandle(false, EventResetMode.AutoReset, "DesktopWidgetApp.BringToFront");
            using (var single = new Mutex(true, "DesktopWidgetApp.SingleInstance", out bool first))
            {
                if (!first)
                {
                    // --settings (the Widget Settings shortcut): the running copy shows its settings window.
                    // Anything else (the pinned taskbar icon, the exe itself): the running copy brings every open widget to the front.
                    (settingsOnly ? signal : front).Set();
                    return 0;
                }

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write("unhandled: " + e.Exception); e.Handled = true; };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("fatal: " + e.ExceptionObject);
                app.Startup += (s, e) => WidgetManager.Start(settingsOnly, signal, front);
                return app.Run();
            }
        }
    }
}
