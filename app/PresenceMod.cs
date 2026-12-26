using System.Reflection;
using System.Text.RegularExpressions;

namespace Solana;

// What Solana puts into a port's mods folder: the plugin that tells the Discord card which hero is played, and the one
// that spreads LarpMoreBetter's interface over a wide screen.
static class PresenceMod
{
    const string Off = ".off";  // ".off": not loaded, as on the Mods page
    // Solana had a multiplayer until 0.8.6: its own mod first, then FasterMP. What it left in a port goes.
    static readonly string[] OldFiles = { "SolanaOnline.asi", "SolanaOnline.asi.off", "SolanaOnline.ini", "SolanaOnline.net", "SolanaOnline.peer", "Solana.log", "SolanaSession.log",
        "LeonidaOnline.asi", "LeonidaOnline.asi.off", "LeonidaOnline.ini", "LeonidaOnline.net", "LeonidaOnline.peer", "LeonidaOnline.log" };
    static string FasterMp => Path.Combine(AppSettings.AppFolder, "fastermp");

    public static void Sweep(PortInfo port)
    {
        string mods = Ports.ModsDir(port), mark = Path.Combine(mods, "sixm.release");
        if (!Directory.Exists(mods)) return;
        foreach (var f in OldFiles) File.Delete(Path.Combine(mods, f));
        if (!File.Exists(mark)) return;
        // SixM's files have the same names: only those that are byte for byte a copy Solana had fetched are taken out.
        var copies = !Directory.Exists(FasterMp) ? new() : new[] { "sixm.dll", "sixm_host.dll" }
            .SelectMany(f => Directory.EnumerateFiles(FasterMp, f, SearchOption.AllDirectories)).Select(Files.Hash).ToHashSet();
        foreach (var f in new[] { "sixm.dll", "sixm.dll.off", "sixm_host.dll", "sixm_host.dll.off" }.Select(f => Path.Combine(mods, f)))
            if (File.Exists(f) && copies.Contains(Files.Hash(f))) File.Delete(f);
        File.Delete(Path.Combine(mods, "FasterMP-LICENSE.txt"));
        File.Delete(mark);
    }

    // The same in Solana's own folder, once the ports have been swept: FasterMP's copies and server, the reference save.
    public static void SweepOwn()
    {
        foreach (var f in new[] { "coop-save.zip", "cloudflared.exe" }) File.Delete(Path.Combine(AppSettings.AppFolder, f));
        foreach (var d in new[] { FasterMp, Path.Combine(AppSettings.AppFolder, "coop-data") }) if (Directory.Exists(d)) Directory.Delete(d, true);
    }

    // SolanaPresence.asi with the ViceHook.dll it needs: put in before a game while the card is on, stepped aside
    // otherwise. ViceHook.dll only serves the .asi files beside it: with none left to load it steps aside too.
    public static void Set(PortInfo port, bool on)
    {
        string mods = Ports.ModsDir(port), asi = Path.Combine(mods, "SolanaPresence.asi"), hook = Path.Combine(mods, "ViceHook.dll");
        if (!on)
        {
            SwitchOff(asi);
            if (Directory.Exists(mods) && !Directory.EnumerateFiles(mods, "*.asi").Any(f => Path.GetFileName(f) != "SolanaWide.asi")) SwitchOff(hook);
            return;
        }
        Put(hook);
        Put(asi);
    }

    // SolanaWide.asi, for LarpMoreBetter 0.9. Its "screen edges" would move the radar a second time: back to "centered".
    public static void SetWide(PortInfo port, bool on)
    {
        string asi = Path.Combine(Ports.ModsDir(port), "SolanaWide.asi"), toml = Path.Combine(port.Folder, "lmb.toml");
        if (!on) { SwitchOff(asi); return; }
        if (File.Exists(toml))
        {
            string text = File.ReadAllText(toml), centered = Regex.Replace(text, @"(?m)^(\s*hud_placement\s*=\s*)""screen edges""", "$1\"centered\"");
            if (centered != text) File.WriteAllText(toml, centered);
        }
        Put(asi);
    }

    static void Put(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("mods/" + Path.GetFileName(file)) ?? throw new AppError("missing_file", Path.GetFileName(file)))
        using (var dst = File.Create(file))
            src.CopyTo(dst);
        File.Delete(file + Off);
    }

    static void SwitchOff(string file)
    {
        if (File.Exists(file)) File.Move(file, file + Off, overwrite: true);
    }
}
