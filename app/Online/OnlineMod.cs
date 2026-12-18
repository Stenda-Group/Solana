using System.Reflection;

namespace Solana;

// What the player chose for multiplayer.
sealed class OnlineSettings
{
    public string Name { get; set; } = Environment.UserName;  // used when not signed in
    public bool Host { get; set; } = true;
    public string Address { get; set; } = "";            // the last game joined: an address or an invite code
    public string Visibility { get; set; } = "friends";  // who sees a hosted game in Solana: friends, public, private
}

// What Solana itself puts into a port's mods folder (FasterMP's files are FasterMp.cs's).
static class OnlineMod
{
    const string Off = ".off";  // ".off": not loaded, as on the Mods page
    // Solana's own two-player mod, up to 0.7.1, and its first name: left in a port, the plugin would be loaded
    // beside FasterMP. ViceHook.dll and ViceMenu.asi, which it brought along, are other people's mods: they stay.
    static readonly string[] OldFiles = { "SolanaOnline.asi", "SolanaOnline.asi.off", "SolanaOnline.ini", "SolanaOnline.net", "SolanaOnline.peer", "Solana.log", "SolanaSession.log",
        "LeonidaOnline.asi", "LeonidaOnline.asi.off", "LeonidaOnline.ini", "LeonidaOnline.net", "LeonidaOnline.peer", "LeonidaOnline.log" };

    public static void Sweep(PortInfo port)
    {
        File.Delete(Path.Combine(AppSettings.AppFolder, "cloudflared.exe"));  // its relay's tunnel, fetched from Cloudflare
        string mods = Ports.ModsDir(port);
        if (!Directory.Exists(mods)) return;
        foreach (var f in OldFiles) File.Delete(Path.Combine(mods, f));
    }

    // SolanaPresence.asi, which tells the Discord card the hero played, with the ViceHook.dll it needs: put in
    // before a solo game while the card is on, stepped aside otherwise. ViceHook.dll only serves the .asi files
    // beside it: with none left to load it steps aside too, and a game on FasterMP is not hooked twice for nothing.
    public static void PresenceMod(PortInfo port, bool on)
    {
        string mods = Ports.ModsDir(port), asi = Path.Combine(mods, "SolanaPresence.asi"), hook = Path.Combine(mods, "ViceHook.dll");
        if (!on)
        {
            SwitchOff(asi);
            if (Directory.Exists(mods) && !Directory.EnumerateFiles(mods, "*.asi").Any()) SwitchOff(hook);
            return;
        }
        Directory.CreateDirectory(mods);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var f in new[] { hook, asi })
        {
            using (var src = asm.GetManifestResourceStream("mods/" + Path.GetFileName(f)) ?? throw new AppError("missing_file", Path.GetFileName(f)))
            using (var dst = File.Create(f))
                src.CopyTo(dst);
            File.Delete(f + Off);
        }
    }

    static void SwitchOff(string file)
    {
        if (File.Exists(file)) File.Move(file, file + Off, overwrite: true);
    }
}
