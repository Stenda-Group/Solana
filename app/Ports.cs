using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Solana;

// What Solana knows of one family of ports: where it is published, how its folder is recognised, how it starts.
//   Launch "script": a larp-style PowerShell script (Script) started as the port's own .cmd files do.
//   Launch "program": its program takes the family's command line (run <game exe> --execute ...).
//   Launch "entry": Solana opens what the author tells people to double-click (Entry: its own launcher or .cmd),
//     in a window, and the port does the rest its own way. shortcut: no direct start for these, add one per port
//     when its command line is known and stable.
// Online: the multiplayer mod is known to load on it (played, not guessed).
sealed record PortDef(string Id, string Name, string Repo, string[] Cores, string Launch, string? Script, string? Entry,
    string[] Processes, bool Online, string[] DataDirs, string? GameDirFile)
{
    public bool Profiles => Id is "larpcity" or "cnf" or "larp";  // "data" and "data-*" beside the script
    // What Solana itself can set on it: the frame generation's files, ultrawide, mods on or off, the mods folder.
    // shortcut: known for these four only; a family joins the list once its own way is read and tried.
    public bool Tunable => Id is "larpcity" or "cnf" or "larp" || Vodka;
    // VODKA and what is built on it: the same program, command line, settings, runtimes script and data folder.
    public bool Vodka => Id is "vodka" or "bayside";
}

// A port found on this PC. Kind: its family's name (LarpCity, VODKA, VIctory Bogdy, Clancy, Funk Larp, larp-amd, CNF, larp).
// Core: its program. Script: it is started through its launch script.
sealed record PortInfo(string Folder, string Kind, string Version, string Core, bool Script)
{
    public PortDef Def => Ports.DefOf(Kind);
    public string ScriptPath => Path.Combine(Folder, Def.Script ?? @"bin\launch.ps1");
}

static class Ports
{
    public const string GameExe = "game_scarlett_master.exe";
    static readonly string[] LarpCores = { @"bin\larp.exe", "larp.exe" };

    // In the order a folder is recognised: the most specific first (a fork of larp also has bin\larp.exe).
    // Multiplayer (the "true" below): every family carries larp's mods loader (apps\<name>\src\mods.rs: the DLLs of
    // <root>\mods and <exe folder>\mods are loaded at start), which is all the multiplayer mod needs.
    // shortcut: played on LarpCity and VODKA only; Funk Larp, Clancy and VIctory Bogdy are open on that evidence.
    public static readonly PortDef[] Defs =
    {
        new("funk", "Funk Larp", "funkyraptorzz/funk-larp", new[] { @"bin\larp.exe" }, "script", @"bin\launch-funk.ps1", null,
            new[] { "larp" }, true, new[] { "data", @"%APPDATA%\funk-larp\data" }, "game-dir.txt"),
        new("clancy", "Clancy", "ka1qux/clancy-larp", new[] { @"bin\clancy.exe" }, "entry", null, "Clancy Launcher.exe",
            new[] { "clancy" }, true, new[] { "data" }, null),
        new("victory", "VIctory Bogdy", "git.victorybogdy.com/victory-bogdy/victory-bogdy", new[] { "victory-amd.exe" }, "entry", null, "PLAY.cmd",
            new[] { "victory-amd" }, true, Array.Empty<string>(), "game-folder.txt"),
        // BaysideVI: VODKA with fixes for the Radeon RX 9000 (4.0.0: "Rebased onto skuza-oss/vodka v0.7.3"), the same
        // files under another name. Before VODKA: only its stamp or its folder's name tells them apart.
        // shortcut: its 3.0.0 was built on larp-amd, another layout: not offered (AssetOf). Never run by us.
        new("bayside", "BaysideVI", "Micuks/BaysideVI", new[] { "vodka.exe" }, "program", null, null,
            new[] { "vodka" }, true, new[] { @"%LOCALAPPDATA%\larp\data" }, null),
        new("vodka", "VODKA", "git.vodka.build/skuza/vodka|git.gtahub.st/skuza/vodka", new[] { "vodka.exe", @"bin\vodka.exe" }, "program", null, null,
            new[] { "vodka" }, true, new[] { @"%LOCALAPPDATA%\larp\data" }, null),
        // LarpMoreBetter (larp-more-better, on git.gtahub.st with a GitHub mirror): "Run larp-launcher.exe", which picks
        // bin\larp.exe or bin\larp-znver5.exe (AMD Zen 5) and keeps every choice in lmb.toml; saves in data\. The mirror
        // is the one asked: GTAHub holds the same archive cut in four pieces, GitHub whole and with its SHA-256.
        // shortcut: opened through its own launcher, never run by us; its shader cache (%LOCALAPPDATA%\larp-epoch3-frontier,
        // which larp-frontier shares) is left to its own Tools page. Multiplayer: open on its loader's source, not played.
        new("lmb", "LarpMoreBetter", "larp-more-better/larp-more-better", new[] { @"bin\larp.exe" }, "entry", null, "larp-launcher.exe",
            new[] { "larp", "larp-znver5" }, true, new[] { "data" }, null),
        // larp-amd (a fork of the CNF build): its README says to unpack it and open launcher.cmd, and its release
        // notes name data\, cache\, game-dir.txt, options.ini, launcher.ini and controls.ini as the user's.
        // shortcut: opened through its own launcher, its package's scripts were not read; multiplayer not tried on it.
        new("larpamd", "larp-amd", "", new[] { @"bin\larp.exe" }, "entry", null, "launcher.cmd",
            new[] { "larp" }, false, new[] { "data" }, "game-dir.txt"),
        // Jaxe (JaxeMaster/Jaxe): "Unpack into a new folder, run jaxe Launcher.cmd"; saves in %LOCALAPPDATA%\jaxe\data.
        // shortcut: opened through its own launcher, never run by us; multiplayer not tried on it.
        new("jaxe", "Jaxe", "JaxeMaster/Jaxe", new[] { @"bin\jaxe.exe" }, "entry", null, "jaxe Launcher.cmd",
            new[] { "jaxe" }, false, new[] { @"%LOCALAPPDATA%\jaxe\data" }, null),
        // LarpCity left GitHub for its own forge on 16 December 2026 (GitHub closed it and its 1,600 forks, larp-amd
        // among them, on Take-Two's notice).
        new("larpcity", "LarpCity", "git.larpcity.xyz/larpcity/larp", LarpCores, "script", @"bin\launch.ps1", null,
            new[] { "larp" }, true, new[] { "data" }, "game-dir.txt"),
        // Found on the PC only: nothing of theirs is published to download.
        new("cnf", "CNF", "", LarpCores, "script", @"bin\launch.ps1", null, new[] { "larp" }, true, new[] { "data" }, "game-dir.txt"),
        new("larp", "larp", "", LarpCores, "script", @"bin\launch.ps1", null, new[] { "larp" }, true, new[] { "data" }, "game-dir.txt"),
    };
    public static PortDef DefOf(string kind) => Defs.FirstOrDefault(d => d.Name == kind) ?? Defs[^1];
    public static PortDef DefById(string id) => Defs.FirstOrDefault(d => d.Id == id) ?? throw new AppError("not_found", id);
    public static readonly string[] ProcessNames = Defs.SelectMany(d => d.Processes).Append("game_scarlett_master").Distinct().ToArray();

    // The file Solana leaves in a port it installed or updated: the release it comes from (ports that name no version).
    public const string Stamp = "solana-port.json";

    // What this folder holds, or null when it is not a port.
    public static PortInfo? Inspect(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
        folder = Path.GetFullPath(folder).TrimEnd('\\');
        string head = "";
        foreach (var name in new[] { "BUILD.txt", "README.txt" })
            try { if (head.Length == 0 && File.Exists(Path.Combine(folder, name))) head = File.ReadLines(Path.Combine(folder, name)).FirstOrDefault() ?? ""; }
            catch (IOException) { }
        // Several families share bin\larp.exe. A port Solana installed says which one it is (its stamp), and that
        // comes first; any other folder is told by what only its family has.
        string stamped = StampedId(folder);
        foreach (var def in Defs.OrderByDescending(d => d.Id == stamped))
        {
            string? exe = def.Cores.FirstOrDefault(f => File.Exists(Path.Combine(folder, f)));
            if (exe == null) continue;
            // The bin folder of a port is that port, not another one.
            string? parent = Path.GetDirectoryName(folder);
            if (!exe.Contains('\\') && parent != null && Path.GetFileName(folder).Equals("bin", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(parent, "bin", exe))) return null;
            bool match = def.Id == stamped || def.Id switch
            {
                "funk" => File.Exists(Path.Combine(folder, def.Script!)),
                "lmb" => head.StartsWith("LarpMoreBetter") && File.Exists(Path.Combine(folder, def.Entry!)),
                "larpamd" => File.Exists(Path.Combine(folder, def.Entry!)),  // launcher.cmd: no other larp has one
                "bayside" => Path.GetFileName(folder).Contains("bayside", StringComparison.OrdinalIgnoreCase),  // unpacked by hand: BaysideVI-v4.0.0-win64
                "larpcity" => head.Contains("LarpCity"),
                "cnf" => head.Contains("CNF", StringComparison.OrdinalIgnoreCase),
                _ => true,
            };
            if (!match) continue;
            bool script = def.Script != null && File.Exists(Path.Combine(folder, def.Script));
            return new PortInfo(folder, def.Name, VersionOf(folder, def, exe, head), Path.Combine(folder, exe), script);
        }
        return null;
    }

    // The version a port says it is: Solana's own stamp, what the family writes (BUILD.txt, VERSION, CHANGELOG.md),
    // the folder's name, and at last the program's own version.
    static string VersionOf(string folder, PortDef def, string exe, string head)
    {
        try
        {
            // LarpMoreBetter says it itself, and is also updated by hand (its "dropin" archives): before our stamp.
            string own = Path.Combine(folder, @"bin\version.json");
            if (def.Id == "lmb" && File.Exists(own) && Regex.Match(File.ReadAllText(own), @"""version""\s*:\s*""v?([\w.-]{1,40})""") is { Success: true } l) return l.Groups[1].Value;
            string stamp = Path.Combine(folder, Stamp);
            // "v0.7.5" and larp-amd's "amd-4.7.4" are shown as their number.
            if (File.Exists(stamp) && Regex.Match(File.ReadAllText(stamp), @"""tag""\s*:\s*""(?:v|amd-)?([\w.-]{1,40})""") is { Success: true } s) return s.Groups[1].Value;
            // larp-amd unpacked by hand: only its folder may tell (larp-amd-4.7.4), nothing read in its package does.
            if (def.Id == "larpamd") return Regex.Match(Path.GetFileName(folder), @"amd-(\d+\.\d+(\.\d+)?)") is { Success: true } a ? a.Groups[1].Value : "";
            // BaysideVI's files name VODKA's version (its CHANGELOG.md is VODKA's): only its folder may tell its own.
            if (def.Id == "bayside") return Regex.Match(Path.GetFileName(folder), @"v(\d+\.\d+\.\d+)") is { Success: true } b ? b.Groups[1].Value : "";
            if (Regex.Match(head, @"v(\d+\.\d+\.\d+[\w.-]*)") is { Success: true } m) return m.Groups[1].Value;
            if (File.Exists(Path.Combine(folder, "VERSION")) && Regex.Match(File.ReadLines(Path.Combine(folder, "VERSION")).FirstOrDefault() ?? "", @"\A\s*v?(\d+(\.\d+){1,3})") is { Success: true } v)
                return v.Groups[1].Value;
            if (def.Id == "vodka" && VodkaVersion(folder) is { } vodka) return vodka;
            if (Regex.Match(Path.GetFileName(folder), @"v(\d+\.\d+\.\d+)") is { Success: true } n) return n.Groups[1].Value;
            if (def.Id is "larp" or "cnf") return FileVersionInfo.GetVersionInfo(Path.Combine(folder, exe)).ProductVersion ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return "";
    }

    static string StampedId(string folder)
    {
        try
        {
            string stamp = Path.Combine(folder, Stamp);
            return File.Exists(stamp) ? Regex.Match(File.ReadAllText(stamp), @"""port""\s*:\s*""(\w{1,20})""").Groups[1].Value : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    public static void WriteStamp(string folder, string id, string tag) =>
        Files.WriteText(Path.Combine(folder, Stamp), $"{{ \"port\": \"{id}\", \"tag\": \"{tag}\" }}\n");

    // VODKA names its version at the top of its CHANGELOG.md ("## 0.5.5 - ..."); its program carries none.
    static string? VodkaVersion(string folder)
    {
        try
        {
            var m = File.ReadLines(Path.Combine(folder, "CHANGELOG.md")).Take(30).Select(l => Regex.Match(l, @"^##\s*v?(\d+\.\d+\.\d+)")).FirstOrDefault(x => x.Success);
            return m?.Groups[1].Value;
        }
        catch (IOException) { return null; }
    }

    // Every port on this PC: running ones first, then a walk of the fixed drives (a few levels deep, ~10 s at most).
    public static List<PortInfo> Scan(IEnumerable<string> extra)
    {
        var found = new Dictionary<string, PortInfo>(StringComparer.OrdinalIgnoreCase);
        void Try(string? folder)
        {
            if (folder == null) return;
            var p = Inspect(folder);
            if (p != null) found[p.Folder] = p;
        }
        foreach (var e in extra) Try(e);
        foreach (var name in Defs.SelectMany(d => d.Processes).Distinct())
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try
                {
                    string? dir = Path.GetDirectoryName(proc.MainModule?.FileName);
                    Try(dir);
                    Try(Path.GetDirectoryName(dir));  // bin\larp.exe
                }
                catch { }
                finally { proc.Dispose(); }
            }

        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Windows", "ProgramData", "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs", "AppData",
            "node_modules", ".git", "WinSxS", "cache", "shader-replace", "Microsoft", "Packages", "WindowsApps" };
        var deadline = Stopwatch.StartNew();
        var queue = new Queue<(string dir, int depth)>();
        // Where people unzip things first (deeper than the drive walk reaches), then every fixed drive.
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        foreach (var f in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Desktop), downloads,
                     Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }.Where(Directory.Exists))
            queue.Enqueue((f, 1));
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && !IsAlias(d.Name)))
            queue.Enqueue((d.RootDirectory.FullName, 0));
        while (queue.Count > 0 && deadline.ElapsedMilliseconds < 10000)
        {
            var (dir, depth) = queue.Dequeue();
            Try(dir);
            if (depth >= 4) continue;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var info = new DirectoryInfo(sub);
                    if (skip.Contains(info.Name) || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    queue.Enqueue((sub, depth + 1));
                }
            }
            catch { }
        }
        // The newest version first, then the most recently used.
        return found.Values.OrderByDescending(p => VersionKey(p.Version)).ThenByDescending(LastUse).ToList();
    }

    internal static Version VersionKey(string v)
    {
        var m = Regex.Match(v, @"^\d+(\.\d+){1,3}");
        bool preview = v.Contains('-');  // 1.3.0-rc.1 comes before 1.3.0
        return m.Success && Version.TryParse(m.Value, out var r)
            ? new Version(r.Major, Math.Max(r.Minor, 0), Math.Max(r.Build, 0), preview ? 0 : 1)
            : new Version(0, 0);
    }

    static DateTime LastUse(PortInfo p)
    {
        try
        {
            return new[] { p.Core, Path.Combine(p.Folder, @"logs\play.log") }.Where(File.Exists)
                .Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        }
        catch { return DateTime.MinValue; }
    }

    // Why a port's folder must not be sent to the Recycle Bin, or null: a drive's root, or a folder that holds the game.
    public static string? RemovalBlocker(string folder, IEnumerable<string> gameDirs)
    {
        string full = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        if (Path.GetDirectoryName(full.TrimEnd('\\')) == null) return "bad_path";
        if (GameDirValid(folder)) return "holds_game";
        foreach (var game in gameDirs.Where(GameDirValid))
            if ((Path.GetFullPath(game).TrimEnd('\\') + "\\").StartsWith(full, StringComparison.OrdinalIgnoreCase)) return "holds_game";
        return null;
    }

    // Where the port reads its mods: beside options.ini for a script port, beside its program otherwise.
    public static string ModsDir(PortInfo p) => Path.Combine(p.Script ? p.Folder : Path.GetDirectoryName(p.Core)!, "mods");

    public static bool GameRunning()
    {
        // For trials on a throw-away port while a real game runs on this PC.
        if (Environment.GetEnvironmentVariable("SOLANA_TEST_NO_GAME") == "1") return false;
        foreach (var name in ProcessNames)
        {
            var processes = Process.GetProcessesByName(name);
            try { if (processes.Any(p => !p.HasExited)) return true; }
            catch { }
            finally { foreach (var p in processes) p.Dispose(); }
        }
        return false;
    }

    // The port whose program runs now, by the folder its process was started from; null when none is found
    // (no game, or a process that cannot be read).
    public static PortInfo? RunningPort(IEnumerable<PortInfo> ports)
    {
        var list = ports.ToList();
        foreach (var name in Defs.SelectMany(d => d.Processes).Distinct())
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var proc in processes)
                {
                    string? path = null;
                    try { path = proc.HasExited ? null : proc.MainModule?.FileName; } catch { }
                    if (path != null && list.FirstOrDefault(p => path.StartsWith(p.Folder + "\\", StringComparison.OrdinalIgnoreCase)) is { } found) return found;
                }
            }
            finally { foreach (var p in processes) p.Dispose(); }
        }
        return null;
    }

    // The switches the port's launch script takes (param([switch]$Intro, [switch]$SeriesS) in LarpCity).
    public static HashSet<string> ScriptSwitches(PortInfo p)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!p.Script) return set;
        try
        {
            string head = string.Join("\n", File.ReadLines(p.ScriptPath).Take(40));
            foreach (Match m in Regex.Matches(Regex.Match(head, @"(?im)^\s*param\((.*)\)\s*$").Groups[1].Value, @"\[switch\]\s*\$(\w+)"))
                set.Add(m.Groups[1].Value);
        }
        catch (IOException) { }
        return set;
    }

    // The data folders a script port can start on: "data" and its "data-*" neighbours (each holds saves and settings).
    public static List<string> Profiles(PortInfo p)
    {
        var list = new List<string> { "data" };
        if (!p.Script || !p.Def.Profiles) return list;
        try
        {
            list.AddRange(Directory.EnumerateDirectories(p.Folder, "data-*").Select(Path.GetFileName).OfType<string>()
                .Where(n => Regex.IsMatch(n, @"\Adata-[\w.-]+\z")).Order(StringComparer.OrdinalIgnoreCase));
        }
        catch (IOException) { }
        return list;
    }

    static readonly Dictionary<string, string> CoreConfig = new(StringComparer.OrdinalIgnoreCase);

    // What a program of VODKA's family answers to "config" (its data_dir and cache_dir lines), asked once.
    static string ConfigOf(PortInfo p)
    {
        lock (CoreConfig)
        {
            if (CoreConfig.TryGetValue(p.Core, out var known)) return known;
            string text = "";
            try
            {
                using var proc = Process.Start(new ProcessStartInfo(p.Core, "config")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
                var reading = proc.StandardOutput.ReadToEndAsync();
                if (proc.WaitForExit(5000) && reading.Wait(1000)) text = reading.Result;
                else try { proc.Kill(); } catch { }
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
            return CoreConfig[p.Core] = text;
        }
    }

    internal static string? ConfigLine(string config, string key) =>
        Regex.Match(config, $@"(?m)^{key}\s*:\s*(.+?)\s*$") is { Success: true } m && Path.IsPathFullyQualified(m.Groups[1].Value) ? m.Groups[1].Value : null;

    static string LocalLarp(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp", name);

    // Where the port keeps its saves and settings. A script port: the chosen folder beside the script.
    // Another one: what its program answers to "config" (%LOCALAPPDATA%\larp\data unless the user set LARP_DATA_DIR).
    public static string DataDir(PortInfo p, string profile)
    {
        if (p.Script && p.Def.Profiles) return Files.Guarded(p.Folder, Profiles(p).Contains(profile, StringComparer.OrdinalIgnoreCase) ? profile : "data");
        if (!p.Def.Vodka)
        {
            // The first of the family's usual places that exists; a port that never ran has none yet.
            var places = p.Def.DataDirs.Select(d => Environment.ExpandEnvironmentVariables(d)).Select(d => Path.IsPathFullyQualified(d) ? d : Path.Combine(p.Folder, d)).ToList();
            return places.FirstOrDefault(Directory.Exists) ?? places.FirstOrDefault() ?? Path.Combine(p.Folder, "data");
        }
        return ConfigLine(ConfigOf(p), "data_dir") ?? LocalLarp("data");
    }

    // What a port makes again by itself: translated shaders, prepared pipelines, unpacked textures. In "cache" beside
    // the port or its program; VODKA's family names its own (%LOCALAPPDATA%\larp\cache unless one stands beside the
    // program), which is why deleting the port's folder left it there (a friend's RX 9070 XT, 15/12/2026).
    // Only folders named "cache" are ever listed: saves and settings are in none of them.
    // shortcut: Funk Larp and Clancy may keep one elsewhere, never read; the graphics driver's own cache is not ours.
    public static List<string> CacheDirs(PortInfo p)
    {
        var places = new List<string> { Path.Combine(p.Folder, "cache"), Path.Combine(Path.GetDirectoryName(p.Core)!, "cache") };
        if (p.Def.Vodka) places.Add(ConfigLine(ConfigOf(p), "cache_dir") ?? LocalLarp("cache"));
        return places.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(d => Path.GetFileName(d).Equals("cache", StringComparison.OrdinalIgnoreCase) && Directory.Exists(d) && !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint))
            .ToList();
    }

    public static long CacheBytes(PortInfo p)
    {
        var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return CacheDirs(p).Sum(d => new DirectoryInfo(d).EnumerateFiles("*", all).Sum(f => f.Length));
    }

    // Empties them (the folders stay). What is held open or protected stays too, and is counted.
    public static int ClearCaches(PortInfo p)
    {
        int left = 0;
        foreach (string dir in CacheDirs(p))
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                try
                {
                    if (entry is DirectoryInfo sub && !sub.Attributes.HasFlag(FileAttributes.ReparsePoint)) sub.Delete(true);
                    else entry.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left++; }
            }
        return left;
    }

    // The folder of the title inside a data folder (data\7952987A): the one that has settings.ini, else the only one.
    // A letter made by "subst" shows a folder of another drive a second time: its ports would be listed twice, and
    // deleting the "copy" would delete the port itself.
    internal static bool IsAlias(string drive)
    {
        var target = new System.Text.StringBuilder(600);
        return QueryDosDevice(drive.TrimEnd('\\'), target, target.Capacity) > 0 && target.ToString().StartsWith(@"\??\", StringComparison.Ordinal);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern uint QueryDosDevice(string name, System.Text.StringBuilder target, int size);

    public static string? TitleDir(string dataDir)
    {
        try
        {
            var subs = Directory.GetDirectories(dataDir);
            return subs.FirstOrDefault(d => File.Exists(Path.Combine(d, "settings.ini"))) ?? (subs.Length == 1 ? subs[0] : null);
        }
        catch (IOException) { return null; }
    }

    public static string GameDir(PortInfo p, PortPrefs prefs)
    {
        if (p.Def.GameDirFile == null) return prefs.GameDir;
        try { return File.ReadLines(Path.Combine(p.Folder, p.Def.GameDirFile)).FirstOrDefault()?.Trim() ?? ""; }
        catch (IOException) { return ""; }
    }

    public static bool GameDirValid(string dir)
    {
        try { return Path.IsPathFullyQualified(dir) && File.Exists(Path.Combine(dir, GameExe)); }
        catch (ArgumentException) { return false; }
    }

    public static void SetGameDir(PortInfo p, PortPrefs prefs, string dir)
    {
        if (!GameDirValid(dir)) throw new AppError("no_game", dir);
        // As configure.cmd writes it: with a UTF-8 mark, which Windows PowerShell needs to read an accent in the path.
        prefs.GameDir = dir;
        if (p.Def.GameDirFile == null) return;
        string file = Path.Combine(p.Folder, p.Def.GameDirFile);
        // VIctory Bogdy's .cmd reads it back with "set /p": the console's code page, no mark, no line end.
        if (p.Def.Launch == "entry")
            File.WriteAllText(file, dir, System.Text.CodePagesEncodingProvider.Instance.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage) ?? System.Text.Encoding.Default);
        else File.WriteAllText(file, dir + Environment.NewLine, new System.Text.UTF8Encoding(true));
    }
}
