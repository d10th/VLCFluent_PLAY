using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
