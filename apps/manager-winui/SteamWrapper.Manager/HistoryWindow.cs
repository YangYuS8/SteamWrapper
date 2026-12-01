using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using SteamWrapper.Application.Localization;
using SteamWrapper.Application.Services;
using Windows.UI;

namespace SteamWrapper.Manager;

internal sealed class HistoryWindow : Window
{
    private readonly Localizer strings;
    private readonly PlayHistoryReader reader;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly ComboBox games = new(), mode = new();
    private readonly StackPanel calendar = new() { Spacing = 6 }, details = new() { Spacing = 8 };
    private readonly TextBlock period = Label(19), summary = Label(18), live = Label(14), dayHeading = Label(18);
    private double annualCellWidth = 13;
    private DateOnly view = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly? selection;
    private IReadOnlyList<PlaySession> sessions = [];
    private bool loading, closed;
    private readonly StackPanel legend = new() { Spacing = 6, Orientation = Orientation.Horizontal };
    private readonly Dictionary<uint, SolidColorBrush> brushes = [];
    private HeatmapPalette Palette => calendar.ActualTheme == ElementTheme.Dark ? HeatmapPalette.Dark : HeatmapPalette.Light;
    private SolidColorBrush BrushFor(uint rgb)
    {
        if (!brushes.TryGetValue(rgb, out var brush))
            brushes[rgb] = brush = new SolidColorBrush(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        return brush;
    }
    private static TextBlock Label(double size) => new() { FontSize = size, TextWrapping = TextWrapping.Wrap };
    private string Duration(TimeSpan t) => string.Format(strings["PlayDuration"], (int)t.TotalHours, t.Minutes);

    public HistoryWindow(string directory, Localizer strings)
    {
        reader = new(directory);
        this.strings = strings;
        Title = strings["PlayHistory"];
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "steamwrapper.ico"));
        var wrapper = new StackPanel { Padding = new Thickness(28), Spacing = 18 };
        wrapper.Language = strings.Language;
        var title = Label(30);
        title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        title.Text = Title;
        wrapper.Children.Add(title);
        wrapper.Children.Add(live);
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        games.Header = strings["GameFilter"];
        games.MaxWidth = 320;
        games.Items.Add(new ComboBoxItem { Content = strings["AllGames"] });
        games.SelectedIndex = 0;
        mode.Header = strings["Calendar"];
        mode.Items.Add(strings["YearView"]);
        mode.Items.Add(strings["MonthView"]);
        mode.SelectedIndex = 0;
        filters.Children.Add(games);
        filters.Children.Add(mode);
        wrapper.Children.Add(filters);
        wrapper.Children.Add(summary);
        var nav = new StackPanel { Spacing = 12, Orientation = Orientation.Horizontal };
        foreach (var delta in new[] { -1, 1 })
        {
            var b = new Button { Content = delta < 0 ? "‹" : "›", FontSize = 19 };
            AutomationProperties.SetName(b, strings[delta < 0 ? "Earlier" : "Later"]);
            b.Click += (_, _) => { if ((view.Year <= 2 && delta < 0) || (view.Year >= 9998 && delta > 0)) return;
                view = mode.SelectedIndex == 0 ? view.AddYears(delta) : view.AddMonths(delta); selection = null; Render(); };
            nav.Children.Add(b);
        }
        period.VerticalAlignment = VerticalAlignment.Center;
        nav.Children.Add(period);
        wrapper.Children.Add(nav);
        var calendarViewport = new ScrollViewer { Content = calendar, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        calendarViewport.SizeChanged += (_, e) =>
        {
            // Leave space for weekday labels and the inter-column gaps. A narrow window
            // can still scroll once shrinking the day buttons would make them unreadable.
            var width = Math.Clamp(Math.Floor((e.NewSize.Width - 26) / 54) - 2, 9, 13);
            if (annualCellWidth == width) return;
            annualCellWidth = width;
            if (mode.SelectedIndex == 0) Render();
        };
        wrapper.Children.Add(calendarViewport);
        wrapper.Children.Add(legend);
        wrapper.Children.Add(dayHeading);
        wrapper.Children.Add(details);
        Content = new ScrollViewer { Content = wrapper, Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["PlayHistoryScrollStyle"] };
        calendar.ActualThemeChanged += (_, _) => { RenderLegend(); Render(); };
        games.SelectionChanged += (_, _) => { selection = null; Render(); };
        mode.SelectionChanged += (_, _) => { selection = null; Render(); };
        Closed += (_, _) => { closed = true; timer.Stop(); };
        timer.Tick += async (_, _) => await RefreshAsync();
        wrapper.Loaded += async (_, _) => { RenderLegend(); await RefreshAsync(true); if (!closed) timer.Start(); };
    }

    private Border Swatch(DaySwatch colors, bool selected = false) => new()
    {
        CornerRadius = new CornerRadius(3), Background = BrushFor(colors.Fill),
        BorderThickness = new Thickness(selected ? 2 : 1), BorderBrush = BrushFor(selected ? Palette.Selection : colors.Edge)
    };

    private void RenderLegend()
    {
        string[] labels = ["0", "<30", "30–59", "60–119", "120+"];
        legend.Children.Clear();
        for (int i = 0; i < labels.Length; i++)
        {
            var patch = Swatch(Palette.Levels[i]);
            patch.Width = patch.Height = 14;
            legend.Children.Add(patch);
            legend.Children.Add(new TextBlock { Text = labels[i], FontSize = 12 });
        }
        legend.Children.Add(new TextBlock { Text = strings["Minutes"], FontSize = 12 });
    }

    private async Task RefreshAsync(bool force = false)
    {
        if (loading) return;
        loading = true;
        try
        {
            var next = await Task.Run(reader.Read);
            if (closed) return;
            var now = DateTimeOffset.UtcNow;
            var running = next.Where(s => s.IsLive(now)).Select(s => $"{s.Name}   ·   {TimeSpan.FromMilliseconds(s.Last - s.Start):hh\\:mm\\:ss}   ·   {string.Join(", ", s.Active.Select(s.DescribeProcess))}").ToArray();
            live.Text = running.Length == 0 ? strings["NoActiveGame"] : strings["PlayingNow"] + "\n" + string.Join("\n", running);
            if (!force && next.Select(s => (s.AppId,s.Start,s.Last,s.Finished)).SequenceEqual(sessions.Select(s => (s.AppId,s.Start,s.Last,s.Finished)))) return;
            sessions = next;
            foreach (var s in next.DistinctBy(s => s.AppId))
                if (!games.Items.Cast<ComboBoxItem>().Any(i => Equals(i.Tag,s.AppId)))
                    games.Items.Add(new ComboBoxItem { Content = $"{s.Name}  ·  {s.AppId}", Tag = s.AppId });
            Render();
        }
        catch (Exception ex) { live.Text = ex.Message; }
        finally { loading = false; }
    }

    private void Render()
    {
        var annual = mode.SelectedIndex == 0;
        var first = new DateOnly(view.Year, annual ? 1 : view.Month, 1);
        var end = annual ? first.AddYears(1) : first.AddMonths(1);
        var id = (games.SelectedItem as ComboBoxItem)?.Tag as string;
        var statistics = PlayHistory.Summarize(sessions, id, first, end, TimeZoneInfo.Local);
        var slices = statistics.Days;
        period.Text = annual ? view.Year.ToString() : view.ToString("yyyy · MM");
        summary.Text = string.Format(strings["PlaySummary"], Duration(statistics.Total), statistics.Count, statistics.ActiveDays, statistics.LongestStreak);
        calendar.Children.Clear();
        var grid = new Grid { RowSpacing = annual ? 2 : 4, ColumnSpacing = annual ? 2 : 4, HorizontalAlignment = HorizontalAlignment.Left };
        var offset = ((int)first.DayOfWeek + 6) % 7;
        var weeks = (end.DayNumber - first.DayNumber + offset + 6) / 7;
        for (int i = 0; i < (annual ? weeks + 1 : 7); i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < (annual ? 8 : weeks + 1); i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var culture = System.Globalization.CultureInfo.GetCultureInfo(strings.Language);
        void Caption(string text, int row, int column, int span = 1)
        {
            var label = new TextBlock { Text = text, FontSize = 11, Opacity = .8, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row); Grid.SetColumn(label, column); Grid.SetColumnSpan(label, span);
            grid.Children.Add(label);
        }
        for (var weekday = 0; weekday < 7; weekday++)
        {
            var name = culture.DateTimeFormat.GetShortestDayName((DayOfWeek)((weekday + 1) % 7));
            if (!annual || weekday % 2 == 0) Caption(name, annual ? weekday + 1 : 0, annual ? 0 : weekday);
        }
        if (annual)
            for (var month = 1; month <= 12; month++)
            {
                var index = (new DateOnly(view.Year, month, 1).DayNumber - first.DayNumber + offset) / 7;
                Caption(culture.DateTimeFormat.GetAbbreviatedMonthName(month), 0, index + 1, 3);
            }
        for (var day = first; day < end; day = day.AddDays(1))
        {
            var minutes = slices[day].Sum(s => s.Duration.TotalMinutes);
            var colors = Palette.ForMinutes(minutes);
            var tip = $"{day:yyyy-MM-dd}   ·   {Duration(TimeSpan.FromMinutes(minutes))}";
            var face = Swatch(colors, selection == day);
            if (!annual) face.Child = new TextBlock { Text = day.Day.ToString(), Foreground = BrushFor(colors.Text),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var cell = new Button { Padding = new Thickness(0), MinWidth = 0, MinHeight = 0, Width = annual ? annualCellWidth : 46,
                Height = annual ? 13 : 34, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Content = face };
            AutomationProperties.SetName(cell, tip);
            ToolTipService.SetToolTip(cell,tip);
            var selected = day;
            cell.Click += (_, _) => { selection = selection == selected ? null : selected; Render(); };
            var n = day.DayNumber - first.DayNumber + offset;
            Grid.SetColumn(cell, annual ? 1 + n / 7 : n % 7);
            Grid.SetRow(cell, 1 + (annual ? n % 7 : n / 7));
            grid.Children.Add(cell);
        }
        calendar.Children.Add(grid);
        dayHeading.Text = selection?.ToString("yyyy-MM-dd") ?? strings["Sessions"];
        details.Children.Clear();
        var rows = (selection is DateOnly d ? slices[d] : slices.SelectMany(g => g)).GroupBy(x => x.Session).OrderByDescending(g => g.Key.Start);
        foreach (var group in rows)
        {
            var s = group.Key;
            var line = Label(14);
            var from = DateTimeOffset.FromUnixTimeMilliseconds(s.Start).ToLocalTime();
            var to = DateTimeOffset.FromUnixTimeMilliseconds(s.Last).ToLocalTime();
            line.Text = $"{from:MM-dd HH:mm} – {to:MM-dd HH:mm}   ·   {s.Name}   ·   {Duration(TimeSpan.FromMilliseconds(group.Sum(x => x.Duration.TotalMilliseconds)))}\n{Path.GetFileName(s.Target)}   ·   {string.Join(", ",s.Processes.Select(s.DescribeProcess))}";
            details.Children.Add(line);
        }
        if (details.Children.Count == 0) details.Children.Add(new TextBlock { Text = strings["NoSessions"], Opacity = .7 });
    }
}
