using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Solana;

// The account, the friends and multiplayer: what the page asks of Solana's server and of FasterMP (FasterMp.cs).
sealed partial class Bridge
{
    JsonNode? _me;        // the signed-in user, as the server describes them
    JsonNode? _social;    // friends and requests: the last answer to "presence"
    JsonNode? _home;      // what the home page shows (trailer, news), what the server offers (Discord)
    DateTime _homeAt;
    string _discordPoll = "";
    bool _session;        // the game running was started for multiplayer
    bool _hosting;        // ...to host
    bool _published;      // a hosted game is listed on the server
    System.Threading.Timer? _beat;
    PortInfo? _sessionPort;  // the port that game was started on
    bool _launchJoin;  // the next game joins the public server written in launch-join.txt
    string _fasterKey = "", _fasterTag = "";  // hosting: the fingerprint of FasterMP's server, and the release played

    string Token => Api.Unprotect(_s.Session);

    bool Social(string action, JsonObject m, out object? result)
    {
        result = null;
        string Text(string key) => m[key]?.GetValue<string>() ?? "";
        switch (action)
        {
            // ---- what the server says, asked once at start and again now and then
            case "openRepo":
                if (Catalog.Page(Ports.DefById(Text("id"))) is { Length: > 0 } site) Process.Start(new ProcessStartInfo(site + "/releases") { UseShellExecute = true })?.Dispose();
                return true;
            case "home":
                if (_home == null || DateTime.UtcNow - _homeAt > TimeSpan.FromMinutes(10))
                {
                    try { var home = Api.Call("home"); lock (_lock) { _home = home; _homeAt = DateTime.UtcNow; } }
                    catch (AppError) { }
                    if (_me == null && Token.Length > 0) Signed(() => Api.Call("me", null, Token), keepToken: true);
                    _beat ??= new System.Threading.Timer(_ => Beat(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30));
                }
                break;

            // ---- the account
            case "accRegister":
                Signed(() => Api.Call("register", new JsonObject { ["name"] = Text("name"), ["email"] = Text("email"), ["password"] = Text("password"), ["device"] = Environment.MachineName, ["version"] = Version }));
                break;
            case "accLogin":
                Signed(() => Api.Call("login", new JsonObject { ["login"] = Text("login"), ["password"] = Text("password"), ["device"] = Environment.MachineName, ["version"] = Version }));
                break;
            case "accDiscord":
                var start = Api.Call("discordStart", new JsonObject { ["device"] = Environment.MachineName, ["version"] = Version });
                string url = start["url"]?.GetValue<string>() ?? "";
                if (!url.StartsWith("https://discord.com/")) throw new AppError("api_server");
                lock (_lock) _discordPoll = start["poll"]?.GetValue<string>() ?? "";
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
                break;
            case "accDiscordPoll":
                string poll;
                lock (_lock) poll = _discordPoll;
                if (poll.Length == 0) break;
                try
                {
                    var polled = Api.Call("discordPoll", new JsonObject { ["poll"] = poll });
                    if (polled["pending"]?.GetValue<bool>() != true) { lock (_lock) _discordPoll = ""; Signed(() => polled); }
                }
                catch (AppError e) when (e.Code != "offline") { lock (_lock) _discordPoll = ""; throw; }
                break;
            case "accDiscordCancel":
                lock (_lock) _discordPoll = "";
                break;
            case "accForgot":
                Api.Call("forgot", new JsonObject { ["email"] = Text("email") });
                break;
            case "accRename":
                var renamed = Api.Call("rename", new JsonObject { ["name"] = Text("name") }, Token);
                lock (_lock) { _me = renamed["user"]?.DeepClone() ?? _me; KeepAccountName(); _s.Save(); }
                break;
            case "accLogout":
                try { Api.Call("logout", null, Token); } catch (AppError) { }
                SignOut();
                break;
            case "accDelete":
                Api.Call("deleteAccount", new JsonObject { ["password"] = Text("password") }, Token);
                SignOut();
                break;

            // ---- friends
            case "friendAdd": Friends(Api.Call("friendAdd", new JsonObject { ["name"] = Text("name") }, Token)); break;
            case "friendAccept": Friends(Api.Call("friendAccept", new JsonObject { ["id"] = m["id"]?.GetValue<int>() ?? 0 }, Token)); break;
            case "friendRemove": Friends(Api.Call("friendRemove", new JsonObject { ["id"] = m["id"]?.GetValue<int>() ?? 0 }, Token)); break;
            case "beat": Beat(); break;

            // ---- multiplayer
            case "servers":
                result = Servers(Text("tab") is { Length: > 0 } tab ? tab : "friends");
                return true;
            case "onlineSave": lock (_lock) { ApplyOnline(m); _s.Save(); } break;
            case "host":
                lock (_lock) ApplyOnline(m);
                FasterPlay(true, "", null);
                Beat();
                break;
            case "openFaster":
                Process.Start(new ProcessStartInfo(FasterMp.Page) { UseShellExecute = true })?.Dispose();
                return true;
            case "sendLogs": SendLogs(); break;
            case "connect":
                {
                    lock (_lock) ApplyOnline(m);
                    // An invite code names the server; an address says where it is, and the fingerprint which one.
                    string typed = Text("address"), sixm = Text("sixm");
                    var (host, hostPort) = FasterMp.ReadCode(typed) == null ? ParseAddress(typed, FasterMp.Port) : ("", 0);
                    FasterPlay(false, FasterMp.ReadCode(typed) ?? $"{host}:{hostPort}", FasterMp.IsFingerprint(sixm) ? sixm : null);
                    Beat();
                    break;
                }
            case "playMulti":
                // The game with FasterMP and no server chosen: the player picks one in its browser (F8).
                FasterPlay(false, "", null);
                Beat();
                break;
            case "joinPublic":
                lock (_lock) ApplyOnline(m);
                FasterPlay(false, Text("join"), FasterMp.IsFingerprint(Text("sixm")) ? Text("sixm") : throw new AppError("bad_address"),
                    Text("mode") is "free" or "story" ? Text("mode") : "any");
                Beat();
                break;
            case "onlineRemove":
                lock (_lock)
                {
                    if (Running()) throw new AppError("game_running");
                    FasterMp.Uninstall(RequirePort());
                }
                break;
            default:
                return false;
        }
        lock (_lock) result = State();
        return true;
    }

    // ---------------------------------------------------------------- account

    // Keeps what a sign-in answered: the session and the user. A refused session is forgotten.
    // The player's name in game is the account's: kept as the multiplayer name too, so that it stays the default
    // once signed out (instead of the Windows user name). Under _lock.
    void KeepAccountName()
    {
        string name = (_me?["name"]?.GetValue<string>() ?? "").Trim();
        if (name.Length > 0) _s.Online.Name = name.Length > 31 ? name[..31] : name;
    }

    void Signed(Func<JsonObject> ask, bool keepToken = false)
    {
        try
        {
            var answer = ask();
            lock (_lock)
            {
                if (!keepToken) _s.Session = Api.Protect(answer["token"]?.GetValue<string>() ?? "");
                _me = answer["user"]?.DeepClone();
                KeepAccountName();
                _s.Save();
            }
            Log($"signed in: {_me?["name"]}");
            Beat();
        }
        catch (AppError e) when (keepToken && e.Code == "api_auth") { SignOut(); }
        catch (AppError e) when (keepToken && e.Code == "offline") { }
    }

    void SignOut()
    {
        lock (_lock) { _s.Session = ""; _me = null; _social = null; _published = false; _s.Save(); }
    }

    void Friends(JsonObject answer)
    {
        lock (_lock) _social = answer.DeepClone();
    }

    // Every 30 s while signed in: tells the server what this player is doing, takes the friends' news, and lists
    // (or unlists) the game hosted here.
    bool _startNoted;

    void Beat()
    {
        string token = Token;
        if (token.Length == 0) return;
        try
        {
            bool running = Running();
            PortInfo? port;
            bool hosting;
            OnlineSettings online;
            List<PortInfo> ports;
            lock (_lock) { port = Selected(); ports = _ports.ToList(); hosting = running && _session && _hosting; online = _s.Online; }
            // What the friends read: the port really running (started here or not), else the one in use.
            if (running) port = Ports.RunningPort(ports) ?? port;
            string state = hosting ? "hosting" : running ? "playing" : "online";
            var answer = Api.Call("presence", new JsonObject { ["state"] = state, ["detail"] = running && port != null ? $"{port.Kind} {port.Version}".Trim() : "" }, token);
            lock (_lock) _social = answer.DeepClone();
            if (!_startNoted)
            {
                _startNoted = true;
                Activity.Note("app.start", new { gpu = _gpu.Name, vramMb = _gpu.VramMb, windows = Environment.OSVersion.Version.ToString(),
                    language = _s.Language, ports = ports.Select(p => $"{p.Kind} {p.Version}".Trim()) });
            }
            try { Activity.Flush(token, Version); }
            catch (AppError e) when (e.Code != "api_auth") { }  // they stay for the next beat
            if (hosting && port != null && Publish(port, online, token)) _published = true;
            else if (_published) { _published = false; Api.Call("serverClose", null, token); }
        }
        catch (AppError e) when (e.Code == "api_auth") { SignOut(); }
        catch (AppError) { }
    }

    // A hosted game is told to the server with where FasterMP's server is, and which one (its fingerprint): the
    // server finds its own way in (the router, or an introduction). A private game is told too, and listed to nobody.
    bool Publish(PortInfo port, OnlineSettings online, string token)
    {
        if (_fasterKey.Length == 0 || !FasterMp.Serving || (PublicAddress() ?? VpnAddress()) is not { } at) return false;
        Api.Call("serverPublish", new JsonObject
        {
            ["name"] = (_me?["name"]?.GetValue<string>() ?? online.Name), ["address"] = $"{at}:{FasterMp.Port}", ["port_kind"] = port.Kind,
            ["players"] = 1, ["max_players"] = FasterMp.MaxPlayers, ["visibility"] = online.Visibility, ["build"] = "1.0.2.1",
            ["mod_version"] = "FasterMP " + _fasterTag, ["sixm"] = _fasterKey,
        }, token);
        return true;
    }

    // "Send my logs": the end of Solana's log (FasterMP's server speaks there) and of the game's, to Solana's team (by e-mail,
    // from the server): a failed game is understood without asking the player for files.
    void SendLogs()
    {
        string token = Token;
        if (token.Length == 0) throw new AppError("api_auth");
        PortInfo? port;
        lock (_lock) port = _sessionPort ?? Selected();
        // Solana's log carries the game's own lines (VODKA's GPU figures, every 5 s): left out, or 60 KB held 2 minutes.
        string solana = string.Join('\n', Tail(LogFile, 1_500_000).Split('\n').Where(l => !l.Contains("larp_gpu") && !l.Contains("vodka::hooks")));
        var logs = new JsonObject { ["solana"] = solana.Length > 60000 ? solana[^60000..] : solana };
        if (port != null) logs["game"] = Tail(Path.Combine(port.Folder, @"logs\play.log"), 30000);
        Api.Call("logSend", new JsonObject { ["version"] = Version, ["port"] = port == null ? "" : $"{port.Kind} {port.Version}", ["logs"] = logs }, token);
        Log("logs sent to Solana's team");
    }

    // The last max bytes of a file another program may be writing; empty when it is not there.
    static string Tail(string file, int max)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > max) stream.Seek(-max, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    object AccountState() => new
    {
        user = _me, friends = _social?["friends"], incoming = _social?["incoming"], outgoing = _social?["outgoing"],
        discord = _home?["discord"]?.GetValue<bool>() ?? false, discordPending = _discordPoll.Length > 0, reachable = _home != null,
    };

    // ---------------------------------------------------------------- multiplayer

    // A game on FasterMP: its files fetched and put into the port, its server started when hosting, the game told
    // which server to join, then the game itself.
    // host: this PC's server; listed: a server of FasterMP's public list (its mode), joined through launch-join.txt;
    // no target: the game alone with FasterMP, the player picks a server in its browser; else the server named.
    void FasterPlay(bool host, string target, string? pin, string? listed = null)
    {
        PortInfo port;
        string name, language;
        bool everyone;
        lock (_lock)
        {
            port = RequirePort();
            if (!port.Def.Online) throw new AppError("online_unsupported", port.Kind);
            if (Running()) throw new AppError("game_running");
            name = _me?["name"]?.GetValue<string>() ?? _s.Online.Name;
            everyone = _s.Online.Visibility == "public";
            language = _s.Language.Length > 0 ? _s.Language : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        }
        FasterMp.Package? package = null;
        string? key = pin;
        Job("fastermp", port.Kind, progress =>
        {
            package = FasterMp.Fetch(host, progress);
            progress(-1);
            if (host) key = FasterMp.StartServer(package.Server!, name, Log, everyone: everyone, language: language);
        });
        try
        {
            lock (_lock)
            {
                if (Running()) throw new AppError("game_running");
                FasterMp.Install(port, package!);
                if (listed != null) { FasterMp.WriteLaunchJoin(target, key!, listed); FasterMp.KeepName(name); _launchJoin = true; }
                else if (!host && target.Length == 0) { FasterMp.ForgetLast(); FasterMp.KeepName(name); }
                else FasterMp.WriteJoin(host ? $"127.0.0.1:{FasterMp.Port}" : target, key, name);
                _s.For(port.Folder).Mods = true;
                _s.Online.Host = host;
                if (!host && listed == null && target.Length > 0) _s.Online.Address = target;
                _s.Save();
                (_session, _hosting, _sessionPort, _fasterKey, _fasterTag) = (true, host, port, host ? key! : "", package!.Tag);
                // FasterMP plays free roam on a save of its own; the reference save keeps the player's own out of reach.
                Play(ReferenceSave(port));
            }
        }
        catch { FasterMp.StopServer(); lock (_lock) (_session, _hosting, _launchJoin) = (false, false, false); throw; }
    }

    void ApplyOnline(JsonObject m)
    {
        if (m["settings"] is not JsonObject r) return;
        var o = _s.Online;
        string name = (r["name"]?.GetValue<string>() ?? o.Name).Trim();
        o.Name = name.Length == 0 ? "Player" : name.Length > 31 ? name[..31] : name;
        if (r["visibility"]?.GetValue<string>() is "friends" or "public" or "private") o.Visibility = r["visibility"]!.GetValue<string>();
    }

    // "host", "host:port" or an IPv4 address with or without a port.
    static (string address, int port) ParseAddress(string text, int defaultPort)
    {
        text = text.Trim();
        int port = defaultPort;
        int colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out int p)) { port = p; text = text[..colon]; }
        if (text.Length == 0 || text.Any(char.IsWhiteSpace) || Uri.CheckHostName(text) == UriHostNameType.Unknown) throw new AppError("bad_address");
        if (port < 1 || port > 65535) throw new AppError("bad_address");
        return (text, port);
    }

    // friends, public: the games listed on Solana's server. One without the fingerprint of a FasterMP server is hosted
    // on the mod of an older Solana, which this one cannot join: left out.
    object Servers(string tab)
    {
        if (tab == "public")
        {
            // FasterMP's own list, the one its F8 browser shows: no account needed.
            try
            {
                var found = FasterMp.PublicServers().Select(l => new { name = l.Name, address = l.Join, sixm = l.Fingerprint, players = l.Players, max = l.Max, tags = l.Tags, mode = l.Mode, listed = true });
                return new { tab, signedIn = true, rows = found };
            }
            catch (Exception e) when (e is AppError or HttpRequestException or IOException or System.Text.Json.JsonException or OperationCanceledException)
            {
                Log("public list: " + e.Message);
                return new { tab, signedIn = true, rows = Array.Empty<object>(), error = "list_down" };
            }
        }
        string token = Token;
        if (token.Length == 0) return new { tab, signedIn = false, rows = Array.Empty<object>() };
        var listed = Api.Call("servers", null, token)["servers"] as JsonArray ?? new JsonArray();
        var rows = new List<object>();
        foreach (var s in listed)
        {
            bool friend = s?["friend"]?.GetValue<bool>() ?? false;
            string sixm = s?["sixm"]?.GetValue<string>() ?? "";
            if ((tab == "friends" && !friend) || !FasterMp.IsFingerprint(sixm)) continue;
            (string address, int port) at;
            try { at = ParseAddress(s?["address"]?.GetValue<string>() ?? "", FasterMp.Port); } catch (AppError) { continue; }
            rows.Add(new { address = at.address, port = at.port, name = s?["name"]?.GetValue<string>() ?? "", host = s?["host"], kind = s?["port_kind"]?.GetValue<string>() ?? "", sixm });
        }
        return new { tab, signedIn = true, rows };
    }

    object OnlineState(PortInfo? port)
    {
        var o = _s.Online;
        return new
        {
            settings = new { name = o.Name, visibility = o.Visibility },
            // The code a friend without Solana types to join this PC's server.
            code = _fasterKey.Length > 0 && FasterMp.Serving ? FasterMp.Code(_fasterKey) : null,
            session = new { active = _session && Running(), host = o.Host, address = o.Address },
            supported = port?.Def.Online ?? false, installed = port != null && FasterMp.Installed(port),
            listed = _published && o.Visibility != "private",
        };
    }

    // This PC's address on the internet, as Solana's server saw it (IPv4 only: the game listens there).
    string? PublicAddress() => _home?["ip"]?.GetValue<string>() is { Length: > 0 } ip && System.Net.IPAddress.TryParse(ip, out var parsed)
        && parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? ip : null;

    static string? VpnAddress() => LocalAddresses().FirstOrDefault(a => a.network != "lan").address;

    // The addresses a partner can use: each with the kind of network it belongs to.
    static IEnumerable<(string address, string network)> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => (address: a.Address.ToString(), network:
                    n.Description.Contains("Radmin", StringComparison.OrdinalIgnoreCase) ? "Radmin VPN"
                    : n.Description.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase) ? "ZeroTier"
                    : n.Description.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) ? "Tailscale"
                    : n.Description.Contains("Hamachi", StringComparison.OrdinalIgnoreCase) ? "Hamachi"
                    : n.Description.Contains("VMware", StringComparison.OrdinalIgnoreCase) || n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                      || n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) || n.Description.Contains("WSL", StringComparison.OrdinalIgnoreCase) ? "virtual"
                    : "lan")))
            .Where(a => a.network != "virtual")
            .DistinctBy(a => a.address);

    public void CloseSocial()
    {
        _beat?.Dispose();
        _presenceTimer?.Dispose();
        lock (_presenceLock) _presence.Close();
        if (!Running()) FasterMp.StopServer();  // a game still running keeps its server: the next one hosted takes it over
        // The server forgets a silent player after 90 s by itself: nothing to say on the way out.
    }
}
