using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Solana;

// What Solana knows of one family of ports: where it is published, how its folder is recognised, how it starts.
// Entry: the port's own launcher, which Solana opens in its window and which does the rest its own way. None: its
// program is started with the command line VODKA's family takes (run <game exe> --execute ...).
// DataDirs: where it keeps saves and settings; VODKA's family says it itself (Ports.DataDir).
sealed record PortDef(string Id, string Name, string Repo, string[] Cores, string? Entry, string[] Processes, string[] DataDirs)
{
    public bool OwnLauncher => Entry != null;
    // VODKA's descendants: the same command line, settings, runtimes script and data folder. All Solana sets on a port
    // (frame generation's files, ultrawide, mods) it sets on these.
    public bool Vodka => Cores.Length > 0 && !OwnLauncher;
}

// A port found on this PC. Kind: its family's name. Core: its program.
sealed record PortInfo(string Folder, string Kind, string Version, string Core)
{
    public PortDef Def => Ports.DefOf(Kind);
    // LarpMoreBetter 0.9 or newer laid over a 0.8: the version its launcher has yet to prepare (Native Setup), while the
    // game still starts on the older program, in bin. Empty otherwise.
    public string AwaitingSetup => Def.Id == "lmb" && InBin ? Ports.OwnVersion(Folder, "release-manifest.json") : "";
    // LarpMoreBetter 0.9: its interface stays 16:9 in the middle of a wide screen without our plugin (PresenceMod.SetWide).
    public bool WideByMod => Def.Id == "lmb" && !InBin;
    bool InBin => Core.StartsWith(Folder + @"\bin\", StringComparison.OrdinalIgnoreCase);
}

static class Ports
{
    public const string GameExe = "game_scarlett_master.exe";

    // The five families kept on 26 December 2026, in the order the page shows them and a card is advised one.
    public static readonly PortDef[] Defs =
    {
        // LarpMoreBetter (larp-more-better, on git.gtahub.st with a GitHub mirror): "open larp-launcher.exe", which keeps
        // every choice in lmb.toml; saves in data\. Since 0.9.0 its Native Setup makes larp.exe at the root from the
        // player's own files; before, the program was bin\larp.exe; a package just unpacked has the launcher alone.
        // shortcut: opened through its own launcher, never run by us; its shader cache is left to its own Tools page.
        new("lmb", "LarpMoreBetter", "larp-more-better/larp-more-better", new[] { "larp.exe", @"bin\larp.exe", "larp-launcher.exe" }, "larp-launcher.exe",
            new[] { "larp", "larp-znver5" }, new[] { "data" }),
        // Vodka Continued (ClemEsBot1, on GTAHub): VODKA 0.9.2 taken further since its author stopped on 25 December 2026.
        new("continued", "Vodka Continued", "git.gtahub.st/ClemEsBot1/vodka-continued", new[] { "vodka-continued.exe" }, null,
            new[] { "vodka-continued" }, Array.Empty<string>()),
        // Tequila (recompdev, GPL-3.0): the same program and command line under another name, for GeForce RTX.
        new("tequila", "Tequila", "recompdev/tequila", new[] { "tequila.exe" }, null, new[] { "tequila" }, Array.Empty<string>()),
        // BaysideVI: VODKA 0.7.3 with fixes for the Radeon RX 9000. Its program is still named vodka.exe: only Solana's
        // stamp or its folder's name tells it from VODKA itself, which nobody publishes any more.
        new("bayside", "BaysideVI", "Micuks/BaysideVI", new[] { "vodka.exe" }, null, new[] { "vodka" }, Array.Empty<string>()),
        // PengVIn is for Linux: "Windows is not and will not be supported". Shown with its page, nothing to install here.
        new("pengvin", "PengVIn", "", Array.Empty<string>(), null, Array.Empty<string>(), Array.Empty<string>()),
    };
    public static PortDef DefOf(string kind) => Defs.First(d => d.Name == kind);
    public static PortDef DefById(string id) => Defs.FirstOrDefault(d => d.Id == id) ?? throw new AppError("not_found", id);
    public static readonly string[] ProcessNames = Defs.SelectMany(d => d.Processes).Append("game_scarlett_master").Distinct().ToArray();

    // The file Solana leaves in a port it installed or updated: the release it comes from (ports that name no version).
    public const string Stamp = "solana-port.json";

    // What this folder holds, or null when it is not a port.
    public static PortInfo? Inspect(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
        folder = Path.GetFullPath(folder).TrimEnd('\\');
        string stamped = StampedId(folder);
        foreach (var def in Defs)
        {
            string? exe = def.Cores.FirstOrDefault(f => File.Exists(Path.Combine(folder, f)));
            if (exe == null) continue;
            // The bin folder of a port is that port, not another one.
            string? parent = Path.GetDirectoryName(folder);
            if (!exe.Contains('\\') && parent != null && Path.GetFileName(folder).Equals("bin", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(parent, "bin", exe))) return null;
            bool match = def.Id == stamped || def.Id switch
            {
                "lmb" => File.Exists(Path.Combine(folder, def.Entry!)) && Regex.IsMatch(FirstLine(folder, "README.txt"), @"\A\s*(LarpMoreBetter|LMB )"),
                "bayside" => Path.GetFileName(folder).Contains("bayside", StringComparison.OrdinalIgnoreCase),  // unpacked by hand: BaysideVI-v4.0.0-win64
                _ => true,
            };
            if (match) return new PortInfo(folder, def.Name, VersionOf(folder, def, exe), Path.Combine(folder, exe));
        }
        return null;
    }

    static string FirstLine(string folder, string name)
    {
        try { return File.ReadLines(Path.Combine(folder, name)).FirstOrDefault() ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // The version a port says it is: LarpMoreBetter's own file, Solana's stamp, the folder's name, the changelog.
    // The version LarpMoreBetter writes in one of its own files, or "".
    internal static string OwnVersion(string folder, string file)
    {
        try { return Regex.Match(File.ReadAllText(Path.Combine(folder, file)), @"""version""\s*:\s*""v?([\w.-]{1,40})""") is { Success: true } v ? v.Groups[1].Value : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    static string VersionOf(string folder, PortDef def, string exe)
    {
        try
        {
            // LarpMoreBetter also updates itself, and by hand: what it says comes before our stamp. The program that runs
            // tells which file: bin\version.json up to 0.8, still the one in use until 0.9's Native Setup is done.
            if (def.Id == "lmb" && OwnVersion(folder, exe.StartsWith(@"bin\") ? @"bin\version.json" : "release-manifest.json") is { Length: > 0 } own) return own;
            string stamp = Path.Combine(folder, Stamp);
            // "v0.7.1" and "vodka-continued-1.1.1" are shown as their number.
            if (File.Exists(stamp) && Regex.Match(File.ReadAllText(stamp), @"""tag""\s*:\s*""(?:vodka-continued-|v)?([\w.-]{1,40})""") is { Success: true } s) return s.Groups[1].Value;
            // BaysideVI's CHANGELOG.md is VODKA's: only its folder may tell its own version.
            if (def.Id != "bayside" && ChangelogVersion(folder) is { } version) return version;
            if (Regex.Match(Path.GetFileName(folder), @"v(\d+\.\d+\.\d+)") is { Success: true } n) return n.Groups[1].Value;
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

    // VODKA's descendants name their version at the top of their CHANGELOG.md ("## 1.1.1 - ...", "## v0.7.1 (...)").
    static string? ChangelogVersion(string folder)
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
                    Try(Path.GetDirectoryName(dir));  // LarpMoreBetter's bin\larp.exe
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
            return File.GetLastWriteTimeUtc(p.Core);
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

    // Where the port reads its mods: beside its program.
    public static string ModsDir(PortInfo p) => Path.Combine(Path.GetDirectoryName(p.Core)!, "mods");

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

    // Where the port keeps its saves and settings: what a program of VODKA's family answers to "config"
    // (%LOCALAPPDATA%\larp\data unless the user set LARP_DATA_DIR or a "data" folder stands beside it), else its own folder.
    public static string DataDir(PortInfo p) =>
        p.Def.Vodka ? ConfigLine(ConfigOf(p), "data_dir") ?? LocalLarp("data") : Path.Combine(p.Folder, p.Def.DataDirs[0]);

    // What a port makes again by itself: translated shaders, prepared pipelines, unpacked textures. In "cache" beside
    // the port or its program; VODKA's family names its own (%LOCALAPPDATA%\larp\cache unless one stands beside the
    // program), which is why deleting the port's folder left it there (a friend's RX 9070 XT, 15/12/2026).
    // Only folders named "cache" are ever listed: saves and settings are in none of them.
    // shortcut: the graphics driver's own cache is not ours.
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

    public static bool GameDirValid(string dir)
    {
        try { return Path.IsPathFullyQualified(dir) && File.Exists(Path.Combine(dir, GameExe)); }
        catch (ArgumentException) { return false; }
    }
}
