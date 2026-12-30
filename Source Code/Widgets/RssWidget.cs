using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;

namespace DesktopWidgetApp
{
    // Method: headlines from one or more RSS / Atom feeds, newest first. The feeds are fetched in parallel every N minutes (and when you press
    //         the refresh icon), merged and sorted by date. Click a headline to open it in your browser.
    // Options: Feeds (one address per line), RefreshMinutes, MaxItems.
    internal sealed class RssWidget : WidgetContent
    {
        private const string DefaultFeeds = "https://feeds.bbci.co.uk/news/world/rss.xml";
        private static readonly HttpClient Http = CreateClient();
        private readonly StackPanel _list = new StackPanel();
        private readonly TextBlock _status = Ui.Text("", 11, dim: true);
        private DispatcherTimer _timer;
        private bool _loading;

        private sealed class Headline { public string Title, Link, Source, Version; public DateTimeOffset? Date; }

        private static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DesktopWidgetApp/1.0 (+RSS widget)");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml, text/xml, */*");
            return c;
        }

        protected override void Build()
        {
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var refresh = Ui.Icon("", "Refresh now", () => _ = RefreshAsync());
            DockPanel.SetDock(refresh, Dock.Right);
            bar.Children.Add(refresh);
            _status.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(_status);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(bar, 0); grid.Children.Add(bar);
            var scroll = Ui.Scroll(_list); Grid.SetRow(scroll, 1); grid.Children.Add(scroll);
            Child = grid;

            _timer = new DispatcherTimer();
            _timer.Tick += (s, e) => _ = RefreshAsync();
            ApplyTimer();
            _ = RefreshAsync();
        }

        public override void Shutdown() { _timer?.Stop(); }

        private void ApplyTimer()
        {
            _timer.Stop();
            _timer.Interval = TimeSpan.FromMinutes(Math.Max(1, Cfg.OptInt("RefreshMinutes", 15)));
            _timer.Start();
        }

        public override void OnOptionsChanged() { ApplyTimer(); _ = RefreshAsync(); }

        private IEnumerable<string> FeedUrls() =>
            Cfg.Opt("Feeds", DefaultFeeds).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.StartsWith("http", StringComparison.OrdinalIgnoreCase)).Distinct();

        // comma-separated words from an option; a headline is matched by any of them, ignoring case
        private List<string> Keywords(string option) =>
            Cfg.Opt(option, "").Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        private async Task RefreshAsync()
        {
            if (_loading) return;
            _loading = true;
            _status.Text = "Loading…";
            try
            {
                var urls = FeedUrls().ToList();
                if (urls.Count == 0) { _status.Text = "No feed address set. Open this widget's settings (gear)."; return; }
                var results = await Task.WhenAll(urls.Select(FetchFeed));
                var inc = Keywords("Include"); var exc = Keywords("Exclude");
                int perFeed = Math.Max(1, Cfg.OptInt("MaxPerFeed", 8));          // no single feed may fill the list
                var all = results.SelectMany(r => r.items.OrderByDescending(h => h.Date ?? DateTimeOffset.MinValue).Take(perFeed))
                    .Where(h => (inc.Count == 0 || inc.Any(k => h.Title.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) && !exc.Any(k => h.Title.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderByDescending(h => h.Date ?? DateTimeOffset.MinValue).Take(Math.Max(5, Math.Min(200, Cfg.OptInt("MaxItems", 40)))).ToList();
                var failed = results.Where(r => r.error != null).Select(r => r.error).ToList();

                _list.Children.Clear();
                foreach (var h in all) _list.Children.Add(Row(h));
                _status.Text = all.Count == 0
                    ? (failed.Count > 0 ? "Could not load: " + failed[0] : "The feed has no items")
                    : "Updated " + DateTime.Now.ToString("h:mm tt") + (failed.Count > 0 ? $"  ({failed.Count} feed(s) failed)" : "");
                _status.ToolTip = failed.Count > 0 ? string.Join("\n", failed) : null;
            }
            catch (Exception ex) { _status.Text = "Could not load: " + ex.Message; Log.Write("rss: " + ex); }
            finally { _loading = false; }
        }

        private static async Task<(List<Headline> items, string error)> FetchFeed(string url)
        {
            try
            {
                string xml = await Http.GetStringAsync(url);
                var doc = XDocument.Parse(xml.TrimStart('﻿', ' ', '\r', '\n'));
                var items = new List<Headline>();
                var root = doc.Root;
                if (root == null) return (items, url + ": empty");

                XNamespace atom = "http://www.w3.org/2005/Atom";
                if (root.Name.LocalName == "feed")                         // Atom
                {
                    string source = Clean((string)root.Element(atom + "title") ?? new Uri(url).Host);
                    foreach (var e in root.Elements(atom + "entry"))
                    {
                        var link = e.Elements(atom + "link").FirstOrDefault(l => (string)l.Attribute("rel") == null || (string)l.Attribute("rel") == "alternate") ?? e.Element(atom + "link");
                        string title = Clean((string)e.Element(atom + "title")), version = null, src = source;
                        if (source.StartsWith("Release notes from ") && Regex.IsMatch(title, @"^v?\d+(\.\d+)+"))
                        {
                            // a GitHub release: a bare version number says nothing, so use what changed as the headline
                            src = source.Substring("Release notes from ".Length); version = title;
                            string summary = ReleaseSummary((string)e.Element(atom + "content"), out bool onlyBoilerplate);
                            if (onlyBoilerplate) continue;                       // "bug fixes and improvements" only: not news
                            if (summary != null) title = summary;
                        }
                        items.Add(new Headline { Title = title, Version = version, Link = (string)link?.Attribute("href"), Source = src, Date = ParseDate((string)e.Element(atom + "updated") ?? (string)e.Element(atom + "published")) });
                    }
                }
                else                                                         // RSS 2.0 / RDF
                {
                    var channel = root.Element("channel") ?? root;
                    string source = Clean((string)channel.Element("title") ?? new Uri(url).Host);
                    foreach (var e in root.Descendants().Where(x => x.Name.LocalName == "item"))
                    {
                        string date = (string)e.Elements().FirstOrDefault(x => x.Name.LocalName == "pubDate") ?? (string)e.Elements().FirstOrDefault(x => x.Name.LocalName == "date");
                        items.Add(new Headline { Title = Clean((string)e.Elements().FirstOrDefault(x => x.Name.LocalName == "title")), Link = ((string)e.Elements().FirstOrDefault(x => x.Name.LocalName == "link"))?.Trim(), Source = source, Date = ParseDate(date) });
                    }
                }
                return (items.Where(h => !string.IsNullOrWhiteSpace(h.Title)).ToList(), null);
            }
            catch (Exception ex) { return (new List<Headline>(), url + ": " + ex.Message); }
        }

        // first one or two bullet points of a release's notes, joined with "; " and cut to about 170 characters. Returns null when the notes have no
        // bullet list (the caller then keeps the version number). onlyBoilerplate is true when every bullet is a generic "bug fixes" line.
        private static string ReleaseSummary(string html, out bool onlyBoilerplate)
        {
            onlyBoilerplate = false;
            if (string.IsNullOrWhiteSpace(html)) return null;
            var bullets = Regex.Matches(html, @"<li>(.*?)</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Cast<Match>()
                .Select(m => Regex.Replace(Clean(m.Groups[1].Value), @"\s+", " ")).Where(s => s.Length > 0).ToList();
            if (bullets.Count == 0) return null;
            var real = bullets.Where(b => !Regex.IsMatch(b, @"^(minor )?(bug ?fix(es)?|fixes)( and (reliability|stability|performance|other) improvements)?\.?$", RegexOptions.IgnoreCase)).ToList();
            if (real.Count == 0) { onlyBoilerplate = true; return null; }
            string text = string.Join("; ", real.Take(2));
            return text.Length > 170 ? text.Substring(0, 167).TrimEnd() + "…" : text;
        }

        private static string Clean(string s) => s == null ? "" : Regex.Replace(WebUtility.HtmlDecode(s), "<[^>]+>", "").Trim();

        private static DateTimeOffset? ParseDate(string s) =>
            !string.IsNullOrWhiteSpace(s) && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTimeOffset?)null;

        private static string Ago(DateTimeOffset? d)
        {
            if (d == null) return "";
            var span = DateTimeOffset.Now - d.Value;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return (int)span.TotalMinutes + " min ago";
            if (span.TotalHours < 24) return (int)span.TotalHours + " h ago";
            if (span.TotalDays < 7) return (int)span.TotalDays + " d ago";
            return d.Value.ToLocalTime().ToString("MMM d");
        }

        private UIElement Row(Headline h)
        {
            var title = Ui.Text(h.Title, 13, weight: FontWeights.SemiBold);
            title.MaxHeight = 52; title.TextTrimming = TextTrimming.CharacterEllipsis;
            var meta = Ui.Text((h.Source.Length > 30 ? h.Source.Substring(0, 30) + "…" : h.Source) + (h.Version != null ? "  ·  " + h.Version : "") + (h.Date != null ? "  ·  " + Ago(h.Date) : ""), 10.5, dim: true);
            meta.TextWrapping = TextWrapping.NoWrap; meta.TextTrimming = TextTrimming.CharacterEllipsis;
            var stack = new StackPanel(); stack.Children.Add(title); stack.Children.Add(meta);
            var card = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 3), Background = Brushes.Transparent, Child = stack, Cursor = Cursors.Hand, ToolTip = h.Title };
            card.MouseEnter += (s, e) => card.SetResourceReference(Border.BackgroundProperty, "Hover");
            card.MouseLeave += (s, e) => card.Background = Brushes.Transparent;
            card.MouseLeftButtonUp += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(h.Link)) return;
                try { Process.Start(new ProcessStartInfo(h.Link) { UseShellExecute = true }); } catch (Exception ex) { Log.Write("open link: " + ex.Message); }
            };
            return card;
        }

        public override UIElement CreateSettingsPanel()
        {
            var p = new StackPanel();
            p.Children.Add(new TextBlock { Text = "Feed addresses (RSS or Atom), one per line", Foreground = ModernWindow.MutedBrush, Margin = new Thickness(0, 0, 0, 2) });
            var feeds = new TextBox { Text = Cfg.Opt("Feeds", DefaultFeeds), AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(4) };
            feeds.LostFocus += (s, e) => { Cfg.SetOpt("Feeds", feeds.Text.Trim()); OnOptionsChanged(); };
            p.Children.Add(feeds);

            foreach (var (opt, label, hint) in new[] { ("Include", "Only show headlines containing", "e.g. release, launches, outperforms, benchmark, new model (empty = show everything)"), ("Exclude", "Hide headlines containing", "e.g. interview, podcast, weblog") })
            {
                p.Children.Add(new TextBlock { Text = label + " (separate words with commas)", Foreground = ModernWindow.MutedBrush, Margin = new Thickness(0, 10, 0, 2) });
                var box = new TextBox { Text = Cfg.Opt(opt, ""), Padding = new Thickness(4) };
                string key = opt;
                box.LostFocus += (s, e) => { Cfg.SetOpt(key, box.Text.Trim()); OnOptionsChanged(); };
                p.Children.Add(box);
                p.Children.Add(new TextBlock { Text = hint, Foreground = ModernWindow.MutedBrush, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var minutes = new TextBox { Text = Cfg.Opt("RefreshMinutes", "15"), Width = 50, Padding = new Thickness(4, 2, 4, 2) };
            var max = new TextBox { Text = Cfg.Opt("MaxItems", "40"), Width = 50, Padding = new Thickness(4, 2, 4, 2) };
            minutes.LostFocus += (s, e) => { if (int.TryParse(minutes.Text, out int n)) { n = Math.Max(1, Math.Min(1440, n)); Cfg.SetOpt("RefreshMinutes", n.ToString()); minutes.Text = n.ToString(); OnOptionsChanged(); } };
            max.LostFocus += (s, e) => { if (int.TryParse(max.Text, out int n)) { n = Math.Max(5, Math.Min(200, n)); Cfg.SetOpt("MaxItems", n.ToString()); max.Text = n.ToString(); OnOptionsChanged(); } };
            row.Children.Add(new TextBlock { Text = "Refresh every", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(minutes);
            row.Children.Add(new TextBlock { Text = "min     Show", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
            row.Children.Add(max);
            row.Children.Add(new TextBlock { Text = "headlines", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
            p.Children.Add(row);

            var perFeedRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var perFeed = new TextBox { Text = Cfg.Opt("MaxPerFeed", "8"), Width = 50, Padding = new Thickness(4, 2, 4, 2) };
            perFeed.LostFocus += (s, e) => { if (int.TryParse(perFeed.Text, out int n)) { n = Math.Max(1, Math.Min(200, n)); Cfg.SetOpt("MaxPerFeed", n.ToString()); perFeed.Text = n.ToString(); OnOptionsChanged(); } };
            perFeedRow.Children.Add(new TextBlock { Text = "At most", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            perFeedRow.Children.Add(perFeed);
            perFeedRow.Children.Add(new TextBlock { Text = "headlines from any one feed", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
            p.Children.Add(perFeedRow);
            return p;
        }
    }
}
