using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VLCFluent.Pages;

namespace VLCFluent;

/// <summary>
/// Optional web remote control (Controls &gt; Remotes). Serves a small
/// control page on loopback only (127.0.0.1:&lt;port&gt;) so other devices
/// on the network cannot reach it. <see cref="PollSettings"/> is called
/// from the main window's 1s timer to start/stop/restart the listener
/// as the settings change; connections are handled on thread-pool
/// threads and dispatched to the UI thread for playback actions.
/// </summary>
public sealed class RemoteControlService
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private int _port;

    public void PollSettings()
    {
        try
        {
            if (!SettingsService.IsOn(SettingsService.ControlsWebRemote))
            {
                Stop();
                return;
            }

            var port = ParsePort(SettingsService.Get(SettingsService.ControlsWebRemotePort, "8080"));
            if (_listener is not null && _port == port)
            {
                return;
            }

            Stop();
            Start(port);
        }
        catch (Exception exception)
        {
            AppLogger.Log("Warning", $"Web remote control poll failed: {exception.Message}");
        }
    }

    private static int ParsePort(string text) =>
        int.TryParse(text, out var port) && port is >= 1024 and <= 65535 ? port : 8080;

    private void Start(int port)
    {
        try
        {
            _listener = new TcpListener(IPAddress.Loopback, port);
            _listener.Start();
            _port = port;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            var listener = _listener;
            _ = Task.Run(() => AcceptLoop(listener, token));
            AppLogger.Log("Warning", $"Web remote control listening on 127.0.0.1:{port}");
        }
        catch (Exception exception)
        {
            _listener = null;
            AppLogger.Log("Warning", $"Web remote control could not start on port {port}: {exception.Message}");
        }
    }

    private void Stop()
    {
        try
        {
            _cts?.Cancel();
            _listener?.Stop();
        }
        catch (Exception)
        {
            // Listener already stopped.
        }

        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _port = 0;
    }

    private async Task AcceptLoop(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token);
            }
            catch (Exception)
            {
                break;
            }

            _ = Task.Run(() => HandleClient(client, token), token);
        }
    }

    private void HandleClient(TcpClient client, CancellationToken token)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                stream.ReadTimeout = 5000;
                stream.WriteTimeout = 5000;
                var buffer = new byte[16384];
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    return;
                }

                var request = Encoding.ASCII.GetString(buffer, 0, read);
                var (status, contentType, body) = Route(request);
                var header = $"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n";
                var headerBytes = Encoding.ASCII.GetBytes(header);
                stream.Write(headerBytes, 0, headerBytes.Length);
                var bodyBytes = Encoding.UTF8.GetBytes(body);
                stream.Write(bodyBytes, 0, bodyBytes.Length);
                stream.Flush();
            }
        }
        catch (Exception)
        {
            // A dropped or malformed request is not fatal to the listener.
        }
    }

    private (string Status, string ContentType, string Body) Route(string request)
    {
        var firstLine = request.Split('\r', '\n')[0];
        var parts = firstLine.Split(' ');
        if (parts.Length < 2 || !parts[0].Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            return ("405 Method Not Allowed", "text/plain", "GET only");
        }

        var target = parts[1];
        var queryIndex = target.IndexOf('?');
        var path = queryIndex >= 0 ? target[..queryIndex] : target;
        var query = queryIndex >= 0 ? target[(queryIndex + 1)..] : string.Empty;

        return path switch
        {
            "/" or "/index.html" => ("200 OK", "text/html; charset=utf-8", ControlPageHtml),
            "/status" => Status(),
            "/cmd" => Command(query),
            _ => ("404 Not Found", "text/plain", "Not found")
        };
    }

    private (string, string, string) Status()
    {
        var home = App.MainWindow?.RemoteHomePage;
        if (home is null)
        {
            return ("503 Service Unavailable", "application/json", "{}");
        }

        var snapshot = RunOnUi(() => new
        {
            title = home.RemoteTitle,
            playing = home.IsPlayingForWellbeing,
            positionMs = home.RemotePositionMs,
            durationMs = home.RemoteDurationMs,
            volume = home.VolumeForWellbeing
        });
        return ("200 OK", "application/json", JsonSerializer.Serialize(snapshot));
    }

    private (string, string, string) Command(string query)
    {
        var home = App.MainWindow?.RemoteHomePage;
        if (home is null)
        {
            return ("503 Service Unavailable", "application/json", "{}");
        }

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2)
            {
                parameters[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
            }
        }

        var command = parameters.GetValueOrDefault("c", string.Empty).ToLowerInvariant();
        RunOnUi(() =>
        {
            switch (command)
            {
                case "toggle":
                    home.TogglePlayPauseFromTray();
                    break;
                case "next":
                    home.NextTrackFromShortcut();
                    break;
                case "prev":
                    home.PreviousTrackFromShortcut();
                    break;
                case "stop":
                    home.RemoteStop();
                    break;
                case "vol":
                    if (double.TryParse(parameters.GetValueOrDefault("v"), out var volume))
                    {
                        home.RemoteSetVolume(volume);
                    }

                    break;
                case "seek":
                    if (long.TryParse(parameters.GetValueOrDefault("ms"), out var ms))
                    {
                        home.RemoteSeekMs(ms);
                    }

                    break;
            }

            return true;
        });
        return Status();
    }

    private static T? RunOnUi<T>(Func<T> action)
    {
        var home = App.MainWindow?.RemoteHomePage;
        if (home is null)
        {
            return default;
        }

        // Already on the UI thread (status polling from the page itself).
        T? result = default;
        using var done = new ManualResetEventSlim();
        if (!home.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                result = action();
            }
            finally
            {
                done.Set();
            }
        }))
        {
            return default;
        }

        done.Wait(TimeSpan.FromSeconds(3));
        return result;
    }

    private const string ControlPageHtml = """
        <!DOCTYPE html>
        <html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>PLAY Remote</title>
        <style>body{background:#202020;color:#eee;font-family:Segoe UI,system-ui,sans-serif;text-align:center;margin:24px}button{background:#FF6500;color:#fff;border:0;border-radius:8px;padding:12px 18px;margin:4px;font-size:16px;cursor:pointer}input[type=range]{width:80%;max-width:480px}#status{margin:16px;color:#bbb;word-break:break-word}</style></head>
        <body><h2>PLAY Remote</h2><div id="status">Loading…</div>
        <div><button onclick="cmd('prev')">⏮ Prev</button><button onclick="cmd('toggle')">▶/⏸ Play-Pause</button><button onclick="cmd('next')">Next ⏭</button><button onclick="cmd('stop')">⏹ Stop</button></div>
        <div>Volume <input type="range" min="0" max="100" oninput="fetch('/cmd?c=vol&v='+this.value)"></div>
        <div>Seek <input id="seek" type="range" min="0" max="1000" onchange="seekTo(this.value)"></div>
        <script>
        async function cmd(c){await fetch('/cmd?c='+c);refresh();}
        async function seekTo(v){const s=await (await fetch('/status')).json();await fetch('/cmd?c=seek&ms='+Math.round(s.durationMs*v/1000));}
        async function refresh(){try{const s=await (await fetch('/status')).json();document.getElementById('status').textContent=(s.title||'No media')+' — '+(s.playing?'playing':'paused');}catch(e){document.getElementById('status').textContent='Unreachable';}}
        refresh();setInterval(refresh,2000);
        </script></body></html>
        """;
}
