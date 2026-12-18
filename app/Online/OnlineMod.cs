using System.Reflection;
using System.Text;

namespace Solana;

// A server kept in the favourites or in the history.
sealed class SavedServer
{
    public string Address { get; set; } = "";
    public int Port { get; set; } = 27350;
    public string Name { get; set; } = "";
    public DateTime Last { get; set; }
    public bool Is(string address, int port) => Port == port && Address.Equals(address, StringComparison.OrdinalIgnoreCase);
}

// What the player chose for multiplayer.
sealed class OnlineSettings
{
    public string Name { get; set; } = Environment.UserName;  // used when not signed in
    public string Engine { get; set; } = "fastermp";   // what a game is hosted on: FasterMP (FasterMp.cs), or "solana", Solana's first mod
    public bool Host { get; set; } = true;
    public string Address { get; set; } = "";
    public int Port { get; set; } = 27350;             // the port hosted on
    public int JoinPort { get; set; } = 27350;         // the port of the host joined
    public string Character { get; set; } = "0";       // what the partner sees for you; 0: Jason hosts, Lucia joins
    public string Color { get; set; } = "0xFFFFFFFF";   // your name's colour on the partner's screen
    public bool ViceMenu { get; set; }
    public bool GuestCheats { get; set; }              // when hosting: the partner may open ViceMenu
    public string Visibility { get; set; } = "friends"; // who sees a hosted game in Solana: friends, public, private
    public bool ShareSession { get; set; }             // "Help improve multiplayer": the session logs go to Solana's server (SessionLog)
    public List<SavedServer> Favorites { get; set; } = new();
    public List<SavedServer> History { get; set; } = new();
}

// The multiplayer mod: its files travel inside the exe and are put into the port's mods folder for a multiplayer
// game. ViceHook.dll and ViceMenu.asi are also used by other mods: Solana writes them, and never deletes them.
static class OnlineMod
{
    public static readonly string[] ModFiles = { "ViceHook.dll", "SolanaOnline.asi", "ViceMenu.asi" };
    const string Plugin = "SolanaOnline.asi", Ini = "SolanaOnline.ini", Off = ".off";  // ".off": not loaded, as on the Mods page
    // Written by the plugin: its game's public address and whether the partner is there. Written for a hosting
    // plugin: the public address of who asks to join (plugin\rendezvous.h).
    const string Net = "SolanaOnline.net", Peer = "SolanaOnline.peer";
    // The mod's first name, up to Solana 0.1.8: left in a port, it would be loaded beside SolanaOnline.asi.
    static readonly string[] OldFiles = { "LeonidaOnline.asi", "LeonidaOnline.asi.off", "LeonidaOnline.ini", "LeonidaOnline.net", "LeonidaOnline.peer" };

    // What the plugin writes as it plays: the first thing to read when a multiplayer game fails.
    public static string LogFile(PortInfo port) => Path.Combine(Ports.ModsDir(port), "Solana.log");

    static void DropOld(string mods)
    {
        foreach (var f in OldFiles) File.Delete(Path.Combine(mods, f));
    }

    public static (string address, bool partner) ReadNet(PortInfo port) => ParseNet(ReadShared(Path.Combine(Ports.ModsDir(port), Net)));

    public static (string address, bool partner) ParseNet(string text)
    {
        string Value(string key) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(key + "="))?[(key.Length + 1)..] ?? "";
        string address = Value("public");
        return (System.Text.RegularExpressions.Regex.IsMatch(address, @"\A\d{1,3}(\.\d{1,3}){3}:\d{1,5}\z") ? address : "", Value("partner") == "1");
    }

    // The plugin may be writing the file at this very moment: then nothing is read, and the next look tells.
    static string ReadShared(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // Empty: nobody asks any more.
    public static void WritePeer(PortInfo port, string endpoint)
    {
        string file = Path.Combine(Ports.ModsDir(port), Peer);
        try
        {
            if (endpoint.Length == 0) File.Delete(file);
            else if (ReadShared(file).Trim() != endpoint) File.WriteAllText(file, endpoint + "\n", Encoding.ASCII);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static bool Installed(PortInfo port) => File.Exists(Path.Combine(Ports.ModsDir(port), Plugin));

    public static void Install(PortInfo port, OnlineSettings s, string name, string language)
    {
        string mods = Directory.CreateDirectory(Ports.ModsDir(port)).FullName;
        var asm = Assembly.GetExecutingAssembly();
        foreach (var f in ModFiles)
        {
            string target = Path.Combine(mods, f);
            if (f == "ViceMenu.asi" && !s.ViceMenu) { SwitchOff(target); continue; }
            using (var src = asm.GetManifestResourceStream("mods/" + f) ?? throw new AppError("missing_file", f))
            using (var dst = File.Create(target))
                src.CopyTo(dst);
            File.Delete(target + Off);
        }
        foreach (var f in new[] { Net, Peer }) File.Delete(Path.Combine(mods, f));  // the last game's
        DropOld(mods);
        WriteIni(port, s, name, language);
    }

    // SolanaPresence.asi, which tells the Discord card the hero played, with the ViceHook.dll it needs: put in
    // before each game while the card is on, stepped aside when it is off.
    public static void PresenceMod(PortInfo port, bool on)
    {
        string mods = Ports.ModsDir(port), asi = Path.Combine(mods, "SolanaPresence.asi");
        if (!on) { SwitchOff(asi); return; }
        Directory.CreateDirectory(mods);
        var asm = Assembly.GetExecutingAssembly();
        foreach (var f in new[] { "ViceHook.dll", "SolanaPresence.asi" })
        {
            using (var src = asm.GetManifestResourceStream("mods/" + f) ?? throw new AppError("missing_file", f))
            using (var dst = File.Create(Path.Combine(mods, f)))
                src.CopyTo(dst);
        }
        File.Delete(asi + Off);
    }

    // A solo game: only the multiplayer plugin steps aside, what it shares with other mods stays.
    public static void Rest(PortInfo port)
    {
        SwitchOff(Path.Combine(Ports.ModsDir(port), Plugin));
        if (Directory.Exists(Ports.ModsDir(port))) DropOld(Ports.ModsDir(port));
    }

    static void SwitchOff(string file)
    {
        if (File.Exists(file)) File.Move(file, file + Off, overwrite: true);
    }

    public static string IniText(OnlineSettings s, string name, string language)
    {
        var ini = new StringBuilder();
        ini.AppendLine("; Written by Solana: change these settings in the app.");
        ini.AppendLine("[leonida]");
        ini.AppendLine("name=" + name.Replace("\r", "").Replace("\n", ""));
        ini.AppendLine("mode=" + (s.Host ? "host" : "join"));
        ini.AppendLine("address=" + s.Address.Trim());
        ini.AppendLine("port=" + (s.Host ? s.Port : s.JoinPort));
        ini.AppendLine("character=" + s.Character);
        ini.AppendLine("color=" + s.Color);
        ini.AppendLine("language=" + language);
        ini.AppendLine("guest_cheats=" + (s.GuestCheats ? 1 : 0));
        return ini.ToString();
    }

    // GetPrivateProfileString reads UTF-16 with a BOM: accented names get through.
    public static void WriteIni(PortInfo port, OnlineSettings s, string name, string language) =>
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Ports.ModsDir(port)).FullName, Ini), IniText(s, name, language), Encoding.Unicode);

    public static void Uninstall(PortInfo port)
    {
        foreach (var f in new[] { Plugin, Plugin + Off, Ini, Net, Peer }.Concat(OldFiles)) File.Delete(Path.Combine(Ports.ModsDir(port), f));
    }
}
