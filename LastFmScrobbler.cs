using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Windows.Storage;

namespace VLCFluent;

public sealed record ScrobbleItem(
    string Artist,
    string Title,
    string Album,
    long StartedAtUnix,
    long DurationSeconds,
    string FileType);

/// <summary>
/// Submits played tracks to last.fm using the Audioscrobbler 1.2 protocol
/// (the same handshake media players have used for years): MD5 challenge
/// handshake with username/password, then submission posts. Scrobbles that
/// cannot be delivered are kept in a small persisted queue and retried the
/// next time a track is submitted.
/// </summary>
public static class LastFmScrobbler
{
    private const string QueueKey = "Privacy.LastFmPending";
    private const string DefaultSubmissionUrl = "http://post.audioscrobbler.com/";

    private static readonly HttpClient Client = CreateClient();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object QueueLock = new();
    private static string? _sessionId;
    private static string _nowPlayingUrl = string.Empty;
    private static string _submissionUrl = string.Empty;

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler();
        SettingsService.ConfigureHttpHandler(handler);
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PLAY/0.1.0.0");
        return client;
    }

    public static bool IsConfigured =>
        SettingsService.IsOn(SettingsService.PrivacyLastFm)
        && !string.IsNullOrWhiteSpace(Username)
        && !string.IsNullOrWhiteSpace(Password);

    private static string Username => SettingsService.Get(SettingsService.PrivacyLastFmUser).Trim();

    private static string Password => SettingsService.Get(SettingsService.PrivacyLastFmPassword);

    private static string ConfiguredSubmissionUrl
    {
        get
        {
            var url = SettingsService.Get(SettingsService.PrivacyLastFmUrl).Trim();
            return string.IsNullOrWhiteSpace(url) ? DefaultSubmissionUrl : url;
        }
    }

    private static string EffectiveSubmissionUrl =>
        string.IsNullOrWhiteSpace(_submissionUrl) ? ConfiguredSubmissionUrl : _submissionUrl;

    public static async Task SubmitNowPlayingAsync(ScrobbleItem item)
    {
        if (!IsConfigured)
        {
            return;
        }

        await Gate.WaitAsync();
        try
        {
            if (!await EnsureSessionAsync())
            {
                return;
            }

            var url = string.IsNullOrWhiteSpace(_nowPlayingUrl)
                ? EffectiveSubmissionUrl
                : _nowPlayingUrl;
            var form = new List<KeyValuePair<string, string>>
            {
                new("s", _sessionId!),
                new("a[0]", item.Artist),
                new("t[0]", item.Title),
                new("b[0]", item.Album),
                new("l[0]", item.DurationSeconds.ToString()),
                new("n[0]", string.Empty),
                new("m[0]", string.Empty)
            };
            var response = await PostFormAsync(url, form);
            if (!IsOk(response))
            {
                AppLogger.Log("Warning", $"Last.fm now-playing was not accepted: {FirstLine(response)}");
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Last.fm now-playing failed: {exception.Message}");
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task SubmitAsync(ScrobbleItem item)
    {
        if (!IsConfigured)
        {
            return;
        }

        Enqueue(item);
        await FlushQueueAsync();
    }

    private static async Task FlushQueueAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var queue = LoadQueue();
            if (queue.Count == 0)
            {
                return;
            }

            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (!await EnsureSessionAsync())
                {
                    return;
                }

                var response = await PostFormAsync(EffectiveSubmissionUrl, BuildSubmissionForm(queue));
                if (IsOk(response))
                {
                    SaveQueue(new List<ScrobbleItem>());
                    return;
                }

                if (FirstLine(response).Equals("BADSESSION", StringComparison.OrdinalIgnoreCase))
                {
                    _sessionId = null;
                    continue;
                }

                AppLogger.Log("Warning", $"Last.fm submission was not accepted: {FirstLine(response)}");
                return;
            }
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Last.fm submission failed: {exception.Message}");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static List<KeyValuePair<string, string>> BuildSubmissionForm(List<ScrobbleItem> queue)
    {
        var form = new List<KeyValuePair<string, string>> { new("s", _sessionId!) };
        for (var index = 0; index < queue.Count; index++)
        {
            var item = queue[index];
            form.Add(new($"a[{index}]", item.Artist));
            form.Add(new($"t[{index}]", item.Title));
            form.Add(new($"i[{index}]", item.StartedAtUnix.ToString()));
            form.Add(new($"o[{index}]", "P"));
            form.Add(new($"r[{index}]", "L"));
            form.Add(new($"l[{index}]", item.DurationSeconds.ToString()));
            form.Add(new($"m[{index}]", string.Empty));
            form.Add(new($"b[{index}]", item.Album));
            form.Add(new($"n[{index}]", string.Empty));
            form.Add(new($"f[{index}]", item.FileType.TrimStart('.').ToLowerInvariant()));
        }

        return form;
    }

    private static async Task<bool> EnsureSessionAsync()
    {
        if (!string.IsNullOrWhiteSpace(_sessionId))
        {
            return true;
        }

        var challenge = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var auth = Md5Hex(Password + challenge);
        var form = new List<KeyValuePair<string, string>>
        {
            new("hs", "true"),
            new("p", "1.2"),
            new("c", "PLAY"),
            new("v", "0.1.0.0"),
            new("u", Username),
            new("t", challenge),
            new("a", auth)
        };
        var response = await PostFormAsync(ConfiguredSubmissionUrl, form);
        var lines = SplitLines(response);
        if (lines.Count >= 2 && lines[0].Equals("OK", StringComparison.OrdinalIgnoreCase))
        {
            _sessionId = lines[1].Trim();
            _nowPlayingUrl = lines.Count > 2 ? lines[2].Trim() : string.Empty;
            _submissionUrl = lines.Count > 3 ? lines[3].Trim() : string.Empty;
            return true;
        }

        AppLogger.Log("Warning", $"Last.fm handshake failed: {FirstLine(response)}");
        return false;
    }

    private static async Task<string> PostFormAsync(string url, List<KeyValuePair<string, string>> form)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await Client.PostAsync(url, content);
        return await response.Content.ReadAsStringAsync();
    }

    private static bool IsOk(string response) =>
        FirstLine(response).Equals("OK", StringComparison.OrdinalIgnoreCase);

    private static string FirstLine(string response)
    {
        var lines = SplitLines(response);
        return lines.Count > 0 ? lines[0].Trim() : string.Empty;
    }

    private static List<string> SplitLines(string response) =>
        response.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).ToList();

    private static string Md5Hex(string value) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static void Enqueue(ScrobbleItem item)
    {
        lock (QueueLock)
        {
            var queue = LoadQueue();
            queue.Add(item);
            if (queue.Count > 100)
            {
                queue.RemoveRange(0, queue.Count - 100);
            }

            SaveQueue(queue);
        }
    }

    private static List<ScrobbleItem> LoadQueue()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue(QueueKey, out var value)
                && value is string json
                && !string.IsNullOrWhiteSpace(json))
            {
                return JsonSerializer.Deserialize<List<ScrobbleItem>>(json) ?? new List<ScrobbleItem>();
            }
        }
        catch (Exception)
        {
            // A damaged queue must never block playback or new submissions.
        }

        return new List<ScrobbleItem>();
    }

    private static void SaveQueue(List<ScrobbleItem> queue)
    {
        lock (QueueLock)
        {
            ApplicationData.Current.LocalSettings.Values[QueueKey] =
                JsonSerializer.Serialize(queue);
        }
    }
}
