**This app has not been thoroughly tested and may have errors. It was built for personal use and simply uploaded to be available for public use.**

# Desktop Widget App

Four small desktop widgets for Windows in one lightweight program: **clipboard history**, an **RSS feed reader**, **sticky notes**, and a **currency tracker**. Each widget is its own resizable, see-through window that you can snap to the others.

![The four widgets side by side, shown with dummy data](Screenshots/Desktop%20Widgets.png)

## The widgets

| Widget | What it does |
|---|---|
| **Clipboard History** | Lists what you copy, newest first. Click an entry to copy it again, pin the ones you want to keep (pinned entries stay at the top and survive "Clear all"), remove single entries. Text only. |
| **RSS Feed** | Headlines from one or more RSS or Atom feeds, merged and sorted by date. Click a headline to open it in your browser. Filter by words to show or hide, and cap how many headlines one feed can contribute. GitHub release feeds (`https://github.com/OWNER/REPO/releases.atom`) show the first bullets of the release notes instead of the bare version number. |
| **Sticky Notes** | Any number of notes in one widget, saved as you type. |
| **Currency** | One currency pair (default EUR/USD, with quick picks for USD/JOD and JPY/USD): today's rate and the change over the last 1, 6 and 12 months. Rates come from the free, key-less [fawazahmed0 currency-api](https://github.com/fawazahmed0/exchange-api). |

## Features

- **Snapping.** Drag a widget next to another one (side by side or stacked) and its edge snaps flush. Snapped widgets move together, but each one resizes on its own. To take one out, hover over it and click the unsnap icon, hold Alt while dragging, or right-click and choose Unsnap from group.
- **Hover icons.** Each widget shows a gear (its settings) and an X (close) when you hover over it.
- **Your colors.** Per widget: window transparency, window color, text color, keep-on-top.
- **Starts with Windows**, and the overall settings (which widgets open at startup) live in one window you can open from the tray icon or the `Widget Settings` shortcut.
- **Tray icon.** Launching the exe again brings every open widget to the front, so you can pin it to the taskbar and use it as a "show my widgets" button.

## Run it

Needs Windows 10 or 11 and the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (or the .NET 8 SDK to build it).

```
cd "Source Code"
dotnet build -c Release -o "..\App"
..\App\DesktopWidgetApp.exe
```

- `DesktopWidgetApp.exe` starts the widgets (or brings them to the front if it is already running).
- `DesktopWidgetApp.exe --settings` opens the overall settings window.
- Settings are stored in `%APPDATA%\Desktop Widget App`, notes in the same folder, pinned clipboard entries in `%LOCALAPPDATA%\Desktop Widget App`.

## Code layout

- `Source Code/Core` — the widget window frame, snapping and group logic (`SnapManager`), settings windows, tray menu.
- `Source Code/Widgets` — the four widgets.
- `Source Code/Theme.xaml`, `ModernTheme.xaml` — styles for the widgets and for the app's own windows.
