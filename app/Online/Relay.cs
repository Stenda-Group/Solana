using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.RegularExpressions;

namespace Solana;

// The way in when two home routers will not let the games talk straight (both behind a strict NAT, or a provider
// that shares one address between homes): the host's Solana opens a free Cloudflare quick tunnel to a small local
// WebSocket server, and the guest's Solana carries the game's UDP packets through it, one datagram per message.
// Neither game knows: the guest's plays with 127.0.0.1, the host's sees a partner on 127.0.0.1. Slower than straight
// (TCP, through Cloudflare), so only used when the straight way does not answer. Idea taken from Vice Link's
// "tunnel = true"; the code is Solana's own.
static class Cloudflared
{
    const string Url = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";
    public static string Exe => Path.Combine(AppSettings.AppFolder, "cloudflared.exe");

    // Cloudflare's own program, fetched once from its GitHub releases the first time a game is hosted.
    public static string Ensure(Action<string> log)
    {
        if (File.Exists(Exe) && new FileInfo(Exe).Length > 1_000_000) return Exe;
        log("relay: fetching cloudflared");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Solana");
        Directory.CreateDirectory(AppSettings.AppFolder);
        string part = Exe + ".part";
        using (var src = http.GetStreamAsync(Url).GetAwaiter().GetResult())
        using (var dst = File.Create(part))
            src.CopyTo(dst);
        File.Move(part, Exe, true);
        return Exe;
    }
}

// Host side: the local WebSocket server and the tunnel to it. Url is the address guests are given, once known.
sealed class HostRelay : IDisposable
{
    static readonly Regex Address = new(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);
    readonly HttpListener _http = new();
    readonly CancellationTokenSource _stop = new();
    readonly int _gamePort;
    readonly Action<string> _log;
    Process? _tunnel;
    public volatile string? Url;

    public HostRelay(int gamePort, Action<string> log)
    {
        _gamePort = gamePort;
        _log = log;
        int port = FreePort();
        _http.Prefixes.Add($"http://localhost:{port}/");
        _http.Start();
        _ = Task.Run(() => Accept());
        _ = Task.Run(() => StartTunnel(port));
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    void StartTunnel(int port)
    {
        try
        {
            string exe = Cloudflared.Ensure(_log);
            if (_stop.IsCancellationRequested) return;
            // HttpListener answers 400 to any Host but its prefix's: the tunnel says "localhost", not its own name.
            var psi = new ProcessStartInfo(exe, $"tunnel --no-autoupdate --http-host-header localhost --url http://localhost:{port}")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            _tunnel = Process.Start(psi);
            if (_tunnel == null) return;
            void Read(string? line)
            {
                if (line == null || Url != null) return;
                if (line.Contains(" ERR ")) _log("relay: cloudflared: " + line[(line.IndexOf(" ERR ") + 5)..].Trim());
                var m = Address.Match(line);
                if (m.Success) { Url = m.Value; _log("relay: tunnel ready"); }
            }
            _tunnel.ErrorDataReceived += (_, e) => Read(e.Data);
            _tunnel.OutputDataReceived += (_, e) => Read(e.Data);
            _tunnel.BeginErrorReadLine();
            _tunnel.BeginOutputReadLine();
        }
        catch (Exception e) when (e is IOException or HttpRequestException or TaskCanceledException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            _log("relay: no tunnel: " + e.Message);
        }
    }

    async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
            if (!ctx.Request.IsWebSocketRequest) { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }
            _ = Task.Run(() => Serve(ctx));
        }
    }

    // One guest: its messages go to the host's game from a UDP port of its own, the game's answers come back.
    async Task Serve(HttpListenerContext ctx)
    {
        WebSocket ws;
        try { ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket; }
        catch (Exception e) when (e is WebSocketException or HttpListenerException) { return; }
        _log("relay: a guest came through the tunnel");
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        udp.Connect(IPAddress.Loopback, _gamePort);
        using var done = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        await Task.WhenAny(Relay.WebToUdp(ws, udp, null, done.Token), Relay.UdpToWeb(udp, ws, null, done.Token));
        done.Cancel();
        try { ws.Abort(); } catch (ObjectDisposedException) { }
        _log("relay: the guest left the tunnel");
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _http.Close(); } catch (ObjectDisposedException) { }
        try { if (_tunnel is { HasExited: false }) _tunnel.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _tunnel?.Dispose();
    }
}

// Guest side: a UDP port on 127.0.0.1 that the game plays with, carried to the host's tunnel.
sealed class GuestRelay : IDisposable
{
    readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    readonly ClientWebSocket _ws = new();
    readonly CancellationTokenSource _stop = new();
    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    // Throws when the tunnel does not answer (WebSocketException, HttpRequestException).
    public GuestRelay(string url, Action<string> log)
    {
        _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
        using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            _ws.ConnectAsync(new Uri("wss://" + new Uri(url).Host + "/"), wait.Token).GetAwaiter().GetResult();
        log("relay: joined the host's tunnel");
        _ = Task.Run(async () =>
        {
            await Task.WhenAny(Relay.UdpToWeb(_udp, _ws, this, _stop.Token), Relay.WebToUdp(_ws, _udp, this, _stop.Token));
            log("relay: the tunnel closed");
        });
    }

    public IPEndPoint? Game;  // the game's socket, learnt from its first packet

    public void Dispose()
    {
        _stop.Cancel();
        try { _ws.Abort(); } catch (ObjectDisposedException) { }
        _ws.Dispose();
        _udp.Dispose();
    }
}

static class Relay
{
    // UDP datagrams to WebSocket messages. guest: the guest's side, which answers the game that wrote last.
    public static async Task UdpToWeb(UdpClient udp, WebSocket ws, GuestRelay? guest, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var r = await udp.ReceiveAsync(stop);
                if (guest != null) guest.Game = r.RemoteEndPoint;
                await ws.SendAsync(r.Buffer, WebSocketMessageType.Binary, true, stop);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or WebSocketException or ObjectDisposedException) { }
    }

    // WebSocket messages to UDP datagrams: to the host's game (connected socket), or back to the guest's game.
    public static async Task WebToUdp(WebSocket ws, UdpClient udp, GuestRelay? guest, CancellationToken stop)
    {
        var buffer = new byte[65536];
        try
        {
            while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                int n = 0;
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer, n, buffer.Length - n), stop);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    n += r.Count;
                } while (!r.EndOfMessage && n < buffer.Length);
                if (guest == null) await udp.SendAsync(buffer.AsMemory(0, n), stop);
                else if (guest.Game is { } to) await udp.SendAsync(buffer.AsMemory(0, n), to, stop);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or WebSocketException or ObjectDisposedException) { }
    }
}
