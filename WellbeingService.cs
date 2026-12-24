using System.Globalization;
using System.Text.Json;
using Windows.Storage;

namespace VLCFluent;

/// <summary>
/// Opt-in, on-device playback activity tracking and reminder timers.
/// Counts only playback inside PLAY; it cannot measure device sound
/// pressure, so volume guidance is based on PLAY's own volume slider.
/// Stored through <see cref="SettingsService"/> (local settings) and
/// pruned to the last 90 days.
/// </summary>
public sealed class WellbeingService
{
    private readonly List<WellbeingDay> _days = new();
    private DateTimeOffset? _lastTick;
    private DateTimeOffset? _lastPlaying;
    private DateTimeOffset _lastSave;
    private double _sessionSeconds;
    private double _breakSeconds;
    private double _visualSeconds;
    private DateTime _lastBedtimeDate;

    public bool Enabled { get; private set; }
    public bool BreakReminders { get; private set; }
    public bool VisualReminders { get; private set; }
    public bool BedtimeReminders { get; private set; }
    public bool VolumeReminder { get; private set; }
    public int BreakMinutes { get; private set; }
    public int VisualMinutes { get; private set; }
    public int BedtimeHour { get; private set; }
    public int BedtimeMinute { get; private set; }
    public DateTimeOffset? SleepUntil { get; private set; }
    public IReadOnlyList<WellbeingDay> Days => _days;

    public WellbeingService()
    {
        Enabled = Read("Enabled", false);
        BreakReminders = Read("BreakReminders", true);
        VisualReminders = Read("VisualReminders", false);
        BedtimeReminders = Read("BedtimeReminders", false);
        VolumeReminder = Read("VolumeReminder", false);
        BreakMinutes = Math.Clamp(Read("BreakMinutes", 60), 5, 240);
        VisualMinutes = Math.Clamp(Read("VisualMinutes", 20), 5, 120);
        BedtimeHour = Math.Clamp(Read("BedtimeHour", 23), 0, 23);
        BedtimeMinute = Math.Clamp(Read("BedtimeMinute", 0), 0, 59);
        try
        {
            foreach (var date in JsonSerializer.Deserialize<List<string>>(SettingsService.Get("Wellbeing.Dates", "[]")) ?? new List<string>())
            {
                var day = JsonSerializer.Deserialize<WellbeingDay>(SettingsService.Get("Wellbeing.Day." + date, "null"));
                if (day is not null)
                {
                    _days.Add(day);
                }
            }
        }
        catch (JsonException)
        {
        }
        _lastBedtimeDate = DateTime.TryParse(SettingsService.Get("Wellbeing.LastBedtime"), out var parsed)
            ? parsed.Date
            : DateTime.MinValue;
    }

    private static T Read<T>(string key, T fallback)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(SettingsService.Get("Wellbeing." + key, JsonSerializer.Serialize(fallback))) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static void Write<T>(string key, T value) =>
        SettingsService.Set("Wellbeing." + key, JsonSerializer.Serialize(value));

    public void Configure(bool enabled, bool breaks, bool visual, bool bedtime, bool volume,
        int breakMinutes, int visualMinutes, int hour, int minute)
    {
        Enabled = enabled;
        BreakReminders = breaks;
        VisualReminders = visual;
        BedtimeReminders = bedtime;
        VolumeReminder = volume;
        BreakMinutes = Math.Clamp(breakMinutes, 5, 240);
        VisualMinutes = Math.Clamp(visualMinutes, 5, 120);
        BedtimeHour = Math.Clamp(hour, 0, 23);
        BedtimeMinute = Math.Clamp(minute, 0, 59);
        Write("Enabled", Enabled);
        Write("BreakReminders", BreakReminders);
        Write("VisualReminders", VisualReminders);
        Write("BedtimeReminders", BedtimeReminders);
        Write("VolumeReminder", VolumeReminder);
        Write("BreakMinutes", BreakMinutes);
        Write("VisualMinutes", VisualMinutes);
        Write("BedtimeHour", BedtimeHour);
        Write("BedtimeMinute", BedtimeMinute);
        if (!enabled)
        {
            ResetSession();
        }
        Flush();
    }

    public void SetSleepTimer(int minutes) =>
        SleepUntil = minutes > 0 ? DateTimeOffset.Now.AddMinutes(minutes) : null;

    public void ClearHistory()
    {
        _days.Clear();
        ResetSession();
        Flush();
    }

    private void ResetSession()
    {
        _lastTick = null;
        _lastPlaying = null;
        _sessionSeconds = 0;
        _breakSeconds = 0;
        _visualSeconds = 0;
    }

    public void Flush()
    {
        var dates = _days.Select(d => d.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)).ToList();
        try
        {
            var stored = JsonSerializer.Deserialize<List<string>>(SettingsService.Get("Wellbeing.Dates", "[]")) ?? new List<string>();
            foreach (var stale in stored.Except(dates))
            {
                ApplicationData.Current.LocalSettings.Values.Remove("Wellbeing.Day." + stale);
            }
        }
        catch (JsonException)
        {
        }
        foreach (var day in _days)
        {
            Write("Day." + day.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), day);
        }
        Write("Dates", dates);
        _lastSave = DateTimeOffset.Now;
    }

    /// <summary>Ticks once per second from the status timer. Returns a
    /// reminder message when one is due, otherwise null.</summary>
    public string? Tick(DateTimeOffset now, bool playing, bool audio)
    {
        if (!Enabled)
        {
            ResetSession();
            return null;
        }

        var elapsed = _lastTick.HasValue ? (now - _lastTick.Value).TotalSeconds : 0;
        _lastTick = now;
        if (!playing)
        {
            _lastTick = null;
            return null;
        }

        if (!_lastPlaying.HasValue || (now - _lastPlaying.Value).TotalMinutes >= 5)
        {
            _sessionSeconds = 0;
            _breakSeconds = 0;
            _visualSeconds = 0;
            var started = GetDay(now.LocalDateTime.Date);
            Replace(started with { Sessions = started.Sessions + 1 });
        }
        _lastPlaying = now;

        elapsed = Math.Clamp(elapsed, 0, 2);
        _sessionSeconds += elapsed;
        _breakSeconds += elapsed;
        if (!audio)
        {
            _visualSeconds += elapsed;
        }

        var today = GetDay(now.LocalDateTime.Date);
        Replace(today with
        {
            AudioSeconds = today.AudioSeconds + (audio ? elapsed : 0),
            VideoSeconds = today.VideoSeconds + (audio ? 0 : elapsed),
            LongestSeconds = Math.Max(today.LongestSeconds, _sessionSeconds)
        });
        _days.RemoveAll(d => d.Date < now.LocalDateTime.Date.AddDays(-89));

        if ((now - _lastSave).TotalSeconds >= 30)
        {
            Flush();
        }

        if (BedtimeReminders
            && now.LocalDateTime.TimeOfDay >= new TimeSpan(BedtimeHour, BedtimeMinute, 0)
            && _lastBedtimeDate != now.LocalDateTime.Date)
        {
            _lastBedtimeDate = now.LocalDateTime.Date;
            SettingsService.Set("Wellbeing.LastBedtime", _lastBedtimeDate.ToString("O"));
            return "It is your scheduled bedtime. Consider setting a sleep timer.";
        }
        if (BreakReminders && _breakSeconds >= BreakMinutes * 60.0)
        {
            _breakSeconds = 0;
            return "Consider taking a short movement or listening break.";
        }
        if (VisualReminders && !audio && _visualSeconds >= VisualMinutes * 60.0)
        {
            _visualSeconds = 0;
            return "Give your eyes a break. Look away from the screen for a little while.";
        }
        return null;
    }

    /// <summary>PLAY's own volume slider is uncalibrated (no device SPL),
    /// so this is a nudge about the slider position only.</summary>
    public bool ShouldRemindVolume(double volume) => Enabled && VolumeReminder && volume >= 80;

    private WellbeingDay GetDay(DateTime date) =>
        _days.FirstOrDefault(d => d.Date == date) ?? new WellbeingDay(date, 0, 0, 0, 0);

    private void Replace(WellbeingDay day)
    {
        var index = _days.FindIndex(d => d.Date == day.Date);
        if (index < 0)
        {
            _days.Add(day);
        }
        else
        {
            _days[index] = day;
        }
    }
}
