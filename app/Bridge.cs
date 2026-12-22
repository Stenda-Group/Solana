using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Solana;

// What the page asks of the app. Most actions return the full state, so the page just redraws.
sealed partial class Bridge
{
    public static readonly string Version = SelfUpdate.Current.ToString(3);  // the csproj's <Version>
    readonly AppSettings _s = AppSettings.Load();
    readonly object _lock = new();
    readonly Gpu _gpu = Catalog.DetectGpu();
    List<PortInfo> _ports = new();
    bool _scanned;
    readonly List<string> _log = new();
    Process? _game;
    // One long job at a time (install, update, Streamline): what it is, on what, how far.
    string? _task;
    string _taskDetail = "";
    int _taskPercent = -1;
    // What is known of each port's updates, by folder: status, its detail, the newer version found.
    readonly Dictionary<string, (string Status, string Detail, string? Available)> _updates = new(StringComparer.OrdinalIgnoreCase);
    public Func<string, string, string?> PickFolder = (_, _) => null;  // (folder to start in, the dialog's title)
    public Func<string, bool> Recycle = _ => false;                    // a folder or a file to the Recycle Bin; false when given up
    public Func<string, string[]?> PickFiles = _ => null;              // mods to add (.dll, .asi); the dialog's title

    static string LogFile => Path.Combine(AppSettings.AppFolder, "Solana.log");

    public object? Handle(string action, JsonObject m)
    {
        Activity.Request(action, m);
        if (Social(action, m, out var social)) return social;
        // The slow ones run outside the lock; the page keeps asking for the state meanwhile.
        switch (action)
        {
            case "scan":
                var found = Ports.Scan(_s.ExtraFolders.Append(_s.Folder));
                if (!Ports.GameRunning()) found.ForEach(p => { RejoinSaves(p); DropBorrowed(p); });
                lock (_lock)
                {
                    _ports = found;
                    _scanned = true;
                    if (Ports.Inspect(_s.Folder) == null && found.Count > 0) _s.Folder = found[0].Folder;
                    _s.Save();
                    return State();
                }
            case "catalog": return CatalogState();
            case "install": Install(m["id"]?.GetValue<string>() ?? "", Title(m)); lock (_lock) return State();
            case "checkUpdate": CheckUpdates(m); lock (_lock) return State();
            case "installUpdate": Update(install: true, Target(m)); lock (_lock) return State();
            case "rollback": Rollback(Target(m)); lock (_lock) return State();
            case "versions": return VersionsState(Target(m));
            case "cacheInfo": { var cached = Target(m); return new { kind = cached.Kind, version = cached.Version, bytes = Ports.CacheBytes(cached) }; }
            case "clearCache": ClearCache(Target(m)); lock (_lock) return State();
            case "shaders": PrepareShaders(RequirePort()); lock (_lock) return State();
            case "shadersStop":
                _shadersStopped = true;
                try { _shaders?.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                lock (_lock) return State();
            case "health": return Health();
            case "pcOpen":
                // Windows' own page for what a check found, nothing is changed from here.
                if (m["id"]?.GetValue<string>() switch { "hags" => "ms-settings:display-advancedgraphics", "pagefile" => "SystemPropertiesAdvanced.exe", _ => null } is { } windows)
                    Process.Start(new ProcessStartInfo(windows) { UseShellExecute = true })?.Dispose();
                return null;
            case "crashSeen": lock (_lock) { _crash = null; return State(); }
            case "installVersion": InstallVersion(Target(m), m["tag"]?.GetValue<string>() ?? ""); lock (_lock) return State();
            case "portInfo": return Summary(Target(m));
            case "fg": SetFgBackend(m["backend"]?.GetValue<string>() ?? ""); lock (_lock) return State();
            case "runtimes": Runtimes(Target(m)); lock (_lock) return State();
            case "mfg": SetMfg(m["on"]?.GetValue<bool>() ?? false); lock (_lock) return State();
            case "xessFg": SetXessFg(m["on"]?.GetValue<bool>() ?? false); lock (_lock) return State();
            case "ultrawide": SetUltrawide(m["on"]?.GetValue<bool>() ?? false); lock (_lock) return State();
            case "extra": InstallExtra(m["id"]?.GetValue<string>() ?? ""); lock (_lock) return State();
            case "extraRemove": RemoveExtra(m["id"]?.GetValue<string>() ?? ""); lock (_lock) return State();
            case "saves": return SavesState();
        }

        lock (_lock)
        {
            switch (action)
            {
                case "state":
                    return State();
                case "select":
                    Select(Ports.Inspect(m["folder"]?.GetValue<string>() ?? "") ?? throw new AppError("not_a_port"));
                    return State();
                case "addFolder":
                    string? picked = PickFolder(_s.Folder, Title(m));
                    if (picked == null) return State();
                    // The user may pick the bin folder or a parent folder: look one level around.
                    var port = new[] { picked, Path.GetDirectoryName(picked) }.Concat(Subfolders(picked))
                        .Select(f => f == null ? null : Ports.Inspect(f)).FirstOrDefault(p => p != null) ?? throw new AppError("not_a_port", picked);
                    if (!_s.ExtraFolders.Contains(port.Folder, StringComparer.OrdinalIgnoreCase)) _s.ExtraFolders.Add(port.Folder);
                    Select(port);
                    return State();
                case "installFolder":
                    if (PickFolder(_s.InstallFolder, Title(m)) is { } where) { _s.InstallFolder = where; _s.Save(); }
                    return State();
                case "removePort":
                    Remove(m["folder"]?.GetValue<string>() ?? "");
                    return State();
                case "prefs":
                    if (m["language"]?.GetValue<string>() is { } language) _s.Language = language;
                    if (m["autoUpdate"] is { } a) _s.AutoUpdate = a.GetValue<bool>();
                    if (m["syncSaves"] is { } sync) _s.SyncSaves = sync.GetValue<bool>();
                    if (m["discordPresence"] is { } card) _s.DiscordPresence = card.GetValue<bool>();
                    if (Selected() is { } current)
                    {
                        var prefs = _s.For(current.Folder);
                        if (m["seriesS"] is { } s) prefs.SeriesS = s.GetValue<bool>();
                        if (m["ps5Pro"] is { } pro && current.Def.Vodka) Config(current).SetPs5Pro(pro.GetValue<bool>(), _gpu.Vendor == "nvidia");
                        if (m["intro"] is { } i) prefs.Intro = i.GetValue<bool>();
                        if (m["mods"] is { } mods) prefs.Mods = mods.GetValue<bool>();
                        if (m["profile"]?.GetValue<string>() is { } profile && Ports.Profiles(current).Contains(profile, StringComparer.OrdinalIgnoreCase)) prefs.Profile = profile;
                        if (m["resolution"]?.GetValue<string>() is { } size && (size == "default" || Game.Resolutions(current).Contains(size))) prefs.Resolution = size;
                        if (m["streamBudget"]?.GetValue<string>() is { } budget && (budget == "default" || (int.TryParse(budget, out int mb) && mb is > 0 and <= 9_999_999))) prefs.StreamBudget = budget;
                    }
                    _s.Save();
                    return State();
                case "gameDir":
                    var target = RequirePort();
                    string? dir = PickFolder(Ports.GameDir(target, _s.For(target.Folder)), Title(m));
                    if (dir == null) return State();
                    // The folder itself or, picked one level too high, the one sub-folder that holds the game.
                    dir = new[] { dir }.Concat(Subfolders(dir)).FirstOrDefault(Ports.GameDirValid) ?? throw new AppError("no_game", dir);
                    Ports.SetGameDir(target, _s.For(target.Folder), dir);
                    _s.Save();
                    return State();
                case "play":
                    // A solo game: FasterMP steps aside first, and its server stops.
                    if (Selected() is { } alone && !Running()) { FasterMp.Rest(alone); FasterMp.StopServer(); FasterMp.Orphans(); }
                    _hosting = false;
                    _session = false;
                    _fasterKey = "";
                    _launchJoin = false;
                    Play();
                    return State();
                case "config":
                    return ConfigState();
                case "saveOptions":
                    var changes = (m["changes"] as JsonArray ?? new JsonArray()).Select(c => new OptionChange(
                        c?["file"]?.GetValue<string>() ?? "", c?["key"]?.GetValue<string>() ?? "",
                        c?["original"]?.GetValue<string>() ?? "", c?["value"]?.GetValue<string>() ?? "")).ToList();
                    Config().SaveOptions(changes);
                    Log($"settings saved: {string.Join(", ", changes.Select(c => $"{c.Key} = {c.Value}"))}");
                    return ConfigState();
                case "saveBindings":
                    string before = m["previous"]?.GetValue<string>() ?? "";
                    var keys = (m["bindings"] as JsonObject ?? new JsonObject()).ToDictionary(b => b.Key,
                        b => (b.Value as JsonArray ?? new JsonArray()).Select(k => k?.GetValue<string>() ?? "").ToArray());
                    Config().SaveControls(before, GameConfig.SetBindings(before, keys));
                    Log($"controls.ini saved: {string.Join("; ", keys.Select(k => $"{k.Key} = {string.Join(", ", k.Value)}"))}");
                    return ConfigState();
                case "createControls":
                    var owner = RequirePort();
                    if (Running()) throw new AppError("game_running");
                    string example = Path.Combine(owner.Folder, "controls.example.ini"), mine = Files.Guarded(owner.Folder, "controls.ini");
                    if (!File.Exists(example)) throw new AppError("not_found", example);
                    if (!File.Exists(mine)) File.Copy(example, mine);
                    return ConfigState();
                case "mods":
                    return ModsState();
                case "modToggle":
                case "modRemove":
                case "modAdd":
                    ChangeMods(action, m);
                    return ModsState();
                case "saveToggle":
                case "saveDelete":
                case "saveImport":
                case "saveCopy":
                    ChangeSaves(action, m);
                    return SavesState();
                case "open":
                    Open(m["what"]?.GetValue<string>() ?? "", m["folder"]?.GetValue<string>());
                    return null;
                default:
                    throw new AppError("unexpected", action);
            }
        }
    }

    // ---------------------------------------------------------------- shaders, this PC, why the game stopped

    Process? _shaders;
    volatile bool _shadersStopped;
    (string Kind, string Why, int Code)? _crash;

    // The port prepares its shaders with no game on screen (Shaders.cs); "prepared" is remembered for this program
    // and this driver only.
    void PrepareShaders(PortInfo port)
    {
        if (Shaders.Way(port) == null) throw new AppError("unexpected", "shaders");
        if (Ports.GameRunning()) throw new AppError("game_running");
        PortPrefs prefs;
        lock (_lock) prefs = _s.For(port.Folder);
        string dir = Ports.GameDir(port, prefs);
        if (!Ports.GameDirValid(dir)) throw new AppError("no_game", dir);
        _shadersStopped = false;
        int code = -1;
        try { Job("shaders", port.Kind, progress => code = Shaders.Run(port, prefs, progress, Log, p => _shaders = p)); }
        finally { _shaders = null; }
        Log($"shaders: exit {code}{(_shadersStopped ? " (stopped)" : "")}");
        Activity.Note("shaders", new { port = port.Kind, version = port.Version, code, stopped = _shadersStopped });
        if (_shadersStopped) return;
        // Funk Larp's 3 and LarpCity's 1 say "not all of it": what was made is kept, nothing is called prepared.
        if (code != 0) throw new AppError("shaders_failed", code.ToString());
        lock (_lock) { _s.For(port.Folder).ShadersFor = Shaders.Stamp(port, _gpu, _s.For(port.Folder)); _s.Save(); }
    }

    object Health()
    {
        PortInfo? port;
        string dir = "";
        lock (_lock) { port = Selected(); if (port != null) dir = Ports.GameDir(port, _s.For(port.Folder)); }
        return new { checks = PcCheck.Run(_gpu, port, dir) };
    }

    // What the game printed since it was started, read for a known cause when it leaves on an error.
    void ReadCrash(PortInfo port, int code)
    {
        string[] last;
        lock (_log) { int from = _log.FindLastIndex(l => l.Contains("  > ")); last = _log.Skip(Math.Max(from, 0)).ToArray(); }
        string? why = code == 0 ? null : PcCheck.Crash(code, last);
        lock (_lock) _crash = why == null ? null : (port.Kind, why, code);
        if (why != null) Log($"exit {code}: {why}");
    }

    // ---------------------------------------------------------------- ports

    PortInfo? Selected() => Ports.Inspect(_s.Folder);
    PortInfo RequirePort() => Selected() ?? throw new AppError("no_port");

    // The port an action is about: the one whose folder it names, else the one in use.
    PortInfo Target(JsonObject m) =>
        m["folder"]?.GetValue<string>() is { Length: > 0 } folder ? Ports.Inspect(folder) ?? throw new AppError("not_a_port", folder) : RequirePort();

    static string Title(JsonObject m) => m["title"]?.GetValue<string>() is { Length: > 0 } title ? title : "Solana";

    // The list keeps what a port was when it was found: read it again after an update changed it.
    void Refresh(PortInfo port)
    {
        lock (_lock)
        {
            int at = _ports.FindIndex(p => p.Folder.Equals(port.Folder, StringComparison.OrdinalIgnoreCase));
            if (at >= 0 && Ports.Inspect(port.Folder) is { } now) _ports[at] = now;
        }
    }

    // What deleting a port would take away, for the question asked before it.
    object Summary(PortInfo port)
    {
        long bytes = 0;
        int files = 0;
        var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var file in new DirectoryInfo(port.Folder).EnumerateFiles("*", all)) { files++; bytes += file.Length; }
        string root = port.Folder.TrimEnd('\\') + "\\";
        int saves = Ports.Profiles(port).Select(profile => Ports.DataDir(port, profile))
            .Where(data => data.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            .Sum(data => Ports.TitleDir(data) is { } title ? Saves.List(title).Count : 0);
        return new { folder = port.Folder, kind = port.Kind, version = port.Version, files, bytes, saves };
    }

    bool Running() => Ports.GameRunning() || _game is { HasExited: false };

    // Empties what the port makes again by itself (Ports.CacheDirs). Not while a game runs: it holds these files.
    void ClearCache(PortInfo port)
    {
        if (Running()) throw new AppError("game_running");
        Job("cache", port.Kind, _ =>
        {
            long before = Ports.CacheBytes(port);
            int left = Ports.ClearCaches(port);
            Log($"cache: {(before - Ports.CacheBytes(port)) / 1048576} MB freed in {string.Join(", ", Ports.CacheDirs(port))}, {left} left in use");
        });
    }

    object ModsState()
    {
        var port = RequirePort();
        string dir = Ports.ModsDir(port);
        return new { folder = dir, on = _s.For(port.Folder).Mods, running = Running(), files = Mods.List(dir) };
    }

    void ChangeMods(string action, JsonObject m)
    {
        var port = RequirePort();
        if (Running()) throw new AppError("game_running");
        string dir = Ports.ModsDir(port), name = m["name"]?.GetValue<string>() ?? "";
        switch (action)
        {
            case "modToggle": Mods.Toggle(dir, name, m["on"]?.GetValue<bool>() ?? true); break;
            case "modRemove": Recycle(Mods.PathOf(dir, name)); break;
            case "modAdd":
                if (PickFiles(Title(m)) is not { } files) return;
                Mods.Add(dir, files);
                name = string.Join(", ", files.Select(Path.GetFileName));
                break;
        }
        Log($"{action}: {name}");
    }

    // The port's folder goes to the Recycle Bin, with what the launcher kept about it (its backups).
    void Remove(string folder)
    {
        var port = Ports.Inspect(folder) ?? throw new AppError("not_a_port", folder);
        if (Running()) throw new AppError("game_running");
        if (_task != null) throw new AppError("busy");
        var games = _ports.Append(port).Select(p => Ports.GameDir(p, _s.For(p.Folder))).ToList();
        if (Ports.RemovalBlocker(port.Folder, games) is { } why) throw new AppError(why, port.Folder);
        string store = StoreOf(port);
        if (!Recycle(port.Folder)) return;
        if (Directory.Exists(store)) Recycle(store);
        _s.ExtraFolders.RemoveAll(f => f.Equals(port.Folder, StringComparison.OrdinalIgnoreCase));
        _s.Forget(port.Folder);
        _updates.Remove(port.Folder);
        _ports.RemoveAll(p => p.Folder.Equals(port.Folder, StringComparison.OrdinalIgnoreCase));
        if (_s.Folder.Equals(port.Folder, StringComparison.OrdinalIgnoreCase)) _s.Folder = _ports.FirstOrDefault()?.Folder ?? "";
        _s.Save();
        Log($"port sent to the Recycle Bin: {port.Folder}");
    }

    void Select(PortInfo port)
    {
        _s.Folder = port.Folder;
        _ports.RemoveAll(p => p.Folder.Equals(port.Folder, StringComparison.OrdinalIgnoreCase));
        _ports.Insert(0, port);
        // A port that takes the game folder from us (no script, no game-dir.txt) starts with the one another port uses.
        if (!port.Script && !Ports.GameDirValid(_s.For(port.Folder).GameDir)
            && _ports.Select(p => Ports.GameDir(p, _s.For(p.Folder))).FirstOrDefault(Ports.GameDirValid) is { } game)
            _s.For(port.Folder).GameDir = game;
        _s.Save();
    }

    static IEnumerable<string> Subfolders(string folder)
    {
        try { return Directory.GetDirectories(folder); } catch { return Array.Empty<string>(); }
    }

    static string StoreOf(PortInfo port)
    {
        string id = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(port.Folder.ToLowerInvariant())))[..12];
        return Path.Combine(AppSettings.AppFolder, "ports", id);
    }

    GameConfig Config(PortInfo? port = null)
    {
        port ??= RequirePort();
        return new GameConfig(port, Ports.DataDir(port, _s.For(port.Folder).Profile), StoreOf(port), Ports.GameRunning);
    }

    object ConfigState()
    {
        var config = Config();
        var port = RequirePort();
        return new
        {
            options = config.LoadOptions(),
            controls = config.PathOf("controls") is { } c && File.Exists(c) ? config.Read("controls") : null,
            bindings = config.PathOf("controls") is { } k && File.Exists(k) ? GameConfig.Bindings(config.Read("controls")) : null,
            hasExample = File.Exists(Path.Combine(port.Folder, "controls.example.ini")),
            settingsFile = config.PathOf("settings"),
            running = Running(),
        };
    }

    // ---------------------------------------------------------------- long jobs

    void Log(string line)
    {
        lock (_log)
        {
            _log.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            if (_log.Count > 400) _log.RemoveRange(0, 100);
        }
        try
        {
            Directory.CreateDirectory(AppSettings.AppFolder);
            File.AppendAllText(LogFile, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  {line}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Runs one job, the only one at that moment; its progress is in the state the page reads.
    void Job(string kind, string detail, Action<Action<int>> work)
    {
        lock (_lock)
        {
            if (_task != null) throw new AppError("busy");
            (_task, _taskDetail, _taskPercent) = (kind, detail, -1);
        }
        Log($"{kind}: {detail}");
        try { work(p => _taskPercent = p); }
        catch (Exception ex)
        {
            Log($"{kind} failed: {(ex is AppError e ? e.Code + " " + e.Detail : ex.Message)}");
            if (ex is HttpRequestException or IOException or UnauthorizedAccessException) throw new AppError("io", ex.Message);
            throw;
        }
        finally { lock (_lock) _task = null; }
    }

    // ---------------------------------------------------------------- catalog

    object CatalogState()
    {
        // One card per family, whether GitHub answered for it or not: the page says what this PC can run.
        var (offers, failed) = Catalog.Offers(_gpu);
        List<PortInfo> ports;
        lock (_lock) ports = _ports.ToList();
        return new
        {
            families = Catalog.Listed.Select(Ports.DefById).Select(def =>
            {
                var offer = offers.FirstOrDefault(o => o.Id == def.Id);
                return new
                {
                    id = def.Id, name = def.Name, repo = Catalog.Page(def), fit = Catalog.Fit(def, _gpu), online = def.Online, ownLauncher = def.Launch == "entry",
                    tag = offer?.Tag, size = offer?.Size ?? 0, page = offer?.Page ?? Catalog.Page(def), notes = Notes(offer?.Notes),
                    recommended = offer?.Recommended ?? false, unreachable = failed.Contains(def.Name),
                    installed = ports.Where(p => p.Kind == def.Name).Select(p => p.Folder).ToArray(),
                };
            }),
        };
    }

    void Install(string id, string title)
    {
        var offer = Catalog.Offer(id, _gpu) ?? throw new AppError("feed", Ports.DefById(id).Name);
        // Ports go into one folder, asked the first time and kept (it is changed in the launcher's settings).
        string parent;
        lock (_lock) parent = _s.InstallFolder;
        if (!Directory.Exists(parent))
        {
            string? picked = PickFolder(Selected() is { } current ? Path.GetDirectoryName(current.Folder) ?? "" : "", title);
            if (picked == null) return;
            lock (_lock) { _s.InstallFolder = parent = picked; _s.Save(); }
        }
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(parent))!).AvailableFreeSpace < offer.Size * 4) throw new AppError("disk_full", parent);
        Job("install", $"{offer.Name} {offer.Tag}", progress =>
        {
            string folder = Catalog.Install(offer, parent, progress);
            var port = Ports.Inspect(folder)!;
            // What the port needs beside itself: LarpCity's FULL archive is complete, VODKA fetches its runtimes itself.
            if (Catalog.HasRuntimeScript(port))
            {
                _taskPercent = -1;
                Catalog.GetRuntimes(port, Catalog.BaseRuntimes, Log);
            }
            lock (_lock)
            {
                var prefs = _s.For(port.Folder);
                prefs.SeriesS = Catalog.AdviseSeriesS(_gpu);
                // The game is the same for every port: take its folder from one that already knows it.
                string? game = _ports.Select(p => Ports.GameDir(p, _s.For(p.Folder))).FirstOrDefault(Ports.GameDirValid);
                if (game != null) Ports.SetGameDir(port, prefs, game);
                if (port.Kind == "LarpCity") Installer(port).Adopt();
                if (!_s.ExtraFolders.Contains(port.Folder, StringComparer.OrdinalIgnoreCase)) _s.ExtraFolders.Add(port.Folder);
                Select(port);
            }
            Log($"installed in {folder}");
        });
    }

    void Runtimes(PortInfo port)
    {
        if (!Catalog.HasRuntimeScript(port)) throw new AppError("unexpected", "runtimes");
        Job("runtimes", port.Kind, _ => Catalog.GetRuntimes(port, Catalog.BaseRuntimes, Log));
    }

    // ---------------------------------------------------------------- frame generation: NGX or Streamline

    void SetFgBackend(string backend)
    {
        if (backend is not ("ngx" or "streamline")) throw new AppError("invalid_value", backend);
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        if (backend == "streamline" && !Catalog.StreamlineInstalled(port))
            Job("streamline", "NVIDIA Streamline", progress => Catalog.InstallStreamline(port, progress, Log));
        lock (_lock)
        {
            if (port.Script) Config(port).SetFgBackend(backend);
            else { _s.For(port.Folder).FgBackend = backend; _s.Save(); }
        }
        Log($"frame generation backend: {backend}");
    }

    void SetXessFg(bool on)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        if (!Catalog.ReadsXess(port)) throw new AppError("invalid_value", "xess");
        if (on && !Catalog.ExtraInstalled(port, Catalog.Xess)) throw new AppError("not_found", "libxess_fg.dll");
        lock (_lock) { _s.For(port.Folder).XessFg = on; _s.Save(); }
        Log($"XeSS frame generation: {(on ? "on" : "off")}");
    }

    void SetMfg(bool on)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        lock (_lock)
        {
            if (port.Script) Config(port).SetMfgUnlocker(on);
            else
            {
                // VODKA is given the unlocker's path: there is nothing to turn on without the file.
                if (on && !Catalog.ExtraInstalled(port, Catalog.Mfg)) throw new AppError("not_found", "MFGUnlocker.dll");
                _s.For(port.Folder).MfgUnlocker = on;
                _s.Save();
            }
        }
        Log($"MFG Unlocker: {(on ? "on" : "off")}");
    }

    // VODKA: its built-in switch, given at launch. The others: VI-Ultrawide's dxgi.dll beside the program; LarpCity
    // must also leave the output size to it, so its own "resolution" goes to default and comes back when switched off.
    // shortcut: the resolution of the data profile in use only; another profile keeps its own and the mod steps aside there.
    void SetUltrawide(bool on)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        if (Game.ReadsUltrawide(port))
        {
            lock (_lock) { _s.For(port.Folder).Ultrawide = on; _s.Save(); }
            return;
        }
        Job("runtimes", "VI-Ultrawide", progress => Catalog.SetUltrawideDll(port, on, progress, Log));
        lock (_lock)
        {
            var prefs = _s.For(port.Folder);
            var config = Config(port);
            string now = config.Resolution;
            if (on && now != "default") { prefs.ResolutionBefore = now; config.SetResolution("default"); }
            if (!on && now == "default" && prefs.ResolutionBefore.Length > 0) { config.SetResolution(prefs.ResolutionBefore); prefs.ResolutionBefore = ""; }
            _s.Save();
        }
        Log($"VI-Ultrawide: {(on ? "on" : "off")}");
    }

    void InstallExtra(string id)
    {
        var port = RequirePort();
        if (id == "framewarp")
        {
            // VODKA's own downloader fetches it and checks its SHA-256 and NVIDIA's signature.
            if (!Catalog.ReadsFrameWarp(port, _gpu)) throw new AppError("invalid_value", id);
            if (Ports.GameRunning()) throw new AppError("game_running");
            Job("runtimes", "Reflex 2 Frame Warp", _ => Catalog.GetRuntimes(port, Catalog.FrameWarpComponent, Log));
            return;
        }
        var extra = id == "mfg" ? Catalog.Mfg : id == "xess" && Catalog.ReadsXess(port) ? Catalog.Xess
            : id == "nr" && Catalog.ReadsNr(port, _gpu) ? Catalog.NrFor(_gpu) : throw new AppError("invalid_value", id);
        if (Ports.GameRunning()) throw new AppError("game_running");
        // An external unlocker hooks Streamline: without NVIDIA's files the ports do not even load it.
        bool streamline = id == "mfg" && !Catalog.StreamlineInstalled(port);
        Job("runtimes", (streamline ? "NVIDIA Streamline + " : "") + extra.Label, progress =>
        {
            if (streamline) Catalog.InstallStreamline(port, progress, Log);
            Catalog.InstallExtra(port, extra, progress, Log);
        });
    }

    // An option's files leave the port's folder; a switch that needed them goes off with them.
    void RemoveExtra(string id)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        lock (_lock)
        {
            var prefs = _s.For(port.Folder);
            switch (id)
            {
                case "mfg": Catalog.RemoveExtra(port, Catalog.Mfg); if (!port.Script) prefs.MfgUnlocker = false; break;
                case "xess": Catalog.RemoveExtra(port, Catalog.Xess); prefs.XessFg = false; break;
                case "framewarp": File.Delete(Catalog.FrameWarpDll(port)); break;
                case "nr": Catalog.RemoveExtra(port, Catalog.Nr); Catalog.RemoveExtra(port, Catalog.NrCompat); break;
                default: throw new AppError("invalid_value", id);
            }
            _s.Save();
        }
        Log($"removed: {id}");
    }

    // ---------------------------------------------------------------- play

    // coop: a multiplayer game, on Solana's reference save (CoopSave), in a data folder of its own deleted when the
    // game stops; the player's own saves are never touched.
    void Play(bool coop = false)
    {
        var port = RequirePort();
        var prefs = _s.For(port.Folder);
        if (Ports.GameRunning() || _game is { HasExited: false }) throw new AppError("game_running");
        if (_task != null) throw new AppError("busy");
        if (port.Kind == "LarpCity" && Installer(port).RecoveryPending) throw new AppError("update_recovery");
        string dir = Ports.GameDir(port, prefs);
        if (!Ports.GameDirValid(dir) && port.Def.Launch != "entry") throw new AppError("no_game", dir);
        RejoinSaves(port);
        if (coop) prefs = prefs.OnCoop();
        if (_launchJoin)
        {
            if (!coop) prefs = prefs.On(prefs.Profile);
            prefs.LaunchJoin = true;
            _launchJoin = false;
        }
        string profile = prefs.Profile;
        Log($"{port.Kind} {port.Version} · Xbox Series {(prefs.SeriesS ? "S" : "X")} · {(coop ? Game.CoopFolder : profile)}");
        var started = DateTime.UtcNow;
        lock (_lock) _crash = null;
        Activity.Note("game.start", new { port = port.Kind, version = port.Version, coop, settings = prefs });
        if (!coop) SyncSaves(port, profile, pull: true);
        // The hero only shows on a solo game's card: a multiplayer game goes without the plugin that reads it.
        try { OnlineMod.Sweep(port); OnlineMod.PresenceMod(port, prefs.Mods && _s.DiscordPresence && !coop); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Discord card: " + e.Message); }  // the game starts anyway
        lock (_lock) _played = (port, Ports.TitleDir(coop ? Game.CoopDir(port) : Ports.DataDir(port, profile)), DateTime.UtcNow);
        _presenceTimer ??= new System.Threading.Timer(_ => PresenceTick(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
        try
        {
            _game = Game.Start(port, prefs, Log, code =>
            {
                Log($"exit {code}");
                ReadCrash(port, code);
                Activity.Note("game.exit", new { port = port.Kind, version = port.Version, code, minutes = (int)(DateTime.UtcNow - started).TotalMinutes, why = _crash?.Why });
                if (Ports.GameRunning()) return;
                FasterMp.StopServer();
                RejoinSaves(port);
                if (coop) DropBorrowed(port);
                else SyncSaves(port, profile, pull: false);
            });
        }
        catch { RejoinSaves(port); if (coop) DropBorrowed(port); throw; }  // the game did not start: all comes back at once
    }

    // The Discord card (Presence): every 5 s, what the game Solana started is at; cleared once it has stopped.
    (PortInfo port, string? title, DateTime start)? _played;
    System.Threading.Timer? _presenceTimer;
    readonly Presence _presence = new();
    readonly object _presenceLock = new();

    void PresenceTick()
    {
        if (!Monitor.TryEnter(_presenceLock)) return;
        try
        {
            (PortInfo port, string? title, DateTime start)? played;
            bool on, together;
            string language;
            lock (_lock) { played = _played; on = _s.DiscordPresence; language = _s.Language; together = _session; }
            if (language.Length == 0) language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            Presence.Card? card = null;
            if (on && played is { } p && Running())
            {
                long start = new DateTimeOffset(p.start).ToUnixTimeSeconds();
                card = together ? new(Presence.Multiplayer(language), Presence.Launcher, start)
                    : new(Presence.Details(language, Presence.Chapter(p.title), Presence.Hero(p.port, p.start)), Presence.State(p.port), start);
            }
            if (_presence.Show(card)) Log($"Discord: {card!.Details} · {card.State}");
        }
        finally { Monitor.Exit(_presenceLock); }
    }

    // Every multiplayer game, host and guest alike, starts on the same save: Solana's reference save, a 100 % game
    // kept on Solana's site (download/coop-save.zip, the last one taken kept beside the settings for when the site does
    // not answer). It is written in a data folder of its own, with this player's own settings. False when this port
    // cannot start on another folder, or no reference save could be had: the player's own save then.
    bool ReferenceSave(PortInfo port)
    {
        DropBorrowed(port);
        if (!Game.CanCoopData(port)) { Log("this port cannot start on the reference save: the player's own is used"); return false; }
        try
        {
            if (CoopSave.Get(Log) is not { } zip) { Log("no reference save: the player's own is used"); return false; }
            string? own = Ports.TitleDir(Ports.DataDir(port, _s.For(port.Folder).Profile));
            string root = Game.CoopDir(port), title = Directory.CreateDirectory(Path.Combine(root, own == null ? "7952987A" : Path.GetFileName(own))).FullName;
            string container = Saves.Unpack(zip, Path.Combine(root, "in"));
            Saves.Import(title, container);
            Directory.Delete(Path.Combine(root, "in"), true);
            if (own != null) Saves.BringSettings(own, title);
            Log($"playing on the reference save: {Path.GetFileName(container)} (in {root}, deleted when the game stops)");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError)
        {
            Log("the reference save was not set up: " + ex.Message);
            DropBorrowed(port);
            return false;
        }
    }

    // The folder of the reference save goes when its game has stopped, and wherever that was missed.
    void DropBorrowed(PortInfo port)
    {
        try { if (Directory.Exists(Game.CoopDir(port))) Directory.Delete(Game.CoopDir(port), true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("the lent save's folder was not removed: " + ex.Message); }
    }

    // The saves a game on a chosen save put aside come back: when it stops, and wherever that was missed
    // (Solana closed before the game).
    void RejoinSaves(PortInfo port)
    {
        try
        {
            foreach (var profile in Ports.Profiles(port))
                if (Ports.TitleDir(Ports.DataDir(port, profile)) is { } title && Saves.Rejoin(title) is > 0 and var back) Log($"saves given back: {back} ({profile})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError) { Log("saves not given back: " + ex.Message); }
    }

    // The same saves on every port (the launcher's setting): before a port starts it takes what the others hold
    // newer, once it has stopped it gives them what it wrote. Between data profiles of the same name only (a port
    // without that profile is left alone: two profiles are two games); a port that never ran has no data folder yet.
    // A failure is logged and never stops the game from starting.
    void SyncSaves(PortInfo port, string profile, bool pull)
    {
        try
        {
            List<PortInfo> others;
            lock (_lock)
            {
                if (!_s.SyncSaves) return;
                others = _ports.Where(p => !SamePath(p.Folder, port.Folder)).ToList();
            }
            if (Ports.TitleDir(Ports.DataDir(port, profile)) is not { } mine) return;
            foreach (var other in others)
            {
                if (!Ports.Profiles(other).Contains(profile, StringComparer.OrdinalIgnoreCase)) continue;
                if (Ports.TitleDir(Ports.DataDir(other, profile)) is not { } theirs || SamePath(theirs, mine)) continue;
                int copied = pull ? Saves.Sync(theirs, mine) : Saves.Sync(mine, theirs);
                if (copied > 0) Log($"saves synced: {copied} {(pull ? "from" : "to")} {other.Kind} {other.Version} ({theirs})");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError) { Log("saves sync failed: " + ex.Message); }
    }

    // ---------------------------------------------------------------- updates (LarpCity: its UPDATE archives; VODKA: its package)

    UpdateInstaller Installer(PortInfo port) => new(port.Folder, StoreOf(port), Ports.GameRunning);

    static bool Updatable(PortInfo port) => port.Def.Repo.Length > 0;

    // A release's own text, as much as a page needs.
    static string Notes(string? text) => text == null ? "" : text.Length > 20_000 ? text[..20_000] : text;

    (string Status, string Detail, string? Available) UpdateOf(PortInfo port) =>
        _updates.TryGetValue(port.Folder, out var u) ? u : ("idle", "", null);

    void SetUpdate(PortInfo port, string status, string detail = "")
    {
        lock (_lock) _updates[port.Folder] = (status, detail, UpdateOf(port).Available);
        Log($"update: {port.Kind} {status} {detail}".TrimEnd());
    }

    void Found(PortInfo port, string? tag)
    {
        lock (_lock) { var u = UpdateOf(port); _updates[port.Folder] = (u.Status, u.Detail, tag); }
    }

    // One port when the page names it, else every port that publishes updates; a port that fails says so on its card.
    void CheckUpdates(JsonObject m)
    {
        if (m["folder"] != null) { Update(install: false, Target(m)); return; }
        List<PortInfo> all;
        lock (_lock) all = _ports.Where(Updatable).ToList();
        foreach (var listed in all)
        {
            if (Ports.Inspect(listed.Folder) is not { } port) continue;
            try { Update(install: false, port); }
            catch (Exception ex) when (ex is not AppError { Code: "busy" }) { }
        }
    }

    void Update(bool install, PortInfo port)
    {
        if (!Updatable(port)) throw new AppError("update_unavailable");
        try
        {
            Job("update", $"{port.Kind} {port.Version}", progress =>
            {
                SetUpdate(port, "checking");
                // Only the port in use updates itself: another one found on the PC may be a copy kept on purpose.
                bool auto;
                lock (_lock) auto = _s.AutoUpdate && port.Folder.Equals(_s.Folder, StringComparison.OrdinalIgnoreCase);
                if (port.Kind != "LarpCity")
                {
                    // Every other family: its latest package is laid over the port, the user's own files kept.
                    var offer = Catalog.Offer(port.Def.Id, _gpu) ?? throw new AppError("feed", port.Kind);
                    // A port that names no version (unpacked by hand) is offered the latest once: the stamp then tells.
                    if (port.Version.Length > 0 && Catalog.ParseVersion(offer.Tag) <= Catalog.ParseVersion(port.Version)) { Found(port, null); SetUpdate(port, "latest", port.Version); return; }
                    // The version the user chose to leave (Versions): never put back by itself, installed when asked.
                    bool kept;
                    lock (_lock) kept = _s.For(port.Folder).HeldTag == offer.Tag;
                    Found(port, offer.Tag);
                    SetUpdate(port, kept ? "held" : "available", offer.Tag);
                    // By itself (the automatic setting) only when nothing is being played; asked for, it says why it cannot.
                    if (!install && (!auto || kept || Ports.GameRunning())) return;
                    LayOver(port, offer, null, "", progress);
                    return;
                }
                var installer = Installer(port);
                if (!Ports.GameRunning()) installer.Recover();
                var current = installer.Current();
                var latest = ReleaseFeed.LatestAsync(current.Variant).GetAwaiter().GetResult();
                if (System.Version.Parse(latest.Tag[1..]) <= System.Version.Parse(current.Tag[1..])) { Found(port, null); SetUpdate(port, "latest", current.Tag); return; }
                bool held = installer.State().HeldTag == latest.Tag;  // the version the user went back from: never put back by itself
                Found(port, latest.Tag);
                SetUpdate(port, held ? "held" : "available", latest.Tag);
                if (!install && (!auto || held || Ports.GameRunning())) return;
                if (Ports.GameRunning()) throw new AppError("game_running");
                SetUpdate(port, "downloading", latest.Tag);
                string stage = installer.CreateStage();
                try
                {
                    string zip = Path.Combine(stage, "update.zip");
                    Catalog.Download(latest.Archive.AbsoluteUri, latest.Digest, latest.Size, zip, progress);
                    SetUpdate(port, "installing", latest.Tag);
                    installer.Install(latest, zip, stage);
                }
                finally { try { installer.CleanStage(stage); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                Found(port, null);
                SetUpdate(port, "installed", latest.Tag);
            });
            Refresh(port);
        }
        catch (Exception ex) when (ex is not AppError { Code: "busy" })
        {
            SetUpdate(port, "failed", ex is AppError e ? e.Code + (e.Detail.Length > 0 ? ": " + e.Detail : "") : ex.Message);
            throw;
        }
    }

    // One release's package laid over the port, as an update does; hold: the tag the automatic update then leaves alone.
    void LayOver(PortInfo port, Offer offer, Offer? leaving, string hold, Action<int> progress)
    {
        if (Ports.GameRunning()) throw new AppError("game_running");
        SetUpdate(port, "downloading", offer.Tag);
        Catalog.UpdateOver(port, offer, Path.Combine(StoreOf(port), "Backups"), progress, leaving);
        Ports.WriteStamp(port.Folder, offer.Id, offer.Tag);
        lock (_lock) { _s.For(port.Folder).HeldTag = hold; _s.Save(); }
        // After an older version the card goes on saying that a newer one exists.
        Found(port, hold.Length > 0 ? hold : null);
        SetUpdate(port, hold.Length > 0 ? "held" : "installed", hold.Length > 0 ? hold : offer.Tag);
        // Another VODKA may pin other runtimes: its script fetches only what changed.
        if (Catalog.HasRuntimeScript(port)) Catalog.GetRuntimes(port, Catalog.BaseRuntimes, Log);
    }

    // Earlier versions: every family but LarpCity, whose updates are its own UPDATE archives with their own go-back.
    static bool Versioned(PortInfo port) => Updatable(port) && port.Kind != "LarpCity";

    // The family's recent releases, the installed one and the one the port was before its last change.
    object VersionsState(PortInfo port)
    {
        if (!Versioned(port)) throw new AppError("update_unavailable");
        var releases = Catalog.Releases(port.Def, _gpu);
        string previous = Catalog.PreviousVersion(Path.Combine(StoreOf(port), "Backups"), port.Kind, port.Version);
        string latest = releases.FirstOrDefault(r => !r.Prerelease)?.Tag ?? "";
        return new
        {
            folder = port.Folder, kind = port.Kind, version = port.Version,
            list = releases.Select(r => new
            {
                tag = r.Tag, date = r.Date, prerelease = r.Prerelease, size = r.Offer?.Size ?? 0, ok = r.Offer != null,
                installed = Catalog.SameVersion(r.Tag, port.Version), previous = Catalog.SameVersion(r.Tag, previous), latest = r.Tag == latest,
            }),
        };
    }

    // A chosen release, older or newer, through the same path as an update.
    void InstallVersion(PortInfo port, string tag)
    {
        if (!Versioned(port)) throw new AppError("update_unavailable");
        try
        {
            Job("update", $"{port.Kind} {port.Version}", progress =>
            {
                var releases = Catalog.Releases(port.Def, _gpu);
                var chosen = releases.FirstOrDefault(r => r.Tag == tag)?.Offer ?? throw new AppError("invalid_value", tag);
                string latest = releases.FirstOrDefault(r => !r.Prerelease)?.Tag ?? "";
                // Going down: the package being left is read too, to take out what only it brought (Catalog.Lay).
                // One that can no longer be read (unknown version, no SHA-256) leaves those files in place.
                Offer? leaving = Catalog.ParseVersion(tag) < Catalog.ParseVersion(port.Version)
                    ? releases.FirstOrDefault(r => Catalog.SameVersion(r.Tag, port.Version))?.Offer : null;
                if (leaving == null && Catalog.ParseVersion(tag) < Catalog.ParseVersion(port.Version)) Log($"update: {port.Kind} {port.Version} has no package to compare, the files only it brought stay");
                LayOver(port, chosen, leaving, Catalog.HoldAfter(tag, latest), progress);
            });
            Refresh(port);
        }
        catch (Exception ex) when (ex is not AppError { Code: "busy" })
        {
            SetUpdate(port, "failed", ex is AppError e ? e.Code + (e.Detail.Length > 0 ? ": " + e.Detail : "") : ex.Message);
            throw;
        }
    }

    void Rollback(PortInfo port)
    {
        if (port.Kind != "LarpCity") throw new AppError("update_unavailable");
        try
        {
            Job("update", $"{port.Kind} {port.Version}", _ =>
            {
                string tag = Installer(port).Rollback();
                Found(port, null);
                SetUpdate(port, "rolledback", tag);
            });
            Refresh(port);
        }
        catch (Exception ex) when (ex is not AppError { Code: "busy" })
        {
            SetUpdate(port, "failed", ex is AppError e ? e.Code + (e.Detail.Length > 0 ? ": " + e.Detail : "") : ex.Message);
            throw;
        }
    }

    // ---------------------------------------------------------------- saves

    // The data folders of the selected port, each with its saves (the ones the game sees, the ones put aside).
    object SavesState()
    {
        PortInfo port;
        string active;
        List<PortInfo> others;
        lock (_lock) { port = RequirePort(); active = _s.For(port.Folder).Profile; others = _ports.Where(p => !SamePath(p.Folder, port.Folder)).ToList(); }
        if (!Ports.GameRunning()) RejoinSaves(port);
        var profiles = Ports.Profiles(port).Select(profile =>
        {
            string? title = Ports.TitleDir(Ports.DataDir(port, profile));
            return new { name = profile, folder = title, saves = title == null ? new List<SaveInfo>() : Saves.List(title) };
        }).ToList();
        // What "copy from" offers: the other ports' data folders that hold saves (two ports may share one folder).
        var sources = others.SelectMany(o => Ports.Profiles(o).Select(profile => (port: o, profile, title: Ports.TitleDir(Ports.DataDir(o, profile)))))
            .Where(x => x.title != null && !profiles.Any(mine => mine.folder != null && SamePath(mine.folder, x.title)))
            .Select(x => new { folder = x.port.Folder, kind = x.port.Kind, version = x.port.Version, profile = x.profile, count = Saves.List(x.title!).Count })
            .Where(x => x.count > 0).ToList();
        return new { profiles, sources, active, running = Ports.GameRunning() };
    }

    static bool SamePath(string a, string b) => Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    void ChangeSaves(string action, JsonObject m)
    {
        var port = RequirePort();
        string profile = m["profile"]?.GetValue<string>() ?? "data";
        if (!Ports.Profiles(port).Contains(profile, StringComparer.OrdinalIgnoreCase)) throw new AppError("bad_path", profile);
        if (Ports.GameRunning()) throw new AppError("game_running");
        string title = Ports.TitleDir(Ports.DataDir(port, profile)) ?? throw new AppError("no_title_dir");
        if (action == "saveImport")
        {
            string? source = PickFolder(port.Folder, Title(m));
            if (source == null) return;
            Log($"saves imported into {profile}: {Saves.Import(title, source)} ({source})");
            return;
        }
        if (action == "saveCopy")
        {
            // From another port on this PC: its saves are read, never changed.
            string from = m["from"]?.GetValue<string>() ?? "", fromProfile = m["fromProfile"]?.GetValue<string>() ?? "data";
            PortInfo source;
            lock (_lock) source = _ports.FirstOrDefault(p => SamePath(p.Folder, from) && !SamePath(p.Folder, port.Folder)) ?? throw new AppError("bad_path", from);
            if (!Ports.Profiles(source).Contains(fromProfile, StringComparer.OrdinalIgnoreCase)) throw new AppError("bad_path", fromProfile);
            string origin = Ports.TitleDir(Ports.DataDir(source, fromProfile)) ?? throw new AppError("no_saves", from);
            Log($"saves copied into {profile}: {Saves.Import(title, origin)} ({origin})");
            return;
        }
        string id = m["id"]?.GetValue<string>() ?? "";
        if (action == "saveDelete")
        {
            if (!Saves.Delete(title, id, Recycle)) return;
            Log($"save sent to the Recycle Bin: {profile}\\{id}");
            // The ports share their saves: left in another port, the same save would come back at the next start.
            bool shared;
            List<PortInfo> others;
            lock (_lock) { shared = _s.SyncSaves; others = _ports.Where(p => !SamePath(p.Folder, port.Folder)).ToList(); }
            if (!shared || !id.StartsWith(@"saves\")) return;
            foreach (var other in others)
            {
                if (!Ports.Profiles(other).Contains(profile, StringComparer.OrdinalIgnoreCase)) continue;
                if (Ports.TitleDir(Ports.DataDir(other, profile)) is not { } theirs || SamePath(theirs, title)) continue;
                foreach (var twin in Saves.List(theirs).Where(x => x.Active && Path.GetFileName(x.Id).Equals(Path.GetFileName(id), StringComparison.OrdinalIgnoreCase)))
                    if (Saves.Delete(theirs, twin.Id, Recycle)) Log($"save sent to the Recycle Bin: {other.Kind} {profile}\\{twin.Id}");
            }
            return;
        }
        bool active = m["active"]?.GetValue<bool>() == true;
        if (active) Saves.Enable(title, id);
        else Saves.Disable(title, id);
        Log($"save {(active ? "enabled" : "put aside")}: {profile}\\{id}");
    }

    // ---------------------------------------------------------------- state

    object State()
    {
        var port = Selected();
        object? selected = null, update = null;
        if (port != null)
        {
            var prefs = _s.For(port.Folder);
            var profiles = Ports.Profiles(port);
            if (!profiles.Contains(prefs.Profile, StringComparer.OrdinalIgnoreCase)) prefs.Profile = "data";
            var switches = Ports.ScriptSwitches(port);
            string gameDir = Ports.GameDir(port, prefs), settings = "", fg = "ngx";
            bool canFg = false, mfgOn = prefs.MfgUnlocker;
            try
            {
                var config = Config(port);
                settings = config.Read("settings");
                fg = port.Script ? config.FgBackend : prefs.FgBackend;
                if (port.Script) mfgOn = config.MfgUnlocker;
                canFg = !port.Script || config.PathOf("menu") != null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError) { }
            selected = new
            {
                folder = port.Folder, kind = port.Kind, version = port.Version, script = port.Script, core = Path.GetFileName(port.Core), id = port.Def.Id,
                fit = Catalog.Fit(port.Def, _gpu), online = port.Def.Online, ownLauncher = port.Def.Launch == "entry",
                // What this port offers to set: the pages and switches follow it.
                can = new
                {
                    tune = port.Def.Tunable, mods = port.Def.Tunable,
                    controls = port.Script && (File.Exists(Path.Combine(port.Folder, "controls.ini")) || File.Exists(Path.Combine(port.Folder, "controls.example.ini"))),
                },
                // A port opened through its own launcher asks for the game's folder there.
                gameDir, gameDirOk = Ports.GameDirValid(gameDir) || port.Def.Launch == "entry", profiles,
                canSeriesS = !port.Script || switches.Contains("SeriesS"), canIntro = !port.Script || switches.Contains("Intro"),
                seriesS = prefs.SeriesS, canPs5Pro = port.Def.Vodka, ps5Pro = port.Def.Vodka && !prefs.SeriesS && Config(port).IsPs5Pro(), intro = prefs.Intro, profile = prefs.Profile, streamBudget = prefs.StreamBudget,
                outputSize = prefs.Resolution, outputSizes = Game.Resolutions(port),
                ultrawide = Game.ReadsUltrawide(port) ? Game.Ultrawide(port, prefs) : File.Exists(Catalog.UltrawideDll(port)), ultrawideBuiltIn = Game.ReadsUltrawide(port),
                mods = prefs.Mods, modCount = Mods.List(Ports.ModsDir(port)).Count(f => f.On),
                updatable = Updatable(port), canRuntimes = Catalog.RuntimesMissing(port),
                fgBackend = fg, canFg, streamline = Catalog.StreamlineInstalled(port),
                // builtIn: LarpCity unlocks RTX 40/50 itself, with no file.
                mfg = new { on = mfgOn, file = Catalog.ExtraInstalled(port, Catalog.Mfg), builtIn = port.Script && _gpu.Series is 40 or 50, size = Catalog.Mfg.Size },
                xess = new { reads = Catalog.ReadsXess(port), file = Catalog.ExtraInstalled(port, Catalog.Xess), fg = prefs.XessFg && Catalog.ExtraInstalled(port, Catalog.Xess), size = Catalog.Xess.Size },
                // compat: the unsigned openNR build, the one a card before the RTX 50 is given.
                nr = new { reads = Catalog.ReadsNr(port, _gpu), file = Catalog.ExtraInstalled(port, Catalog.NrFor(_gpu)), size = Catalog.Nr.Size, compat = Catalog.NrFor(_gpu) == Catalog.NrCompat },
                frameWarp = new { reads = Catalog.ReadsFrameWarp(port, _gpu), file = Catalog.FrameWarpInstalled(port) },
                resolution = GameConfig.GetValue(settings, "resolution") ?? "", upscaler = GameConfig.GetValue(settings, "upscaler") ?? "",
                frameGeneration = GameConfig.GetValue(settings, "frame_generation") ?? "",
                line = Game.Plan(port, prefs).Display,
                // first: this port only prepares what an earlier game has shown it.
                shaders = new { state = Shaders.State(port, prefs, _gpu), first = Shaders.Way(port) is not (null or "vodka") },
            };
            update = UpdateState(port);
        }
        string[] log;
        lock (_log) log = _log.TakeLast(200).ToArray();
        return new
        {
            version = Version, language = _s.Language, scanned = _scanned, running = Running(),
            autoUpdate = _s.AutoUpdate, syncSaves = _s.SyncSaves, discordPresence = _s.DiscordPresence, installFolder = _s.InstallFolder,
            ports = _ports.Select(p => new
            {
                folder = p.Folder, kind = p.Kind, version = p.Version, script = p.Script, id = p.Def.Id,
                fit = Catalog.Fit(p.Def, _gpu), online = p.Def.Online, ownLauncher = p.Def.Launch == "entry",
                canRuntimes = Catalog.RuntimesMissing(p), update = UpdateState(p), versions = Versioned(p), caches = Ports.CacheDirs(p).Count > 0,
            }),
            port = selected, update, log,
            crash = _crash is { } crashed ? new { kind = crashed.Kind, why = crashed.Why, code = crashed.Code } : null,
            task = _task == null ? null : new { kind = _task, detail = _taskDetail, percent = _taskPercent },
            gpu = new { name = _gpu.Name, vendor = _gpu.Vendor, vramMb = _gpu.VramMb, series = _gpu.Series, rtx = _gpu.Rtx },
            advice = new { variant = _gpu.Variant, seriesS = Catalog.AdviseSeriesS(_gpu), frameGeneration = Catalog.AdviseFrameGeneration(_gpu) },
            account = AccountState(), home = _home, online = OnlineState(port),
        };
    }

    // What the page shows of a port's updates; null for a port that publishes none.
    object? UpdateState(PortInfo port)
    {
        if (!Updatable(port)) return null;
        bool canRollback = false, recovery = false;
        if (port.Kind == "LarpCity")
        {
            var installer = Installer(port);
            recovery = installer.RecoveryPending;
            try { canRollback = installer.State().LastBackup != null; } catch (Exception ex) when (ex is IOException or JsonException or AppError) { }
        }
        var u = UpdateOf(port);
        return new { status = u.Status, detail = u.Detail, available = u.Available, canRollback, recovery };
    }

    void Open(string what, string? folder = null)
    {
        var port = string.IsNullOrEmpty(folder) ? Selected() : Ports.Inspect(folder);
        string? item = what switch
        {
            "releases" => port is { Def.Repo.Length: > 0 } ? Catalog.Page(port.Def) + "/releases" : ReleaseFeed.ReleasesPage,
            "log" => File.Exists(LogFile) ? LogFile : AppSettings.AppFolder,
            _ when port == null => null,
            "folder" => port.Folder,
            "data" => Ports.DataDir(port, _s.For(port.Folder).Profile),
            "gamelog" => File.Exists(Path.Combine(port.Folder, @"logs\play.log")) ? Path.Combine(port.Folder, @"logs\play.log") : port.Folder,
            "example" => Path.Combine(port.Folder, "controls.example.ini"),
            "controls" => Path.Combine(port.Folder, "controls.ini"),
            "mods" => Directory.CreateDirectory(Ports.ModsDir(port)).FullName,
            "backups" => Directory.CreateDirectory(Path.Combine(StoreOf(port), "Backups")).FullName,
            _ => null,
        };
        if (item == null || (!item.StartsWith("https://") && !File.Exists(item) && !Directory.Exists(item))) throw new AppError("not_found", item ?? what);
        Process.Start(new ProcessStartInfo(item) { UseShellExecute = true })?.Dispose();
    }
}
