using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace VLCFluent.Pages;

public sealed partial class WellbeingPage : Page
{
    private bool _loading = true;
    private int _graphDays = 7;

    private WellbeingService Service => App.MainWindow!.Wellbeing;

    public WellbeingPage()
    {
        InitializeComponent();
        var service = Service;
        EnabledSwitch.IsOn = service.Enabled;
        BreakSwitch.IsOn = service.BreakReminders;
        VisualSwitch.IsOn = service.VisualReminders;
        BedtimeSwitch.IsOn = service.BedtimeReminders;
        VolumeSwitch.IsOn = service.VolumeReminder;
        BreakMinutes.Value = service.BreakMinutes;
        VisualMinutes.Value = service.VisualMinutes;
        Bedtime.Time = new TimeSpan(service.BedtimeHour, service.BedtimeMinute, 0);
        _loading = false;
        Refresh();
        Loaded += (_, _) => Refresh();
    }

    private void Save()
    {
        if (_loading)
        {
            return;
        }
        Service.Configure(
            EnabledSwitch.IsOn,
            BreakSwitch.IsOn,
            VisualSwitch.IsOn,
            BedtimeSwitch.IsOn,
            VolumeSwitch.IsOn,
            double.IsFinite(BreakMinutes.Value) ? (int)BreakMinutes.Value : 60,
            double.IsFinite(VisualMinutes.Value) ? (int)VisualMinutes.Value : 20,
            Bedtime.Time.Hours,
            Bedtime.Time.Minutes);
        Refresh();
    }

    private void Enabled_Toggled(object sender, RoutedEventArgs e) => Save();

    private void Options_Changed(object sender, RoutedEventArgs e) => Save();

    private void Number_Changed(NumberBox sender, NumberBoxValueChangedEventArgs e) => Save();

    private void Time_Changed(object sender, TimePickerValueChangedEventArgs e) => Save();

    public void Refresh()
    {
        if (_loading)
        {
            return;
        }
        var service = Service;
        Dashboard.Visibility = service.Enabled ? Visibility.Visible : Visibility.Collapsed;
        var today = service.Days.FirstOrDefault(d => d.Date == DateTime.Today);
        TodayText.Text = $"Listening {Duration(today?.AudioSeconds ?? 0)}   ·   Viewing {Duration(today?.VideoSeconds ?? 0)}   ·   Sessions {today?.Sessions ?? 0}   ·   Longest {Duration(today?.LongestSeconds ?? 0)}";
        var week = service.Days.Where(d => d.Date >= DateTime.Today.AddDays(-6) && d.Date <= DateTime.Today).ToList();
        WeekText.Text = "Last 7 days · Listening " + Duration(week.Sum(d => d.AudioSeconds)) + " · Viewing " + Duration(week.Sum(d => d.VideoSeconds));
        BuildWeekGraph(service.Days);
        WeekRows.Children.Clear();
        for (var offset = 6; offset >= 0; offset--)
        {
            var date = DateTime.Today.AddDays(-offset);
            var day = week.FirstOrDefault(d => d.Date == date);
            WeekRows.Children.Add(new TextBlock
            {
                Text = $"{date:ddd, MMM d}   ·   {Duration((day?.AudioSeconds ?? 0) + (day?.VideoSeconds ?? 0))}"
            });
        }
        SleepStatus.Text = service.SleepUntil is { } until
            ? $"Playback will pause at {until.LocalDateTime:t}."
            : "Sleep timer off.";
    }

    private static string Duration(double seconds) =>
        $"{(int)(seconds / 3600)}h {(int)(seconds % 3600 / 60)}m";

    private void GraphRange_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var days))
        {
            _graphDays = days;
            Refresh();
        }
    }

    /// <summary>Activity bar graph over the selected range (7/30 days daily,
    /// 90 days as weekly buckets — history is kept 90 days). Paired
    /// listening/viewing bars scaled to the busiest bucket, rebuilt on each
    /// Refresh (15s cadence while open).</summary>
    private void BuildWeekGraph(IReadOnlyList<WellbeingDay> days)
    {
        Graph7Button.FontWeight = _graphDays == 7 ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        Graph30Button.FontWeight = _graphDays == 30 ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        Graph90Button.FontWeight = _graphDays == 90 ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;

        var buckets = new List<(string Label, string Tooltip, double Audio, double Video)>();
        if (_graphDays <= 30)
        {
            for (var offset = _graphDays - 1; offset >= 0; offset--)
            {
                var date = DateTime.Today.AddDays(-offset);
                var day = days.FirstOrDefault(d => d.Date == date);
                buckets.Add((
                    _graphDays == 7 ? date.ToString("ddd") : date.Day.ToString(),
                    date.ToString("ddd, MMM d"),
                    day?.AudioSeconds ?? 0,
                    day?.VideoSeconds ?? 0));
            }
        }
        else
        {
            for (var weekOffset = 12; weekOffset >= 0; weekOffset--)
            {
                var start = DateTime.Today.AddDays(-7 * weekOffset - 6);
                var end = DateTime.Today.AddDays(-7 * weekOffset);
                var inWeek = days.Where(d => d.Date >= start && d.Date <= end).ToList();
                buckets.Add((
                    start.ToString("MMM d"),
                    $"{start:MMM d} - {end:MMM d}",
                    inWeek.Sum(d => d.AudioSeconds),
                    inWeek.Sum(d => d.VideoSeconds)));
            }
        }

        WeekGraph.Children.Clear();
        WeekGraph.ColumnDefinitions.Clear();
        foreach (var _ in buckets)
        {
            WeekGraph.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var week = buckets;
        var maxSeconds = week.Select(bucket => Math.Max(bucket.Audio, bucket.Video)).DefaultIfEmpty(0).Max();
        var barWidth = _graphDays <= 7 ? 14 : _graphDays <= 30 ? 6 : 12;
        const double chartHeight = 92;
        Brush audioBrush = Application.Current.Resources.TryGetValue("BrandAccentBrush", out var accent) && accent is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Gray);
        Brush videoBrush = Application.Current.Resources.TryGetValue("TextFillColorSecondaryBrush", out var secondary) && secondary is Brush secondaryBrush
            ? secondaryBrush
            : new SolidColorBrush(Microsoft.UI.Colors.Gray);

        Border Bar(double seconds, Brush fill, string label)
        {
            var height = maxSeconds > 0 && seconds > 0
                ? Math.Max(3, chartHeight * seconds / maxSeconds)
                : 0;
            var barBorder = new Border
            {
                Width = barWidth,
                Height = height,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = fill,
                Margin = new Thickness(1, 0, 1, 0)
            };
            AutomationProperties.SetName(barBorder, label);
            return barBorder;
        }

        for (var i = 0; i < buckets.Count; i++)
        {
            var bucket = buckets[i];
            var cell = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            var bars = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Height = chartHeight,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            bars.Children.Add(Bar(bucket.Audio, audioBrush, $"{bucket.Tooltip}: listening {Duration(bucket.Audio)}"));
            bars.Children.Add(Bar(bucket.Video, videoBrush, $"{bucket.Tooltip}: viewing {Duration(bucket.Video)}"));
            cell.Children.Add(bars);
            cell.Children.Add(new TextBlock
            {
                Text = bucket.Label,
                FontSize = _graphDays == 30 ? 11 : 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = secondaryBrushForLabel()
            });
            Grid.SetColumn(cell, i);
            WeekGraph.Children.Add(cell);
        }

        Brush secondaryBrushForLabel() =>
            Application.Current.Resources.TryGetValue("TextFillColorSecondaryBrush", out var secondary) && secondary is Brush brush
                ? brush
                : new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }

    private void Sleep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var minutes))
        {
            Service.SetSleepTimer(minutes);
            Refresh();
        }
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Clear wellbeing history?",
            Content = "This removes local activity summaries.",
            PrimaryButtonText = "Clear",
            CloseButtonText = "Cancel",
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Service.ClearHistory();
            Refresh();
        }
    }
}
