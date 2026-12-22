using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Solana;

// Solana.exe --self-test <report file>: the checks that need no game and no network, on throw-away folders.
// With SOLANA_TEST_PORT set to a port's folder, the settings and saves checks run on copies of its real files.
static class SelfTest
{
    static readonly List<string> Lines = new();
    static bool _failed;

    static void Check(string name, bool ok, string detail = "")
    {
        Lines.Add($"{(ok ? "ok  " : "FAIL")} {name}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
        _failed |= !ok;
    }

    static string? Code(Action action)
    {
        try { action(); return null; } catch (AppError e) { return e.Code; }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetErrorMode(uint mode);

    public static int Run(string report)
    {
        SetErrorMode(1);  // SEM_FAILCRITICALERRORS: a fake program (two letters, "MZ") must fail, not open a Windows box that waits for a click
        string root = Path.Combine(Path.GetTempPath(), $"solana-selftest-{Guid.NewGuid():N}");
        string? real = Environment.GetEnvironmentVariable("SOLANA_TEST_PORT");
        try
        {
            Directory.CreateDirectory(root);
            AppSettings.AppFolder = Path.Combine(root, "app");
            Detection();
            var port = FakePort(root, real);
            Settings(port, root);
            Launch(port, root);
            Updater(root);
            Archives(root);
            Versions(root);
            Families(root);
            Multiplayer(port, root);
            Check("discord card: chapter and hero", Presence.Details("fr", Presence.ChapterOf("(Auto) Moses"), "jason") == "Chapitre II - Joue avec Jason"
                && Presence.Details("en", null, "lucia") == "Playing as Lucia" && Presence.Details("fr", Presence.ChapterOf("Unknown"), null) == "Mode histoire"
                && Presence.ChapterOf("The End of the Road") == "V" && Presence.ChapterOf("Конец пути") == "V"
                && Presence.Multiplayer("fr") == "Multijoueur" && Presence.Multiplayer("ru") == "Мультиплеер");
            OwnUpdate(root);
            Health(root);
            Faster(root);
            if (int.TryParse(Environment.GetEnvironmentVariable("SOLANA_TEST_FASTER_SERVER"), out int serve)) RealServer(serve);
            if (real != null) SavesOn(real, root);
            if (real != null && int.TryParse(Environment.GetEnvironmentVariable("SOLANA_TEST_SHADERS"), out int seconds)) RealShaders(real, seconds);
            if (Environment.GetEnvironmentVariable("SOLANA_TEST_NET") == "1") Network(root);
        }
        catch (Exception ex) { Check("no exception", false, ex.ToString()); }
        finally { try { Directory.Delete(root, recursive: true); } catch { } }
        File.WriteAllLines(report, Lines.Append(_failed ? "FAILED" : "ALL OK"));
        return _failed ? 1 : 0;
    }

    static void Detection()
    {
        var a = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303);
        Check("gpu: RTX 50 -> nvidia package, Series X, DLSS up to 6x", a is { Vendor: "nvidia", Series: 50, Variant: "nvidia" } && !Catalog.AdviseSeriesS(a) && Catalog.AdviseFrameGeneration(a) == "dlss6");
        var b = Catalog.Describe("NVIDIA GeForce RTX 3070", 8192);
        Check("gpu: RTX 30 8 GB -> Series S, FSR", b.Rtx && Catalog.AdviseSeriesS(b) && Catalog.AdviseFrameGeneration(b) == "fsr");
        Check("gpu: GTX is not RTX", !Catalog.Describe("NVIDIA GeForce GTX 1660 SUPER", 6144).Rtx);
        Check("gpu: Radeon -> amd package", Catalog.Describe("AMD Radeon RX 9070 XT", 16384) is { Vendor: "amd", Variant: "amd", Rtx: false });
        Check("gpu: Arc -> arc package", Catalog.Describe("Intel(R) Arc(TM) B580 Graphics", 12288) is { Vendor: "intel", Variant: "arc" });
    }

    // The five families: each one's folder, as its archive lays it out, is recognised and has its way to start;
    // and what each card is told.
    static void Families(string root)
    {
        string Make(string name, params string[] files)
        {
            string dir = Path.Combine(root, "families", name);
            foreach (var f in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!);
                File.WriteAllText(Path.Combine(dir, f), f == "VERSION" ? "1.8.3\n" : f == "CHANGELOG.md" ? "# Changelog\n\n## 0.7.0 - 2026\n" : "x");
            }
            return dir;
        }
        var funk = Ports.Inspect(Make("funk-larp-v1.5.2", @"bin\larp.exe", @"bin\launch-funk.ps1", "options.ini"));
        var clancy = Ports.Inspect(Make("Clancy", @"bin\clancy.exe", "Clancy Launcher.exe", "VERSION"));
        var victory = Ports.Inspect(Make("victory", "victory-amd.exe", "PLAY.cmd"));
        var vodka = Ports.Inspect(Make("vodka", "vodka.exe", "CHANGELOG.md"));
        Check("families: Funk Larp, by its script, with its folder's version", funk is { Kind: "Funk Larp", Version: "1.5.2", Script: true } && funk.Def is { Launch: "script", Online: true });
        // The multiplayer mod goes where each port's loader looks: <root>\mods, or the mods folder beside its program.
        Check("families: each has its mods folder where its loader reads", Ports.ModsDir(funk) == Path.Combine(funk.Folder, "mods") && Ports.ModsDir(clancy!) == Path.Combine(clancy!.Folder, "bin", "mods")
            && Ports.ModsDir(victory!) == Path.Combine(victory!.Folder, "mods") && clancy.Def.Online && victory.Def.Online, $"{Ports.ModsDir(funk)} | {Ports.ModsDir(clancy)} | {Ports.ModsDir(victory)}");
        Check("families: Clancy, by its program, with its VERSION file", clancy is { Kind: "Clancy", Version: "1.8.3", Script: false } && clancy.Def.Launch == "entry");
        Check("families: VIctory Bogdy, by its program", victory is { Kind: "VIctory Bogdy", Version: "" } && victory.Def.Launch == "entry");
        Check("families: VODKA, with its changelog's version", vodka is { Kind: "VODKA", Version: "0.7.0" } && vodka.Def is { Launch: "program", Online: true });
        Ports.WriteStamp(victory!.Folder, "victory", "v2.1.0");
        Check("families: a port Solana installed says its release", Ports.Inspect(victory.Folder)?.Version == "2.1.0");

        var prefs = new PortPrefs();
        File.WriteAllText(Path.Combine(funk!.Folder, "options.ini"), "; Supported: 1920x1080, 2560x1440\r\nresolution = 2560x1440\r\n; fast, hybrid or free\r\ncores = fast\r\nframe_rate = default\r\n");
        var funkConfig = new GameConfig(funk, Path.Combine(funk.Folder, "data"), Path.Combine(root, "funk-store"), () => false);
        var own = funkConfig.LoadOptions();
        Check("families: Funk Larp's own options are offered with its comments", own.Any(o => o is { Key: "resolution", Free: true, Value: "2560x1440" } && o.Description.Contains("Supported")) && own.Any(o => o is { Key: "cores", Value: "fast" }) && own.Any(o => o is { Key: "frame_rate", Free: false }),
            string.Join(", ", own.Select(o => o.Key + "=" + o.Value)));
        funkConfig.SaveOptions(new[] { new OptionChange("launch", "resolution", "2560x1440", "1920x1080") });
        Check("families: one of them is changed, the comments kept", File.ReadAllText(Path.Combine(funk.Folder, "options.ini")).Contains("; Supported: 1920x1080, 2560x1440\r\nresolution = 1920x1080\r\n; fast, hybrid or free\r\ncores = fast"));
        Check("families: Funk Larp starts through its own script", Game.Plan(funk!, prefs).Arguments.EndsWith("bin\\launch-funk.ps1\""), Game.Plan(funk!, prefs).Arguments);
        Check("families: Clancy opens its own launcher, in its window", Game.Plan(clancy!, prefs) is { Window: true } c && c.File.EndsWith("Clancy Launcher.exe"));
        Check("families: VIctory Bogdy opens its PLAY.cmd", Game.Plan(victory, prefs) is { Window: true } v && v.Arguments.Contains("PLAY.cmd"), Game.Plan(victory, prefs).Arguments);
        string game = Make("game", Ports.GameExe);
        Ports.SetGameDir(victory, prefs, game);
        Check("families: VIctory Bogdy is given the game's folder its own way", File.ReadAllText(Path.Combine(victory.Folder, "game-folder.txt")) == game && Ports.GameDir(victory, prefs) == game);

        Gpu rtx = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303), amd = Catalog.Describe("AMD Radeon RX 9070 XT", 16384), gtx = Catalog.Describe("NVIDIA GeForce GTX 1660 SUPER", 6144);
        string Fit(string id, Gpu g) => Catalog.Fit(Ports.DefById(id), g);
        Check("fit: an RTX runs LarpCity, VODKA, Clancy and Funk; VIctory Bogdy is experimental on it",
            Fit("larpcity", rtx) == "ok" && Fit("vodka", rtx) == "ok" && Fit("clancy", rtx) == "ok" && Fit("funk", rtx) == "ok" && Fit("victory", rtx) == "experimental");
        Check("fit: a Radeon is experimental on VODKA, at home on VIctory Bogdy, untested on Funk", Fit("vodka", amd) == "experimental" && Fit("victory", amd) == "ok" && Fit("funk", amd) == "untested" && Fit("larpcity", amd) == "ok");
        Check("fit: a GTX is refused by VODKA only", Fit("vodka", gtx) == "no" && Fit("larpcity", gtx) == "ok");

        // larp-amd shares bin\larp.exe with LarpCity, CNF and larp: its launcher.cmd tells it, or the stamp Solana wrote.
        var larpAmd = Ports.Inspect(Make("larp-amd-4.7.4", @"bin\larp.exe", "launcher.cmd", "options.ini"));
        Check("families: larp-amd, by its launcher.cmd, with its folder's version", larpAmd is { Kind: "larp-amd", Version: "4.7.4", Script: false } && larpAmd.Def is { Launch: "entry", Online: false });
        Check("families: larp-amd opens its launcher.cmd, and keeps its saves in data", Game.Plan(larpAmd!, prefs) is { Window: true } l && l.Arguments.Contains("launcher.cmd") && Ports.DefById("larpamd").DataDirs.SequenceEqual(new[] { "data" }));
        string city = Make("city-plain", @"bin\larp.exe", "series-x.cmd"), cnf = Make("cnf-plain", @"bin\larp.exe", "series-x.cmd"), bare = Make("larp-plain", @"bin\larp.exe", "series-x.cmd");
        File.WriteAllText(Path.Combine(city, "BUILD.txt"), "LarpCity v1.3.1 - Windows NVIDIA (FULL)\n");
        File.WriteAllText(Path.Combine(cnf, "BUILD.txt"), "larp CNF build v0.9.0\n");
        Check("families: LarpCity, CNF and larp are not taken for larp-amd", Ports.Inspect(city)?.Kind == "LarpCity" && Ports.Inspect(cnf)?.Kind == "CNF" && Ports.Inspect(bare)?.Kind == "larp",
            $"{Ports.Inspect(city)?.Kind} | {Ports.Inspect(cnf)?.Kind} | {Ports.Inspect(bare)?.Kind}");
        string stampedAmd = Make("amd-installed", @"bin\larp.exe", "series-x.cmd");
        Ports.WriteStamp(stampedAmd, "larpamd", "amd-4.7.3");
        Check("families: a larp-amd Solana installed is known by its stamp, with its release", Ports.Inspect(stampedAmd) is { Kind: "larp-amd", Version: "4.7.3" }, $"{Ports.Inspect(stampedAmd)?.Kind} {Ports.Inspect(stampedAmd)?.Version}");
        Gpu rx6 = Catalog.Describe("AMD Radeon RX 6700 XT", 12288), rx5 = Catalog.Describe("AMD Radeon RX 5700 XT", 8192), arc = Catalog.Describe("Intel(R) Arc(TM) B580 Graphics", 12288);
        Check("fit: larp-amd runs on a Radeon RX 6000 or newer, an RTX and an Intel; not on an RX 5000 or a GTX 10",
            Fit("larpamd", amd) == "ok" && Fit("larpamd", rx6) == "ok" && Fit("larpamd", rtx) == "ok" && Fit("larpamd", arc) == "ok" && Fit("larpamd", rx5) == "no"
            && Fit("larpamd", Catalog.Describe("NVIDIA GeForce GTX 1080 Ti", 11264)) == "no" && Fit("larpamd", gtx) == "untested",
            $"{Fit("larpamd", amd)} {Fit("larpamd", rx6)} {Fit("larpamd", rtx)} {Fit("larpamd", arc)} {Fit("larpamd", rx5)} {Fit("larpamd", gtx)}");
        // BaysideVI is VODKA's files under another name: its folder's name or Solana's stamp tells it, and it is set as VODKA is.
        var bayside = Ports.Inspect(Make("BaysideVI-v4.0.0-win64", "vodka.exe", "CHANGELOG.md"));
        string stampedBay = Make("bay", "vodka.exe");
        Ports.WriteStamp(stampedBay, "bayside", "v4.0.0");
        Check("families: BaysideVI, by its folder's name or its stamp, with its own version", bayside is { Kind: "BaysideVI", Version: "4.0.0", Script: false } && Ports.Inspect(stampedBay) is { Kind: "BaysideVI", Version: "4.0.0" },
            $"{bayside?.Kind} {bayside?.Version} / {Ports.Inspect(stampedBay)?.Kind} {Ports.Inspect(stampedBay)?.Version}");
        Check("families: BaysideVI has VODKA's settings; a VODKA folder is still VODKA", bayside!.Def is { Vodka: true, Tunable: true, Online: true, Launch: "program" } && Game.ReadsUltrawide(bayside) && Catalog.ReadsXess(bayside) && Game.CanCoopData(bayside)
            && Ports.Inspect(Make("vodka-win64", "vodka.exe", "CHANGELOG.md"))?.Kind == "VODKA");
        var bayAsset = Catalog.AssetOf(Ports.DefById("bayside"), amd);
        Check("BaysideVI's package is its zip from 4.0.0 (3.0.0 was another layout); at home on an RX 9000", bayAsset.IsMatch("BaysideVI-v4.0.0-win64.zip") && !bayAsset.IsMatch("BaysideVI-v3.0.0-win64.zip") && !bayAsset.IsMatch("vodka.exe")
            && Catalog.Listed.Contains("bayside") && Fit("bayside", amd) == "ok" && Fit("bayside", rx6) == "experimental" && Fit("bayside", rtx) == "untested" && Fit("bayside", gtx) == "no",
            $"{Fit("bayside", amd)} {Fit("bayside", rx6)} {Fit("bayside", rtx)} {Fit("bayside", gtx)}");
        // Clearing the caches empties "cache" and nothing else: the saves beside it stay.
        var cachePort = Ports.Inspect(Make("larp-amd-cache", @"bin\larp.exe", "launcher.cmd", @"cache\shaders\a.bin", @"cache\pipelines\b.bin", @"cache\loose.bin", @"data\save.bin", @"cache-old\keep.bin"))!;
        var cacheDirs = Ports.CacheDirs(cachePort);
        long cacheBefore = Ports.CacheBytes(cachePort);
        int cacheLeft = Ports.ClearCaches(cachePort);
        Check("caches: only the folder named cache is emptied, saves and other folders stay",
            cacheDirs.Count == 1 && cacheDirs[0].EndsWith(@"\cache") && cacheBefore == 3 && cacheLeft == 0 && Ports.CacheBytes(cachePort) == 0 && Directory.Exists(cacheDirs[0])
            && !Directory.EnumerateFileSystemEntries(cacheDirs[0]).Any() && File.Exists(Path.Combine(cachePort.Folder, @"data\save.bin")) && File.Exists(Path.Combine(cachePort.Folder, @"cache-old\keep.bin")),
            $"{cacheDirs.Count} dirs, {cacheBefore} bytes, {cacheLeft} left");
        Check("caches: VODKA's own folder is read in its program's answer", Ports.ConfigLine("game_dir    : (not set)\ncache_dir   : C:\\Ports\\VODKA\\cache\ndata_dir    : C:\\Users\\x\\AppData\\Local\\larp\\data\n"
, "cache_dir") == @"C:\Ports\VODKA\cache"
            && Ports.ConfigLine("cache_dir : cache\n", "cache_dir") == null && Ports.CacheDirs(Ports.Inspect(Make("no-cache", @"bin\larp.exe", "launcher.cmd"))!).Count == 0);
        Sources();
        Journal();
        var amdAsset = Catalog.AssetOf(Ports.DefById("larpamd"), amd);
        Check("larp-amd's package is its one zip", amdAsset.IsMatch("larp-amd-4.7.4.zip") && !amdAsset.IsMatch("larp-amd-4.7.4.zip.sig") && !amdAsset.IsMatch("larp-v1.3.1-windows-amd-FULL.zip")
            && !Catalog.Listed.Contains("larpamd") && Catalog.ParseVersion("amd-4.7.4") == new Version(4, 7, 4) && Catalog.ParseVersion("amd-4.7") == new Version(4, 7, 0));
    }

    // Earlier versions: which releases can be installed, what the automatic update then leaves alone, which
    // version the port was before, and what an older version laid over a newer one takes out.
    static void Versions(string root)
    {
        var vodka = Ports.DefById("vodka") with { Repo = "owner/vodka" };  // the GitHub form of a feed
        var gpu = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303);
        string Fit(string id, Gpu g) => Catalog.Fit(Ports.DefById(id), g);
        string sha = "sha256:" + new string('a', 64);
        object Asset(string tag, string name, string? digest, string? url = null) =>
            new { name, size = 1000, digest, browser_download_url = url ?? $"https://github.com/owner/vodka/releases/download/{tag}/{name}" };
        object Release(string tag, bool draft, bool pre, params object[] assets) => new { tag_name = tag, draft, prerelease = pre, published_at = "2026-12-14T10:00:00Z", assets };
        var feed = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new[]
        {
            Release("v0.8.0-rc1", false, true, Asset("v0.8.0-rc1", "vodka-win64.zip", sha)),
            Release("v0.7.5", false, false, Asset("v0.7.5", "VODKA-Setup.exe", sha), Asset("v0.7.5", "vodka-win64.zip", sha)),
            Release("v0.7.4", true, false, Asset("v0.7.4", "vodka-win64.zip", sha)),
            Release("v0.7.3", false, false, Asset("v0.7.3", "vodka-win64.zip", null)),
            Release("v0.7.2", false, false, Asset("v0.7.2", "vodka-win64.zip", sha, "https://example.org/vodka-win64.zip")),
            Release("v0.7.1 beta", false, false, Asset("v0.7.1", "vodka-win64.zip", sha)),
        })).RootElement;
        var list = Catalog.ReadReleases(vodka, gpu, feed);
        Check("versions: releases are listed newest first, drafts and odd tags left out", string.Join(" ", list.Select(r => r.Tag)) == "v0.8.0-rc1 v0.7.5 v0.7.3 v0.7.2" && list[0].Prerelease && !list[1].Prerelease,
            string.Join(" ", list.Select(r => r.Tag)));
        Check("versions: a release's package is the port's zip, at its own release", list[1].Offer is { Tag: "v0.7.5", Id: "vodka", Size: 1000 } o && o.Url.EndsWith("/v0.7.5/vodka-win64.zip") && o.Digest.Length == 64, list[1].Offer?.Url ?? "none");
        Check("versions: a package without SHA-256, or kept elsewhere, cannot be installed", list[2].Offer == null && list[3].Offer == null);

        Check("versions: after an older version, the latest is held; after the latest or a newer one, nothing is",
            Catalog.HoldAfter("v0.7.3", "v0.7.5") == "v0.7.5" && Catalog.HoldAfter("v0.7.5", "v0.7.5") == "" && Catalog.HoldAfter("v0.8.0-rc1", "v0.7.5") == "" && Catalog.HoldAfter("v0.7.3", "") == ""
            && Catalog.HoldAfter("amd-4.7.3", "amd-4.7.4") == "amd-4.7.4");
        Check("versions: a tag and the version read in a folder are compared as one", Catalog.SameVersion("v0.7.3", "0.7.3") && Catalog.SameVersion("amd-4.7.4", "4.7.4") && !Catalog.SameVersion("v0.7.3", "0.7.5") && !Catalog.SameVersion("v0.7.3", ""));

        string backups = Path.Combine(root, "versions", "Backups");
        foreach (var name in new[] { "VODKA-0.7.1-20261214-120000", "VODKA-0.7.2-20261215-090000", "VODKA-0.7.3-20261215-154423", "Clancy-1.9.0-20261215-200000", "notes" })
            Directory.CreateDirectory(Path.Combine(backups, name));
        Check("versions: the version before is the one the last change put aside", Catalog.PreviousVersion(backups, "VODKA", "0.7.5") == "0.7.3" && Catalog.PreviousVersion(backups, "VODKA", "0.7.3") == "0.7.2"
            && Catalog.PreviousVersion(backups, "Funk Larp", "1.5.4") == "" && Catalog.PreviousVersion(Path.Combine(root, "versions", "none"), "VODKA", "0.7.5") == "",
            Catalog.PreviousVersion(backups, "VODKA", "0.7.5"));

        // 0.7.5 laid, then 0.7.3 over it: what only 0.7.5 brought goes to the backup, unless the user changed it.
        string port = Path.Combine(root, "versions", "port"), newer = Path.Combine(root, "versions", "p075"), older = Path.Combine(root, "versions", "p073"), kept = Path.Combine(root, "versions", "kept");
        void Put(string folder, string name, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, name))!);
            File.WriteAllText(Path.Combine(folder, name), text);
        }
        foreach (var (name, text) in new[] { ("vodka.exe", "0.7.5"), (@"shader-replace\a.bin", "a5"), (@"shader-replace\new.bin", "n5"), (@"shader-replace\tuned.bin", "t5"), (@"cache\pso.bin", "packaged"), ("settings.ini", "stock") })
        {
            Put(newer, name, text);
            Put(port, name, text);
        }
        Put(older, "vodka.exe", "0.7.3");
        Put(older, @"shader-replace\a.bin", "a3");
        Put(older, "settings.ini", "stock 0.7.3");
        Put(port, @"shader-replace\tuned.bin", "changed by the user");
        Put(port, "settings.ini", "mine");
        Put(port, @"cache\pso.bin", "built here");
        Put(port, @"shader-replace\mine.bin", "added by the user");
        Catalog.Lay(port, older, kept, newer);
        string Read(string folder, string name) => File.Exists(Path.Combine(folder, name)) ? File.ReadAllText(Path.Combine(folder, name)) : "-";
        Check("versions: an older version replaces the files it has, the ones in place kept in backup", Read(port, "vodka.exe") == "0.7.3" && Read(port, @"shader-replace\a.bin") == "a3" && Read(kept, "vodka.exe") == "0.7.5" && Read(kept, @"shader-replace\a.bin") == "a5");
        Check("versions: what only the newer version brought is moved to the backup", Read(port, @"shader-replace\new.bin") == "-" && Read(kept, @"shader-replace\new.bin") == "n5");
        Check("versions: a file the user changed or added, the settings and the cache stay", Read(port, @"shader-replace\tuned.bin") == "changed by the user" && Read(port, @"shader-replace\mine.bin") == "added by the user"
            && Read(port, "settings.ini") == "mine" && Read(port, @"cache\pso.bin") == "built here" && Read(kept, "settings.ini") == "-" && Read(kept, @"cache\pso.bin") == "-");

        // A plain update (no package to compare) removes nothing; one that fails puts everything back.
        string plain = Path.Combine(root, "versions", "plain");
        Put(plain, "vodka.exe", "0.7.5");
        Put(plain, @"shader-replace\new.bin", "n5");
        Catalog.Lay(plain, older, Path.Combine(root, "versions", "kept2"));
        Check("versions: without the package being left, nothing is removed", Read(plain, "vodka.exe") == "0.7.3" && Read(plain, @"shader-replace\new.bin") == "n5");
        string broken = Path.Combine(root, "versions", "broken");
        Put(broken, "vodka.exe", "0.7.5");
        Put(broken, @"shader-replace\new.bin", "n5");
        Put(newer, @"zz\last.bin", "x");
        Put(broken, @"zz\last.bin", "x");
        string blocked = Path.Combine(root, "versions", "kept3");
        Put(blocked, "zz", "a file where the backup needs a folder");
        bool failed = false;
        try { Catalog.Lay(broken, older, blocked, newer); } catch (IOException) { failed = true; }
        Check("versions: a change that fails half-way puts every file back", failed && Read(broken, "vodka.exe") == "0.7.5" && Read(broken, @"shader-replace\new.bin") == "n5" && Read(broken, @"zz\last.bin") == "x",
            $"{Read(broken, "vodka.exe")} {Read(broken, @"shader-replace\new.bin")} {Read(broken, @"zz\last.bin")}");
    }

    // What Solana itself puts into a port's mods folder: the Discord card's plugin, and the sweep of its old mod.
    static void Multiplayer(PortInfo port, string root)
    {
        string mods = Ports.ModsDir(port);
        if (Directory.Exists(mods)) Directory.Delete(mods, recursive: true);  // what the tests before left there
        Directory.CreateDirectory(mods);
        foreach (var f in new[] { "SolanaOnline.asi.off", "SolanaOnline.ini", "LeonidaOnline.asi", "Solana.log", "ViceMenu.asi.off", "other.dll" }) File.WriteAllText(Path.Combine(mods, f), "x");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(AppSettings.AppFolder).FullName, "cloudflared.exe"), "x");
        OnlineMod.Sweep(port);
        Check("online: the mod of Solana's first versions is swept out of the port with its relay's program, and nothing else",
            !File.Exists(Path.Combine(AppSettings.AppFolder, "cloudflared.exe")) && string.Join(' ', Directory.GetFiles(mods).Select(Path.GetFileName).Order()) == "other.dll ViceMenu.asi.off", string.Join(' ', Directory.GetFiles(mods).Select(Path.GetFileName)));
        OnlineMod.PresenceMod(port, true);
        bool put = File.Exists(Path.Combine(mods, "SolanaPresence.asi")) && File.Exists(Path.Combine(mods, "ViceHook.dll"));
        OnlineMod.PresenceMod(port, false);
        bool aside = File.Exists(Path.Combine(mods, "SolanaPresence.asi.off")) && File.Exists(Path.Combine(mods, "ViceHook.dll.off")) && !File.Exists(Path.Combine(mods, "ViceHook.dll"));
        File.Move(Path.Combine(mods, "ViceMenu.asi.off"), Path.Combine(mods, "ViceMenu.asi"));
        OnlineMod.PresenceMod(port, true);
        OnlineMod.PresenceMod(port, false);
        Check("discord card: its plugin comes with ViceHook, and ViceHook steps aside with it unless another .asi needs it",
            put && aside && File.Exists(Path.Combine(mods, "ViceHook.dll")) && !File.Exists(Path.Combine(mods, "ViceHook.dll.off")) && !File.Exists(Path.Combine(mods, "SolanaPresence.asi")), $"{put} {aside}");
        Check("session: a token is kept unreadable and comes back", Api.Unprotect(Api.Protect("abc123")) == "abc123" && !Api.Protect("abc123").Contains("abc123") && Api.Unprotect("not base64") == "");
        Directory.Delete(mods, recursive: true);
    }

    // A port made of text files only: the real one's settings when given, else a small stand-in.
    static PortInfo FakePort(string root, string? real)
    {
        string port = Path.Combine(root, "Larp"), title = Path.Combine(port, @"data\7952987A");
        Directory.CreateDirectory(Path.Combine(port, "bin"));
        Directory.CreateDirectory(title);
        Directory.CreateDirectory(Path.Combine(port, "data-coop", "7952987A"));
        File.WriteAllText(Path.Combine(port, @"bin\larp.exe"), "not a program");
        File.WriteAllText(Path.Combine(port, "BUILD.txt"), "LarpCity v1.3.0 - Windows NVIDIA (FULL)\n");
        void Take(string name, string fallback)
        {
            string source = real == null ? "" : Path.Combine(real, name);
            if (File.Exists(source)) File.Copy(source, Path.Combine(port, name));
            else File.WriteAllText(Path.Combine(port, name), fallback);
        }
        Take(@"bin\launch.ps1", "param([switch]$Intro, [switch]$SeriesS)\r\n$env:LARP_DATA_DIR = Join-Path $here 'data'\r\n");
        Take("options.ini", "; pace\r\nframe_rate = 60\r\nstream_budget = default\r\n");
        Take("controls.ini", "# keys\r\njump = B\r\n");
        Take(@"data\7952987A\settings.ini", "[picture]\r\n\r\n; Upscaler. Which one.\r\n; Values: default, off, dlss, fsr. Takes effect at once. LARP_UPSCALER wins over it.\r\nupscaler = default ; kept\r\n\r\n; Gamma. The picture's gamma.\r\n; Values: default, 0 to 30. Takes effect at once.\r\ngamma = default\r\n\r\n[layer]\r\n; Cache folder. Where.\r\n; Values: default, a folder's path. Takes effect at the next start.\r\npipeline_cache_dir = default\r\n");
        Take(@"data\7952987A\menu_style.ini", "display_mode = borderless\r\nfg_backend = ngx\r\n");
        var info = Ports.Inspect(port);
        Check("port detected as LarpCity 1.3.0 with its script", info is { Kind: "LarpCity", Version: "1.3.0", Script: true });
        Check("a real drive is searched for ports", !Ports.IsAlias(Path.GetPathRoot(Environment.SystemDirectory)!));
        Check("data folders listed", Ports.Profiles(info!).SequenceEqual(new[] { "data", "data-coop" }));
        return info!;
    }

    static void Settings(PortInfo port, string root)
    {
        bool playing = false;
        var config = new GameConfig(port, Path.Combine(port.Folder, "data"), Path.Combine(root, "store"), () => playing);
        var options = config.LoadOptions();
        string before = config.Read("settings");
        int assignments = before.Split('\n').Count(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^[a-z_0-9]+\s*="));
        Check("every documented setting is offered", options.Count(o => o.File == "settings") == assignments, $"{options.Count(o => o.File == "settings")}/{assignments}");
        Check("each has a label and its current value among its values", options.All(o => o.Label.Length > 0 && o.Values.Contains(o.Value, StringComparer.OrdinalIgnoreCase)));

        var upscaler = options.First(o => o.Key == "upscaler");
        var gamma = options.First(o => o.Key == "gamma");
        var rate = options.First(o => o.Key == "frame_rate");
        string newUpscaler = upscaler.Values.First(v => !v.Equals(upscaler.Value, StringComparison.OrdinalIgnoreCase));
        string newRate = rate.Value == "30" ? "40" : "30";
        config.SaveOptions(new[] {
            new OptionChange("settings", "upscaler", upscaler.Value, newUpscaler), new OptionChange("settings", "gamma", gamma.Value, "17"),
            new OptionChange("launch", "frame_rate", rate.Value, newRate) });
        var after = config.LoadOptions();
        Check("written values are read back", after.First(o => o.Key == "upscaler").Value == newUpscaler && after.First(o => o.Key == "gamma").Value == "17" && after.First(o => o.Key == "frame_rate").Value == newRate);
        var was = before.Split('\n');
        var now = config.Read("settings").Split('\n');
        var changed = Enumerable.Range(0, Math.Min(was.Length, now.Length)).Where(i => was[i] != now[i]).ToList();
        Check("only the two changed lines differ, comments kept", was.Length == now.Length && changed.Count == 2 &&
            changed.All(i => now[i].StartsWith("upscaler") || now[i].StartsWith("gamma")) &&
            changed.All(i => was[i].Contains(';') == now[i].Contains(';')), $"{changed.Count} lines");
        Check("a copy of each file was kept first", Directory.GetFiles(Path.Combine(root, "store", "Backups"), "*.ini", SearchOption.AllDirectories).Length == 2);

        Check("a value outside the list is refused", Code(() => config.SaveOptions(new[] { new OptionChange("settings", "upscaler", newUpscaler, "magic") })) == "invalid_value");
        Check("a file changed meanwhile is not overwritten", Code(() => config.SaveOptions(new[] { new OptionChange("settings", "gamma", "3", "4") })) == "changed_on_disk");
        playing = true;
        Check("nothing is written while the game runs", Code(() => config.SaveOptions(new[] { new OptionChange("settings", "gamma", "17", "4") })) == "game_running");
        playing = false;
        config.SaveOptions(new[] { new OptionChange("launch", "stream_budget", "default", "3200") });
        Check("a custom stream budget is taken", GameConfig.GetValue(config.Read("launch"), "stream_budget") == "3200");
        Check("Streamline is refused without NVIDIA's files", Code(() => config.SetFgBackend("streamline")) == "streamline_missing");
        config.SetFgBackend("ngx");
        config.SetMfgUnlocker(true);
        bool unlockerOn = config.MfgUnlocker && GameConfig.GetValue(config.Read("menu"), "mfg_unlocker") == "1";
        config.SetMfgUnlocker(false);
        Check("the MFG Unlocker switch is written to the menu file and read back", unlockerOn && !config.MfgUnlocker && config.FgBackend == "ngx");
        Check("the frame-generation backend is written", config.FgBackend == "ngx" && GameConfig.GetValue(config.Read("menu"), "display_mode") == "borderless");

        string controls = config.Read("controls");
        config.SaveControls(controls, controls + "crouch = SHIFT\r\n");
        Check("controls are written", config.Read("controls").EndsWith("crouch = SHIFT\r\n"));
        Check("a line that is no assignment is refused", Code(() => config.SaveControls(config.Read("controls"), "jump B\r\n")) == "controls_invalid");

        string keys = "# keys\r\nprofile = custom\r\nmove_up = Z ; forward\r\nenter_vehicle = F, e\r\nmap = none\r\nkeyboard_driving = 1\r\n; walk = G\r\n";
        var read = GameConfig.Bindings(keys);
        Check("keys: actions are read, settings and comments are not",
            read.Select(b => b.Action).SequenceEqual(new[] { "move_up", "enter_vehicle", "map" }) && read[1].Keys.SequenceEqual(new[] { "F", "E" }) && read[2].Keys.Length == 0);
        string rebound = GameConfig.SetBindings(keys, new Dictionary<string, string[]> { ["move_up"] = new[] { "W", "UP" }, ["enter_vehicle"] = Array.Empty<string>(), ["profile"] = new[] { "X" } });
        Check("keys: only the bound lines change, comments and settings stay",
            rebound == keys.Replace("move_up = Z ;", "move_up = W, UP ;").Replace("enter_vehicle = F, e", "enter_vehicle = none"), rebound);
        Check("keys: a name that is no key is refused", Code(() => GameConfig.SetBindings(keys, new Dictionary<string, string[]> { ["map"] = new[] { "M = 1" } })) == "invalid_value");
    }

    static void Launch(PortInfo port, string root)
    {
        var prefs = new PortPrefs { SeriesS = true };
        var plan = Game.Plan(port, prefs);
        // series-s.cmd: powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\launch.ps1" -SeriesS
        Check("Series S starts the port's own script as series-s.cmd does",
            plan.Arguments == $"-NoProfile -ExecutionPolicy Bypass -File \"{port.Folder}\\bin\\launch.ps1\" -SeriesS" && plan.File.EndsWith("powershell.exe"), plan.Arguments);
        Check("Series X with the intro", Game.Plan(port, new PortPrefs { Intro = true }).Arguments.EndsWith("launch.ps1\" -Intro"));

        prefs = new PortPrefs { Profile = "data-coop" };
        Game.WriteProfileScript(port, prefs);
        string stock = File.ReadAllText(Path.Combine(port.Folder, @"bin\launch.ps1")), ours = File.ReadAllText(Path.Combine(port.Folder, @"bin\launch-profile.ps1"));
        Game.WriteProfileScript(port, new PortPrefs().OnCoop());
        Check("guest: a port with a script starts on the lent save's folder, beside the script",
            Game.Plan(port, new PortPrefs().OnCoop()).Arguments.Contains(@"bin\launch-profile.ps1") && Game.CoopDir(port) == Path.Combine(port.Folder, "coop-data")
            && File.ReadAllText(Path.Combine(port.Folder, @"bin\launch-profile.ps1")) == stock.Replace("Join-Path $here 'data'", "Join-Path $here 'coop-data'"));
        Game.WriteProfileScript(port, prefs);
        Check("another data folder: the same script, only the data folder differs",
            Game.Plan(port, prefs).Arguments.Contains(@"bin\launch-profile.ps1") && ours == stock.Replace("Join-Path $here 'data'", "Join-Path $here 'data-coop'") && ours != stock);

        prefs = new PortPrefs { Mods = false };
        Game.WriteProfileScript(port, prefs);
        ours = File.ReadAllText(Path.Combine(port.Folder, @"bin\launch-profile.ps1"));
        Check("without mods: the same script, told not to load them after it cleared the variables",
            Game.Plan(port, prefs).Arguments.Contains(@"bin\launch-profile.ps1") && ours.Replace("$env:LARP_NO_MODS = '1'\r\n", "") == stock
            && ours.IndexOf("LARP_NO_MODS") < ours.IndexOf("$env:LARP_DATA_DIR") && ours.IndexOf("LARP_NO_MODS") > ours.IndexOf("Remove-Item"));
        Check("with mods and the main data folder: the port's own script", Game.Plan(port, new PortPrefs()).Arguments.Contains(@"bin\launch.ps1"));

        string mods = Ports.ModsDir(port), pick = Path.Combine(root, "picked.asi");
        File.WriteAllText(pick, "a mod");
        Mods.Add(mods, new[] { pick });
        Mods.Toggle(mods, "picked.asi", false);
        bool aside = Mods.List(mods) is [{ Name: "picked.asi", On: false }] && File.Exists(Path.Combine(mods, "picked.asi.off"));
        Mods.Toggle(mods, "picked.asi", true);
        File.WriteAllText(Path.Combine(mods, "notes.txt"), "");
        Check("mods: added beside options.ini, put aside and given back, other files ignored",
            mods == Path.Combine(port.Folder, "mods") && aside && Mods.List(mods) is [{ Name: "picked.asi", On: true, Size: 5 }]);
        Check("mods: a name outside the folder or that is no mod is refused",
            Code(() => Mods.Toggle(mods, @"..\bin\larp.exe", false)) == "bad_path" && Code(() => Mods.PathOf(mods, "notes.txt")) == "bad_path" && Code(() => Mods.Add(mods, new[] { Path.Combine(mods, "notes.txt") })) == "bad_path");

        Check("delete: a drive's root and a folder that holds the game are refused, a port's folder is not",
            Ports.RemovalBlocker(Path.GetPathRoot(root)!, Array.Empty<string>()) == "bad_path" && Ports.RemovalBlocker(port.Folder, new[] { Path.Combine(port.Folder, "game") }) == null);

        string bare = Path.Combine(root, "vodka"), game = Path.Combine(root, "game");
        Directory.CreateDirectory(bare);
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(bare, "vodka.exe"), "not a program");
        File.WriteAllText(Path.Combine(bare, "CHANGELOG.md"), "# Changelog\n\n## 0.5.5 — notes\n");
        File.WriteAllText(Path.Combine(game, Ports.GameExe), "");
        var vodka = Ports.Inspect(bare);
        Check("a bare vodka.exe is a VODKA port, version from its changelog", vodka is { Kind: "VODKA", Version: "0.5.5", Script: false });
        var direct = Game.Plan(vodka!, new PortPrefs { SeriesS = true, GameDir = game, StreamBudget = "3000", FgBackend = "streamline" });
        Check("a port without script is started by its program, with the family's command line",
            direct.File == vodka!.Core && direct.Arguments == $"run \"{game}\\{Ports.GameExe}\" --execute --console series-s --stream-budget 3000 -- -skipToIIS" &&
            direct.Env["LARP_GAME_DIR"] == game && direct.Env["LARP_FG_BACKEND"] == "streamline", direct.Arguments);
        var wanted = new PortPrefs { GameDir = game, MfgUnlocker = true };
        bool without = !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_MFG_UNLOCKER");
        Directory.CreateDirectory(Path.Combine(bare, "mfg"));
        File.WriteAllText(Path.Combine(bare, @"mfg\MFGUnlocker.dll"), "");
        Check("delete: the folder the game is in stays", Ports.RemovalBlocker(root, new[] { game }) == "holds_game" && Ports.RemovalBlocker(game, Array.Empty<string>()) == "holds_game");
        Check("output size: a port without script is told the one chosen, and nothing by default",
            Game.Plan(vodka, new PortPrefs { GameDir = game, Resolution = "2560x1440" }).Env["LARP_RESOLUTION"] == "2560x1440"
            && Game.Plan(vodka with { Version = "0.9.0" }, new PortPrefs { GameDir = game, Resolution = "5120x1440", Ultrawide = true }).Env is var wide && wide["LARP_RESOLUTION"] == "5120x1440" && !wide.ContainsKey("LARP_ULTRAWIDE")
            && !Game.Plan(vodka with { Version = "0.8.1" }, new PortPrefs { GameDir = game, Resolution = "5120x1440" }).Env.ContainsKey("LARP_RESOLUTION")
            && !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_RESOLUTION") && !Game.Plan(vodka, new PortPrefs { GameDir = game, Resolution = "1x1" }).Env.ContainsKey("LARP_RESOLUTION"));
        Check("guest: a port without script starts on the lent save's folder",
            Game.Plan(vodka, new PortPrefs { GameDir = game }.OnCoop()).Env["LARP_DATA_DIR"] == Game.CoopDir(vodka) && !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_DATA_DIR"));
        Check("without mods: a port without script is told so", Game.Plan(vodka, new PortPrefs { GameDir = game, Mods = false }).Env["LARP_NO_MODS"] == "1" && !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_NO_MODS"));
        Check("VODKA fills a wide screen: asked for, or by itself on a screen wider than 16:9",
            Game.Plan(vodka, new PortPrefs { GameDir = game, Ultrawide = true }).Env["LARP_ULTRAWIDE"] == "1"
            && !Game.Plan(vodka, new PortPrefs { GameDir = game, Ultrawide = false }).Env.ContainsKey("LARP_ULTRAWIDE")
            && Game.WiderThan16By9(3440, 1440) && Game.WiderThan16By9(5120, 1440) && !Game.WiderThan16By9(2560, 1440) && !Game.WiderThan16By9(1920, 1200));
        // VI-Ultrawide's DLL beside a program: put aside and given back, never deleted (the download is not tried here).
        string dxgi = Catalog.UltrawideDll(vodka);
        File.WriteAllText(dxgi, "mod");
        Catalog.SetUltrawideDll(vodka, false, _ => { }, _ => { });
        bool steppedAside = !File.Exists(dxgi) && File.ReadAllText(dxgi + ".off") == "mod";
        Catalog.SetUltrawideDll(vodka, true, _ => { }, _ => { });
        Check("VI-Ultrawide's DLL steps aside and comes back", steppedAside && File.ReadAllText(dxgi) == "mod" && !File.Exists(dxgi + ".off"));
        File.Delete(dxgi);
        Check("VODKA is given the unlocker's path only when the option is on and the file is there",
            without && Game.Plan(vodka, wanted).Env["LARP_MFG_UNLOCKER"] == Path.Combine(bare, @"mfg\MFGUnlocker.dll")
            && !Game.Plan(vodka, new PortPrefs { GameDir = game }).Env.ContainsKey("LARP_MFG_UNLOCKER"));
        // Intel's frame generation is asked at start by two variables, and only once its files are beside the program.
        var xessWanted = new PortPrefs { GameDir = game, XessFg = true };
        bool xessWithout = !Game.Plan(vodka, xessWanted).Env.ContainsKey("LARP_XESS_FG");
        foreach (var f in Catalog.Xess.Files) { Directory.CreateDirectory(Catalog.ExtraDir(vodka, Catalog.Xess)); File.WriteAllText(Path.Combine(Catalog.ExtraDir(vodka, Catalog.Xess), f.Name), "x"); }
        Check("vodka: XeSS frame generation is asked at start once its files are there, and only when wanted",
            xessWithout && Game.Plan(vodka, xessWanted).Env is var xe && xe["LARP_XESS_FG"] == "2" && xe["LARP_FG_HUDLESS"] == "1"
            && !Game.Plan(vodka, new PortPrefs { GameDir = game }).Env.ContainsKey("LARP_XESS_FG"));
        File.Delete(Path.Combine(bare, @"mfg\MFGUnlocker.dll"));
    }

    static void Updater(string root)
    {
        string port = Path.Combine(root, "city"), store = Path.Combine(root, "city-store");
        Directory.CreateDirectory(Path.Combine(port, "bin"));
        Directory.CreateDirectory(Path.Combine(port, "data"));
        void Build(string folder, string tag, string exe)
        {
            File.WriteAllText(Path.Combine(folder, @"bin\larp.exe"), exe);
            File.WriteAllText(Path.Combine(folder, "BUILD.txt"), $"LarpCity {tag} - Windows NVIDIA (FULL)\nlarp.exe SHA-256: {Files.Hash(Path.Combine(folder, @"bin\larp.exe"))}\n");
        }
        Build(port, "v1.0.0", "old program");
        File.WriteAllText(Path.Combine(port, "series-x.cmd"), "stock script");
        File.WriteAllText(Path.Combine(port, @"data\save"), "my progress");
        File.WriteAllText(Path.Combine(port, "options.ini"), "frame_rate = 40\n");

        string package = Path.Combine(root, "package", "Larp");
        Directory.CreateDirectory(Path.Combine(package, "bin"));
        Directory.CreateDirectory(Path.Combine(package, "data"));
        Build(package, "v9.9.9", "new program");
        File.WriteAllText(Path.Combine(package, "BUILD.txt"), File.ReadAllText(Path.Combine(package, "BUILD.txt")).Replace("(FULL)", "(UPDATE)"));
        File.WriteAllText(Path.Combine(package, "series-x.cmd"), "new script");
        File.WriteAllText(Path.Combine(package, @"bin\new.dll"), "new file");
        File.WriteAllText(Path.Combine(package, "user.example.ps1"), "a file this launcher never heard of");
        File.WriteAllText(Path.Combine(package, "user.ps1"), "someone else's settings");
        File.WriteAllText(Path.Combine(port, "user.ps1"), "my settings");
        File.WriteAllText(Path.Combine(package, @"data\save"), "someone else's progress");
        File.WriteAllText(Path.Combine(package, "options.ini"), "frame_rate = 30\n");
        string zip = Path.Combine(root, "update.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "package"), "*", SearchOption.AllDirectories))
                archive.CreateEntryFromFile(file, Path.GetRelativePath(Path.Combine(root, "package"), file).Replace('\\', '/'));
        var release = new Release("v9.9.9", new Uri("https://example.invalid/"), new Uri("https://example.invalid/u.zip"), Files.Hash(zip), new FileInfo(zip).Length);

        bool playing = false;
        var installer = new UpdateInstaller(port, store, () => playing);
        installer.Adopt();
        string Exe() => File.ReadAllText(Path.Combine(port, @"bin\larp.exe"));

        playing = true;
        string stage = installer.CreateStage();
        Check("no update while the game runs", Code(() => installer.Install(release, zip, stage)) == "game_running" && Exe() == "old program");
        playing = false;

        Check("an install cut in the middle is undone", Code(() => installer.Install(release, zip, stage, () => throw new AppError("cut"))) == "cut"
            && Exe() == "old program" && File.ReadAllText(Path.Combine(port, "series-x.cmd")) == "stock script" && !installer.RecoveryPending);
        installer.CleanStage(stage);

        stage = installer.CreateStage();
        installer.Install(release, zip, stage);
        installer.CleanStage(stage);
        Check("the update is installed", installer.Current().Tag == "v9.9.9" && Exe() == "new program" && File.Exists(Path.Combine(port, @"bin\new.dll")));
        Check("a new file at the port's root comes with the update, the user's own stays",
            File.Exists(Path.Combine(port, "user.example.ps1")) && File.ReadAllText(Path.Combine(port, "user.ps1")) == "my settings");
        Check("saves and the user's files are left alone", File.ReadAllText(Path.Combine(port, @"data\save")) == "my progress" && File.ReadAllText(Path.Combine(port, "options.ini")) == "frame_rate = 40\n");
        Check("saves were copied before the update", Directory.GetFiles(Path.Combine(store, "Backups"), "save", SearchOption.AllDirectories).Any(f => File.ReadAllText(f) == "my progress"));

        Check("one step back gives the previous version", installer.Rollback() == "v1.0.0" && Exe() == "old program" && !File.Exists(Path.Combine(port, @"bin\new.dll"))
            && installer.State().HeldTag == "v9.9.9" && File.ReadAllText(Path.Combine(port, @"data\save")) == "my progress");

        string foreign = Path.Combine(root, "foreign.zip");
        File.Copy(zip, foreign);
        using (var archive = ZipFile.Open(foreign, ZipArchiveMode.Update))
            using (var w = new StreamWriter(archive.CreateEntry("Larp/tools/x.dll").Open())) w.Write("x");
        stage = installer.CreateStage();
        Check("an archive with a folder that is not the port's is refused",
            Code(() => installer.Install(release with { Digest = Files.Hash(foreign), Size = new FileInfo(foreign).Length }, foreign, stage)) == "update_archive" && Exe() == "old program");
        installer.CleanStage(stage);

        File.WriteAllText(Path.Combine(port, "series-x.cmd"), "my own script");
        stage = installer.CreateStage();
        Check("a script the user changed stops the update", Code(() => installer.Install(release, zip, stage)) == "update_custom_script" && Exe() == "old program");
        installer.CleanStage(stage);
    }

    // FasterMP: what is taken from its release, put into a port, told to the game, and its server on the host's PC.
    static void Faster(string root)
    {
        const string print = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        Check("fastermp: the invite code is the one FasterMP makes of a fingerprint, and is read back as typed",
            FasterMp.Code(print) == "sixm-04hm-asw9-nf6y" && FasterMp.ReadCode(" SIXM 04HM-ASW9 NF6Y ") == "sixm-04hm-asw9-nf6y" && FasterMp.ReadCode("sixm-o4hm-asw9-nf6y") == "sixm-04hm-asw9-nf6y"
            && FasterMp.ReadCode("sixm-04hm") == null && FasterMp.ReadCode("203.0.113.5:30120") == null && FasterMp.ReadCode("sixm-04hm-asw9-nf6u") == null
            && FasterMp.Fingerprint(System.Text.Encoding.ASCII.GetBytes("abc")) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
            && FasterMp.IsFingerprint(print) && !FasterMp.IsFingerprint(print.ToUpperInvariant()) && !FasterMp.IsFingerprint("ab"), FasterMp.Code(print));
        Check("fastermp: a name it takes without asking, or none",
            FasterMp.PlayerName("Azunis") == "Azunis" && FasterMp.PlayerName(" J'ai  un_nom-très long de joueur ") == "Jai un_nom-trs l" && FasterMp.PlayerName("é") == null
            && FasterMp.PlayerName("ab") == null && FasterMp.PlayerName("-_ Bob _-") == "Bob", FasterMp.PlayerName(" J'ai  un_nom-très long de joueur ") ?? "null");

        string Release(string tag, string modUrl, string? digest) => JsonSerializer.Serialize(new
        {
            tag_name = tag,
            assets = new object[]
            {
                new { name = "sixm-mod-p11.zip", size = 10L, browser_download_url = modUrl, digest },
                new { name = "sixm-server-p11.zip", size = 20L, browser_download_url = $"https://github.com/traidy2222/FasterMP/releases/download/{tag}/sixm-server-p11.zip", digest = "sha256:" + print },
                new { name = "sixm.dll", size = 30L, browser_download_url = "https://example.test/sixm.dll", digest = "" },
            },
        });
        JsonElement Parse(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }
        const string good = "https://github.com/traidy2222/FasterMP/releases/download/p11.200/sixm-mod-p11.zip";
        var read = FasterMp.Read(Parse(Release("p11.200", good, "sha256:" + print)));
        Check("fastermp: a release gives its two archives, from the project's own downloads and with GitHub's digest, or nothing",
            read.tag == "p11.200" && read.assets["mod"] == (good, print, 10L) && read.assets["server"].size == 20 && read.assets.Count == 2
            && Code(() => FasterMp.Read(Parse(Release("p11.200", "https://example.test/sixm-mod-p11.zip", "sha256:" + print)))) == "feed"
            && Code(() => FasterMp.Read(Parse(Release("p11.200", good, null)))) == "feed" && Code(() => FasterMp.Read(Parse(Release("p11.200", good, "sha256:abc")))) == "feed"
            && Code(() => FasterMp.Read(Parse(Release("../p11", good, "sha256:" + print)))) == "feed");

        string Make(string name, params (string file, string text)[] files)
        {
            string dir = Path.Combine(root, "fastermp", name);
            foreach (var (file, text) in files) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, file))!); File.WriteAllText(Path.Combine(dir, file), text); }
            return dir;
        }
        var port = Ports.Inspect(Make("vodka", ("vodka.exe", "x"), (@"mods\Ours.asi", "ours"), (@"mods\other.dll", "theirs")))!;
        string mods = Ports.ModsDir(port);
        string Mod(string f) => File.Exists(Path.Combine(mods, f)) ? File.ReadAllText(Path.Combine(mods, f)) : "";
        var first = new FasterMp.Package("p11.200", Make("pkg1", ("sixm.dll", "client 200"), ("sixm_host.dll", "host 200"), ("LICENSE.txt", "GPL")), null);
        var second = new FasterMp.Package("p11.201", Make("pkg2", ("sixm.dll", "client 201"), ("sixm_host.dll", "host 201")), null);
        bool none = !FasterMp.Installed(port);
        FasterMp.Install(port, first);
        bool put = FasterMp.Installed(port) && Mod("sixm.dll") == "client 200" && Mod("sixm_host.dll") == "host 200" && Mod("FasterMP-LICENSE.txt") == "GPL";
        File.WriteAllText(Path.Combine(mods, "sixm.dll"), "client 200, updated in game");
        FasterMp.Install(port, first);
        bool keptOwn = Mod("sixm.dll") == "client 200, updated in game";
        FasterMp.Rest(port);
        bool aside = !FasterMp.Installed(port) && Mod("sixm.dll.off") == "client 200, updated in game" && Mod("sixm_host.dll.off") == "host 200" && Mod("other.dll") == "theirs";
        FasterMp.Install(port, second);
        bool newer = Mod("sixm.dll") == "client 201" && Mod("sixm_host.dll") == "host 201" && !File.Exists(Path.Combine(mods, "sixm.dll.off")) && !File.Exists(Path.Combine(mods, "sixm_host.dll.off"));
        FasterMp.Uninstall(port);
        Check("fastermp: its two files go into the port, step aside for a solo game, keep the mod's own update until a newer release, and leave other mods alone",
            none && put && keptOwn && aside && newer && !FasterMp.Installed(port) && Mod("other.dll") == "theirs" && Mod("Ours.asi") == "ours"
            && Directory.GetFiles(mods).Length == 2, $"{none} {put} {keptOwn} {aside} {newer} | {string.Join(", ", Directory.GetFiles(mods).Select(Path.GetFileName))}");

        string former = FasterMp.DataDir;
        FasterMp.DataDir = Path.Combine(root, "fastermp", "data");
        try
        {
            string Data(string f) => File.Exists(Path.Combine(FasterMp.DataDir, f)) ? File.ReadAllText(Path.Combine(FasterMp.DataDir, f)) : "";
            FasterMp.WriteJoin("203.0.113.5:30120", print, "Azunis");
            bool byAddress = Data("last-server.txt") == "203.0.113.5:30120 " + print && Data("last-server-mode.txt") == "free" && Data("name.txt") == "Azunis";
            FasterMp.WriteJoin("sixm-04hm-asw9-nf6y", null, "Someone Else");
            Check("fastermp: the game is told which server to join at start, checked by its fingerprint, and a name already chosen is kept",
                byAddress && Data("last-server.txt") == "sixm-04hm-asw9-nf6y" && Data("name.txt") == "Azunis", Data("last-server.txt"));

            FasterMp.ForgetLast();
            bool forgot = Data("last-server.txt") == "" && Data("last-server-mode.txt") == "" && Data("name.txt") == "Azunis";
            FasterMp.WriteLaunchJoin("play.example.test:30120", print, "free");
            Check("fastermp: a public server is chosen in launch-join.txt, one line FasterMP checks; a game with no server forgets the last one",
                forgot && Data("launch-join.txt") == $"play.example.test:30120 {print} free" && !File.Exists(Path.Combine(FasterMp.DataDir, "launch-join.txt.new"))
                && Code(() => FasterMp.WriteLaunchJoin("a b:1", print, "free")) == "bad_address" && Code(() => FasterMp.WriteLaunchJoin("a:1", "ab", "free")) == "bad_address"
                && Code(() => FasterMp.WriteLaunchJoin("a:1", print, "solo")) == "bad_address", Data("launch-join.txt"));

            bool noKey = FasterMp.OwnKey() == null;
            var k = new byte[] { 0x30, 0x51, 0x02, 0x01, 0x01, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x04, 0x22, 0x04, 0x20 }
                .Concat(Enumerable.Repeat((byte)0x11, 32)).Concat(new byte[] { 0x81, 0x21, 0x00 }).Concat(Enumerable.Range(0, 32).Select(i => (byte)i)).ToArray();
            File.WriteAllBytes(Path.Combine(FasterMp.DataDir, "identity.key"), k);
            string want = string.Concat(Enumerable.Range(0, 32).Select(i => i.ToString("x2")));
            Check("fastermp: the host's key is the public half of the game's identity file, and nothing else is taken for one",
                noKey && FasterMp.OwnKey() == want && FasterMp.PublicKey(new byte[83]) == null && FasterMp.PublicKey(k[..82]) == null
                && FasterMp.ServerArguments("Azunis", true, want) == $"--who everyone --name \"Azunis\" --max-players 8 --bind 0.0.0.0:30120 --admin {want}"
                && FasterMp.ServerArguments("Azunis", false, "--who everyone") == "--who friends --name \"Azunis\" --max-players 8 --bind 0.0.0.0:30120", FasterMp.OwnKey() ?? "null");
        }
        finally { FasterMp.DataDir = former; }

        Check("fastermp: the server is started for friends, with a name that cannot break out of its quotes",
            FasterMp.ServerArguments("Azu\"nis\\ --who everyone") == "--who friends --name \"Azunis --who everyone\" --max-players 8 --bind 0.0.0.0:30120", FasterMp.ServerArguments("Azu\"nis\\ --who everyone"));
        // The server's place taken by a program that waits (cmd) or leaves at once (where): starting, reading the
        // certificate, stopping. FasterMP's own server is not run by this test.
        string system = Environment.GetFolderPath(Environment.SpecialFolder.System), cert = Path.Combine(FasterMp.ServerDir, "sixm-server.cert");
        var said = new List<string>();
        string? gone = Code(() => FasterMp.StartServer(Path.Combine(system, "where.exe"), "Azunis", l => { lock (said) said.Add(l); }, 5));
        bool stopped = !FasterMp.Serving;
        File.WriteAllBytes(cert, System.Text.Encoding.ASCII.GetBytes("abc"));
        string key = FasterMp.StartServer(Path.Combine(system, "cmd.exe"), "Azunis", _ => { }, 5);
        bool serving = FasterMp.Serving;
        FasterMp.StopServer();
        string res = Path.Combine(FasterMp.ServerDir, "resources", "solana"), toml = Path.Combine(FasterMp.ServerDir, "server.toml");
        File.WriteAllText(toml, "# made by init\nwho = \"home\"\n[console]\ncars = \"all\"\n");
        FasterMp.EnableOnline(FasterMp.ServerDir);
        FasterMp.EnableOnline(FasterMp.ServerDir);
        bool online = File.ReadAllText(toml) == "optional = [\"online\"]\n# made by init\nwho = \"home\"\n[console]\ncars = \"all\"\n";
        File.WriteAllText(toml, "optional = []\n");
        FasterMp.EnableOnline(FasterMp.ServerDir);
        bool hostsOwn = File.ReadAllText(toml) == "optional = []\n";
        FasterMp.WriteCheat(FasterMp.ServerDir, "fr");
        string Res(string f) => File.Exists(Path.Combine(res, f)) ? File.ReadAllText(Path.Combine(res, f)) : "";
        var listed = System.Text.RegularExpressions.Regex.Matches(Res("resource.toml"), "\"([^\"]+)\"").Select(m => m.Groups[1].Value).Where(v => v.EndsWith(".luau") || v.StartsWith("ui/")).ToList();
        Check("fastermp: Solana Cheat is written into the server's resources in the host's language, every file it names there, and FasterMP Online is switched on once",
            online && hostsOwn && listed.Count >= 8 && listed.All(v => Res(v).Length > 0) && Res("ui/lang.js").Contains("\"fr\"")
            && listed.Contains("ui/labels.js") && Res("ui/labels.js").Contains("SOLANA_WEAPONS") && Res("ui/index.html").Contains("\"labels.js\"")
            && !Directory.EnumerateFiles(res, "*", SearchOption.AllDirectories).Any(p => File.ReadAllText(p).Contains("{{LANG}}")) && Res("ui/vehicles.js").Contains("Kerosene"),
            string.Join(" ", listed.Where(v => Res(v).Length == 0)));
        FasterMp.WriteCheat(FasterMp.ServerDir, "de");
        Check("fastermp: a language Solana Cheat does not speak is English", Res("ui/lang.js").Contains("\"en\""));
        File.Delete(toml);  // the real server's trial (SOLANA_TEST_FASTER_SERVER) starts in this folder: as a host's first time

        var list = FasterMp.ReadList(Parse(JsonSerializer.Serialize(new
        {
            servers = new object[]
            {
                new { name = "Quiet (story mode)", join = "198.51.100.7:30121", fingerprint = print, players = Array.Empty<string>(), max_players = 32, tags = new[] { "story" } },
                new { name = "Busy RP (Free Roam)", join = "rp.example.test:14684", fingerprint = print.ToUpperInvariant(), players = new[] { "a", "b" }, player_count = 58, max_players = 1000, tags = new[] { "eu", "" } },
                new { name = "No pin", join = "203.0.113.9:30120", fingerprint = "abc", players = Array.Empty<string>(), max_players = 8, tags = Array.Empty<string>() },
                new { name = "Odd address", join = "a b:1", fingerprint = print, players = Array.Empty<string>(), max_players = 8, tags = Array.Empty<string>() },
                new { name = "Plain", join = "203.0.113.10:30120", fingerprint = print, players = new[] { "c" }, max_players = 2, tags = Array.Empty<string>() },
            },
        })));
        Check("fastermp: the public list gives the servers a game can join, the busiest first, with the mode their name ends with",
            list.Count == 3 && list[0].Name == "Busy RP (Free Roam)" && list[0].Players == 58 && list[0].Mode == "free" && list[0].Fingerprint == print && list[0].Tags.SequenceEqual(new[] { "eu" })
            && list[1].Name == "Plain" && list[1].Mode == "any" && list[2].Mode == "story" && list[2].Players == 0,
            string.Join(" | ", list.Select(l => $"{l.Name} {l.Players} {l.Mode}")));
        Check("fastermp: a server that leaves at once is an error with what it said, one that stays gives its fingerprint and is stopped with the game",
            gone == "fmp_server" && stopped && key == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad" && serving && !FasterMp.Serving,
            $"{gone} {stopped} {serving} | {string.Join(" / ", said.Take(3))}");
        File.Delete(cert);
    }

    // Opt-in (SOLANA_TEST_FASTER_SERVER=<seconds>): FasterMP's real server, fetched, started as for a hosted game in
    // the test's own folder (a certificate of its own, thrown away), left up for that long, then stopped.
    static void RealServer(int seconds)
    {
        var package = FasterMp.Fetch(server: true, _ => { });
        var lines = new List<string>();
        string? key = null, why = Code(() => key = FasterMp.StartServer(package.Server!, "Solana test", l => { lock (lines) lines.Add(l); }));
        Thread.Sleep(seconds * 1000);
        bool alive = FasterMp.Serving;
        FasterMp.StopServer();
        lock (lines)
        {
            Check($"real: FasterMP {package.Tag}'s server starts, gives its certificate and stays up ({seconds} s)", alive && FasterMp.IsFingerprint(key) && !FasterMp.Serving,
                $"{why} {(key == null ? "" : FasterMp.Code(key))}\n      " + string.Join("\n      ", lines.TakeLast(22)));
            // What the server said about Solana Cheat and FasterMP Online: read by a person, the test only shows it.
            Check("real: what the server said of Solana Cheat and Online (read it)", true,
                "\n      " + string.Join("\n      ", lines.Where(l => l.Contains("solana", StringComparison.OrdinalIgnoreCase) || l.Contains("online", StringComparison.OrdinalIgnoreCase) || l.Contains("error", StringComparison.OrdinalIgnoreCase)).Take(30)));
        }
    }

    // Shaders prepared ahead, this PC's checks, a crash's cause.
    static void Health(string root)
    {
        string Make(string name, params string[] files)
        {
            string dir = Path.Combine(root, "health", name);
            foreach (var f in files) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!); File.WriteAllText(Path.Combine(dir, f), "x"); }
            return dir;
        }
        Check("shaders: a progress line gives a percentage, colours or not, and nothing else does",
            Shaders.Percent("PROGRESS 128/9000") == 1 && Shaders.Percent("\u001b[2mPROGRESS 9000/9000\u001b[0m") == 100 && Shaders.Percent("PROGRESS 5/0") == null
            && Shaders.Percent("prepared     9000/9000 shaders (1 cached)") == null && Shaders.Plain("\u001b[32m INFO\u001b[0m x  ") == " INFO x");
        string larp = "Get-ChildItem env:LARP_* | ForEach-Object { Remove-Item \"env:$($_.Name)\" }\r\n$env:LARP_CACHE_DIR = Join-Path $here 'cache'\r\n$env:LARP_DATA_DIR = Join-Path $here 'data'\r\n";
        string copy = Shaders.PreloadCopy(larp);
        Check("shaders: LarpCity's script is told to preload after it has cleared its variables", copy.Contains("$env:LARP_PRELOAD = '1'\r\n$env:LARP_DATA_DIR")
            && copy.IndexOf("Remove-Item") < copy.IndexOf("LARP_PRELOAD") && Code(() => Shaders.PreloadCopy("Write-Host 'another script'")) == "no_preload_hook");
        var gpu = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303) with { Driver = "32.0.15.7283" };
        var vodka = Ports.Inspect(Make("vodka", "vodka.exe", @"shader-replace\a.bin"))!;
        var prefs = new PortPrefs { GameDir = @"C:\game" };
        var plan = Shaders.Plan(vodka, prefs);
        // This PC's own VODKA cache counts for a port that names none (as a real VODKA would): "ready" then.
        bool never = Shaders.State(vodka, prefs, gpu) == (Shaders.HasCache(vodka) ? "ready" : "never");
        var funkPort = Ports.Inspect(Make("funk-cache", @"bin\larp.exe", @"cache\shaders\a.bin"));
        Check("shaders: a port whose cache already holds shaders is not asked to prepare them", funkPort == null || Shaders.HasCache(funkPort),
            funkPort?.Kind ?? "not a port");
        string proData = Path.Combine(root, "health", "pro-data"), proTitle = Path.Combine(proData, "7952987A");
        Directory.CreateDirectory(proTitle);
        string proIni = Path.Combine(proTitle, "settings.ini");
        File.WriteAllText(proIni, "; Upscaler.\r\nupscaler = default\r\n" + string.Concat(GameConfig.ProDetail.Keys.Append("reflex").Append("ray_reconstruction").Select(k => $"; {k}.\r\n{k} = default\r\n")));
        var pro = new GameConfig(vodka, proData, Path.Combine(root, "health", "pro-store"), () => false);
        bool before = pro.IsPs5Pro();
        pro.SetPs5Pro(true, nvidia: true);
        string on = File.ReadAllText(proIni);
        bool isPro = pro.IsPs5Pro();
        pro.SetPs5Pro(false, nvidia: true);
        string off = File.ReadAllText(proIni);
        Check("PS5 Pro: VODKA's detail values are written and read back as Pro; leaving it puts them back to default (Reflex on with DLSS)",
            !before && isPro && GameConfig.GetValue(on, "bvh_quality") == "ultra" && GameConfig.GetValue(on, "reflex") == "boost" && GameConfig.GetValue(on, "ray_reconstruction") == "on"
            && on.Contains("; bvh_quality.") && !pro.IsPs5Pro() && GameConfig.GetValue(off, "bvh_quality") == "default" && GameConfig.GetValue(off, "reflex") == "on"
            && GameConfig.GetValue(off, "upscaler") == "default", $"{GameConfig.ProDetail.Count} values");
        prefs.ShadersFor = Shaders.Stamp(vodka, gpu, prefs);
        Check("shaders: VODKA is asked for its full preparation, and 'ready' holds for this program and this driver only",
            Shaders.Way(vodka) == "vodka" && plan.Arguments == @"prepare-shaders ""C:\game"" --pipelines" && plan.Env["LARP_GAME_DIR"] == @"C:\game" && plan.Env["NO_COLOR"] == "1"
            && plan.Env["LARP_SHADER_REPLACE"].EndsWith("shader-replace") && !plan.Window && never && Shaders.State(vodka, prefs, gpu) == "ready"
            && Shaders.State(vodka, prefs, gpu with { Driver = "32.0.15.9000" }) == "stale", plan.Arguments);
        var v08 = vodka with { Version = "0.8.1" };
        var sPrefs = new PortPrefs { GameDir = @"C:\game", SeriesS = true };
        sPrefs.ShadersFor = Shaders.Stamp(v08, gpu, new PortPrefs { GameDir = @"C:\game" });
        Check("shaders: VODKA 0.8 prepares for Series S when played in Series S, and a switch of console makes them again; an older VODKA is not told",
            Shaders.Plan(v08, sPrefs).Arguments.EndsWith("--pipelines --console series-s") && Shaders.State(v08, sPrefs, gpu) == "stale"
            && Shaders.Plan(vodka with { Version = "0.7.7" }, sPrefs).Arguments.EndsWith("--pipelines") && Shaders.Plan(v08, prefs).Arguments.EndsWith("--pipelines"),
            Shaders.Plan(v08, sPrefs).Arguments);
        var jaxe = Ports.Inspect(Make("jaxe", @"bin\jaxe.exe", "jaxe Launcher.cmd"))!;
        Check("shaders: Jaxe keeps it to its launcher",
            Shaders.Way(jaxe) == null && Shaders.State(jaxe, prefs, gpu) == "none");

        long gb = 1024L * 1024 * 1024;
        Check("pc: NVIDIA's driver number is read in Windows' one", PcCheck.NvidiaDriver("32.0.15.7283") == 572.83m && PcCheck.NvidiaDriver("31.0.15.3623") == 536.23m && PcCheck.NvidiaDriver("") == null && PcCheck.NvidiaDriver("10.0.1") == null);
        Check("pc: the page file is right when Windows sizes it with room, or fixed and large enough",
            PcCheck.Pagefile(Array.Empty<string>(), 32 * gb, _ => 100 * gb) is { Level: "bad", Text: "none" }
            && PcCheck.Pagefile(new[] { @"?:\pagefile.sys" }, 32 * gb, _ => 100 * gb) is { Level: "ok", Text: "auto" }
            && PcCheck.Pagefile(new[] { @"C:\pagefile.sys 0 0" }, 32 * gb, _ => 5 * gb) is { Level: "warn", Text: "auto" }
            && PcCheck.Pagefile(new[] { @"C:\pagefile.sys 4096 8192" }, 16 * gb, _ => 100 * gb) is { Level: "warn", Text: "fixed" }
            && PcCheck.Pagefile(new[] { @"C:\pagefile.sys 16384 32768" }, 32 * gb, _ => 100 * gb) is { Level: "ok", Text: "fixed" } big && big.Bytes == 32 * gb);
        var found = PcCheck.Run(gpu, vodka, @"C:\no-game-here");
        Check("pc: the checks run on this PC and name what they read", found.Any(c => c.Id == "driver" && c.Text == "572.83") && found.Any(c => c.Id == "ram" && c.Bytes > 0)
            && found.Any(c => c.Id == "pagefile") && found.Any(c => c.Id == "avx2") && found.Any(c => c.Id == "apps") && found.All(c => c.Id != "files") && found.All(c => c.Level is "ok" or "warn" or "bad"),
            string.Join(", ", found.Select(c => $"{c.Id}={c.Level}")));
        Check("crash: a known cause is read in what the game printed, an unknown one is left alone",
            PcCheck.Crash(1, new[] { "larp: unhandled exception 0x887A0006 at d3d12.dll+0x1" }) == "gpu" && PcCheck.Crash(78, Array.Empty<string>()) == "dxr"
            && PcCheck.Crash(-1073741819, new[] { "larp: unhandled exception 0xC0000005 at amdxc64.dll+0x22" }) == "amd"
            && PcCheck.Crash(-1073741819, new[] { "larp: unhandled exception 0xC0000005 at sl.interposer.dll+0x9" }) == "framegen"
            && PcCheck.Crash(1, new[] { "allocation failed: os error 1455" }) == "memory" && PcCheck.Crash(1, new[] { "larp: unhandled exception 0x80000003 at game+0x2219650" }) == "native"
            && PcCheck.Crash(-1073741819, new[] { "larp: unhandled exception 0xC0000005 at game+0x10" }) == "access" && PcCheck.Crash(1, new[] { "bye" }) == null && PcCheck.Crash(101, Array.Empty<string>()) == "internal");
    }

    // Opt-in (SOLANA_TEST_PORT and SOLANA_TEST_SHADERS=<seconds>): the port's real preparation is started with the
    // game's folder Solana knows, read for that long, then stopped (what it made is kept by the port).
    static void RealShaders(string folder, int seconds)
    {
        var port = Ports.Inspect(folder)!;
        string former = AppSettings.AppFolder;
        AppSettings.AppFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Solana");
        PortPrefs prefs;
        try { prefs = AppSettings.Load().For(folder); } finally { AppSettings.AppFolder = former; }
        var lines = new List<string>();
        int last = -1, code = -2;
        System.Diagnostics.Process? running = null;
        var work = Task.Run(() => code = Shaders.Run(port, prefs, p => last = p, l => { lock (lines) lines.Add(l); }, p => running = p));
        if (!work.Wait(TimeSpan.FromSeconds(seconds))) { try { running?.Kill(true); } catch (InvalidOperationException) { } work.Wait(TimeSpan.FromSeconds(20)); }
        lock (lines) Check($"real: {port.Kind} {port.Version} prepares its shaders ({seconds} s)", last >= 0 || code == 0, $"percent {last}, exit {code}\n      " + string.Join("\n      ", lines.Take(25)));
    }

    // The activity journal: what goes in, and what never does.
    static void Journal()
    {
        int before = Activity.Waiting;
        Activity.Request("state", new System.Text.Json.Nodes.JsonObject());
        Activity.Request("accLogin", new System.Text.Json.Nodes.JsonObject { ["login"] = "someone@example.org", ["password"] = "hunter2" });
        bool bare = Activity.Waiting == before + 1 && Activity.Last == "accLogin ";
        Activity.Request("connect", new System.Text.Json.Nodes.JsonObject { ["rid"] = 4, ["address"] = "203.0.113.5:7777", ["token"] = "abc123",
            ["nested"] = new System.Text.Json.Nodes.JsonObject { ["Password"] = "p", ["folder"] = @"C:\Users\Julien\Ports\VODKA" } });
        string last = Activity.Last ?? "";
        Check("activity: a reading is not noted, an account request is its name alone, secrets, addresses and the Windows name are cut",
            bare && last.StartsWith("connect ") && last.Contains("x.x.x.x:7777") && !last.Contains("abc123") && !last.Contains("Password") && !last.Contains("Julien") && last.Contains(@"Users\\~\\Ports")
            && Activity.Clean(@"D:\Users\Marie Curie\x and 10.0.0.1, v0.7.7, 2026.12.18.7") == @"D:\Users\~\x and x.x.x.x, v0.7.7, 2026.12.18.7", last);
    }

    // Where the families publish since GitHub closed some of them: GitHub, a forge, a mirror.
    static void Sources()
    {
        var gpu = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303);
        string Fit(string id, Gpu g) => Catalog.Fit(Ports.DefById(id), g);
        var amd = Catalog.Describe("AMD Radeon RX 9070 XT", 16304);
        var vodka = Catalog.Sources(Ports.DefById("vodka"));
        var larp = Catalog.Sources(Ports.DefById("larpcity"))[0];
        Check("sources: VODKA on its own forge then its mirror, LarpCity on its own forge, larp-amd nowhere",
            vodka.Length == 2 && vodka[0].Api(true) == "https://git.vodka.build/api/v1/repos/skuza/vodka/releases/latest"
            && vodka[1].Api(false) == "https://git.gtahub.st/api/v1/repos/skuza/vodka/releases?limit=12"
            && !larp.GitHub && larp.Web == "https://git.larpcity.xyz/larpcity/larp" && Catalog.Page(Ports.DefById("larpamd")) == ""
            && Catalog.Sources(Ports.DefById("lmb")) is [{ GitHub: true }], $"{vodka.Length} {larp.Web}");
        Offer Package(string id, string url) => new(id, id, "v1", "nvidia", false, url, "", 1, "", true, false);
        const string own = "https://git.vodka.build/skuza/vodka/releases/download/v1/vodka-win64.zip", mirror = "https://git.gtahub.st/skuza/vodka/releases/download/v1/vodka-win64.zip";
        Check("sources: VODKA's package is taken from its mirror, then from its own forge; a family with one place is asked there only",
            Catalog.PackageUrls(Package("vodka", own)).SequenceEqual(new[] { mirror, own }) && Catalog.PackageUrls(Package("vodka", mirror)).SequenceEqual(new[] { mirror })
            && Catalog.PackageUrls(Package("larpcity", "https://git.larpcity.xyz/a.zip")).Length == 1);
        var sums = Catalog.ReadSums("646510D49837CAD8B7EFC6ADB5B48A7E1ABCAD36DA95A07BEE05CDE66E6DD7A8  larp-v1.3.1-windows-FULL.zip\r\n8E0461E4868939D031B71E47AA9490D1A5B1C22535F41941280DB9664EA2DA96  larp.exe (Windows NVIDIA)\nnot a line\n"
            + new string('a', 64) + " *vodka-win64.zip\n");
        Check("sources: a release's SHA-256 list is read, both of sha256sum's forms", sums.Count == 3 && sums["larp-v1.3.1-windows-FULL.zip"].StartsWith("646510D4") && sums["vodka-win64.zip"] == new string('a', 64));
        // A forge's release as its API gives it: no digest on a file, a list beside them.
        string home = "https://git.larpcity.xyz/larpcity/larp/releases/download/v1.3.1/";
        object File(string name, string? url = null) => new { name, size = 1000, browser_download_url = url ?? home + name };
        var release = JsonSerializer.SerializeToElement(new { tag_name = "v1.3.1", assets = new[] { File("SHA256SUMS.txt"), File("larp-v1.3.1-windows-FULL.zip"), File("larp-v1.3.1-windows-UPDATE.zip"), File("larp-v1.3.1-amd-windows-amd-FULL.zip", "https://example.org/x.zip") } });
        var files = release.GetProperty("assets").EnumerateArray().ToArray();
        string list = new string('b', 64) + "  larp-v1.3.1-windows-FULL.zip\n" + new string('c', 64) + "  larp-v1.3.1-amd-windows-amd-FULL.zip\n";
        Check("sources: a forge's file takes its SHA-256 from the release's list, and is refused when the list does not name it or it lives elsewhere",
            Catalog.Asset(larp, "v1.3.1", files[1], release, _ => list) is { } full && full.digest == new string('b', 64) && full.url == home + "larp-v1.3.1-windows-FULL.zip"
            && Catalog.Asset(larp, "v1.3.1", files[2], release, _ => list) == null && Catalog.Asset(larp, "v1.3.1", files[3], release, _ => list) == null
            && Catalog.Asset(larp, "v1.3.1", files[1], release, _ => throw new IOException("away")) == null);
        var alone = JsonSerializer.SerializeToElement(new { tag_name = "v1.3.1", assets = new[] { File("larp-v1.3.1-windows-FULL.zip") } });
        Check("sources: a forge release with no list of SHA-256 is refused", Catalog.Asset(larp, "v1.3.1", alone.GetProperty("assets")[0], alone, _ => throw new IOException("never asked")) == null);
        var funk = Catalog.AssetOf(Ports.DefById("funk"), amd);
        Check("sources: Funk Larp's -amd- archive suits a Radeon only, Jaxe is its zip, LarpMoreBetter its whole package",
            funk.IsMatch("funk-larp-v1.6.2-amd-win64.zip") && funk.IsMatch("funk-larp-v1.6.1-win64.zip") && !Catalog.AssetOf(Ports.DefById("funk"), gpu).IsMatch("funk-larp-v1.6.2-amd-win64.zip")
            && Catalog.AssetOf(Ports.DefById("lmb"), gpu).IsMatch("LarpMoreBetter-0.8.1.zip") && !Catalog.AssetOf(Ports.DefById("lmb"), gpu).IsMatch("LarpMoreBetter-0.8.1-dropin-from-0.8.0.zip") && Catalog.AssetOf(Ports.DefById("jaxe"), amd).IsMatch("jaxe-v2026.12.18.7.zip") && !Catalog.AssetOf(Ports.DefById("jaxe"), amd).IsMatch("jaxe-rx6000-engine.zip")
            && Fit("lmb", gpu) == "ok" && Fit("lmb", amd) == "experimental" && Fit("jaxe", amd) == "ok" && Fit("jaxe", gpu) == "untested");
        string root = Path.Combine(Path.GetTempPath(), "solana-src-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            // LarpMoreBetter shares bin\larp.exe with the larp family: its README.txt and its launcher tell it, and its own
            // version.json comes before Solana's stamp (it is also updated by hand).
            string lmb = Path.Combine(root, "LMB");
            Directory.CreateDirectory(Path.Combine(lmb, "bin"));
            foreach (var f in new[] { "larp-launcher.exe", @"bin\larp.exe", @"bin\larp-znver5.exe" }) System.IO.File.WriteAllText(Path.Combine(lmb, f), "MZ");
            bool plain = Ports.Inspect(lmb) is { Kind: "larp" };
            System.IO.File.WriteAllText(Path.Combine(lmb, "README.txt"), "LarpMoreBetter - Quick Start & Upgrade Guide\n");
            System.IO.File.WriteAllText(Path.Combine(lmb, @"bin\version.json"), "{\n  \"version\": \"0.8.1\",\n  \"compat_version\": \"v0.8.0\"\n}");
            Ports.WriteStamp(lmb, "lmb", "v0.8.0");
            Check("sources: LarpMoreBetter is told from the other larps, says its version and opens its own launcher", plain && Ports.Inspect(lmb) is { Kind: "LarpMoreBetter", Version: "0.8.1", Script: false } b
                && Game.Plan(b, new PortPrefs()) is { Window: true } bp && bp.File.EndsWith("larp-launcher.exe") && Ports.ModsDir(b) == Path.Combine(lmb, "bin", "mods")
                && Ports.ProcessNames.Contains("larp-znver5"), Ports.Inspect(lmb)?.ToString() ?? "not a port");
            string jaxe = Path.Combine(root, "Jaxe");
            Directory.CreateDirectory(Path.Combine(jaxe, "bin"));
            System.IO.File.WriteAllText(Path.Combine(jaxe, "bin", "jaxe.exe"), "MZ");
            System.IO.File.WriteAllText(Path.Combine(jaxe, "jaxe Launcher.cmd"), "");
            Check("sources: Jaxe opens its own launcher", Ports.Inspect(jaxe) is { Kind: "Jaxe" } j && Game.Plan(j, new PortPrefs()) is { Window: true } jp && jp.Arguments.Contains("jaxe Launcher.cmd"));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    // Opt-in (SOLANA_TEST_NET=1): the real catalog, then each offer this card supports is downloaded, verified and
    // installed in the throw-away folder. Nothing downloaded is executed.
    static void Network(string root)
    {
        var (offers, failed) = Catalog.Offers(Catalog.DetectGpu());
        Check("net: the catalog lists every family", Catalog.Listed.All(id => offers.Any(o => o.Id == id)) && failed.Count == 0,
            string.Join(", ", offers.Select(o => $"{o.Name} {o.Tag} {o.Size >> 20} MB")) + (failed.Count > 0 ? " | failed: " + string.Join(", ", failed) : ""));
        // FasterMP's own release: both archives, checked against GitHub's digests, unpacked. Nothing of it is run.
        string[]? wanted = Environment.GetEnvironmentVariable("SOLANA_TEST_NET_ONLY")?.Split(',');
        if (wanted == null || wanted.Contains("fastermp"))
        {
            var package = FasterMp.Fetch(server: true, _ => { });
            var again = FasterMp.Fetch(server: true, _ => throw new InvalidOperationException("downloaded twice"));
            Check($"net: FasterMP {package.Tag} is downloaded, verified and unpacked: the mod's two files and the server",
                FasterMp.ModFiles.All(f => new FileInfo(Path.Combine(package.Mod, f)).Length > 500_000) && new FileInfo(package.Server!).Length > 5_000_000
                && File.Exists(Path.Combine(package.Mod, "LICENSE.txt")) && again == package,
                string.Join(", ", Directory.GetFiles(package.Mod).Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length >> 10} KB")) + $", sixm-server.exe {new FileInfo(package.Server!).Length >> 20} MB");
            var listed = FasterMp.PublicServers();
            Check("net: FasterMP's public list is read: servers a game can join, with a fingerprint each", listed.Count > 0 && listed.All(l => FasterMp.IsFingerprint(l.Fingerprint)),
                $"{listed.Count} servers, the busiest: {string.Join(", ", listed.Take(3).Select(l => $"{l.Players}/{l.Max} {l.Mode}"))}");
        }
        var bare = Ports.Inspect(Path.Combine(root, "vodka"))!;
        foreach (var extra in new[] { Catalog.Mfg, Catalog.Xess })
        {
            Catalog.InstallExtra(bare, extra, _ => { }, _ => { });
            Check($"net: {extra.Label} is downloaded and every file matches its pinned SHA-256", Catalog.ExtraInstalled(bare, extra),
                string.Join(", ", Directory.GetFiles(Catalog.ExtraDir(bare, extra)).Select(Path.GetFileName)));
        }
        // Every family, whatever this PC's card: what is checked is that the package installs and is recognised.
        // SOLANA_TEST_NET_ONLY=funk,jaxe: only these are downloaded again.
        string[]? only = Environment.GetEnvironmentVariable("SOLANA_TEST_NET_ONLY")?.Split(',');
        foreach (var offer in offers.Where(o => only == null || only.Contains(o.Id)))
        {
            int last = -1;
            string folder = Catalog.Install(offer, Path.Combine(root, "net"), p => last = p);
            var port = Ports.Inspect(folder);
            Check($"net: {offer.Name} {offer.Tag} is downloaded, verified, installed and recognised",
                port != null && port.Kind.Equals(offer.Name, StringComparison.OrdinalIgnoreCase) && offer.Tag.Contains(port.Version.TrimStart('v')) && last == 100,
                $"{port?.Kind} {port?.Version} core {Path.GetFileName(port?.Core)} script {port?.Script} progress {last}");
            if (port == null) continue;
            var plan = Game.Plan(port, new PortPrefs { GameDir = @"C:\game" });
            Check($"net: {offer.Name} has a way to start ({port.Def.Launch})", File.Exists(plan.File) && (port.Def.Launch != "entry" || File.Exists(Path.Combine(folder, port.Def.Entry!))), plan.Display);
            if (port.Kind == "LarpCity")
            {
                Check($"net: {offer.Name} is a build the updater knows", new UpdateInstaller(folder, Path.Combine(root, "net-store"), () => false).Current().Tag.Length > 0);
                continue;
            }
            // The same package laid over the port, as an update does: the user's own files stay, the rest is put back.
            File.WriteAllText(Path.Combine(folder, "options.ini"), "mine");
            File.Delete(port.Core);
            Catalog.UpdateOver(port, offer, Path.Combine(root, "net-backups"), _ => { });
            Check($"net: {offer.Name} is updated over itself, the user's options kept", File.Exists(port.Core) && File.ReadAllText(Path.Combine(folder, "options.ini")) == "mine" && Ports.Inspect(folder)?.Version == port.Version);
        }
    }

    // The launcher's own update: which release is taken, and the exchange of the two exe files.
    static void OwnUpdate(string root)
    {
        // A PC that had Leonida Launcher: its settings are taken once, then Solana's own count.
        string appFolder = AppSettings.AppFolder, former = Path.Combine(root, "former", "LeonidaLauncher");
        Directory.CreateDirectory(former);
        File.WriteAllText(Path.Combine(former, "settings.json"), "{\"Folder\":\"C:\\\\Ports\\\\Larp\",\"Language\":\"it\",\"SyncSaves\":false}");
        AppSettings.AppFolder = Path.Combine(root, "former", "Solana");
        var taken = AppSettings.Load();
        taken.Language = "es";
        taken.Save();
        Check("settings: Leonida Launcher's are taken the first time, Solana's own afterwards",
            taken is { Folder: @"C:\Ports\Larp", SyncSaves: true } && AppSettings.Load() is { Language: "es", Folder: @"C:\Ports\Larp" });
        AppSettings.AppFolder = appFolder;

        // GitHub's answers kept on disk: recent ones spare a question, old ones stand in when GitHub refuses.
        string kept = Path.Combine(root, "feed.json");
        File.WriteAllText(kept, "{\"tag_name\":\"v1\"}");
        bool recent = Catalog.Saved(kept, TimeSpan.FromMinutes(20))?.GetProperty("tag_name").GetString() == "v1";
        File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddHours(-2));
        bool old = Catalog.Saved(kept, TimeSpan.FromMinutes(20)) == null && Catalog.Saved(kept) != null;
        File.WriteAllText(kept, "{ not json");
        Check("feeds: a kept answer is used while recent, as a last resort when old, never when unreadable", recent && old && Catalog.Saved(kept) == null && Catalog.Saved(kept + ".none") == null);

        string digest = new string('a', 64);
        System.Text.Json.JsonElement Feed(string version, string url, string? sha, long size = 48_000_000) =>
            System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new { version, url, sha256 = sha, size })).RootElement;
        string own = Api.Site + "download/" + SelfUpdate.Asset;
        var now = new Version(1, 0, 0);
        var found = SelfUpdate.Pick(Feed("1.0.1", own, digest), now);
        Check("own update: a newer version on Solana's site with its SHA-256 is taken", found is { Tag: "1.0.1", Size: 48_000_000 } && found.Digest == digest);
        Check("own update: the same or an older version is left alone",
            SelfUpdate.Pick(Feed("1.0.0", own, digest), now) == null && SelfUpdate.Pick(Feed("0.9.9", own, digest), now) == null);
        Check("own update: no SHA-256, another address, no size or an odd version is refused",
            SelfUpdate.Pick(Feed("1.0.1", own, null), now) == null
            && SelfUpdate.Pick(Feed("1.0.1", "https://example.com/Solana.exe", digest), now) == null
            && SelfUpdate.Pick(Feed("1.0.1", own, digest, size: 0), now) == null
            && SelfUpdate.Pick(Feed("1.0.1-beta", own, digest), now) == null);
        Check("own update: the running build has a version", SelfUpdate.Current > new Version(0, 0, 0), SelfUpdate.Current.ToString());

        string dir = Path.Combine(root, "own"), exe = Path.Combine(dir, "Solana.exe");
        Directory.CreateDirectory(dir);
        File.WriteAllText(exe, "old");
        File.WriteAllText(exe + ".new", "new");
        // Held open the way Windows holds a running exe: it can be renamed, not written.
        using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            SelfUpdate.Swap(exe + ".new", exe);
        Check("own update: the new exe takes the place of the one in use", File.ReadAllText(exe) == "new" && File.ReadAllText(exe + ".old") == "old" && !File.Exists(exe + ".new"));
        SelfUpdate.Clean(exe);
        Check("own update: the previous exe is removed at the next start", !File.Exists(exe + ".old") && File.ReadAllText(exe) == "new");
        bool threw = false;
        try { SelfUpdate.Swap(exe + ".new", exe); } catch (IOException) { threw = true; }
        Check("own update: a missing download leaves the exe in place", threw && File.ReadAllText(exe) == "new");
    }

    static void Archives(string root)
    {
        string zip = Path.Combine(root, "full.zip"), target = Path.Combine(root, "unpacked");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "Larp/bin/larp.exe", "Larp/series-x.cmd", "INSTALL.txt" })
                using (var w = new StreamWriter(archive.CreateEntry(name).Open(), Encoding.UTF8)) w.Write(name);
        }
        Catalog.Extract(zip, target);
        Check("an archive that is one folder gives that folder's content", File.Exists(Path.Combine(target, @"bin\larp.exe")) && File.Exists(Path.Combine(target, "series-x.cmd")) && !File.Exists(Path.Combine(target, "INSTALL.txt")));

        string evil = Path.Combine(root, "evil.zip");
        using (var archive = ZipFile.Open(evil, ZipArchiveMode.Create))
            using (var w = new StreamWriter(archive.CreateEntry("../outside.txt").Open())) w.Write("x");
        Check("a name that leaves the folder is refused", Code(() => Catalog.Extract(evil, Path.Combine(root, "unpacked2"))) == "archive" && !File.Exists(Path.Combine(root, "outside.txt")));
        string back = Path.Combine(root, "back.zip"), backEvil = Path.Combine(root, "back-evil.zip");
        using (var archive = ZipFile.Open(back, ZipArchiveMode.Create))
            foreach (var name in new[] { @"bin\larp.exe", @"bin\shaders\a.bin", "launch.cmd" })
                using (var w = new StreamWriter(archive.CreateEntry(name).Open())) w.Write(name);
        using (var archive = ZipFile.Open(backEvil, ZipArchiveMode.Create))
            using (var w = new StreamWriter(archive.CreateEntry(@"bin\..\..\outside2.txt").Open())) w.Write("x");
        Catalog.Extract(back, Path.Combine(root, "unpacked3"));
        Check("an archive written with '\' between folders unpacks the same, and still cannot leave the folder",
            File.Exists(Path.Combine(root, @"unpacked3\bin\larp.exe")) && File.Exists(Path.Combine(root, @"unpacked3\bin\shaders\a.bin")) && File.Exists(Path.Combine(root, @"unpacked3\launch.cmd"))
            && Code(() => Catalog.Extract(backEvil, Path.Combine(root, "unpacked4"))) == "archive" && !File.Exists(Path.Combine(root, "outside2.txt")));

        string port = Path.Combine(root, "v"), backups = Path.Combine(root, "v-backups");
        Directory.CreateDirectory(port);
        File.WriteAllText(Path.Combine(port, "vodka.exe"), "old");
        File.WriteAllText(Path.Combine(port, "mine.txt"), "mine");
        string update = Path.Combine(root, "vodka.zip");
        using (var archive = ZipFile.Open(update, ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("vodka.exe", "new"), ("scripts/get-runtimes.ps1", "script") })
                using (var w = new StreamWriter(archive.CreateEntry(name).Open())) w.Write(text);
        // UpdateOver downloads: its file part is checked here through the same steps, on the local archive.
        string stage = Path.Combine(root, "v-stage");
        Catalog.Extract(update, stage);
        Check("a VODKA package unpacks as a port", Ports.Inspect(stage) is { Kind: "VODKA" } && File.Exists(Path.Combine(stage, @"scripts\get-runtimes.ps1")));

        // The script's own parameters, as VODKA 0.5.5 declares them, in a folder whose name needs quoting.
        string spaced = Path.Combine(root, "it's v");
        Directory.CreateDirectory(Path.Combine(spaced, "scripts"));
        File.WriteAllText(Path.Combine(spaced, "vodka.exe"), "x");
        File.WriteAllText(Path.Combine(spaced, @"scripts\get-runtimes.ps1"),
            "param([ValidateSet('D3D12','DLSS','Streamline','FSR','SDL3')][string[]]$Components)\n" +
            "if ($Components -contains 'Streamline') { exit 3 }\nSet-Content (Join-Path $PSScriptRoot 'got.txt') ($Components -join '+')\n");
        var vodka = Ports.Inspect(spaced)!;
        Catalog.GetRuntimes(vodka, Catalog.BaseRuntimes, _ => { });
        Check("VODKA's script receives a list of components", File.ReadAllText(Path.Combine(spaced, @"scripts\got.txt")).Trim() == "D3D12+DLSS+FSR+SDL3");
        bool before = Catalog.RuntimesMissing(vodka);
        foreach (var f in new[] { @"D3D12\D3D12Core.dll", @"dlss\nvngx_dlss.dll", @"fsr\amd_fidelityfx_upscaler_dx12.dll", "SDL3.dll" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(spaced, f))!);
            File.WriteAllText(Path.Combine(spaced, f), "x");
        }
        Check("the runtime download is offered only while a runtime is missing", before && !Catalog.RuntimesMissing(vodka) && !Catalog.RuntimesMissing(Ports.Inspect(stage)! with { Core = Path.Combine(port, "vodka.exe") }));
        Check("a failing script is reported with its exit code", Code(() => Catalog.GetRuntimes(vodka, "Streamline", _ => { })) == "runtimes");

        // Reflex 2 Frame Warp: only a VODKA whose script names the component (0.7.5), only on a GeForce RTX.
        Gpu rtx = Catalog.Describe("NVIDIA GeForce RTX 4070", 12288), radeon = Catalog.Describe("AMD Radeon RX 9070 XT", 16384);
        bool older = Catalog.ReadsFrameWarp(vodka, rtx);
        File.WriteAllText(Path.Combine(spaced, @"scripts\get-runtimes.ps1"),
            "param([ValidateSet('D3D12','DLSS','DLSSLATEWARP')][string[]]$Components)\nSet-Content (Join-Path $PSScriptRoot 'got.txt') ($Components -join '+')\n");
        Check("Frame Warp is offered to a VODKA whose script knows it, on an RTX, and to nothing else",
            !older && Catalog.ReadsFrameWarp(vodka, rtx) && !Catalog.ReadsFrameWarp(vodka, radeon) && !Catalog.ReadsFrameWarp(vodka with { Kind = "LarpCity" }, rtx)
            && !Catalog.ReadsFrameWarp(Ports.Inspect(port)!, rtx));
        Catalog.GetRuntimes(vodka, Catalog.FrameWarpComponent, _ => { });
        bool absent = !Catalog.FrameWarpInstalled(vodka);
        File.WriteAllText(Path.Combine(spaced, @"dlss\nvngx_latewarp.dll"), "x");
        Check("Frame Warp is asked of VODKA's script by its component, and found in dlss",
            File.ReadAllText(Path.Combine(spaced, @"scripts\got.txt")).Trim() == "DLSSLATEWARP" && absent && Catalog.FrameWarpInstalled(vodka));

        // DLSS 5 Neural Rendering: offered when the program names the file it loads; the RTX 50 takes NVIDIA's signed
        // model in dlss, an older RTX the openNR build in dlss-nr-compat.
        Gpu rtx50 = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16384);
        bool unnamed = Catalog.ReadsNr(vodka, rtx50);
        File.WriteAllText(vodka.Core, "program nvngx_dlssnr.dll");
        bool signedOnly = Catalog.ReadsNr(vodka, rtx50) && !Catalog.ReadsNr(vodka, rtx);
        File.WriteAllText(vodka.Core, "program nvngx_dlssnr.dll dlss-nr-compat more");
        Check("DLSS 5 is offered to a VODKA that names its file, on an RTX: the signed model for RTX 50, openNR before",
            !unnamed && signedOnly && Catalog.ReadsNr(vodka, rtx) && !Catalog.ReadsNr(vodka, radeon) && !Catalog.ReadsNr(vodka with { Kind = "LarpCity" }, rtx50)
            && Catalog.NrFor(rtx50) == Catalog.Nr && Catalog.NrFor(rtx) == Catalog.NrCompat
            && Catalog.ExtraDir(vodka, Catalog.Nr).EndsWith(@"\dlss") && Catalog.ExtraDir(vodka, Catalog.NrCompat).EndsWith(@"\dlss-nr-compat"));

        // A file named by its SHA-256 alone is the entry that has it; an option's files leave, the folder too once empty.
        string nrZip = Path.Combine(spaced, "nr.zip"), nrStage = Path.Combine(spaced, "nr-stage");
        using (var made = ZipFile.Open(nrZip, ZipArchiveMode.Create))
            foreach (var (entry, text) in new[] { ("a/other_dlssnr.dll", "signed"), ("x_dlssnr.dll", "open"), ("y/readme.txt", "open") })
            { using var w = new StreamWriter(made.CreateEntry(entry).Open()); w.Write(text); }
        string Sha(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        var picked = new Catalog.Extra("t", "t", "picked", "", "", 0, new[] { ("model.dll", "*dlssnr.dll", Sha("open")), ("exact.dll", "a/other_dlssnr.dll", Sha("signed")) });
        Catalog.Unpack(nrZip, picked, nrStage);
        Check("an extra's file is taken by its SHA-256 among the entries of that name, and refused when none has it",
            File.ReadAllText(Path.Combine(nrStage, "model.dll")) == "open" && File.ReadAllText(Path.Combine(nrStage, "exact.dll")) == "signed"
            && Code(() => Catalog.Unpack(nrZip, picked with { Files = new[] { ("model.dll", "*dlssnr.dll", Sha("absent")) } }, nrStage)) == "archive"
            && Code(() => Catalog.Unpack(nrZip, picked with { Files = new[] { ("model.dll", "y/readme.txt", Sha("signed")) } }, nrStage)) == "archive");
        string pickedDir = Catalog.ExtraDir(vodka, picked);
        Directory.CreateDirectory(pickedDir);
        foreach (var f in picked.Files) File.WriteAllText(Path.Combine(pickedDir, f.Name), "x");
        File.WriteAllText(Path.Combine(pickedDir, "mine.txt"), "x");
        Catalog.RemoveExtra(vodka, picked);
        bool kept = Directory.GetFiles(pickedDir).Select(Path.GetFileName).SequenceEqual(new[] { "mine.txt" });
        File.Delete(Path.Combine(pickedDir, "mine.txt"));
        File.WriteAllText(Path.Combine(pickedDir, "model.dll"), "x");
        Catalog.RemoveExtra(vodka, picked);
        Check("removing an extra takes its own files only, and its folder once nothing else is in it", kept && !Directory.Exists(pickedDir));
    }

    // On copies of one real save: read, put aside, import, give back.
    static void SavesOn(string real, string root)
    {
        string? source = Ports.TitleDir(Path.Combine(real, "data"));
        string? container = source == null ? null : Directory.EnumerateDirectories(Path.Combine(source, "saves"), "SARC*~*", SearchOption.AllDirectories).FirstOrDefault();
        if (container == null) { Check("a real save to copy", false, real); return; }
        string title = Path.Combine(root, "saves-test", "7952987A"), name = Path.GetFileName(container);
        Check("an empty data folder: import makes the save active", Saves.Import(Directory.CreateDirectory(title).FullName, container) == 1);
        var list = Saves.List(title);
        Check("the save is read: title, date, progress", list is [{ Active: true, Error: null, Title.Length: > 0, Story: not null, Total: not null }], list.Count == 1 ? $"{list[0].Title} | story {list[0].Story} | total {list[0].Total} | {list[0].PlayedMs} ms | {list[0].Error}" : $"{list.Count}");
        Saves.Disable(title, list[0].Id);
        list = Saves.List(title);
        Check("put aside: the game's folder no longer holds it", list is [{ Active: false }] && !Directory.EnumerateDirectories(Path.Combine(title, "saves"), name, SearchOption.AllDirectories).Any());
        Saves.Import(title, container);
        Check("imported again: one active, one aside", Saves.List(title).Count(s => s.Active) == 1 && Saves.List(title).Count == 2);
        Saves.Import(title, container);
        Check("a third copy arrives aside, the slot being taken", Saves.List(title).Count(s => s.Active) == 1 && Saves.List(title).Count == 3);
        string aside = Saves.List(title).First(s => !s.Active).Id;
        Saves.Enable(title, aside);
        list = Saves.List(title);
        Check("given back: it takes the slot, the other goes aside", list.Count == 3 && list.Count(s => s.Active) == 1 && list.All(s => s.Id != aside));
        string gone = Saves.List(title).First(x => !x.Active).Id;
        Check("deleted: the save leaves, the others stay", Saves.Delete(title, gone, p => { Directory.Delete(p, true); return true; }) && Saves.List(title) is { Count: 2 } left && left.All(x => x.Id != gone)
            && Code(() => Saves.Delete(title, @"saves\..\..", _ => true)) == "bad_path" && !Saves.Delete(title, Saves.List(title)[0].Id, _ => false) && Saves.List(title).Count == 2);
        // Kept in step with another data folder: a missing save arrives, an equal one is left, an older one is replaced and kept.
        string twin = Directory.CreateDirectory(Path.Combine(root, "saves-twin", "7952987A")).FullName;
        Check("sync: a save the other folder lacks is copied, then nothing more", Saves.Sync(title, twin) == 1 && Saves.Sync(title, twin) == 0 && Saves.Sync(twin, title) == 0
            && Saves.List(twin) is [{ Active: true, Error: null }]);
        Check("sync: the date written in the save decides", Saves.Newer("2026-12-11T19:21:00", "2026-12-11T19:20:59") && !Saves.Newer("2026-12-11T19:21:00", "2026-12-11T19:21:00") && !Saves.Newer("", "2026-12-11T19:21:00"));
        // With a second data profile on the test port holding one same slot at another date: the older one is replaced.
        var mine = Saves.List(source!).Where(s => s.Active && s.Error == null).ToList();
        foreach (var other in Directory.EnumerateDirectories(real, "data-*").Select(Ports.TitleDir).OfType<string>())
        {
            var shared = Saves.List(other).Where(s => s.Active && s.Error == null)
                .Select(s => (theirs: s, ours: mine.FirstOrDefault(m => Path.GetFileName(m.Id) == Path.GetFileName(s.Id)))).FirstOrDefault(x => x.ours != null && x.ours.Date != x.theirs.Date);
            if (shared.ours == null) continue;
            string slot = Path.GetFileName(shared.ours.Id);
            bool otherIsNewer = Saves.Newer(shared.theirs.Date, shared.ours.Date);
            string older = Directory.CreateDirectory(Path.Combine(root, "saves-older", "7952987A")).FullName, newer = Directory.CreateDirectory(Path.Combine(root, "saves-newer", "7952987A")).FullName;
            Saves.Sync(otherIsNewer ? source! : other, older);
            Saves.Sync(otherIsNewer ? other : source!, newer);
            string DateIn(string t) => Saves.List(t).First(s => s.Active && Path.GetFileName(s.Id) == slot).Date;
            string latest = DateIn(newer);
            Saves.Sync(older, newer);
            bool kept = DateIn(newer) == latest && !Directory.Exists(Path.Combine(newer, "saves-replaced"));
            Check("sync: an older save is replaced by the newer one and kept, never the other way",
                kept && Saves.Sync(newer, older) >= 1 && DateIn(older) == latest
                && Directory.EnumerateDirectories(Path.Combine(older, "saves-replaced"), slot, SearchOption.AllDirectories).Any() && Saves.Sync(newer, older) == 0);
            break;
        }
        // A game on a chosen save: the others step aside for its time, then take their slots back.
        string chosenId = Saves.List(title).First(s => s.Active).Id, keptFolder = Path.Combine(title, chosenId);
        string slot2 = Path.Combine(Path.GetDirectoryName(keptFolder)!, "SARC0042~" + name.Split('~')[1]);
        Saves.CopyTree(keptFolder, slot2);
        int known = Saves.List(title).Count;
        bool alone = Saves.Only(title, chosenId) == 1 && Saves.List(title).Where(s => s.Active).Select(s => s.Id).SequenceEqual(new[] { chosenId });
        Saves.CopyTree(keptFolder, slot2);  // the game writes that slot during the game
        Check("chosen save: the others step aside, then come back; what the game wrote in their slot goes aside",
            alone && Saves.Rejoin(title) == 1 && Saves.List(title) is var after && after.Count(s => s.Active) == 2 && after.Count == known + 1
            && !Directory.Exists(Path.Combine(title, "saves-session")) && Saves.Rejoin(title) == 0 && Code(() => Saves.Only(title, @"saves\..\..")) == "bad_path");
        Check("an id outside the saves is refused", Code(() => Saves.Disable(title, @"..\..\x\SARC0001~ab")) == "bad_path");
        // Lent to a guest: packed, then unpacked into a data folder of its own, with the guest's settings.
        byte[] lent = Saves.Pack(title, chosenId);
        string coop = Directory.CreateDirectory(Path.Combine(root, "coop-data", "7952987A")).FullName;
        string unpacked = Saves.Unpack(lent, Path.Combine(root, "coop-data", "in"));
        Saves.Import(coop, unpacked);
        File.WriteAllText(Path.Combine(title, "settings.ini"), "upscaler = dlss");
        Saves.BringSettings(title, coop);
        Check("lent save: it arrives whole in its own folder, readable, with the guest's settings",
            Saves.List(coop) is [{ Active: true, Error: null } got] && got.Title == Saves.List(title).First(s => s.Id == chosenId).Title
            && Directory.GetFiles(unpacked, "*", SearchOption.AllDirectories).Length == Directory.GetFiles(keptFolder, "*", SearchOption.AllDirectories).Length
            && File.ReadAllText(Path.Combine(coop, "settings.ini")) == "upscaler = dlss");
        byte[] Zip(params string[] names)
        {
            using var m = new MemoryStream();
            using (var z = new System.IO.Compression.ZipArchive(m, System.IO.Compression.ZipArchiveMode.Create, true))
                foreach (var n in names) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write("x"); }
            return m.ToArray();
        }
        string trap = Path.Combine(root, "coop-trap");
        Check("lent save: a zip that leaves its folder, holds two saves or is no zip is refused",
            Code(() => Saves.Unpack(Zip(name + "/../../evil.txt"), trap)) is "bad_save" or "bad_path" && Code(() => Saves.Unpack(Zip("evil.txt"), trap)) == "bad_save"
            && Code(() => Saves.Unpack(Zip(name + "/a", "SARC0002~" + name.Split('~')[1] + "/b"), trap)) == "bad_save" && Code(() => Saves.Unpack(new byte[] { 1, 2, 3 }, trap)) == "bad_save"
            && !File.Exists(Path.Combine(root, "evil.txt")));
    }
}
