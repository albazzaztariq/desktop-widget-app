using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;
using Polygon = System.Windows.Shapes.Polygon;
using Polyline = System.Windows.Shapes.Polyline;
using Shape = System.Windows.Shapes.Shape;
using System.Windows.Threading;

namespace DesktopWidgetApp
{
    // Method: one currency pair (default EUR to USD). Shows today's rate, and how far it is up or down compared with 1 month, 6 months and
    //         12 months ago (percent change and the old rate). Rates come from the free, key-less "fawazahmed0 currency-api" (daily rates,
    //         about 200 currencies including KZT, JOD and crypto) through the jsDelivr CDN, with the Cloudflare Pages mirror as a fallback.
    //         Past rates never change, so they are cached on disk and fetched only once.
    //         "Up" means the first currency buys more of the second than it did then.
    // Options: Base, Quote (3-letter codes), RefreshMinutes.
    internal sealed class CurrencyWidget : WidgetContent
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly Dictionary<string, double> Cache = LoadCache();
        private static string CacheFile => Path.Combine(AppSettings.Folder, "currency-cache.json");

        private readonly TextBlock _pair = Ui.Text("", 12, dim: true, weight: FontWeights.SemiBold);
        private readonly TextBlock _rate = Ui.Text("…", 32, weight: FontWeights.Bold);
        private readonly TextBlock _sub = Ui.Text("", 11.5, dim: true);
        private readonly TextBlock _status = Ui.Text("", 10.5, dim: true);
        private readonly List<(TextBlock change, TextBlock old)> _rows = new List<(TextBlock, TextBlock)>();
        private static readonly (string label, int months)[] Periods = { ("1 month", 1), ("6 months", 6), ("12 months", 12) };
        private readonly Canvas _chart = new Canvas { Height = 64, ClipToBounds = true };
        private readonly TextBlock _chartNote = Ui.Text("", 10.5, dim: true);
        private List<double?> _series = new List<double?>();        // monthly rates, oldest first, last = today
        private DispatcherTimer _timer;
        private bool _loading;

        private string Base => Cfg.Opt("Base", "EUR").Trim().ToLowerInvariant();
        private string Quote => Cfg.Opt("Quote", "USD").Trim().ToLowerInvariant();

        // one-click choices in the settings; EUR/USD is the default
        private static readonly (string b, string q)[] Presets = { ("EUR", "USD"), ("USD", "JOD"), ("JPY", "USD") };

        protected override void Build()
        {
            var refresh = Ui.Icon("", "Refresh now", () => _ = RefreshAsync());
            refresh.HorizontalAlignment = HorizontalAlignment.Right;
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _pair.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(refresh, 1);
            top.Children.Add(_pair); top.Children.Add(refresh);

            var rows = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < Periods.Length; i++)
            {
                rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = Ui.Text(Periods[i].label, 12.5, dim: true); label.Margin = new Thickness(0, 3, 0, 3);
                var change = Ui.Text("…", 13, weight: FontWeights.SemiBold); change.Margin = new Thickness(0, 3, 8, 3);
                var old = Ui.Text("", 11, dim: true); old.Margin = new Thickness(0, 4, 0, 3); old.TextWrapping = TextWrapping.NoWrap;
                Grid.SetRow(label, i); Grid.SetRow(change, i); Grid.SetRow(old, i); Grid.SetColumn(change, 1); Grid.SetColumn(old, 2);
                rows.Children.Add(label); rows.Children.Add(change); rows.Children.Add(old);
                _rows.Add((change, old));
            }

            var stack = new StackPanel();
            stack.Children.Add(top); stack.Children.Add(_rate); stack.Children.Add(_sub); stack.Children.Add(rows);
            _chart.Margin = new Thickness(0, 12, 0, 0);
            _chart.SizeChanged += (s, e) => DrawChart();
            stack.Children.Add(_chart);
            _chartNote.Margin = new Thickness(0, 4, 0, 0); stack.Children.Add(_chartNote);
            _status.Margin = new Thickness(0, 8, 0, 0); stack.Children.Add(_status);
            Child = Ui.Scroll(stack);                      // scrolls instead of cutting rows off when the widget is made small

            _timer = new DispatcherTimer();
            _timer.Tick += (s, e) => _ = RefreshAsync();
            ApplyTimer();
            _ = RefreshAsync();
        }

        public override void Shutdown() { _timer?.Stop(); }

        private void ApplyTimer()
        {
            _timer.Stop();
            _timer.Interval = TimeSpan.FromMinutes(Math.Max(5, Cfg.OptInt("RefreshMinutes", 30)));
            _timer.Start();
        }

        public override void OnOptionsChanged() { ApplyTimer(); _ = RefreshAsync(); }

        private async Task RefreshAsync()
        {
            if (_loading) return;
            _loading = true;
            string b = Base, q = Quote;
            _pair.Text = b.ToUpperInvariant() + "  →  " + q.ToUpperInvariant();
            _status.Text = "Loading…";
            try
            {
                double? now = await GetRate("latest", b, q);
                if (now == null) { _status.Text = $"Could not get the {b.ToUpperInvariant()}/{q.ToUpperInvariant()} rate (offline, or unknown currency code)."; _rate.Text = "—"; return; }
                _rate.Text = Format(now.Value);
                _sub.Text = $"1 {b.ToUpperInvariant()} = {Format(now.Value)} {q.ToUpperInvariant()}";

                // one rate per month for the past 12 months (cached once fetched); the 1, 6 and 12 month rows and the chart both use these
                var monthly = await Task.WhenAll(Enumerable.Range(1, 12).Select(m => Historical(b, q, DateTime.Today.AddMonths(-m))));
                _series = new List<double?>(monthly.Reverse());       // oldest first
                _series.Add(now.Value);
                DrawChart();
                var past = Periods.Select(p => monthly[p.months - 1]).ToArray();
                for (int i = 0; i < Periods.Length; i++)
                {
                    var (change, old) = _rows[i];
                    if (past[i] == null) { change.Text = "no data"; old.Text = ""; change.SetResourceReference(TextBlock.ForegroundProperty, "FgDim"); continue; }
                    double pct = (now.Value / past[i].Value - 1) * 100;
                    bool up = pct > 0.005, down = pct < -0.005;
                    change.Text = (up ? "▲ +" : down ? "▼ " : "• ") + pct.ToString("0.00", CultureInfo.InvariantCulture) + "%";
                    change.Foreground = up ? new SolidColorBrush(Color.FromRgb(0x3C, 0xC0, 0x6B)) : down ? new SolidColorBrush(Color.FromRgb(0xF0, 0x55, 0x4F)) : (Brush)Host.Resources["FgDim"];
                    old.Text = Format(past[i].Value) + " → " + Format(now.Value);
                    change.ToolTip = $"{Periods[i].label} ago ({DateTime.Today.AddMonths(-Periods[i].months):MMM d, yyyy}): 1 {b.ToUpperInvariant()} was {Format(past[i].Value)} {q.ToUpperInvariant()}";
                }
                _status.Text = "Updated " + DateTime.Now.ToString("h:mm tt") + "  ·  ▲ = " + b.ToUpperInvariant() + " buys more " + q.ToUpperInvariant() + " than then";
            }
            catch (Exception ex) { _status.Text = "Could not update: " + ex.Message; Log.Write("currency: " + ex); }
            finally { _loading = false; }
        }

        // line chart of the last 12 months (one point per month), with the highest and lowest month named underneath
        private void DrawChart()
        {
            _chart.Children.Clear();
            var pts = _series.Select((v, i) => (v, i)).Where(t => t.v != null).ToList();
            if (pts.Count < 2 || _chart.ActualWidth < 20) { _chartNote.Text = ""; return; }
            double min = pts.Min(t => t.v.Value), max = pts.Max(t => t.v.Value);
            double w = _chart.ActualWidth, h = _chart.Height, pad = 6;
            double span = max - min;
            Func<int, double> x = i => pad + (w - 2 * pad) * i / (_series.Count - 1);
            Func<double, double> y = v => span < 1e-12 ? h / 2 : pad + (h - 2 * pad) * (1 - (v - min) / span);

            var line = new Polyline { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            line.SetResourceReference(Shape.StrokeProperty, "Accent");
            foreach (var t in pts) line.Points.Add(new Point(x(t.i), y(t.v.Value)));
            var area = new Polygon { Opacity = 0.12 };
            area.SetResourceReference(Shape.FillProperty, "Accent");
            area.Points.Add(new Point(x(pts[0].i), h));
            foreach (var p in line.Points) area.Points.Add(p);
            area.Points.Add(new Point(x(pts[pts.Count - 1].i), h));
            _chart.Children.Add(area); _chart.Children.Add(line);
            var last = line.Points[line.Points.Count - 1];
            var dot = new Ellipse { Width = 7, Height = 7 };
            dot.SetResourceReference(Shape.FillProperty, "Accent");
            Canvas.SetLeft(dot, last.X - 3.5); Canvas.SetTop(dot, last.Y - 3.5); _chart.Children.Add(dot);

            var hi = pts.First(t => t.v == max); var lo = pts.First(t => t.v == min);
            DateTime Month(int i) => DateTime.Today.AddMonths(i - (_series.Count - 1));
            _chartNote.Text = span < 1e-12
                ? $"Last 12 months: no movement ({Format(max)})"
                : $"Last 12 months: high {Format(max)} ({Month(hi.i):MMM yyyy}), low {Format(min)} ({Month(lo.i):MMM yyyy})";
        }

        private static string Format(double v) => v >= 100 ? v.ToString("N2", CultureInfo.InvariantCulture) : v >= 1 ? v.ToString("0.0000", CultureInfo.InvariantCulture) : v.ToString("0.00000", CultureInfo.InvariantCulture);

        // rate of 1 base in quote. version = "latest" or a date (yyyy-MM-dd); two mirrors of the same data
        private static async Task<double?> GetRate(string version, string b, string q)
        {
            string[] urls =
            {
                $"https://cdn.jsdelivr.net/npm/@fawazahmed0/currency-api@{version}/v1/currencies/{b}.json",
                $"https://{version}.currency-api.pages.dev/v1/currencies/{b}.json",
            };
            foreach (var url in urls)
            {
                try
                {
                    using (var doc = JsonDocument.Parse(await Http.GetStringAsync(url)))
                        if (doc.RootElement.TryGetProperty(b, out var table) && table.TryGetProperty(q, out var v)) return v.GetDouble();
                }
                catch { /* try the next mirror */ }
            }
            return null;
        }

        // the rate on a past date (cached forever); a day with no file falls back to the day before, up to 3 days
        private static async Task<double?> Historical(string b, string q, DateTime date)
        {
            for (int back = 0; back < 4; back++)
            {
                string day = date.AddDays(-back).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string key = $"{b}|{q}|{day}";
                lock (Cache) { if (Cache.TryGetValue(key, out double hit)) return hit; }
                double? r = await GetRate(day, b, q);
                if (r != null)
                {
                    lock (Cache) { Cache[key] = r.Value; SaveCache(); }
                    return r;
                }
            }
            return null;
        }

        private static Dictionary<string, double> LoadCache()
        {
            try { if (File.Exists(CacheFile)) return JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(CacheFile)) ?? new Dictionary<string, double>(); }
            catch { }
            return new Dictionary<string, double>();
        }

        private static void SaveCache()
        {
            try { Directory.CreateDirectory(AppSettings.Folder); File.WriteAllText(CacheFile, JsonSerializer.Serialize(Cache)); } catch { }
        }

        // ── settings ──────────────────────────────────────────────────────────────

        public override UIElement CreateSettingsPanel()
        {
            var p = new StackPanel();
            var names = new TextBlock { Foreground = ModernWindow.MutedBrush, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            var baseBox = new TextBox { Text = Base.ToUpperInvariant(), Width = 70, CharacterCasing = CharacterCasing.Upper, Padding = new Thickness(4, 2, 4, 2), MaxLength = 10 };
            var quoteBox = new TextBox { Text = Quote.ToUpperInvariant(), Width = 70, CharacterCasing = CharacterCasing.Upper, Padding = new Thickness(4, 2, 4, 2), MaxLength = 10 };
            var swap = new Button { Content = "⇄ Swap", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(10, 0, 0, 0) };

            Action apply = () =>
            {
                string b = baseBox.Text.Trim().ToLowerInvariant(), q = quoteBox.Text.Trim().ToLowerInvariant();
                if (b.Length < 2 || q.Length < 2 || b == q) { names.Text = "Enter two different currency codes, for example USD and EUR."; return; }
                Cfg.SetOpt("Base", b.ToUpperInvariant()); Cfg.SetOpt("Quote", q.ToUpperInvariant());
                names.Text = "Saved. Look up codes: 3-letter ISO codes such as USD, EUR, GBP, JPY, KZT, JOD, AED, TRY, CHF; crypto such as BTC also works.";
                OnOptionsChanged();
            };
            baseBox.LostFocus += (s, e) => apply(); quoteBox.LostFocus += (s, e) => apply();
            swap.Click += (s, e) => { string t = baseBox.Text; baseBox.Text = quoteBox.Text; quoteBox.Text = t; apply(); };

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = "From", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(baseBox);
            row.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) });
            row.Children.Add(quoteBox); row.Children.Add(swap);
            p.Children.Add(new TextBlock { Text = "Quick pick", Foreground = ModernWindow.MutedBrush, Margin = new Thickness(0, 0, 0, 4) });
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var (pb, pq) in Presets)
            {
                var chip = new Button { Content = pb + " / " + pq, Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(12, 5, 12, 5) };
                string cb = pb, cq = pq;
                chip.Click += (s, e) => { baseBox.Text = cb; quoteBox.Text = cq; apply(); };
                chips.Children.Add(chip);
            }
            p.Children.Add(chips);
            p.Children.Add(new TextBlock { Text = "Or type any pair (3-letter codes)", Foreground = ModernWindow.MutedBrush, Margin = new Thickness(0, 0, 0, 4) });
            p.Children.Add(row);
            names.Text = "3-letter ISO codes such as USD, EUR, GBP, JPY, KZT, JOD, AED, TRY, CHF; crypto such as BTC also works.";
            p.Children.Add(names);

            var minutes = new TextBox { Text = Cfg.Opt("RefreshMinutes", "30"), Width = 50, Padding = new Thickness(4, 2, 4, 2) };
            minutes.LostFocus += (s, e) => { if (int.TryParse(minutes.Text, out int n)) { n = Math.Max(5, Math.Min(1440, n)); Cfg.SetOpt("RefreshMinutes", n.ToString()); minutes.Text = n.ToString(); ApplyTimer(); } };
            var mrow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            mrow.Children.Add(new TextBlock { Text = "Refresh every", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            mrow.Children.Add(minutes);
            mrow.Children.Add(new TextBlock { Text = "minutes (daily rates, so this changes little)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Foreground = ModernWindow.MutedBrush });
            p.Children.Add(mrow);
            return p;
        }
    }
}
