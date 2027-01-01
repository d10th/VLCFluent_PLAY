using System.Text.Json;
using Windows.Storage;

namespace VLCFluent;

/// <summary>
/// Small local diagnostic log driven by the General settings. The "Save a log"
/// toggle controls whether anything is written, and "Log details" filters it.
/// </summary>
public static class AppLogger
{
    private const string LogFileName = "play-log.txt";
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string LogFilePath => System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, LogFileName);

    public static bool ShouldWrite(string level)
    {
        if (!SettingsService.IsOn(SettingsService.GeneralSaveLog, true))
        {
            return false;
        }

        if (string.Equals(level, "Warning", StringComparison.OrdinalIgnoreCase)
            && !SettingsService.IsOn(SettingsService.GeneralShowMinorWarnings))
        {
            return false;
        }

        var detail = SettingsService.IsOn(SettingsService.GeneralDeveloperMode)
            ? "Debug"
            : SettingsService.Get(SettingsService.GeneralLogDetails, "Errors only");
        return detail switch
        {
            "Debug" => true,
            "Warnings" => !string.Equals(level, "Info", StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(level, "Error", StringComparison.OrdinalIgnoreCase)
        };
    }

    public static async Task LogAsync(string level, string message)
    {
        if (ShouldWrite(level))
        {
            var line = SettingsService.Get(SettingsService.GeneralLogFormat, "Plain text").Equals("JSON", StringComparison.OrdinalIgnoreCase)
                ? JsonSerializer.Serialize(new { Time = DateTimeOffset.Now, Level = level, Message = message })
                : $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}";

            await Gate.WaitAsync();
            try
            {
                var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    LogFileName, CreationCollisionOption.OpenIfExists);
                await FileIO.AppendTextAsync(file, line + Environment.NewLine);
            }
            catch (Exception)
            {
                // Logging must never break the UI that requested it.
            }
            finally
            {
                Gate.Release();
            }
        }

        if (ShouldWriteToSystemLog(level))
        {
            WriteToSystemLog(level, message);
        }
    }

    // --- Windows Event Log sink (Developer Options) ---

    private static readonly object SystemLogGate = new();
    private static string? _systemLogSource;
    private static IntPtr _systemLogHandle;

    private static bool ShouldWriteToSystemLog(string level)
    {
        try
        {
            if (!SettingsService.IsOn(SettingsService.GeneralSystemLog))
            {
                return false;
            }

            return !string.Equals(level, "Debug", StringComparison.OrdinalIgnoreCase)
                || SettingsService.IsOn(SettingsService.GeneralSystemLogDebug);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static readonly Dictionary<string, int> FacilityByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Kern"] = 0,
        ["User"] = 1,
        ["Mail"] = 2,
        ["Daemon"] = 3,
        ["Cron"] = 9,
        ["Local0"] = 16,
        ["Local1"] = 17,
        ["Local2"] = 18,
        ["Local3"] = 19,
        ["Local4"] = 20,
        ["Local5"] = 21,
        ["Local6"] = 22,
        ["Local7"] = 23
    };

    private static void WriteToSystemLog(string level, string message)
    {
        try
        {
            lock (SystemLogGate)
            {
                var identity = SettingsService.Get(SettingsService.GeneralSystemLogIdentity, "PLAY").Trim();
                identity = identity.Length == 0 ? "PLAY" : identity[..Math.Min(identity.Length, 128)];
                if (_systemLogHandle == IntPtr.Zero || !string.Equals(_systemLogSource, identity, StringComparison.Ordinal))
                {
                    if (_systemLogHandle != IntPtr.Zero)
                    {
                        DeregisterEventSource(_systemLogHandle);
                        _systemLogHandle = IntPtr.Zero;
                    }

                    _systemLogHandle = RegisterEventSourceW(null, identity);
                    _systemLogSource = identity;
                    if (_systemLogHandle == IntPtr.Zero)
                    {
                        return;
                    }
                }

                var facilityName = SettingsService.Get(SettingsService.GeneralSystemLogFacility, "User");
                var facility = FacilityByName.TryGetValue(facilityName, out var value) ? value : 1;
                var (type, code) = level.ToLowerInvariant() switch
                {
                    "error" => ((ushort)1, 1),
                    "warning" => ((ushort)2, 2),
                    "debug" => ((ushort)4, 4),
                    _ => ((ushort)4, 3)
                };
                var text = message.Length > 4000 ? message[..4000] : message;
                ReportEventW(
                    _systemLogHandle,
                    type,
                    (uint)facility,
                    (uint)(facility * 100 + code),
                    IntPtr.Zero,
                    1,
                    0,
                    new[] { text },
                    IntPtr.Zero);
            }
        }
        catch (Exception)
        {
            // The system log is best-effort diagnostics only.
        }
    }

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterEventSourceW(string? lpUNCServerName, string lpSourceName);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ReportEventW(
        IntPtr hEventLog,
        ushort wType,
        uint wCategory,
        uint dwEventID,
        IntPtr lpUserSid,
        uint wNumStrings,
        uint dwDataSize,
        string[]? lpStrings,
        IntPtr lpRawData);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DeregisterEventSource(IntPtr hEventLog);

    public static void Log(string level, string message) => _ = LogAsync(level, message);
}
