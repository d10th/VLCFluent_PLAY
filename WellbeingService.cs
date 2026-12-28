using System.Text.Json;
using Windows.Storage;

namespace VLCFluent;

/// <summary>
/// Opt-in, on-device playback activity tracking and reminder timers.
/// Counts only playback inside PLAY; it cannot measure device sound
/// pressure, so volume guidance is based on PLAY's own volume slider.
/// Stored in a LocalFolder file (like the library and playlists) rather
/// than LocalSettings: the settings hive is wiped by remove/reinstall
/// cycles, which used to turn wellbeing off and erase its history
/// while file-based data survived. Legacy LocalSettings values are
/// migrated on first load. Pruned to the last 90 days.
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

    private sealed class WellbeingState
    {
        public bool Enabled { get; set; }
        public bool BreakReminders { get; set; } = true;
        public bool VisualReminders { get; set; }
        public bool BedtimeReminders { get; set; }
        public bool VolumeReminder { get; set; }
        public int BreakMinutes { get; set; } = 60;
        public int VisualMinutes { get; set; } = 20;
        public int BedtimeHour { get; set; } = 23;
        public int BedtimeMinute { get; set; }
        public string? LastBedtime { get; set; }
        public List<WellbeingDay> Days { get; set; } = new();
    }

    private static string StatePath =>
        System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "Wellbeing.json");

    public WellbeingService()
    {
        var state = LoadStateFile();
        if (state is not null)
        {
            Apply(state);
            return;
        }

        // No state file yet: migrate the legacy LocalSettings values
        // (pre-file-storage builds kept everything in the settings hive).
        Enabled = ReadLegacy("Enabled", false);
        BreakReminders = ReadLegacy("BreakReminders", true);
        VisualReminders = ReadLegacy("VisualReminders", false);
        BedtimeReminders = ReadLegacy("BedtimeReminders", false);
        VolumeReminder = ReadLegacy("VolumeReminder", false);
        BreakMinutes = Math.Clamp(ReadLegacy("BreakMinutes", 60), 5, 240);
        VisualMinutes = Math.Clamp(ReadLegacy("VisualMinutes", 20), 5, 120);
        BedtimeHour = Math.Clamp(ReadLegacy("BedtimeHour", 23), 0, 23);
        BedtimeMinute = Math.Clamp(ReadLegacy("BedtimeMinute", 0), 0, 59);
        var legacyDates = new List<string>();
        try
        {
            legacyDates = JsonSerializer.Deserialize<List<string>>(SettingsService.Get("Wellbeing.Dates", "[]")) ?? new List<string>();
            foreach (var date in legacyDates)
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
        if (SaveStateFile())
        {
            // Migration landed in the file; drop the legacy hive keys so
            // a later hive wipe cannot resurrect stale values.
            try
            {
                foreach (var key in new[]
                {
                    "Enabled", "BreakReminders", "VisualReminders", "BedtimeReminders",
                    "VolumeReminder", "BreakMinutes", "VisualMinutes", "BedtimeHour",
                    "BedtimeMinute", "Dates", "LastBedtime"
                })
                {
                    SettingsService.Remove("Wellbeing." + key);
                }

                foreach (var date in legacyDates)
                {
                    SettingsService.Remove("Wellbeing.Day." + date);
                }
            }
            catch (Exception)
            {
                // Stale legacy keys are harmless; the file wins on load.
            }
        }
    }

    private void Apply(WellbeingState state)
    {
        Enabled = state.Enabled;
        BreakReminders = state.BreakReminders;
        VisualReminders = state.VisualReminders;
        BedtimeReminders = state.BedtimeReminders;
        VolumeReminder = state.VolumeReminder;
        BreakMinutes = Math.Clamp(state.BreakMinutes, 5, 240);
        VisualMinutes = Math.Clamp(state.VisualMinutes, 5, 120);
        BedtimeHour = Math.Clamp(state.BedtimeHour, 0, 23);
        BedtimeMinute = Math.Clamp(state.BedtimeMinute, 0, 59);
        _days.AddRange(state.Days);
        _lastBedtimeDate = DateTime.TryParse(state.LastBedtime, out var parsed)
            ? parsed.Date
            : DateTime.MinValue;
    }

    private static WellbeingState? LoadStateFile()
    {
        try
        {
            var path = StatePath;
            return System.IO.File.Exists(path)
                ? JsonSerializer.Deserialize<WellbeingState>(System.IO.File.ReadAllText(path))
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool SaveStateFile()
    {
        try
        {
            var state = new WellbeingState
            {
                Enabled = Enabled,
                BreakReminders = BreakReminders,
                VisualReminders = VisualReminders,
                BedtimeReminders = BedtimeReminders,
                VolumeReminder = VolumeReminder,
                BreakMinutes = BreakMinutes,
                VisualMinutes = VisualMinutes,
                BedtimeHour = BedtimeHour,
                BedtimeMinute = BedtimeMinute,
                LastBedtime = _lastBedtimeDate == DateTime.MinValue ? null : _lastBedtimeDate.ToString("O"),
                Days = _days
            };
            var path = StatePath;
            var tempPath = path + ".tmp";
            System.IO.File.WriteAllText(tempPath, JsonSerializer.Serialize(state));
            System.IO.File.Move(tempPath, path, true);
            return true;
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Wellbeing state could not be saved: {exception.Message}");
            return false;
        }
    }

    private static T ReadLegacy<T>(string key, T fallback)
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
        SaveStateFile();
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
            SaveStateFile();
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
