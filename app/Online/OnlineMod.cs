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
    public bool Host { get; set; } = true;
    public string Address { get; set; } = "";
    public int Port { get; set; } = 27350;             // the port hosted on
    public int JoinPort { get; set; } = 27350;         // the port of the host joined
    public string Character { get; set; } = "0";       // what the partner sees for you; 0: Jason hosts, Lucia joins
    public string Color { get; set; } = "0xFFFFFFFF";   // your name's colour on the partner's screen
    public bool ViceMenu { get; set; }
    public bool GuestCheats { get; set; }              // when hosting: the partner may open ViceMenu
    public string Visibility { get; set; } = "friends"; // who sees a hosted game in Solana: friends, public, private
    public string Save { get; set; } = "";             // the save a multiplayer game starts on, "profile|id"; empty: the game picks
    public List<SavedServer> Favorites { get; set; } = new();
    public List<SavedServer> History { get; set; } = new();
}

// The multiplayer mod: its files travel inside the exe and are put into the port's mods folder for a multiplayer
// game. ViceHook.dll and ViceMenu.asi are also used by other mods: Solana writes them, and never deletes them.
// shortcut: the mod's files still carry its first name (LeonidaOnline.asi, LeonidaOnline.ini), rename them with
// the plugin's next build.
static class OnlineMod
{
    public static readonly string[] ModFiles = { "ViceHook.dll", "LeonidaOnline.asi", "ViceMenu.asi" };
    const string Plugin = "LeonidaOnline.asi", Ini = "LeonidaOnline.ini", Off = ".off";  // ".off": not loaded, as on the Mods page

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
        WriteIni(port, s, name, language);
    }

    // A solo game: only the multiplayer plugin steps aside, what it shares with other mods stays.
    public static void Rest(PortInfo port) => SwitchOff(Path.Combine(Ports.ModsDir(port), Plugin));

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
        foreach (var f in new[] { Plugin, Plugin + Off, Ini }) File.Delete(Path.Combine(Ports.ModsDir(port), f));
    }
}
