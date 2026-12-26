using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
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
                if (!Ports.GameRunning()) Clean(found);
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
                        if (m["resolution"]?.GetValue<string>() is { } size && (size == "default" || Game.Resolutions(current).Contains(size))) prefs.Resolution = size;
                        if (m["streamBudget"]?.GetValue<string>() is { } budget && (budget == "default" || (int.TryParse(budget, out int mb) && mb is > 0 and <= 9_999_999))) prefs.StreamBudget = budget;
                    }
                    _s.Save();
                    return State();
                case "gameDir":
                    var target = RequirePort();
                    string? dir = PickFolder(_s.For(target.Folder).GameDir, Title(m));
                    if (dir == null) return State();
                    // The folder itself or, picked one level too high, the one sub-folder that holds the game.
                    dir = new[] { dir }.Concat(Subfolders(dir)).FirstOrDefault(Ports.GameDirValid) ?? throw new AppError("no_game", dir);
                    _s.For(target.Folder).GameDir = dir;
                    _s.Save();
                    return State();
                case "play":
                    Play();
                    return State();
                case "config":
                    return ConfigState();
                case "saveOptions":
                    var changes = (m["changes"] as JsonArray ?? new JsonArray()).Select(c => new OptionChange(
                        c?["key"]?.GetValue<string>() ?? "",
                        c?["original"]?.GetValue<string>() ?? "", c?["value"]?.GetValue<string>() ?? "")).ToList();
                    Config().SaveOptions(changes);
                    Log($"settings saved: {string.Join(", ", changes.Select(c => $"{c.Key} = {c.Value}"))}");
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
        if (!Shaders.Can(port)) throw new AppError("unexpected", "shaders");
        if (Ports.GameRunning()) throw new AppError("game_running");
        PortPrefs prefs;
        lock (_lock) prefs = _s.For(port.Folder);
        if (!Ports.GameDirValid(prefs.GameDir)) throw new AppError("no_game", prefs.GameDir);
        _shadersStopped = false;
        int code = -1;
        try { Job("shaders", port.Kind, progress => code = Shaders.Run(port, prefs, progress, Log, p => _shaders = p)); }
        finally { _shaders = null; }
        Log($"shaders: exit {code}{(_shadersStopped ? " (stopped)" : "")}");
        Activity.Note("shaders", new { port = port.Kind, version = port.Version, code, stopped = _shadersStopped });
        if (_shadersStopped) return;
        if (code != 0) throw new AppError("shaders_failed", code.ToString());
        lock (_lock) { _s.For(port.Folder).ShadersFor = Shaders.Stamp(port, _gpu, _s.For(port.Folder)); _s.Save(); }
    }

    object Health()
    {
        PortInfo? port;
        string dir = "";
        lock (_lock) { port = Selected(); if (port != null) dir = _s.For(port.Folder).GameDir; }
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
        string data = Ports.DataDir(port);
        int saves = data.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Ports.TitleDir(data) is { } title ? Saves.List(title).Count : 0;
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
        var games = _ports.Append(port).Select(p => _s.For(p.Folder).GameDir).ToList();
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
        // The game is the same for every port: one that has no folder yet starts with the one another port uses.
        if (!Ports.GameDirValid(_s.For(port.Folder).GameDir) && _ports.Select(p => _s.For(p.Folder).GameDir).FirstOrDefault(Ports.GameDirValid) is { } game)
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
        return new GameConfig(Ports.DataDir(port), StoreOf(port), Ports.GameRunning);
    }

    object ConfigState()
    {
        var config = Config();
        return new { options = config.LoadOptions(), settingsFile = config.File, running = Running() };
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
            families = Ports.Defs.Select(def =>
            {
                var offer = offers.FirstOrDefault(o => o.Id == def.Id);
                return new
                {
                    id = def.Id, name = def.Name, repo = Catalog.Page(def), fit = Catalog.Fit(def, _gpu), ownLauncher = def.OwnLauncher,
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
            // What the port needs beside itself: LarpMoreBetter's archive is complete, VODKA's family fetches its runtimes itself.
            if (Catalog.HasRuntimeScript(port))
            {
                _taskPercent = -1;
                Catalog.GetRuntimes(port, Catalog.BaseRuntimes, Log);
            }
            lock (_lock)
            {
                _s.For(port.Folder).SeriesS = Catalog.AdviseSeriesS(_gpu);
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
        if (!Catalog.ReadsFgBackend(port)) throw new AppError("invalid_value", backend);
        if (Ports.GameRunning()) throw new AppError("game_running");
        if (backend == "streamline" && !Catalog.StreamlineInstalled(port))
            Job("streamline", "NVIDIA Streamline", progress => Catalog.InstallStreamline(port, progress, Log));
        lock (_lock) { _s.For(port.Folder).FgBackend = backend; _s.Save(); }
        Log($"frame generation backend: {backend}");
    }

    void SetXessFg(bool on)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        if (!port.Def.Vodka) throw new AppError("invalid_value", "xess");
        if (on && !Catalog.ExtraInstalled(port, Catalog.Xess)) throw new AppError("not_found", "libxess_fg.dll");
        lock (_lock) { _s.For(port.Folder).XessFg = on; _s.Save(); }
        Log($"XeSS frame generation: {(on ? "on" : "off")}");
    }

    void SetMfg(bool on)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        // The port is given the unlocker's path: there is nothing to turn on without the file.
        if (on && !Catalog.ExtraInstalled(port, Catalog.Mfg)) throw new AppError("not_found", "MFGUnlocker.dll");
        lock (_lock) { _s.For(port.Folder).MfgUnlocker = on; _s.Save(); }
        Log($"MFG Unlocker: {(on ? "on" : "off")}");
    }

    void SetUltrawide(bool on)
    {
        var port = RequirePort();
        if (!port.Def.Vodka && !port.WideByMod) throw new AppError("invalid_value", "ultrawide");
        if (Ports.GameRunning()) throw new AppError("game_running");
        lock (_lock) { _s.For(port.Folder).Ultrawide = on; _s.Save(); }
    }

    void InstallExtra(string id)
    {
        var port = RequirePort();
        if (!port.Def.Vodka) throw new AppError("invalid_value", id);
        if (id == "framewarp")
        {
            // VODKA's own downloader fetches it and checks its SHA-256 and NVIDIA's signature.
            if (!Catalog.ReadsFrameWarp(port, _gpu)) throw new AppError("invalid_value", id);
            if (Ports.GameRunning()) throw new AppError("game_running");
            Job("runtimes", "Reflex 2 Frame Warp", _ => Catalog.GetRuntimes(port, Catalog.FrameWarpComponent, Log));
            return;
        }
        var extra = id == "mfg" ? Catalog.Mfg : id == "xess" ? Catalog.Xess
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
                case "mfg": Catalog.RemoveExtra(port, Catalog.Mfg); prefs.MfgUnlocker = false; break;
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

    void Play()
    {
        var port = RequirePort();
        var prefs = _s.For(port.Folder);
        if (Running()) throw new AppError("game_running");
        if (_task != null) throw new AppError("busy");
        if (!port.Def.OwnLauncher && !Ports.GameDirValid(prefs.GameDir)) throw new AppError("no_game", prefs.GameDir);
        RejoinSaves(port);
        Log($"{port.Kind} {port.Version} · Xbox Series {(prefs.SeriesS ? "S" : "X")}");
        var started = DateTime.UtcNow;
        lock (_lock) _crash = null;
        Activity.Note("game.start", new { port = port.Kind, version = port.Version, settings = prefs });
        SyncSaves(port, pull: true);
        try { PresenceMod.Sweep(port); PresenceMod.Set(port, prefs.Mods && _s.DiscordPresence); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("Discord card: " + e.Message); }  // the game starts anyway
        try { if (port.WideByMod) PresenceMod.SetWide(port, prefs.Mods && Game.Ultrawide(prefs)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log("ultrawide: " + e.Message); }
        lock (_lock) _played = (port, Ports.TitleDir(Ports.DataDir(port)), DateTime.UtcNow);
        _presenceTimer ??= new System.Threading.Timer(_ => PresenceTick(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
        _game = Game.Start(port, prefs, Log, code =>
        {
            Log($"exit {code}");
            ReadCrash(port, code);
            Activity.Note("game.exit", new { port = port.Kind, version = port.Version, code, minutes = (int)(DateTime.UtcNow - started).TotalMinutes, why = _crash?.Why });
            if (!Ports.GameRunning()) SyncSaves(port, pull: false);
        });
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
            bool on;
            string language;
            lock (_lock) { played = _played; on = _s.DiscordPresence; language = _s.Language; }
            if (language.Length == 0) language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            Presence.Card? card = null;
            if (on && played is { } p && Running())
            {
                long start = new DateTimeOffset(p.start).ToUnixTimeSeconds();
                card = new(Presence.Details(language, Presence.Chapter(p.title), Presence.Hero(p.port, p.start)), Presence.State(p.port), start);
            }
            if (_presence.Show(card)) Log($"Discord: {card!.Details} · {card.State}");
        }
        finally { Monitor.Exit(_presenceLock); }
    }

    // What the multiplayer of Solana 0.8.6 and before left behind: its files in the ports and here, saves it had put
    // aside for one game, that game's own data folder.
    void Clean(List<PortInfo> ports)
    {
        bool all = true;
        foreach (var port in ports)
        {
            RejoinSaves(port);
            try { PresenceMod.Sweep(port); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; Log($"left in {port.Folder}: {ex.Message}"); }
        }
        try { if (all) PresenceMod.SweepOwn(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("left in Solana's folder: " + ex.Message); }
    }

    void RejoinSaves(PortInfo port)
    {
        try { if (Ports.TitleDir(Ports.DataDir(port)) is { } title && Saves.Rejoin(title) is > 0 and var back) Log($"saves given back: {back}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError) { Log("saves not given back: " + ex.Message); }
    }

    // The same saves on every port (the launcher's setting): before a port starts it takes what the others hold
    // newer, once it has stopped it gives them what it wrote. A port that never ran has no data folder yet.
    // A failure is logged and never stops the game from starting.
    void SyncSaves(PortInfo port, bool pull)
    {
        try
        {
            List<PortInfo> others;
            lock (_lock)
            {
                if (!_s.SyncSaves) return;
                others = _ports.Where(p => !SamePath(p.Folder, port.Folder)).ToList();
            }
            if (Ports.TitleDir(Ports.DataDir(port)) is not { } mine) return;
            foreach (var other in others)
            {
                if (Ports.TitleDir(Ports.DataDir(other)) is not { } theirs || SamePath(theirs, mine)) continue;
                int copied = pull ? Saves.Sync(theirs, mine) : Saves.Sync(mine, theirs);
                if (copied > 0) Log($"saves synced: {copied} {(pull ? "from" : "to")} {other.Kind} {other.Version} ({theirs})");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError) { Log("saves sync failed: " + ex.Message); }
    }

    // ---------------------------------------------------------------- updates: the latest package laid over the port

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
        lock (_lock) all = _ports.ToList();
        foreach (var listed in all)
        {
            if (Ports.Inspect(listed.Folder) is not { } port) continue;
            try { Update(install: false, port); }
            catch (Exception ex) when (ex is not AppError { Code: "busy" }) { }
        }
    }

    void Update(bool install, PortInfo port)
    {
        try
        {
            Job("update", $"{port.Kind} {port.Version}", progress =>
            {
                SetUpdate(port, "checking");
                var offer = Catalog.Offer(port.Def.Id, _gpu) ?? throw new AppError("feed", port.Kind);
                // A port that names no version (unpacked by hand) is offered the latest once: the stamp then tells.
                // LarpMoreBetter waiting for its setup already has the package: it is not offered again.
                string has = port.AwaitingSetup.Length > 0 ? port.AwaitingSetup : port.Version;
                if (has.Length > 0 && Catalog.ParseVersion(offer.Tag) <= Catalog.ParseVersion(has)) { Found(port, null); SetUpdate(port, "latest", port.Version); return; }
                // The version the user chose to leave (Versions): never put back by itself, installed when asked.
                bool kept, auto;
                lock (_lock)
                {
                    kept = _s.For(port.Folder).HeldTag == offer.Tag;
                    // Only the port in use updates itself: another one found on the PC may be a copy kept on purpose. And
                    // never LarpMoreBetter: its 0.9 then asks for a setup of its own, some 65 GB.
                    auto = _s.AutoUpdate && port.Def.Id != "lmb" && port.Folder.Equals(_s.Folder, StringComparison.OrdinalIgnoreCase);
                }
                Found(port, offer.Tag);
                SetUpdate(port, kept ? "held" : "available", offer.Tag);
                // By itself (the automatic setting) only when nothing is being played; asked for, it says why it cannot.
                if (!install && (!auto || kept || Ports.GameRunning())) return;
                LayOver(port, offer, null, "", progress);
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
        // Another version may pin other runtimes: its script fetches only what changed.
        if (Catalog.HasRuntimeScript(port)) Catalog.GetRuntimes(port, Catalog.BaseRuntimes, Log);
    }

    // The family's recent releases, the installed one and the one the port was before its last change.
    object VersionsState(PortInfo port)
    {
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

    // ---------------------------------------------------------------- saves

    // The selected port's saves (the ones the game sees, the ones put aside), and the ports it can copy some from.
    object SavesState()
    {
        PortInfo port;
        List<PortInfo> others;
        lock (_lock) { port = RequirePort(); others = _ports.Where(p => !SamePath(p.Folder, port.Folder)).ToList(); }
        if (!Ports.GameRunning()) RejoinSaves(port);
        string? folder = Ports.TitleDir(Ports.DataDir(port));
        // Two ports may share one data folder: offered once, and not when it is this port's own.
        var sources = others.Select(o => (port: o, title: Ports.TitleDir(Ports.DataDir(o))))
            .Where(x => x.title != null && (folder == null || !SamePath(folder, x.title)))
            .DistinctBy(x => Path.GetFullPath(x.title!).ToLowerInvariant())
            .Select(x => new { folder = x.port.Folder, kind = x.port.Kind, version = x.port.Version, count = Saves.List(x.title!).Count })
            .Where(x => x.count > 0).ToList();
        return new { folder, saves = folder == null ? new List<SaveInfo>() : Saves.List(folder), sources, running = Ports.GameRunning() };
    }

    static bool SamePath(string a, string b) => Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    void ChangeSaves(string action, JsonObject m)
    {
        var port = RequirePort();
        if (Ports.GameRunning()) throw new AppError("game_running");
        string title = Ports.TitleDir(Ports.DataDir(port)) ?? throw new AppError("no_title_dir");
        if (action == "saveImport")
        {
            string? source = PickFolder(port.Folder, Title(m));
            if (source == null) return;
            Log($"saves imported: {Saves.Import(title, source)} ({source})");
            return;
        }
        if (action == "saveCopy")
        {
            // From another port on this PC: its saves are read, never changed.
            string from = m["from"]?.GetValue<string>() ?? "";
            PortInfo source;
            lock (_lock) source = _ports.FirstOrDefault(p => SamePath(p.Folder, from) && !SamePath(p.Folder, port.Folder)) ?? throw new AppError("bad_path", from);
            string origin = Ports.TitleDir(Ports.DataDir(source)) ?? throw new AppError("no_saves", from);
            Log($"saves copied: {Saves.Import(title, origin)} ({origin})");
            return;
        }
        string id = m["id"]?.GetValue<string>() ?? "";
        if (action == "saveDelete")
        {
            if (!Saves.Delete(title, id, Recycle)) return;
            Log($"save sent to the Recycle Bin: {id}");
            // The ports share their saves: left in another port, the same save would come back at the next start.
            bool shared;
            List<PortInfo> others;
            lock (_lock) { shared = _s.SyncSaves; others = _ports.Where(p => !SamePath(p.Folder, port.Folder)).ToList(); }
            if (!shared || !id.StartsWith(@"saves\")) return;
            foreach (var other in others)
            {
                if (Ports.TitleDir(Ports.DataDir(other)) is not { } theirs || SamePath(theirs, title)) continue;
                foreach (var twin in Saves.List(theirs).Where(x => x.Active && Path.GetFileName(x.Id).Equals(Path.GetFileName(id), StringComparison.OrdinalIgnoreCase)))
                    if (Saves.Delete(theirs, twin.Id, Recycle)) Log($"save sent to the Recycle Bin: {other.Kind} {twin.Id}");
            }
            return;
        }
        bool active = m["active"]?.GetValue<bool>() == true;
        if (active) Saves.Enable(title, id);
        else Saves.Disable(title, id);
        Log($"save {(active ? "enabled" : "put aside")}: {id}");
    }

    // ---------------------------------------------------------------- state

    object State()
    {
        var port = Selected();
        object? selected = null, update = null;
        if (port != null)
        {
            var prefs = _s.For(port.Folder);
            bool vodka = port.Def.Vodka, pro = false;
            string settings = "";
            try { var config = Config(port); settings = config.Read(); pro = vodka && !prefs.SeriesS && config.IsPs5Pro(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppError) { }
            selected = new
            {
                folder = port.Folder, kind = port.Kind, version = port.Version, core = Path.GetFileName(port.Core), id = port.Def.Id,
                fit = Catalog.Fit(port.Def, _gpu), ownLauncher = port.Def.OwnLauncher, setup = port.AwaitingSetup,
                // What Solana sets on this port: the pages and switches follow it.
                can = new { tune = vodka, mods = vodka, wide = vodka || port.WideByMod },
                // A port opened through its own launcher asks for the game's folder there.
                gameDir = prefs.GameDir, gameDirOk = port.Def.OwnLauncher || Ports.GameDirValid(prefs.GameDir),
                seriesS = prefs.SeriesS, ps5Pro = pro, intro = prefs.Intro, streamBudget = prefs.StreamBudget,
                outputSize = prefs.Resolution, outputSizes = Game.Resolutions(port), ultrawide = Game.Ultrawide(prefs),
                mods = prefs.Mods, modCount = Mods.List(Ports.ModsDir(port)).Count(f => f.On),
                canRuntimes = Catalog.RuntimesMissing(port),
                fgBackend = prefs.FgBackend, canFg = Catalog.ReadsFgBackend(port), streamline = Catalog.StreamlineInstalled(port),
                mfg = new { on = prefs.MfgUnlocker, file = Catalog.ExtraInstalled(port, Catalog.Mfg), size = Catalog.Mfg.Size },
                xess = new { file = Catalog.ExtraInstalled(port, Catalog.Xess), fg = prefs.XessFg && Catalog.ExtraInstalled(port, Catalog.Xess), size = Catalog.Xess.Size },
                // compat: the unsigned openNR build, the one a card before the RTX 50 is given.
                nr = new { reads = Catalog.ReadsNr(port, _gpu), file = Catalog.ExtraInstalled(port, Catalog.NrFor(_gpu)), size = Catalog.Nr.Size, compat = Catalog.NrFor(_gpu) == Catalog.NrCompat },
                frameWarp = new { reads = Catalog.ReadsFrameWarp(port, _gpu), file = Catalog.FrameWarpInstalled(port) },
                resolution = GameConfig.GetValue(settings, "resolution") ?? "", upscaler = GameConfig.GetValue(settings, "upscaler") ?? "",
                frameGeneration = GameConfig.GetValue(settings, "frame_generation") ?? "",
                line = Game.Plan(port, prefs).Display,
                shaders = Shaders.State(port, prefs, _gpu),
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
                folder = p.Folder, kind = p.Kind, version = p.Version, id = p.Def.Id,
                fit = Catalog.Fit(p.Def, _gpu), ownLauncher = p.Def.OwnLauncher, setup = p.AwaitingSetup,
                canRuntimes = Catalog.RuntimesMissing(p), update = UpdateState(p), caches = Ports.CacheDirs(p).Count > 0,
            }),
            port = selected, update, log,
            crash = _crash is { } crashed ? new { kind = crashed.Kind, why = crashed.Why, code = crashed.Code } : null,
            task = _task == null ? null : new { kind = _task, detail = _taskDetail, percent = _taskPercent },
            gpu = new { name = _gpu.Name, vendor = _gpu.Vendor, vramMb = _gpu.VramMb, series = _gpu.Series, rtx = _gpu.Rtx },
            advice = new { seriesS = Catalog.AdviseSeriesS(_gpu), frameGeneration = Catalog.AdviseFrameGeneration(_gpu) },
            account = AccountState(), home = _home,
        };
    }

    object UpdateState(PortInfo port)
    {
        var u = UpdateOf(port);
        return new { status = u.Status, detail = u.Detail, available = u.Available };
    }

    void Open(string what, string? folder = null)
    {
        var port = string.IsNullOrEmpty(folder) ? Selected() : Ports.Inspect(folder);
        string? item = what switch
        {
            "log" => File.Exists(LogFile) ? LogFile : AppSettings.AppFolder,
            _ when port == null => null,
            "releases" => Catalog.Page(port.Def),
            "folder" => port.Folder,
            "data" => Ports.DataDir(port),
            "gamelog" => File.Exists(Path.Combine(port.Folder, @"logs\play.log")) ? Path.Combine(port.Folder, @"logs\play.log") : port.Folder,
            "mods" => Directory.CreateDirectory(Ports.ModsDir(port)).FullName,
            "backups" => Directory.CreateDirectory(Path.Combine(StoreOf(port), "Backups")).FullName,
            _ => null,
        };
        if (item == null || (!item.StartsWith("https://") && !File.Exists(item) && !Directory.Exists(item))) throw new AppError("not_found", item ?? what);
        Process.Start(new ProcessStartInfo(item) { UseShellExecute = true })?.Dispose();
    }
}
