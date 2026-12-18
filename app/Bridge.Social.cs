using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Solana;

// The account, the friends and multiplayer: what the page asks of Solana's server and of the multiplayer mod.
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
    Internet.Result? _internet;
    FakePlayer? _fake;
    System.Threading.Timer? _beat, _meeting;
    PortInfo? _sessionPort;  // the port that game was started on
    bool _faster;            // that game is on FasterMP
    string _fasterKey = "", _fasterTag = "";  // hosting on FasterMP: the server's fingerprint, and the release played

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
                    _meeting ??= new System.Threading.Timer(_ => Meet(), null, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(6));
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
            case "internet":
                int port;
                bool open;
                lock (_lock) { port = _s.Online.Port; open = _internet == null; }
                var opened = open ? Internet.Open(port) : null;
                if (!open) Internet.Close(port);
                lock (_lock) _internet = opened;
                break;
            case "onlineSave": lock (_lock) { ApplyOnline(m); _s.Save(); } break;
            case "host":
                {
                    bool faster;
                    lock (_lock) { ApplyOnline(m); _s.Online.Host = true; faster = _s.Online.Engine == "fastermp"; if (!faster) OnlinePlay(); }
                    if (faster) FasterPlay(true, "", null);
                    Beat();
                    break;
                }
            case "openFaster":
                Process.Start(new ProcessStartInfo(FasterMp.Page) { UseShellExecute = true })?.Dispose();
                return true;
            case "connTest":
                {
                    var (testAddress, testPort) = ParseAddress(Text("address"), m["port"]?.GetValue<int>() ?? 27350);
                    var r = ConnectionTest.Run(testAddress, testPort, Token, Log);
                    lock (_lock) { _guestRelay?.Dispose(); _guestRelay = null; }
                    if (!r.Ok && r.Tunnel.Length > 0 && TryRelay(r.Tunnel) is { } relayed)
                    {
                        result = new { ok = relayed.Ok, why = relayed.Ok ? "relay" : relayed.Why, ping = relayed.Ping, name = relayed.Name, relay = relayed.Ok ? $"127.0.0.1:{_guestRelay?.Port}" : null };
                        return true;
                    }
                    result = new { ok = r.Ok, why = r.Why, ping = r.Ping, name = r.Name };
                    return true;
                }
            case "sendLogs": SendLogs(); break;
            case "connect":
                if (Text("engine") == "fastermp")
                {
                    lock (_lock) ApplyOnline(m);
                    // An invite code names the server; an address says where it is, and the fingerprint which one.
                    string typed = Text("address"), sixm = Text("sixm");
                    var (host, hostPort) = FasterMp.ReadCode(typed) == null ? ParseAddress(typed, FasterMp.Port) : ("", 0);
                    FasterPlay(false, FasterMp.ReadCode(typed) ?? $"{host}:{hostPort}", FasterMp.IsFingerprint(sixm) ? sixm : null);
                    Beat();
                    break;
                }
                lock (_lock)
                {
                    ApplyOnline(m);
                    var (address, joinPort) = ParseAddress(Text("address"), m["port"]?.GetValue<int>() ?? 27350);
                    _s.Online.Host = false;
                    _s.Online.Address = address;
                    _s.Online.JoinPort = joinPort;
                    Remember(address, joinPort, Text("name"));
                    OnlinePlay();
                }
                Beat();
                break;
            case "favorite":
                lock (_lock)
                {
                    var (fa, fp) = ParseAddress(Text("address"), m["port"]?.GetValue<int>() ?? 27350);
                    if (_s.Online.Favorites.RemoveAll(f => f.Is(fa, fp)) == 0)
                        _s.Online.Favorites.Add(new SavedServer { Address = fa, Port = fp, Name = Text("name"), Last = DateTime.UtcNow });
                    _s.Save();
                }
                break;
            case "forget":
                lock (_lock) { _s.Online.History.RemoveAll(h => h.Is(Text("address"), m["port"]?.GetValue<int>() ?? 0)); _s.Save(); }
                break;
            case "onlineRemove":
                lock (_lock)
                {
                    if (Running()) throw new AppError("game_running");
                    OnlineMod.Uninstall(RequirePort());
                    FasterMp.Uninstall(RequirePort());
                }
                break;
            case "fake":  // a pretend partner on this PC, for trials
                lock (_lock)
                {
                    if (_fake != null) { _fake.Dispose(); _fake = null; }
                    else _fake = new FakePlayer("127.0.0.1", _s.Online.Port);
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
            Internet.Result? internet;
            List<PortInfo> ports;
            lock (_lock) { port = Selected(); ports = _ports.ToList(); hosting = running && _session && _hosting; online = _s.Online; internet = _internet; }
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
            if (hosting && port != null && Publish(port, online, internet, token) != null) _published = true;
            else if (_published) { _published = false; Api.Call("serverClose", null, token); }
            PortInfo? played;
            lock (_lock) played = _sessionPort;
            if (online.ShareSession && played != null)
                try { SessionLog.Send(played, token, running, Version); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or AppError) { }  // the next beat sends it
        }
        catch (AppError e) when (e.Code == "api_auth") { SignOut(); }
        catch (AppError) { }
    }

    // The straight way does not answer: through the host's tunnel (Relay.cs). Kept until the next join or the app's end.
    ConnectionTest.Result? TryRelay(string tunnel)
    {
        try
        {
            var relay = new GuestRelay(tunnel, Log);
            var r = ConnectionTest.Run("127.0.0.1", relay.Port, "", Log);
            if (!r.Ok) { relay.Dispose(); return r; }
            lock (_lock) _guestRelay = relay;
            return r;
        }
        catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or HttpRequestException or OperationCanceledException or UriFormatException)
        {
            Log("relay: the host's tunnel does not answer: " + e.Message);
            return null;
        }
    }
    GuestRelay? _guestRelay;
    HostRelay? _hostRelay;

    // A hosted game is told to the server with the address others reach it at: the one its own game was seen at
    // from the internet (the plugin asks a STUN server), else this PC's public address, else a game VPN's. A private
    // game is told too, and listed to nobody: who was given the address can then knock (Meet). Returns the knocks.
    JsonNode? Publish(PortInfo port, OnlineSettings online, Internet.Result? internet, string token)
    {
        if (_faster)
        {
            // FasterMP's server finds its own way in (the router, or an introduction): Solana says where it is, and which one.
            if (_fasterKey.Length == 0 || !FasterMp.Serving || (PublicAddress() ?? VpnAddress()) is not { } at) return null;
            return Api.Call("serverPublish", new JsonObject
            {
                ["name"] = (_me?["name"]?.GetValue<string>() ?? online.Name), ["address"] = $"{at}:{FasterMp.Port}", ["port_kind"] = port.Kind,
                ["players"] = 1, ["max_players"] = FasterMp.MaxPlayers, ["visibility"] = online.Visibility, ["build"] = "1.0.2.1",
                ["mod_version"] = "FasterMP " + _fasterTag, ["tunnel"] = "", ["sixm"] = _fasterKey,
            }, token)["knocks"];
        }
        string seen = OnlineMod.ReadNet(_sessionPort ?? port).address;
        string? lone = internet?.PublicAddress is { Length: > 0 } opened ? opened : PublicAddress() ?? VpnAddress();
        string? address = seen.Length > 0 ? seen : lone == null ? null : $"{lone}:{online.Port}";
        if (address == null) return null;
        return Api.Call("serverPublish", new JsonObject
        {
            ["name"] = (_me?["name"]?.GetValue<string>() ?? online.Name), ["address"] = address, ["port_kind"] = port.Kind,
            ["players"] = 1, ["max_players"] = 2, ["visibility"] = online.Visibility, ["build"] = "1.0.2.1", ["mod_version"] = Version,
            ["tunnel"] = _hostRelay?.Url ?? "",
        }, token)["knocks"];
    }

    // Every 6 s while a multiplayer game waits for its partner: the two games meet through the server, with no
    // port to open. The guest leaves its game's public address for the host; the host's game, told of it, sends
    // a packet there, which opens the host's router and firewall to the guest. Once they talk, nothing is asked.
    void Meet()
    {
        string token = Token;
        if (token.Length == 0 || !Monitor.TryEnter(_meetLock)) return;
        try
        {
            PortInfo? port;
            bool hosting;
            OnlineSettings online;
            Internet.Result? internet;
            lock (_lock) { port = _sessionPort; hosting = _hosting; online = _s.Online; internet = _internet; if (!_session || _faster || port == null) return; }
            if (!Running()) return;
            var (mine, partner) = OnlineMod.ReadNet(port);
            if (partner) { if (hosting) OnlineMod.WritePeer(port, ""); return; }
            if (hosting)
            {
                var knocks = Publish(port, online, internet, token) as JsonArray;
                OnlineMod.WritePeer(port, knocks?.FirstOrDefault()?.GetValue<string>() ?? "");
            }
            else if (mine.Length > 0)
                Api.Call("serverKnock", new JsonObject { ["address"] = $"{online.Address}:{online.JoinPort}", ["endpoint"] = mine }, token);
        }
        catch (AppError) { }
        finally { Monitor.Exit(_meetLock); }
    }
    readonly object _meetLock = new();

    // "Send my logs": the end of Solana's log, of the multiplayer mod's and of the game's, to Solana's team (by e-mail,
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
        if (port != null)
        {
            logs["multiplayer"] = Tail(OnlineMod.LogFile(port), 60000);
            logs["game"] = Tail(Path.Combine(port.Folder, @"logs\play.log"), 30000);
        }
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

    // Puts the mod and its settings into the port and starts the game. With the game already running only the
    // settings are written: the mod takes them at its next reload (Insert, in game).
    void OnlinePlay()
    {
        var port = RequirePort();
        if (!port.Def.Online) throw new AppError("online_unsupported", port.Kind);
        string name = _me?["name"]?.GetValue<string>() ?? _s.Online.Name;
        _s.For(port.Folder).Mods = true;
        _s.Save();
        _session = true;
        _hosting = _s.Online.Host;
        _sessionPort = port;
        (_faster, _fasterKey) = (false, "");
        // The host's tunnel, ready for a guest whose router will not let the games talk straight (Relay.cs).
        if (_hosting && Environment.GetEnvironmentVariable("SOLANA_TEST_NO_RELAY") != "1")
        {
            try { _hostRelay ??= new HostRelay(_s.Online.Port, Log); }
            catch (System.Net.HttpListenerException e) { Log("relay: not started: " + e.Message); }  // the game is hosted all the same
        }
        else { _hostRelay?.Dispose(); _hostRelay = null; }
        // The plugin speaks the language of the app: the system's when none was chosen.
        string language = _s.Language.Length > 0 ? _s.Language : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (Running()) { OnlineMod.WriteIni(port, _s.Online, name, language); return; }
        FasterMp.StopServer();
        FasterMp.Rest(port);  // one multiplayer mod at a time
        OnlineMod.Install(port, _s.Online, name, language);
        // The two players on one save: Solana's reference save, for the host as for the guest.
        Play(ReferenceSave(port));
    }

    // A game on FasterMP: its files fetched and put into the port, its server started when hosting, the game told
    // which server to join, then the game itself.
    void FasterPlay(bool host, string target, string? pin)
    {
        PortInfo port;
        string name;
        lock (_lock)
        {
            port = RequirePort();
            if (!port.Def.Online) throw new AppError("online_unsupported", port.Kind);
            if (Running()) throw new AppError("game_running");
            name = _me?["name"]?.GetValue<string>() ?? _s.Online.Name;
        }
        FasterMp.Package? package = null;
        string? key = pin;
        Job("fastermp", port.Kind, progress =>
        {
            package = FasterMp.Fetch(host, progress);
            progress(-1);
            if (host) key = FasterMp.StartServer(package.Server!, name, Log);
        });
        try
        {
            lock (_lock)
            {
                if (Running()) throw new AppError("game_running");
                OnlineMod.Rest(port);  // one multiplayer mod at a time
                FasterMp.Install(port, package!);
                FasterMp.WriteJoin(host ? $"127.0.0.1:{FasterMp.Port}" : target, key, name);
                _s.For(port.Folder).Mods = true;
                _s.Online.Host = host;
                if (!host) _s.Online.Address = target;
                _s.Save();
                (_session, _hosting, _sessionPort, _faster, _fasterKey, _fasterTag) = (true, host, port, true, host ? key! : "", package!.Tag);
                _hostRelay?.Dispose();
                _hostRelay = null;
                // FasterMP plays free roam on a save of its own; the reference save keeps the player's own out of reach.
                Play(ReferenceSave(port));
            }
        }
        catch { FasterMp.StopServer(); lock (_lock) (_session, _hosting) = (false, false); throw; }
    }

    void ApplyOnline(JsonObject m)
    {
        if (m["settings"] is not JsonObject r) return;
        var o = _s.Online;
        string name = (r["name"]?.GetValue<string>() ?? o.Name).Trim();
        o.Name = name.Length == 0 ? "Player" : name.Length > 31 ? name[..31] : name;
        o.Port = Math.Clamp(r["port"]?.GetValue<int>() ?? o.Port, 1024, 65535);
        o.Character = Hex(r["character"]?.GetValue<string>()) ?? o.Character;
        o.Color = Hex(r["color"]?.GetValue<string>()) ?? o.Color;
        o.ViceMenu = r["viceMenu"]?.GetValue<bool>() ?? o.ViceMenu;
        o.GuestCheats = r["guestCheats"]?.GetValue<bool>() ?? o.GuestCheats;
        o.ShareSession = r["shareSession"]?.GetValue<bool>() ?? o.ShareSession;
        if (r["visibility"]?.GetValue<string>() is "friends" or "public" or "private") o.Visibility = r["visibility"]!.GetValue<string>();
        if (r["engine"]?.GetValue<string>() is "fastermp" or "solana") o.Engine = r["engine"]!.GetValue<string>();
    }

    // The page sends model keys and colours as hex: anything else stays out of the .ini.
    static string? Hex(string? v) => v != null && (v == "0" || Regex.IsMatch(v, "^0x[0-9A-Fa-f]{1,16}$")) ? v : null;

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

    void Remember(string address, int port, string name)
    {
        var history = _s.Online.History;
        var old = history.FirstOrDefault(h => h.Is(address, port));
        history.RemoveAll(h => h.Is(address, port));
        history.Insert(0, new SavedServer { Address = address, Port = port, Name = name.Length > 0 ? name : old?.Name ?? "", Last = DateTime.UtcNow });
        if (history.Count > 30) history.RemoveRange(30, history.Count - 30);
    }

    // friends, public: the games listed on Solana's server. lan, favorites, history: asked directly, game by game.
    object Servers(string tab)
    {
        if (tab is "friends" or "public")
        {
            string token = Token;
            if (token.Length == 0) return new { tab, signedIn = false, rows = Array.Empty<object>() };
            var listed = Api.Call("servers", null, token)["servers"] as JsonArray ?? new JsonArray();
            var rows = new List<object>();
            foreach (var s in listed)
            {
                bool friend = s?["friend"]?.GetValue<bool>() ?? false;
                if (tab == "friends" && !friend) continue;
                (string address, int port) at;
                try { at = ParseAddress(s?["address"]?.GetValue<string>() ?? "", 27350); } catch (AppError) { continue; }
                rows.Add(new
                {
                    address = at.address, port = at.port, name = s?["name"]?.GetValue<string>() ?? "", host = s?["host"], kind = s?["port_kind"]?.GetValue<string>() ?? "",
                    players = s?["players"]?.GetValue<int>() ?? 0, max = s?["max_players"]?.GetValue<int>() ?? 0, online = true, friend, ping = (int?)null, favorite = false,
                    sixm = s?["sixm"]?.GetValue<string>() ?? "",
                });
            }
            return new { tab, signedIn = true, rows };
        }
        List<SavedServer> saved;
        int hosted;
        lock (_lock)
        {
            saved = (tab == "favorites" ? _s.Online.Favorites : tab == "history" ? _s.Online.History : new List<SavedServer>()).ToList();
            hosted = _s.Online.Port;
        }
        var found = tab == "lan"
            ? ServerBrowser.Query(Array.Empty<(string, int)>(), new[] { hosted, 27350 })
            : ServerBrowser.Query(saved.Select(s => (s.Address, s.Port)).ToList(), null);
        lock (_lock)
        {
            // What a saved server answered is worth keeping: its name shows even when it is offline.
            foreach (var r in found.Where(r => r.Online))
                foreach (var s in _s.Online.Favorites.Concat(_s.Online.History).Where(s => s.Is(r.Address, r.Port))) s.Name = r.Name;
            return new
            {
                tab, signedIn = true,
                rows = found.Select(r => (object)new
                {
                    address = r.Address, port = r.Port,
                    name = r.Online ? r.Name : saved.FirstOrDefault(s => s.Is(r.Address, r.Port))?.Name ?? "",
                    host = (JsonNode?)null, kind = "", players = r.Players, max = r.MaxPlayers, online = r.Online, friend = false, ping = (int?)r.Ping,
                    favorite = _s.Online.Favorites.Any(f => f.Is(r.Address, r.Port)), sixm = "",
                }).ToList(),
            };
        }
    }

    object OnlineState(PortInfo? port)
    {
        var o = _s.Online;
        return new
        {
            settings = new { name = o.Name, port = o.Port, character = o.Character, color = o.Color, viceMenu = o.ViceMenu, guestCheats = o.GuestCheats, shareSession = o.ShareSession, visibility = o.Visibility, engine = o.Engine },
            // On FasterMP: whether the game running is, and the code a friend without Solana types to join this PC's server.
            faster = new { live = _faster && _session && Running(), code = _fasterKey.Length > 0 && FasterMp.Serving ? FasterMp.Code(_fasterKey) : null },
            session = new { active = _session && Running(), host = o.Host, address = o.Address, port = o.Host ? o.Port : o.JoinPort },
            supported = port?.Def.Online ?? false, installed = port != null && (OnlineMod.Installed(port) || FasterMp.Installed(port)),
            // What a distant partner types: the public address, and a game VPN's. A local address is of no use to them.
            addresses = LocalAddresses().Where(a => a.network != "lan").Select(a => new { a.address, a.network }).ToArray(), listed = _published && o.Visibility != "private",
            publicAddress = _internet?.PublicAddress is { Length: > 0 } opened ? opened : PublicAddress(),
            internet = _internet == null ? null : new { address = _internet.PublicAddress, mapped = _internet.Mapped },
            fake = _fake == null ? null : new { poses = _fake.PosesReceived, host = _fake.HostName },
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
        _meeting?.Dispose();
        _hostRelay?.Dispose();
        _guestRelay?.Dispose();
        _presenceTimer?.Dispose();
        lock (_presenceLock) _presence.Close();
        _fake?.Dispose();
        if (!Running()) FasterMp.StopServer();  // a game still running keeps its server: the next one hosted takes it over
        // The server forgets a silent player after 90 s by itself: nothing to say on the way out.
    }
}
