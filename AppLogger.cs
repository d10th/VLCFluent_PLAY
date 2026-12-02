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
        if (!ShouldWrite(level))
        {
            return;
        }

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

    public static void Log(string level, string message) => _ = LogAsync(level, message);
}
