using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace VLCFluent.Pages;

public sealed partial class WellbeingPage : Page
{
    private bool _loading = true;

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
        BuildWeekGraph(week);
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

    /// <summary>Last-7-days bar graph: paired listening/viewing bars per day,
    /// scaled to the busiest day, rebuilt on each Refresh (the page refresh
    /// cadence is 15s while open, and the graph is only a handful of els).</summary>
    private void BuildWeekGraph(List<WellbeingDay> week)
    {
        WeekGraph.Children.Clear();
        WeekGraph.ColumnDefinitions.Clear();
        for (var i = 0; i < 7; i++)
        {
            WeekGraph.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var maxSeconds = week.Select(day => Math.Max(day.AudioSeconds, day.VideoSeconds)).DefaultIfEmpty(0).Max();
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
                Width = 14,
                Height = height,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = fill,
                Margin = new Thickness(1, 0, 1, 0)
            };
            AutomationProperties.SetName(barBorder, label);
            return barBorder;
        }

        for (var offset = 6; offset >= 0; offset--)
        {
            var date = DateTime.Today.AddDays(-offset);
            var day = week.FirstOrDefault(d => d.Date == date);
            var audio = day?.AudioSeconds ?? 0;
            var video = day?.VideoSeconds ?? 0;
            var cell = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            var bars = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Height = chartHeight,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            bars.Children.Add(Bar(audio, audioBrush, $"{date:ddd}: listening {Duration(audio)}"));
            bars.Children.Add(Bar(video, videoBrush, $"{date:ddd}: viewing {Duration(video)}"));
            cell.Children.Add(bars);
            cell.Children.Add(new TextBlock
            {
                Text = date.ToString("ddd"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = secondaryBrushForLabel()
            });
            Grid.SetColumn(cell, 6 - offset);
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
