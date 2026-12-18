using System.Text.Json;

namespace Solana;

// An error the page shows in the user's language: a code it knows, and a detail (a path, a key) to put in it.
sealed class AppError(string code, string detail = "") : Exception(code + (detail.Length > 0 ? ": " + detail : ""))
{
    public string Code { get; } = code;
    public string Detail { get; } = detail;
}

// What the launcher remembers for one port.
sealed class PortPrefs
{
    // The same preferences on another data profile, for one game: nothing is remembered.
    public PortPrefs On(string profile)
    {
        var copy = (PortPrefs)MemberwiseClone();
        copy.Profile = profile;
        return copy;
    }

    // For one game as a guest: on the data folder that holds the save the host lent (Game.CoopDir). Never remembered.
    [System.Text.Json.Serialization.JsonIgnore] public bool Coop { get; set; }
    public PortPrefs OnCoop()
    {
        var copy = (PortPrefs)MemberwiseClone();
        copy.Coop = true;
        return copy;
    }

    // For one game: FasterMP joins the public server Solana wrote in launch-join.txt (FasterMp.WriteLaunchJoin).
    [System.Text.Json.Serialization.JsonIgnore] public bool LaunchJoin { get; set; }

    public bool SeriesS { get; set; }
    public bool Intro { get; set; }
    public string Profile { get; set; } = "data";  // the data folder the game starts on (ports started by a script)
    // Ports with no launch script keep these here; the others have game-dir.txt and options.ini.
    public string GameDir { get; set; } = "";
    public string StreamBudget { get; set; } = "default";
    public string Resolution { get; set; } = "default";  // a port without script: its output size (LARP_RESOLUTION)
    public string FgBackend { get; set; } = "ngx";
    public bool MfgUnlocker { get; set; }
    public bool XessFg { get; set; }              // VODKA's family: Intel's frame generation, 2x, asked at start (LARP_XESS_FG)
    public bool Mods { get; set; } = true;        // the port loads its mods folder
    public bool? Ultrawide { get; set; }          // VODKA fills a screen that is not 16:9; unset: on when the screen is wider
    public string ResolutionBefore { get; set; } = "";  // LarpCity's own output size, put back when VI-Ultrawide is switched off
    public string ShadersFor { get; set; } = "";  // what the shaders were last prepared for (Shaders.Stamp): this program, this driver
    public string HeldTag { get; set; } = "";     // the release the user chose an older version than: the automatic update leaves it alone
}

// The launcher's own settings, kept in %LOCALAPPDATA%\Solana\settings.json.
sealed class AppSettings
{
    public string Folder { get; set; } = "";
    public List<string> ExtraFolders { get; set; } = new();  // folders the user added by hand
    public string Language { get; set; } = "";               // empty: the system's
    public bool AutoUpdate { get; set; }                     // port updates install themselves
    // The ports keep the same saves (copied before a start and after a stop, the newer one wins). On unless switched
    // off; kept under a new name, so that the "false" an earlier build wrote by default does not count as a choice.
    [System.Text.Json.Serialization.JsonPropertyName("ShareSaves")]
    public bool SyncSaves { get; set; } = true;
    public bool DiscordPresence { get; set; } = true;        // the Discord card while a game runs (Presence)
    public string InstallFolder { get; set; } = "";          // where downloaded ports go; asked at the first install
    public Dictionary<string, PortPrefs> Ports { get; set; } = new();
    public OnlineSettings Online { get; set; } = new();      // multiplayer
    public string Session { get; set; } = "";                // the account's session, protected (Api.Protect)

    public static string AppFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Solana");
    static string FilePath => Path.Combine(AppFolder, "settings.json");

    public PortPrefs For(string folder)
    {
        string key = Key(folder);
        if (!Ports.TryGetValue(key, out var p)) Ports[key] = p = new PortPrefs();
        return p;
    }

    static string Key(string folder) => Path.GetFullPath(folder).TrimEnd('\\').ToLowerInvariant();

    public void Forget(string folder) => Ports.Remove(Key(folder));

    // Leonida Launcher, Solana's first name, kept the same file one folder over: a PC that had it keeps its ports
    // and its preferences the first time Solana opens.
    static string FormerFilePath => Path.Combine(Path.GetDirectoryName(AppFolder) ?? "", "LeonidaLauncher", "settings.json");

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(File.Exists(FilePath) ? FilePath : FormerFilePath)) ?? new(); } catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppFolder);
        Files.WriteText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
