using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Solana;

// The account and the friends: what the page asks of Solana's server.
sealed partial class Bridge
{
    JsonNode? _me;        // the signed-in user, as the server describes them
    JsonNode? _social;    // friends and requests: the last answer to "presence"
    JsonNode? _home;      // what the home page shows (trailer, news), what the server offers (Discord)
    DateTime _homeAt;
    string _discordPoll = "";
    System.Threading.Timer? _beat;

    string Token => Api.Unprotect(_s.Session);

    bool Social(string action, JsonObject m, out object? result)
    {
        result = null;
        string Text(string key) => m[key]?.GetValue<string>() ?? "";
        switch (action)
        {
            // ---- what the server says, asked once at start and again now and then
            case "openRepo":
                if (Catalog.Page(Ports.DefById(Text("id"))) is { Length: > 0 } site) Process.Start(new ProcessStartInfo(site) { UseShellExecute = true })?.Dispose();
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
                lock (_lock) { _me = renamed["user"]?.DeepClone() ?? _me; }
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

            case "sendLogs": SendLogs(); break;
            default:
                return false;
        }
        lock (_lock) result = State();
        return true;
    }

    // ---------------------------------------------------------------- account

    // Keeps what a sign-in answered: the session and the user. A refused session is forgotten.
    void Signed(Func<JsonObject> ask, bool keepToken = false)
    {
        try
        {
            var answer = ask();
            lock (_lock)
            {
                if (!keepToken) _s.Session = Api.Protect(answer["token"]?.GetValue<string>() ?? "");
                _me = answer["user"]?.DeepClone();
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
        lock (_lock) { _s.Session = ""; _me = null; _social = null; _s.Save(); }
    }

    void Friends(JsonObject answer)
    {
        lock (_lock) _social = answer.DeepClone();
    }

    // Every 30 s while signed in: tells the server what this player is doing and takes the friends' news.
    bool _startNoted;

    void Beat()
    {
        string token = Token;
        if (token.Length == 0) return;
        try
        {
            bool running = Running();
            PortInfo? port;
            List<PortInfo> ports;
            lock (_lock) { port = Selected(); ports = _ports.ToList(); }
            // What the friends read: the port really running (started here or not), else the one in use.
            if (running) port = Ports.RunningPort(ports) ?? port;
            var answer = Api.Call("presence", new JsonObject { ["state"] = running ? "playing" : "online", ["detail"] = running && port != null ? $"{port.Kind} {port.Version}".Trim() : "" }, token);
            lock (_lock) _social = answer.DeepClone();
            if (!_startNoted)
            {
                _startNoted = true;
                Activity.Note("app.start", new { gpu = _gpu.Name, vramMb = _gpu.VramMb, windows = Environment.OSVersion.Version.ToString(),
                    language = _s.Language, ports = ports.Select(p => $"{p.Kind} {p.Version}".Trim()) });
            }
            try { Activity.Flush(token, Version); }
            catch (AppError e) when (e.Code != "api_auth") { }  // they stay for the next beat
        }
        catch (AppError e) when (e.Code == "api_auth") { SignOut(); }
        catch (AppError) { }
    }

    // "Send my logs": the end of Solana's log and of the game's, to Solana's team (by e-mail,
    // from the server): a failed game is understood without asking the player for files.
    void SendLogs()
    {
        string token = Token;
        if (token.Length == 0) throw new AppError("api_auth");
        PortInfo? port;
        lock (_lock) port = Selected();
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

    public void CloseSocial()
    {
        _beat?.Dispose();
        _presenceTimer?.Dispose();
        lock (_presenceLock) _presence.Close();
        // The server forgets a silent player after 90 s by itself: nothing to say on the way out.
    }
}
