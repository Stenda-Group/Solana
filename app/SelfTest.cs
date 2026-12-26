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
            Archives(root);
            Versions(root);
            Families(root);
            ModsFolder(port, root);
            Check("discord card: chapter and hero", Presence.Details("fr", Presence.ChapterOf("(Auto) Moses"), "jason") == "Chapitre II - Joue avec Jason"
                && Presence.Details("en", null, "lucia") == "Playing as Lucia" && Presence.Details("fr", Presence.ChapterOf("Unknown"), null) == "Mode histoire"
                && Presence.ChapterOf("The End of the Road") == "V" && Presence.ChapterOf("Конец пути") == "V");
            OwnUpdate(root);
            Health(root);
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
        Check("gpu: RTX 50 -> Series X, DLSS up to 6x", a is { Vendor: "nvidia", Series: 50 } && !Catalog.AdviseSeriesS(a) && Catalog.AdviseFrameGeneration(a) == "dlss6");
        var b = Catalog.Describe("NVIDIA GeForce RTX 3070", 8192);
        Check("gpu: RTX 30 8 GB -> Series S, FSR", b.Rtx && Catalog.AdviseSeriesS(b) && Catalog.AdviseFrameGeneration(b) == "fsr");
        Check("gpu: GTX is not RTX", !Catalog.Describe("NVIDIA GeForce GTX 1660 SUPER", 6144).Rtx);
        Check("gpu: a Radeon is an AMD card", Catalog.Describe("AMD Radeon RX 9070 XT", 16384) is { Vendor: "amd", Rtx: false });
        Check("gpu: an Arc is an Intel card", Catalog.Describe("Intel(R) Arc(TM) B580 Graphics", 12288) is { Vendor: "intel" });
    }

    // The five families: each one's folder, as its archive lays it out, is recognised and has its way to start; what
    // each card is told; and the ports Solana no longer has are left alone.
    static void Families(string root)
    {
        string Make(string name, params string[] files)
        {
            string dir = Path.Combine(root, "families", name);
            foreach (var f in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!);
                File.WriteAllText(Path.Combine(dir, f), f == "CHANGELOG.md" ? "# Changelog\n\n## v0.7.0 (2026-12-20)\n" : "x");
            }
            return dir;
        }
        string Text(string dir, string file, string text) { File.WriteAllText(Path.Combine(dir, file), text); return dir; }
        Check("families: LarpMoreBetter, Vodka Continued, Tequila, BaysideVI and PengVIn, and no other",
            string.Join(", ", Ports.Defs.Select(d => d.Name)) == "LarpMoreBetter, Vodka Continued, Tequila, BaysideVI, PengVIn", string.Join(", ", Ports.Defs.Select(d => d.Name)));

        // LarpMoreBetter up to 0.8: bin\larp.exe and bin\version.json; from 0.9: the launcher alone, then larp.exe beside
        // it once its Native Setup is done, the old bin still there. What it says of itself comes before our stamp.
        string old = Text(Text(Make("LMB 0.8", "larp-launcher.exe", @"bin\larp.exe", @"bin\larp-znver5.exe"), "README.txt", "LarpMoreBetter - Quick Start & Upgrade Guide\n"), @"bin\version.json", "{\n  \"version\": \"0.8.1\",\n  \"compat_version\": \"v0.8.0\"\n}");
        Ports.WriteStamp(old, "lmb", "v0.8.0");
        string fresh = Text(Text(Make("LMB 0.9", "larp-launcher.exe"), "README.txt", "LMB LAUNCHER v0.9.0\n"), "release-manifest.json", "{ \"version\": \"0.9.0\" }");
        string both = Text(Text(Text(Make("LMB updated", "larp-launcher.exe", "larp.exe", @"bin\larp.exe"), "README.txt", "LMB LAUNCHER v0.9.0\n"), "release-manifest.json", "{ \"version\": \"0.9.0\" }"), @"bin\version.json", "{ \"version\": \"0.8.1\" }");
        Check("families: LarpMoreBetter 0.8 is known, says its version, and opens its own launcher in its window", Ports.Inspect(old) is { Kind: "LarpMoreBetter", Version: "0.8.1" } l8 && l8.Def is { OwnLauncher: true, Vodka: false }
            && Game.Plan(l8, new PortPrefs()) is { Window: true } p8 && p8.File.EndsWith("larp-launcher.exe") && Ports.ModsDir(l8) == Path.Combine(old, "bin", "mods") && Ports.DataDir(l8) == Path.Combine(old, "data")
            && Ports.Inspect(Path.Combine(old, "bin")) == null && Ports.ProcessNames.Contains("larp-znver5"), Ports.Inspect(old)?.ToString() ?? "not a port");
        string waiting = Text(Text(Text(Make("LMB waiting", "larp-launcher.exe", @"bin\larp.exe"), "README.txt", "LMB LAUNCHER v0.9.0\n"), "release-manifest.json", "{ \"version\": \"0.9.0\" }"), @"bin\version.json", "{ \"version\": \"0.8.1\" }");
        Ports.WriteStamp(waiting, "lmb", "v0.9.0");
        Check("families: 0.9 laid over a 0.8 is still the 0.8 that runs, and says its setup is awaited", Ports.Inspect(waiting) is { Version: "0.8.1", AwaitingSetup: "0.9.0" } && Ports.Inspect(both)!.AwaitingSetup == ""
            && Ports.Inspect(fresh)!.AwaitingSetup == "" && Ports.Inspect(old)!.AwaitingSetup == "", $"{Ports.Inspect(waiting)}");
        Check("families: LarpMoreBetter 0.9 is known before its setup, and after it with the older bin left in place", Ports.Inspect(fresh) is { Kind: "LarpMoreBetter", Version: "0.9.0" } && Ports.Inspect(both) is { Kind: "LarpMoreBetter", Version: "0.9.0" } l9
            && l9.Core == Path.Combine(both, "larp.exe") && Ports.ModsDir(l9) == Path.Combine(both, "mods"), $"{Ports.Inspect(fresh)} / {Ports.Inspect(both)}");

        string stamped = Make("continued", "vodka-continued.exe", "CHANGELOG.md");
        bool byLog = Ports.Inspect(stamped) is { Kind: "Vodka Continued", Version: "0.7.0" };
        Ports.WriteStamp(stamped, "continued", "vodka-continued-1.1.1");
        var continued = Ports.Inspect(stamped)!;
        var tequila = Ports.Inspect(Make("tequila", "tequila.exe", "CHANGELOG.md"))!;
        Check("families: Vodka Continued and Tequila, by their program; a release named vodka-continued-1.1.1 is 1.1.1",
            byLog && continued is { Kind: "Vodka Continued", Version: "1.1.1" } && continued.Def.Vodka && tequila is { Kind: "Tequila", Version: "0.7.0" } && tequila.Def.Vodka, $"{continued} / {tequila}");
        // BaysideVI's program is VODKA's own: its folder's name or Solana's stamp tells it.
        var bayside = Ports.Inspect(Make("BaysideVI-v4.0.0-win64", "vodka.exe", "CHANGELOG.md"));
        string stampedBay = Make("bay", "vodka.exe");
        Ports.WriteStamp(stampedBay, "bayside", "v4.0.0");
        Check("families: BaysideVI, by its folder's name or its stamp, with its own version", bayside is { Kind: "BaysideVI", Version: "4.0.0" } && Ports.Inspect(stampedBay) is { Kind: "BaysideVI", Version: "4.0.0" } && bayside.Def.Vodka,
            $"{bayside} / {Ports.Inspect(stampedBay)}");
        string gone = Make("larp-gone", @"bin\larp.exe", "series-x.cmd", "launcher.cmd");
        Ports.WriteStamp(gone, "larpcity", "v1.3.1");
        Check("families: a folder of a port Solana no longer has is not taken for another one", Ports.Inspect(gone) == null && Ports.Inspect(Make("vodka-win64", "vodka.exe", "CHANGELOG.md")) == null
            && Ports.Inspect(Make("clancy", @"bin\clancy.exe", "Clancy Launcher.exe")) == null && File.Exists(Path.Combine(gone, @"bin\larp.exe")));

        Gpu rtx = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303), amd = Catalog.Describe("AMD Radeon RX 9070 XT", 16384), rx6 = Catalog.Describe("AMD Radeon RX 6700 XT", 12288),
            gtx = Catalog.Describe("NVIDIA GeForce GTX 1660 SUPER", 6144), arc = Catalog.Describe("Intel(R) Arc(TM) B580 Graphics", 12288);
        string Fits(Gpu g) => string.Join(" ", Ports.Defs.Select(d => Catalog.Fit(d, g)));
        Check("fit: what each card is told of the five", Fits(rtx) == "ok ok ok untested linux" && Fits(amd) == "experimental experimental no ok linux" && Fits(rx6) == "experimental experimental no experimental linux"
            && Fits(gtx) == "untested no no no linux" && Fits(arc) == "experimental no no no linux", $"{Fits(rtx)} | {Fits(amd)} | {Fits(rx6)} | {Fits(gtx)} | {Fits(arc)}");
        bool Takes(string id, string asset) => Catalog.AssetOf(Ports.DefById(id)).IsMatch(asset);
        Check("packages: each family's whole Windows archive, and nothing else of its releases",
            Takes("lmb", "LarpMoreBetter-0.8.1.zip") && Takes("lmb", "LarpMoreBetter-0.9.0-Moonshot.zip") && !Takes("lmb", "LarpMoreBetter-0.8.1-dropin-from-0.8.0.zip") && !Takes("lmb", "LarpMoreBetter-0.9.0-Moonshot.zip.sha256")
            && Takes("continued", "vodka-continued-win64.zip") && !Takes("continued", "vodka-continued-linux.zip") && Takes("tequila", "tequila-win64.zip") && !Takes("tequila", "Tequila-Setup.exe")
            && Takes("bayside", "BaysideVI-v4.0.0-win64.zip") && !Takes("bayside", "BaysideVI-v3.0.0-win64.zip") && !Takes("pengvin", "PengVIn-win64.zip"));

        // Clearing the caches empties "cache" and nothing else: the saves beside it stay.
        var cachePort = Ports.Inspect(Text(Make("lmb-cache", "larp-launcher.exe", @"bin\larp.exe", @"cache\shaders\a.bin", @"cache\pipelines\b.bin", @"cache\loose.bin", @"data\save.bin", @"cache-old\keep.bin"), "README.txt", "LMB LAUNCHER v0.9.0\n"))!;
        var cacheDirs = Ports.CacheDirs(cachePort);
        long cacheBefore = Ports.CacheBytes(cachePort);
        int cacheLeft = Ports.ClearCaches(cachePort);
        Check("caches: only the folder named cache is emptied, saves and other folders stay",
            cacheDirs.Count == 1 && cacheDirs[0].EndsWith(@"\cache") && cacheBefore == 3 && cacheLeft == 0 && Ports.CacheBytes(cachePort) == 0 && Directory.Exists(cacheDirs[0])
            && !Directory.EnumerateFileSystemEntries(cacheDirs[0]).Any() && File.Exists(Path.Combine(cachePort.Folder, @"data\save.bin")) && File.Exists(Path.Combine(cachePort.Folder, @"cache-old\keep.bin")),
            $"{cacheDirs.Count} dirs, {cacheBefore} bytes, {cacheLeft} left");
        Check("caches: a VODKA's own folder is read in its program's answer", Ports.ConfigLine("game_dir    : (not set)\ncache_dir   : C:\\Ports\\VODKA\\cache\ndata_dir    : C:\\Users\\x\\AppData\\Local\\larp\\data\n", "cache_dir") == @"C:\Ports\VODKA\cache"
            && Ports.ConfigLine("cache_dir : cache\n", "cache_dir") == null && Ports.CacheDirs(Ports.Inspect(old)!).Count == 0);
        Sources();
        Journal();
    }

    // Earlier versions: which releases can be installed, what the automatic update then leaves alone, which
    // version the port was before, and what an older version laid over a newer one takes out.
    static void Versions(string root)
    {
        var tequila = Ports.DefById("tequila") with { Repo = "owner/vodka" };
        var gpu = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303);
        string sha = "sha256:" + new string('a', 64);
        object Asset(string tag, string name, string? digest, string? url = null) =>
            new { name, size = 1000, digest, browser_download_url = url ?? $"https://github.com/owner/vodka/releases/download/{tag}/{name}" };
        object Release(string tag, bool draft, bool pre, params object[] assets) => new { tag_name = tag, draft, prerelease = pre, published_at = "2026-12-14T10:00:00Z", assets };
        var feed = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new[]
        {
            Release("v0.8.0-rc1", false, true, Asset("v0.8.0-rc1", "tequila-win64.zip", sha)),
            Release("v0.7.5", false, false, Asset("v0.7.5", "Tequila-Setup.exe", sha), Asset("v0.7.5", "tequila-win64.zip", sha)),
            Release("v0.7.4", true, false, Asset("v0.7.4", "tequila-win64.zip", sha)),
            Release("v0.7.3", false, false, Asset("v0.7.3", "tequila-win64.zip", null)),
            Release("v0.7.2", false, false, Asset("v0.7.2", "tequila-win64.zip", sha, "https://example.org/tequila-win64.zip")),
            Release("v0.7.1 beta", false, false, Asset("v0.7.1", "tequila-win64.zip", sha)),
        })).RootElement;
        var list = Catalog.ReadReleases(tequila, gpu, feed);
        Check("versions: releases are listed newest first, drafts and odd tags left out", string.Join(" ", list.Select(r => r.Tag)) == "v0.8.0-rc1 v0.7.5 v0.7.3 v0.7.2" && list[0].Prerelease && !list[1].Prerelease,
            string.Join(" ", list.Select(r => r.Tag)));
        Check("versions: a release's package is the port's zip, at its own release", list[1].Offer is { Tag: "v0.7.5", Id: "tequila", Size: 1000 } o && o.Url.EndsWith("/v0.7.5/tequila-win64.zip") && o.Digest.Length == 64, list[1].Offer?.Url ?? "none");
        Check("versions: a package without SHA-256, or kept elsewhere, cannot be installed", list[2].Offer == null && list[3].Offer == null);

        Check("versions: after an older version, the latest is held; after the latest or a newer one, nothing is",
            Catalog.HoldAfter("v0.7.3", "v0.7.5") == "v0.7.5" && Catalog.HoldAfter("v0.7.5", "v0.7.5") == "" && Catalog.HoldAfter("v0.8.0-rc1", "v0.7.5") == "" && Catalog.HoldAfter("v0.7.3", "") == ""
            && Catalog.HoldAfter("vodka-continued-1.1.0", "vodka-continued-1.1.1") == "vodka-continued-1.1.1");
        Check("versions: a tag and the version read in a folder are compared as one", Catalog.SameVersion("v0.7.3", "0.7.3") && Catalog.SameVersion("vodka-continued-1.1.1", "1.1.1") && !Catalog.SameVersion("v0.7.3", "0.7.5") && !Catalog.SameVersion("v0.7.3", ""));

        string backups = Path.Combine(root, "versions", "Backups");
        foreach (var name in new[] { "Tequila-0.7.1-20261214-120000", "Tequila-0.7.2-20261215-090000", "Tequila-0.7.3-20261215-154423", "Vodka Continued-1.1.0-20261215-200000", "notes" })
            Directory.CreateDirectory(Path.Combine(backups, name));
        Check("versions: the version before is the one the last change put aside", Catalog.PreviousVersion(backups, "Tequila", "0.7.5") == "0.7.3" && Catalog.PreviousVersion(backups, "Tequila", "0.7.3") == "0.7.2"
            && Catalog.PreviousVersion(backups, "BaysideVI", "4.0.0") == "" && Catalog.PreviousVersion(Path.Combine(root, "versions", "none"), "Tequila", "0.7.5") == "",
            Catalog.PreviousVersion(backups, "Tequila", "0.7.5"));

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

    // What Solana itself puts into a port's mods folder (the Discord card's plugin), and what its old multiplayer left.
    static void ModsFolder(PortInfo port, string root)
    {
        string mods = Ports.ModsDir(port);
        if (Directory.Exists(mods)) Directory.Delete(mods, recursive: true);  // what the tests before left there
        Directory.CreateDirectory(mods);
        foreach (var f in new[] { "SolanaOnline.asi.off", "SolanaOnline.ini", "LeonidaOnline.asi", "Solana.log", "ViceMenu.asi.off", "other.dll" }) File.WriteAllText(Path.Combine(mods, f), "x");
        PresenceMod.Sweep(port);
        Check("sweep: the mod of Solana's first versions leaves the port, and nothing else",
            string.Join(' ', Directory.GetFiles(mods).Select(Path.GetFileName).Order()) == "other.dll ViceMenu.asi.off", string.Join(' ', Directory.GetFiles(mods).Select(Path.GetFileName)));
        // SixM and FasterMP have the same files: only the copies Solana had fetched and put there go.
        string own = Directory.CreateDirectory(Path.Combine(AppSettings.AppFolder, "fastermp", "pkg", "p11.200", "mod")).FullName;
        File.WriteAllText(Path.Combine(own, "sixm.dll"), "fetched by Solana");
        File.WriteAllText(Path.Combine(own, "sixm_host.dll"), "host fetched by Solana");
        File.WriteAllText(Path.Combine(AppSettings.AppFolder, "coop-save.zip"), "x");
        string Named() => string.Join(' ', Directory.GetFiles(mods).Select(Path.GetFileName).Where(f => f!.Contains("sixm", StringComparison.OrdinalIgnoreCase) || f.Contains("FasterMP")).Order());
        File.WriteAllText(Path.Combine(mods, "sixm.dll"), "fetched by Solana");
        PresenceMod.Sweep(port);
        bool unmarked = Named() == "sixm.dll";
        File.WriteAllText(Path.Combine(mods, "sixm.dll"), "the player's own SixM");
        foreach (var (f, text) in new[] { ("sixm_host.dll.off", "host fetched by Solana"), ("FasterMP-LICENSE.txt", "GPL"), ("sixm.release", "p11.200") }) File.WriteAllText(Path.Combine(mods, f), text);
        PresenceMod.Sweep(port);
        bool kept = Named() == "sixm.dll";
        File.WriteAllText(Path.Combine(mods, "sixm.dll"), "fetched by Solana");
        File.WriteAllText(Path.Combine(mods, "sixm.release"), "p11.200");
        PresenceMod.Sweep(port);
        PresenceMod.SweepOwn();
        Check("sweep: the FasterMP Solana had put in a port leaves with its folder; a SixM the player installed stays",
            unmarked && kept && Named() == "" && !Directory.Exists(Path.Combine(AppSettings.AppFolder, "fastermp")) && !File.Exists(Path.Combine(AppSettings.AppFolder, "coop-save.zip")), $"{unmarked} {kept} [{Named()}]");
        PresenceMod.Set(port, true);
        bool put = File.Exists(Path.Combine(mods, "SolanaPresence.asi")) && File.Exists(Path.Combine(mods, "ViceHook.dll"));
        PresenceMod.Set(port, false);
        bool aside = File.Exists(Path.Combine(mods, "SolanaPresence.asi.off")) && File.Exists(Path.Combine(mods, "ViceHook.dll.off")) && !File.Exists(Path.Combine(mods, "ViceHook.dll"));
        File.Move(Path.Combine(mods, "ViceMenu.asi.off"), Path.Combine(mods, "ViceMenu.asi"));
        PresenceMod.Set(port, true);
        PresenceMod.Set(port, false);
        Check("discord card: its plugin comes with ViceHook, and ViceHook steps aside with it unless another .asi needs it",
            put && aside && File.Exists(Path.Combine(mods, "ViceHook.dll")) && !File.Exists(Path.Combine(mods, "ViceHook.dll.off")) && !File.Exists(Path.Combine(mods, "SolanaPresence.asi")), $"{put} {aside}");
        var lmb = new PortInfo(port.Folder, "LarpMoreBetter", "0.9.0", Path.Combine(port.Folder, "larp.exe"));
        string wide = Path.Combine(Ports.ModsDir(lmb), "SolanaWide.asi"), toml = Path.Combine(port.Folder, "lmb.toml");
        File.WriteAllText(toml, "[graphics.game]\nhud_placement = \"screen edges\"\nhud_scale = 1.0\n");
        PresenceMod.SetWide(lmb, true);
        bool laid = File.Exists(wide) && File.ReadAllText(toml) == "[graphics.game]\nhud_placement = \"centered\"\nhud_scale = 1.0\n";
        PresenceMod.SetWide(lmb, false);
        bool off = !File.Exists(wide) && File.Exists(wide + ".off");
        PresenceMod.SetWide(lmb, true);
        Check("ultrawide: LarpMoreBetter 0.9 gets its plugin and a centered HUD, and it steps aside when off",
            laid && off && File.Exists(wide) && !File.Exists(wide + ".off") && lmb.WideByMod && !port.WideByMod
            && !(lmb with { Core = Path.Combine(port.Folder, "bin", "larp.exe") }).WideByMod, $"{laid} {off}");
        File.Delete(toml);
        Check("session: a token is kept unreadable and comes back", Api.Unprotect(Api.Protect("abc123")) == "abc123" && !Api.Protect("abc123").Contains("abc123") && Api.Unprotect("not base64") == "");
        Directory.Delete(mods, recursive: true);
    }

    // A port of VODKA's family made of text files only: the real one's settings when given, else a small stand-in.
    static PortInfo FakePort(string root, string? real)
    {
        string port = Path.Combine(root, "port"), settings = @"data\7952987A\settings.ini";
        Directory.CreateDirectory(Path.Combine(port, Path.GetDirectoryName(settings)!));
        File.WriteAllText(Path.Combine(port, "vodka-continued.exe"), "not a program");
        if (real != null && File.Exists(Path.Combine(real, settings))) File.Copy(Path.Combine(real, settings), Path.Combine(port, settings));
        else File.WriteAllText(Path.Combine(port, settings), "[picture]\r\n\r\n; Upscaler. Which one.\r\n; Values: default, off, dlss, fsr. Takes effect at once. LARP_UPSCALER wins over it.\r\nupscaler = default ; kept\r\n\r\n; Gamma. The picture's gamma.\r\n; Values: default, 0 to 30. Takes effect at once.\r\ngamma = default\r\n\r\n[layer]\r\n; Cache folder. Where.\r\n; Values: default, a folder's path. Takes effect at the next start.\r\npipeline_cache_dir = default\r\n");
        var info = Ports.Inspect(port);
        Check("a bare vodka-continued.exe is a port, of no known version", info is { Kind: "Vodka Continued", Version: "" });
        Check("a real drive is searched for ports", !Ports.IsAlias(Path.GetPathRoot(Environment.SystemDirectory)!));
        return info!;
    }

    static void Settings(PortInfo port, string root)
    {
        bool playing = false;
        var config = new GameConfig(Path.Combine(port.Folder, "data"), Path.Combine(root, "store"), () => playing);
        var options = config.LoadOptions();
        string before = config.Read();
        int assignments = before.Split('\n').Count(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^[a-z_0-9]+\s*="));
        Check("every documented setting is offered", options.Count == assignments, $"{options.Count}/{assignments}");
        Check("each has a label and its current value among its values", options.All(o => o.Label.Length > 0 && o.Values.Contains(o.Value, StringComparer.OrdinalIgnoreCase)));

        var upscaler = options.First(o => o.Key == "upscaler");
        var gamma = options.First(o => o.Key == "gamma");
        string newUpscaler = upscaler.Values.First(v => !v.Equals(upscaler.Value, StringComparison.OrdinalIgnoreCase));
        config.SaveOptions(new[] {
            new OptionChange("upscaler", upscaler.Value, newUpscaler), new OptionChange("gamma", gamma.Value, "17") });
        var after = config.LoadOptions();
        Check("written values are read back", after.First(o => o.Key == "upscaler").Value == newUpscaler && after.First(o => o.Key == "gamma").Value == "17");
        var was = before.Split('\n');
        var now = config.Read().Split('\n');
        var changed = Enumerable.Range(0, Math.Min(was.Length, now.Length)).Where(i => was[i] != now[i]).ToList();
        Check("only the two changed lines differ, comments kept", was.Length == now.Length && changed.Count == 2 &&
            changed.All(i => now[i].StartsWith("upscaler") || now[i].StartsWith("gamma")) &&
            changed.All(i => was[i].Contains(';') == now[i].Contains(';')), $"{changed.Count} lines");
        Check("a copy of the file was kept first", Directory.GetFiles(Path.Combine(root, "store", "Backups"), "*.ini", SearchOption.AllDirectories).Length == 1);

        Check("a value outside the list is refused", Code(() => config.SaveOptions(new[] { new OptionChange("upscaler", newUpscaler, "magic") })) == "invalid_value");
        Check("a file changed meanwhile is not overwritten", Code(() => config.SaveOptions(new[] { new OptionChange("gamma", "3", "4") })) == "changed_on_disk");
        playing = true;
        Check("nothing is written while the game runs", Code(() => config.SaveOptions(new[] { new OptionChange("gamma", "17", "4") })) == "game_running");
        playing = false;
        config.SaveOptions(new[] { new OptionChange("pipeline_cache_dir", "default", @"D:\cache") });
        Check("a setting that takes any text takes a folder's path, and nothing that would break its line", config.Read().Contains(@"pipeline_cache_dir = D:\cache")
            && Code(() => config.SaveOptions(new[] { new OptionChange("pipeline_cache_dir", @"D:\cache", "x\r\ngamma = 1") })) == "invalid_value");
    }

    static void Launch(PortInfo port, string root)
    {
        string mods = Ports.ModsDir(port), pick = Path.Combine(root, "picked.asi");
        File.WriteAllText(pick, "a mod");
        Mods.Add(mods, new[] { pick });
        Mods.Toggle(mods, "picked.asi", false);
        bool aside = Mods.List(mods) is [{ Name: "picked.asi", On: false }] && File.Exists(Path.Combine(mods, "picked.asi.off"));
        Mods.Toggle(mods, "picked.asi", true);
        File.WriteAllText(Path.Combine(mods, "notes.txt"), "");
        Check("mods: added beside the program, put aside and given back, other files ignored",
            mods == Path.Combine(port.Folder, "mods") && aside && Mods.List(mods) is [{ Name: "picked.asi", On: true, Size: 5 }]);
        Check("mods: a name outside the folder or that is no mod is refused",
            Code(() => Mods.Toggle(mods, @"..\vodka-continued.exe", false)) == "bad_path" && Code(() => Mods.PathOf(mods, "notes.txt")) == "bad_path" && Code(() => Mods.Add(mods, new[] { Path.Combine(mods, "notes.txt") })) == "bad_path");

        Check("delete: a drive's root and a folder that holds the game are refused, a port's folder is not",
            Ports.RemovalBlocker(Path.GetPathRoot(root)!, Array.Empty<string>()) == "bad_path" && Ports.RemovalBlocker(port.Folder, new[] { Path.Combine(port.Folder, "game") }) == null);

        string bare = Directory.CreateDirectory(Path.Combine(root, "vodka")).FullName, game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
        File.WriteAllText(Path.Combine(bare, "vodka-continued.exe"), "not a program");
        File.WriteAllText(Path.Combine(bare, "CHANGELOG.md"), "# Changelog\n\n## 1.1.1 - notes\n");
        File.WriteAllText(Path.Combine(game, Ports.GameExe), "");
        var vodka = Ports.Inspect(bare)!;
        Check("its version is read in its changelog", vodka is { Kind: "Vodka Continued", Version: "1.1.1" });
        var bayside = vodka with { Kind = "BaysideVI", Version = "4.0.0" };
        var direct = Game.Plan(vodka, new PortPrefs { SeriesS = true, GameDir = game, StreamBudget = "3000", FgBackend = "streamline" });
        Check("a port of the family is started by its program, with their command line",
            direct.File == vodka.Core && direct.Arguments == $"run \"{game}\\{Ports.GameExe}\" --execute --console series-s --stream-budget 3000 -- -skipToIIS" &&
            direct.Env["LARP_GAME_DIR"] == game && !direct.Env.ContainsKey("LARP_FG_BACKEND"), direct.Arguments);
        File.WriteAllText(vodka.Core, "a program that names LARP_FG_BACKEND");
        Check("frame generation: NGX or Streamline is asked only of a program that reads the choice", Catalog.ReadsFgBackend(vodka)
            && Game.Plan(vodka, new PortPrefs { GameDir = game, FgBackend = "streamline" }).Env["LARP_FG_BACKEND"] == "streamline" && !Game.Plan(vodka, new PortPrefs { GameDir = game }).Env.ContainsKey("LARP_FG_BACKEND"));
        var wanted = new PortPrefs { GameDir = game, MfgUnlocker = true };
        bool without = !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_MFG_UNLOCKER");
        Directory.CreateDirectory(Path.Combine(bare, "mfg"));
        File.WriteAllText(Path.Combine(bare, @"mfg\MFGUnlocker.dll"), "");
        Check("delete: the folder the game is in stays", Ports.RemovalBlocker(root, new[] { game }) == "holds_game" && Ports.RemovalBlocker(game, Array.Empty<string>()) == "holds_game");
        Check("output size: a port is told the one chosen, not with the ultrawide switch, and nothing by default",
            Game.Plan(vodka, new PortPrefs { GameDir = game, Resolution = "2560x1440" }).Env["LARP_RESOLUTION"] == "2560x1440"
            && Game.Plan(vodka, new PortPrefs { GameDir = game, Resolution = "5120x1440", Ultrawide = true }).Env is var wide && wide["LARP_RESOLUTION"] == "5120x1440" && !wide.ContainsKey("LARP_ULTRAWIDE")
            && Game.Plan(bayside, new PortPrefs { GameDir = game, Resolution = "3440x1440", Ultrawide = true }).Env is var older && older["LARP_RESOLUTION"] == "3440x1440" && older["LARP_ULTRAWIDE"] == "1"
            && !Game.Plan(bayside, new PortPrefs { GameDir = game, Resolution = "5120x1440" }).Env.ContainsKey("LARP_RESOLUTION")
            && !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_RESOLUTION") && !Game.Plan(vodka, new PortPrefs { GameDir = game, Resolution = "1x1" }).Env.ContainsKey("LARP_RESOLUTION"));
        Check("without mods: the port is told so, and is never given a data folder of ours", Game.Plan(vodka, new PortPrefs { GameDir = game, Mods = false }).Env["LARP_NO_MODS"] == "1" && !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_NO_MODS") && !Game.Plan(vodka, wanted).Env.ContainsKey("LARP_DATA_DIR"));
        Check("the port fills a wide screen: asked for, or by itself on a screen wider than 16:9",
            Game.Plan(vodka, new PortPrefs { GameDir = game, Ultrawide = true }).Env["LARP_ULTRAWIDE"] == "1"
            && !Game.Plan(vodka, new PortPrefs { GameDir = game, Ultrawide = false }).Env.ContainsKey("LARP_ULTRAWIDE")
            && Game.WiderThan16By9(3440, 1440) && Game.WiderThan16By9(5120, 1440) && !Game.WiderThan16By9(2560, 1440) && !Game.WiderThan16By9(1920, 1200));
        Check("the port is given the unlocker's path only when the option is on and the file is there",
            without && Game.Plan(vodka, wanted).Env["LARP_MFG_UNLOCKER"] == Path.Combine(bare, @"mfg\MFGUnlocker.dll")
            && !Game.Plan(vodka, new PortPrefs { GameDir = game }).Env.ContainsKey("LARP_MFG_UNLOCKER"));
        // Intel's frame generation is asked at start by two variables, and only once its files are beside the program.
        var xessWanted = new PortPrefs { GameDir = game, XessFg = true };
        bool xessWithout = !Game.Plan(vodka, xessWanted).Env.ContainsKey("LARP_XESS_FG");
        foreach (var f in Catalog.Xess.Files) { Directory.CreateDirectory(Catalog.ExtraDir(vodka, Catalog.Xess)); File.WriteAllText(Path.Combine(Catalog.ExtraDir(vodka, Catalog.Xess), f.Name), "x"); }
        Check("XeSS frame generation is asked at start once its files are there, and only when wanted",
            xessWithout && Game.Plan(vodka, xessWanted).Env is var xe && xe["LARP_XESS_FG"] == "2" && xe["LARP_FG_HUDLESS"] == "1"
            && !Game.Plan(vodka, new PortPrefs { GameDir = game }).Env.ContainsKey("LARP_XESS_FG"));
        Check("XeSS frame generation and the DLSS unlocker are not asked together", Game.Plan(vodka, new PortPrefs { GameDir = game, XessFg = true, MfgUnlocker = true }).Env is var one
            && one.ContainsKey("LARP_XESS_FG") && !one.ContainsKey("LARP_MFG_UNLOCKER"));
        File.Delete(Path.Combine(bare, @"mfg\MFGUnlocker.dll"));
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
        var gpu = Catalog.Describe("NVIDIA GeForce RTX 5070 Ti", 16303) with { Driver = "32.0.15.7283" };
        var vodka = Ports.Inspect(Make("vodka", "vodka-continued.exe", @"shader-replace\a.bin"))!;
        var prefs = new PortPrefs { GameDir = @"C:\game" };
        var plan = Shaders.Plan(vodka, prefs);
        // This PC's own cache counts for a port that names none (as a real one would): "ready" then.
        bool never = Shaders.State(vodka, prefs, gpu) == (Shaders.HasCache(vodka) ? "ready" : "never");
        string proData = Path.Combine(root, "health", "pro-data"), proTitle = Path.Combine(proData, "7952987A");
        Directory.CreateDirectory(proTitle);
        string proIni = Path.Combine(proTitle, "settings.ini");
        File.WriteAllText(proIni, "; Upscaler.\r\nupscaler = default\r\n" + string.Concat(GameConfig.ProDetail.Keys.Append("reflex").Append("ray_reconstruction").Select(k => $"; {k}.\r\n{k} = default\r\n")));
        var pro = new GameConfig(proData, Path.Combine(root, "health", "pro-store"), () => false);
        bool before = pro.IsPs5Pro();
        pro.SetPs5Pro(true, nvidia: true);
        string on = File.ReadAllText(proIni);
        bool isPro = pro.IsPs5Pro();
        pro.SetPs5Pro(false, nvidia: true);
        string off = File.ReadAllText(proIni);
        Check("PS5 Pro: the port's detail values are written and read back as Pro; leaving it puts them back to default (Reflex on with DLSS)",
            !before && isPro && GameConfig.GetValue(on, "bvh_quality") == "ultra" && GameConfig.GetValue(on, "reflex") == "boost" && GameConfig.GetValue(on, "ray_reconstruction") == "on"
            && on.Contains("; bvh_quality.") && !pro.IsPs5Pro() && GameConfig.GetValue(off, "bvh_quality") == "default" && GameConfig.GetValue(off, "reflex") == "on"
            && GameConfig.GetValue(off, "upscaler") == "default", $"{GameConfig.ProDetail.Count} values");
        prefs.ShadersFor = Shaders.Stamp(vodka, gpu, prefs);
        Check("shaders: the port is asked for its full preparation, and 'ready' holds for this program and this driver only",
            Shaders.Can(vodka) && plan.Arguments == @"prepare-shaders ""C:\game"" --pipelines" && plan.Env["LARP_GAME_DIR"] == @"C:\game" && plan.Env["NO_COLOR"] == "1"
            && plan.Env["LARP_SHADER_REPLACE"].EndsWith("shader-replace") && !plan.Window && never && Shaders.State(vodka, prefs, gpu) == "ready"
            && Shaders.State(vodka, prefs, gpu with { Driver = "32.0.15.9000" }) == "stale", plan.Arguments);
        var sPrefs = new PortPrefs { GameDir = @"C:\game", SeriesS = true };
        sPrefs.ShadersFor = Shaders.Stamp(vodka, gpu, new PortPrefs { GameDir = @"C:\game" });
        var tequila = vodka with { Kind = "Tequila" };
        Check("shaders: Vodka Continued prepares for Series S when played in Series S, and a switch of console makes them again; Tequila, which takes no console there, is not told",
            Shaders.Plan(vodka, sPrefs).Arguments.EndsWith("--pipelines --console series-s") && Shaders.State(vodka, sPrefs, gpu) == "stale"
            && Shaders.Plan(tequila, sPrefs).Arguments.EndsWith("--pipelines") && Shaders.Plan(vodka, prefs).Arguments.EndsWith("--pipelines"), Shaders.Plan(vodka, sPrefs).Arguments);
        var lmb = vodka with { Kind = "LarpMoreBetter" };
        Check("shaders: LarpMoreBetter keeps it to its launcher", !Shaders.Can(lmb) && Shaders.State(lmb, prefs, gpu) == "none");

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
        Activity.Request("select", new System.Text.Json.Nodes.JsonObject { ["rid"] = 4, ["address"] = "203.0.113.5:7777", ["token"] = "abc123",
            ["nested"] = new System.Text.Json.Nodes.JsonObject { ["Password"] = "p", ["folder"] = @"C:\Users\Julien\Ports\VODKA" } });
        string last = Activity.Last ?? "";
        Check("activity: a reading is not noted, an account request is its name alone, secrets, addresses and the Windows name are cut",
            bare && last.StartsWith("select ") && last.Contains("x.x.x.x:7777") && !last.Contains("abc123") && !last.Contains("Password") && !last.Contains("Julien") && last.Contains(@"Users\\~\\Ports")
            && Activity.Clean(@"D:\Users\Marie Curie\x and 10.0.0.1, v0.7.7, 2026.12.18.7") == @"D:\Users\~\x and x.x.x.x, v0.7.7, 2026.12.18.7", last);
    }

    // Where the families publish: GitHub, or a forge that gives no SHA-256 with a file.
    static void Sources()
    {
        var continued = Catalog.SourceOf(Ports.DefById("continued"));
        Check("sources: Vodka Continued on its forge, the others on GitHub, PengVIn's page on Radicle",
            !continued.GitHub && continued.Api(true) == "https://git.gtahub.st/api/v1/repos/ClemEsBot1/vodka-continued/releases/latest" && continued.Api(false) == "https://git.gtahub.st/api/v1/repos/ClemEsBot1/vodka-continued/releases?limit=12"
            && Catalog.SourceOf(Ports.DefById("lmb")).GitHub && Catalog.Page(Ports.DefById("tequila")) == "https://github.com/recompdev/tequila/releases"
            && Catalog.Page(Ports.DefById("continued")) == "https://git.gtahub.st/ClemEsBot1/vodka-continued/releases" && Catalog.Page(Ports.DefById("pengvin")).StartsWith("https://radicle.network/"),
            $"{continued.Api(true)} | {Catalog.Page(Ports.DefById("continued"))}");
        var sums = Catalog.ReadSums("646510D49837CAD8B7EFC6ADB5B48A7E1ABCAD36DA95A07BEE05CDE66E6DD7A8  vodka-continued-win64.zip\r\n8E0461E4868939D031B71E47AA9490D1A5B1C22535F41941280DB9664EA2DA96  larp.exe (Windows NVIDIA)\nnot a line\n"
            + new string('a', 64) + " *vodka-continued-linux.tar.gz\n");
        Check("sources: a release's SHA-256 list is read, both of sha256sum's forms", sums.Count == 3 && sums["vodka-continued-win64.zip"].StartsWith("646510D4") && sums["vodka-continued-linux.tar.gz"] == new string('a', 64));
        // A forge's release as its API gives it: no digest on a file, a list beside them.
        const string tag = "vodka-continued-1.1.1", home = "https://git.gtahub.st/ClemEsBot1/vodka-continued/releases/download/" + tag + "/";
        object File(string name, string? url = null) => new { name, size = 1000, browser_download_url = url ?? home + name };
        var release = JsonSerializer.SerializeToElement(new { tag_name = tag, assets = new[] { File("SHA256SUMS.txt"), File("vodka-continued-win64.zip"), File("unlisted.zip"), File("elsewhere.zip", "https://example.org/x.zip") } });
        var files = release.GetProperty("assets").EnumerateArray().ToArray();
        string list = new string('b', 64) + "  vodka-continued-win64.zip\n" + new string('c', 64) + "  elsewhere.zip\n";
        Check("sources: a forge's file takes its SHA-256 from the release's list, and is refused when the list does not name it or it lives elsewhere",
            Catalog.Asset(continued, tag, files[1], release, _ => list) is { } full && full.digest == new string('b', 64) && full.url == home + "vodka-continued-win64.zip"
            && Catalog.Asset(continued, tag, files[2], release, _ => list) == null && Catalog.Asset(continued, tag, files[3], release, _ => list) == null
            && Catalog.Asset(continued, tag, files[1], release, _ => throw new IOException("away")) == null);
        var alone = JsonSerializer.SerializeToElement(new { tag_name = tag, assets = new[] { File("vodka-continued-win64.zip") } });
        Check("sources: a forge release with no list of SHA-256 is refused", Catalog.Asset(continued, tag, alone.GetProperty("assets")[0], alone, _ => throw new IOException("never asked")) == null);
    }

    // Opt-in (SOLANA_TEST_NET=1): the real catalog, then each offer this card supports is downloaded, verified and
    // installed in the throw-away folder. Nothing downloaded is executed.
    static void Network(string root)
    {
        var (offers, failed) = Catalog.Offers(Catalog.DetectGpu());
        Check("net: the catalog lists every family", Ports.Defs.All(d => d.Repo.Length == 0 || offers.Any(o => o.Id == d.Id)) && failed.Count == 0,
            string.Join(", ", offers.Select(o => $"{o.Name} {o.Tag} {o.Size >> 20} MB")) + (failed.Count > 0 ? " | failed: " + string.Join(", ", failed) : ""));
        var bare = Ports.Inspect(Path.Combine(root, "vodka"))!;
        foreach (var extra in new[] { Catalog.Mfg, Catalog.Xess })
        {
            Catalog.InstallExtra(bare, extra, _ => { }, _ => { });
            Check($"net: {extra.Label} is downloaded and every file matches its pinned SHA-256", Catalog.ExtraInstalled(bare, extra),
                string.Join(", ", Directory.GetFiles(Catalog.ExtraDir(bare, extra)).Select(Path.GetFileName)));
        }
        // Every family, whatever this PC's card: what is checked is that the package installs and is recognised.
        // SOLANA_TEST_NET_ONLY=lmb,tequila: only these are downloaded again.
        string[]? only = Environment.GetEnvironmentVariable("SOLANA_TEST_NET_ONLY")?.Split(',');
        foreach (var offer in offers.Where(o => only == null || only.Contains(o.Id)))
        {
            int last = -1;
            string folder = Catalog.Install(offer, Path.Combine(root, "net"), p => last = p);
            var port = Ports.Inspect(folder);
            Check($"net: {offer.Name} {offer.Tag} is downloaded, verified, installed and recognised",
                port != null && port.Kind.Equals(offer.Name, StringComparison.OrdinalIgnoreCase) && offer.Tag.Contains(port.Version.TrimStart('v')) && last == 100,
                $"{port?.Kind} {port?.Version} core {Path.GetFileName(port?.Core)} progress {last}");
            if (port == null) continue;
            var plan = Game.Plan(port, new PortPrefs { GameDir = @"C:\game" });
            Check($"net: {offer.Name} has a way to start", File.Exists(plan.File), plan.Display);
            // The same package laid over the port, as an update does: the user's own files stay, the rest is put back.
            File.WriteAllText(Path.Combine(folder, "settings.ini"), "mine");
            File.Delete(port.Core);
            Catalog.UpdateOver(port, offer, Path.Combine(root, "net-backups"), _ => { });
            Check($"net: {offer.Name} is updated over itself, the user's settings kept", File.Exists(port.Core) && File.ReadAllText(Path.Combine(folder, "settings.ini")) == "mine" && Ports.Inspect(folder)?.Version == port.Version);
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
        File.WriteAllText(Path.Combine(port, "tequila.exe"), "old");
        File.WriteAllText(Path.Combine(port, "mine.txt"), "mine");
        string update = Path.Combine(root, "vodka.zip");
        using (var archive = ZipFile.Open(update, ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("tequila.exe", "new"), ("scripts/get-runtimes.ps1", "script") })
                using (var w = new StreamWriter(archive.CreateEntry(name).Open())) w.Write(text);
        // UpdateOver downloads: its file part is checked here through the same steps, on the local archive.
        string stage = Path.Combine(root, "v-stage");
        Catalog.Extract(update, stage);
        Check("a package unpacks as a port", Ports.Inspect(stage) is { Kind: "Tequila" } && File.Exists(Path.Combine(stage, @"scripts\get-runtimes.ps1")));

        // The script's own parameters, as VODKA 0.5.5 declares them, in a folder whose name needs quoting.
        string spaced = Path.Combine(root, "it's v");
        Directory.CreateDirectory(Path.Combine(spaced, "scripts"));
        File.WriteAllText(Path.Combine(spaced, "tequila.exe"), "x");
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
        Check("the runtime download is offered only while a runtime is missing", before && !Catalog.RuntimesMissing(vodka) && !Catalog.RuntimesMissing(Ports.Inspect(stage)! with { Core = Path.Combine(port, "tequila.exe") }));
        Check("a failing script is reported with its exit code", Code(() => Catalog.GetRuntimes(vodka, "Streamline", _ => { })) == "runtimes");

        // Reflex 2 Frame Warp: only a VODKA whose script names the component (0.7.5), only on a GeForce RTX.
        Gpu rtx = Catalog.Describe("NVIDIA GeForce RTX 4070", 12288), radeon = Catalog.Describe("AMD Radeon RX 9070 XT", 16384);
        bool older = Catalog.ReadsFrameWarp(vodka, rtx);
        File.WriteAllText(Path.Combine(spaced, @"scripts\get-runtimes.ps1"),
            "param([ValidateSet('D3D12','DLSS','DLSSLATEWARP')][string[]]$Components)\nSet-Content (Join-Path $PSScriptRoot 'got.txt') ($Components -join '+')\n");
        Check("Frame Warp is offered to a VODKA whose script knows it, on an RTX, and to nothing else",
            !older && Catalog.ReadsFrameWarp(vodka, rtx) && !Catalog.ReadsFrameWarp(vodka, radeon) && !Catalog.ReadsFrameWarp(vodka with { Kind = "LarpMoreBetter" }, rtx)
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
            !unnamed && signedOnly && Catalog.ReadsNr(vodka, rtx) && !Catalog.ReadsNr(vodka, radeon) && !Catalog.ReadsNr(vodka with { Kind = "LarpMoreBetter" }, rtx50)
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
        // Up to 0.8.6 a multiplayer game put the other saves aside, in saves-session\: they take their slots back.
        string keptFolder = Path.Combine(title, Saves.List(title).First(s => s.Active).Id), slot2 = "SARC0042~" + name.Split('~')[1];
        int known = Saves.List(title).Count;
        Saves.CopyTree(keptFolder, Path.Combine(title, "saves-session", slot2));
        Saves.CopyTree(keptFolder, Path.Combine(Path.GetDirectoryName(keptFolder)!, slot2));  // the game wrote that slot meanwhile
        Check("saves put aside by an older Solana come back; what the game wrote in their slot goes aside",
            Saves.Rejoin(title) == 1 && Saves.List(title) is var after && after.Count(s => s.Active) == 2 && after.Count == known + 2 && !Directory.Exists(Path.Combine(title, "saves-session")) && Saves.Rejoin(title) == 0);
        Check("an id outside the saves is refused", Code(() => Saves.Disable(title, @"..\..\x\SARC0001~ab")) == "bad_path");
    }
}
