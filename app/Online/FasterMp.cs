using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Solana;

// FasterMP (github.com/traidy2222/FasterMP, GPL-3.0-or-later): the multiplayer Solana plays on. Its files are the
// project's own: taken from its releases, checked against the digests GitHub publishes for them, and left as they
// are. Solana holds none of its code. The mod (sixm.dll, sixm_host.dll) goes into the port's mods folder; the
// server (sixm-server.exe) runs on the host's PC for as long as the game does.
static class FasterMp
{
    public const string Repo = "traidy2222/FasterMP", Page = "https://github.com/traidy2222/FasterMP";
    public const int Port = 30120, MaxPlayers = 8;
    public static readonly string[] ModFiles = { "sixm.dll", "sixm_host.dll" };
    const string Off = ".off", Licence = "FasterMP-LICENSE.txt", Downloads = "https://github.com/" + Repo + "/releases/download/";

    sealed record Asset(string Url, string Digest, long Size);
    public sealed record Package(string Tag, string Mod, string? Server);

    static string Root => Path.Combine(AppSettings.AppFolder, "fastermp");
    public static string ServerDir => Path.Combine(Root, "server");

    // FasterMP's own settings, where its host keeps them. For trials, another folder.
    public static string DataDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp", "mods-data", "sixm");

    // ---------------------------------------------------------------- the project's files

    // The player's and the server's archives in a release: named with the network protocol (sixm-mod-p11.zip), from
    // the project's own downloads, with the digest GitHub computed. Anything else is refused.
    internal static (string tag, Dictionary<string, (string url, string digest, long size)> assets) Read(JsonElement release)
    {
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        if (!Regex.IsMatch(tag, @"\A[A-Za-z0-9._-]{1,40}\z") || tag.Contains("..")) throw new AppError("feed", "FasterMP: " + tag);
        var found = new Dictionary<string, (string, string, long)>();
        foreach (var a in release.GetProperty("assets").EnumerateArray())
        {
            string name = a.GetProperty("name").GetString() ?? "";
            var kind = Regex.Match(name, @"\Asixm-(mod|server)-p\d+\.zip\z");
            if (!kind.Success) continue;
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            string digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (url != Downloads + tag + "/" + name || !Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z")) throw new AppError("feed", "FasterMP: " + name);
            found[kind.Groups[1].Value] = (url, digest["sha256:".Length..], a.GetProperty("size").GetInt64());
        }
        if (!found.ContainsKey("mod") || !found.ContainsKey("server")) throw new AppError("feed", "FasterMP: " + tag);
        return (tag, found);
    }

    // The latest release, on this PC: fetched once per release, then read from Solana's folder. With no network, the
    // one fetched last.
    public static Package Fetch(bool server, Action<int> progress)
    {
        var (tag, assets) = Read(Catalog.Api(Repo + "/releases/latest"));
        string kept = Path.Combine(Root, "pkg", tag);
        foreach (var kind in server ? new[] { "mod", "server" } : new[] { "mod" })
        {
            string target = Path.Combine(kept, kind);
            if (Directory.Exists(target)) continue;
            string zip = Path.Combine(Directory.CreateDirectory(kept).FullName, kind + ".zip"), part = target + ".part";
            File.Delete(zip);
            if (Directory.Exists(part)) Directory.Delete(part, true);
            var (url, digest, size) = assets[kind];
            Catalog.Download(url, digest, size, zip, progress, 10);
            Catalog.Extract(zip, part);
            File.Delete(zip);
            Directory.Move(part, target);
        }
        // Older releases: the two ends must be on the same one, nothing is played on them again.
        foreach (var old in Directory.GetDirectories(Path.Combine(Root, "pkg")).Where(d => !d.Equals(kept, StringComparison.OrdinalIgnoreCase)))
            try { Directory.Delete(old, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        string exe = Path.Combine(kept, "server", "sixm-server.exe");
        if (ModFiles.Any(f => !File.Exists(Path.Combine(kept, "mod", f))) || (server && !File.Exists(exe))) throw new AppError("missing_file", "FasterMP " + tag);
        return new Package(tag, Path.Combine(kept, "mod"), server ? exe : null);
    }

    // ---------------------------------------------------------------- in a port

    public static bool Installed(PortInfo port) => ModFiles.All(f => File.Exists(Path.Combine(Ports.ModsDir(port), f)));

    // Both files, loaded: the release's, unless the ones there are already that release's (the mod also updates
    // itself in game, and a file it replaced is left alone until a newer release).
    public static void Install(PortInfo port, Package package)
    {
        string mods = Directory.CreateDirectory(Ports.ModsDir(port)).FullName, mark = Path.Combine(mods, "sixm.release");
        bool same = File.Exists(mark) && File.ReadAllText(mark).Trim() == package.Tag;
        foreach (var f in ModFiles)
        {
            string target = Path.Combine(mods, f);
            if (File.Exists(target + Off) && !File.Exists(target)) File.Move(target + Off, target);
            File.Delete(target + Off);
            if (!same || !File.Exists(target)) File.Copy(Path.Combine(package.Mod, f), target, overwrite: true);
        }
        if (File.Exists(Path.Combine(package.Mod, "LICENSE.txt"))) File.Copy(Path.Combine(package.Mod, "LICENSE.txt"), Path.Combine(mods, Licence), overwrite: true);
        File.WriteAllText(mark, package.Tag);
    }

    // A solo game, or one on Solana's own mod: FasterMP steps aside, as on the Mods page.
    public static void Rest(PortInfo port)
    {
        foreach (var f in ModFiles.Select(f => Path.Combine(Ports.ModsDir(port), f)))
            if (File.Exists(f)) File.Move(f, f + Off, overwrite: true);
    }

    public static void Uninstall(PortInfo port)
    {
        foreach (var f in ModFiles.SelectMany(f => new[] { f, f + Off }).Append(Licence).Append("sixm.release")) File.Delete(Path.Combine(Ports.ModsDir(port), f));
    }

    // ---------------------------------------------------------------- joining

    // A server's fingerprint (the SHA-256 of its certificate) and the invite code FasterMP makes of its start:
    // what a friend types after "connect" in the game's F9 console.
    public static string Fingerprint(byte[] certificate) => Convert.ToHexString(SHA256.HashData(certificate)).ToLowerInvariant();

    const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    public static string Code(string fingerprint)
    {
        ulong start = Convert.ToUInt64(fingerprint[..16], 16);
        var c = new string(Enumerable.Range(0, 12).Select(i => Alphabet[(int)((start >> (59 - 5 * i)) & 31)]).ToArray());
        return $"sixm-{c[..4]}-{c[4..8]}-{c[8..]}";
    }

    // An invite code as typed (case, spaces and dashes aside; o for 0, i or l for 1), or null.
    public static string? ReadCode(string text)
    {
        text = text.Trim().ToLowerInvariant();
        if (!text.StartsWith("sixm")) return null;
        var c = new string(text[4..].Where(ch => ch is not ('-' or ' ' or '_')).Select(ch => ch == 'o' ? '0' : ch is 'i' or 'l' ? '1' : ch).ToArray());
        return c.Length == 12 && c.All(Alphabet.Contains) ? $"sixm-{c[..4]}-{c[4..8]}-{c[8..]}" : null;
    }

    public static bool IsFingerprint(string? text) => text != null && Regex.IsMatch(text, @"\A[0-9a-f]{64}\z");

    // The name FasterMP takes without asking: 3 to 16 letters or digits, single spaces, - and _ inside. Null: it asks.
    public static string? PlayerName(string name)
    {
        var kept = Regex.Replace(new string(name.Where(c => c < 128 && (char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).ToArray()), " {2,}", " ");
        kept = kept.Trim(' ', '-', '_');
        if (kept.Length > 16) kept = kept[..16].TrimEnd(' ', '-', '_');
        return kept.Length >= 3 ? kept : null;
    }

    // "Join this server when the game starts": the note FasterMP keeps of its last server (address or invite code,
    // then the fingerprint to check), in free roam. A name of its own is given only when it has none.
    // shortcut: this is the file FasterMP writes itself, not a documented door (its documented one only takes
    // servers of the public list); if a release stops reading it, the friend types "connect <code>" in F9.
    public static void WriteJoin(string target, string? fingerprint, string name)
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(Path.Combine(DataDir, "last-server.txt"), fingerprint == null ? target : target + " " + fingerprint, Encoding.ASCII);
        File.WriteAllText(Path.Combine(DataDir, "last-server-mode.txt"), "free", Encoding.ASCII);
        KeepName(name);
    }

    public static void KeepName(string name)
    {
        string own = Path.Combine(Directory.CreateDirectory(DataDir).FullName, "name.txt");
        if (!File.Exists(own) && PlayerName(name) is { } given) File.WriteAllText(own, given, Encoding.ASCII);
    }

    // A multiplayer game with no server chosen: the game opens on FasterMP's own browser (F8), not on the last server.
    public static void ForgetLast()
    {
        foreach (var f in new[] { "last-server.txt", "last-server-mode.txt" }) File.Delete(Path.Combine(DataDir, f));
    }

    // A server of the public list, joined the way FasterMP offers launchers: one line in launch-join.txt, which the
    // game reads at its start when SIXM_LAUNCH_JOIN=1 is set for that game only (Game.Start). Written whole, then renamed.
    public static void WriteLaunchJoin(string join, string fingerprint, string mode)
    {
        if (!IsFingerprint(fingerprint) || mode is not ("free" or "story" or "any") || join.Length is 0 or > 300 || join.Any(c => c <= ' ' || c > '~'))
            throw new AppError("bad_address");
        string file = Path.Combine(Directory.CreateDirectory(DataDir).FullName, "launch-join.txt");
        File.WriteAllText(file + ".new", $"{join} {fingerprint} {mode}", Encoding.ASCII);
        File.Move(file + ".new", file, overwrite: true);
    }

    // ---------------------------------------------------------------- the public list (FasterMP's F8 browser)

    public const string List = "https://sixm-servers.vercel.app";
    public sealed record Listed(string Name, string Join, string Fingerprint, int Players, int Max, string[] Tags, string Mode);

    // The servers a game can join from the list: an address and a fingerprint. The mode is the one its name ends with,
    // as FasterMP reads it: " (free roam)", " (story mode)", otherwise any.
    internal static List<Listed> ReadList(JsonElement root)
    {
        var found = new List<Listed>();
        if (!root.TryGetProperty("servers", out var all) || all.ValueKind != JsonValueKind.Array) return found;
        foreach (var s in all.EnumerateArray())
        {
            string Str(string k) => s.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            int Num(string k) => s.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? Math.Max(0, n) : 0;
            string name = Str("name").Trim(), join = Str("join"), pin = Str("fingerprint").ToLowerInvariant();
            if (!IsFingerprint(pin) || join.Length is 0 or > 300 || join.Any(c => c <= ' ' || c > '~')) continue;
            int names = s.TryGetProperty("players", out var p) && p.ValueKind == JsonValueKind.Array ? p.GetArrayLength() : 0;
            int max = Num("max_players");
            var tags = s.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length is > 0 and <= 40).Take(4).ToArray() : Array.Empty<string>();
            string mode = name.EndsWith(" (free roam)", StringComparison.OrdinalIgnoreCase) ? "free" : name.EndsWith(" (story mode)", StringComparison.OrdinalIgnoreCase) ? "story" : "any";
            found.Add(new Listed(name.Length > 0 ? name : join, join, pin, Math.Min(Math.Max(names, Num("player_count")), max > 0 ? max : int.MaxValue), max, tags, mode));
        }
        return found.OrderByDescending(l => l.Players).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<Listed> PublicServers() =>
        ReadList(JsonDocument.Parse(Catalog.Fetch(List + "/api/servers", 10, 4 * 1024 * 1024)).RootElement);

    // ---------------------------------------------------------------- Solana Cheat, the host's menu

    // Its files are Solana's own (app/fastermp/solana, embedded in the exe), written into the server's resources at
    // each start in the host's language: FasterMP sends them to every player, and only the server's admins open it.
    public static void WriteCheat(string serverDir, string language)
    {
        string lang = new[] { "fr", "en", "es", "it", "ru" }.Contains(language) ? language : "en";
        string root = Path.Combine(serverDir, "resources", "solana");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var asm = typeof(FasterMp).Assembly;
        foreach (var name in asm.GetManifestResourceNames())
        {
            string rel = name.Replace('\\', '/');
            if (!rel.StartsWith("fastermp/solana/", StringComparison.Ordinal)) continue;
            string target = Path.Combine(root, rel["fastermp/solana/".Length..].Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var reader = new StreamReader(asm.GetManifestResourceStream(name)!, Encoding.UTF8);
            File.WriteAllText(target, reader.ReadToEnd().Replace("{{LANG}}", lang), new UTF8Encoding(false));
        }
    }

    // FasterMP Online (its own game mode: one wallet a player, jobs, a car dealer) keeps the money the menu gives.
    // Listed at the top of server.toml, before any table, as its README asks; a host's own "optional" stays.
    public static void EnableOnline(string serverDir)
    {
        string file = Path.Combine(serverDir, "server.toml");
        string text = File.Exists(file) ? File.ReadAllText(file) : "";
        if (Regex.IsMatch(text, @"(?m)^[ \t]*optional[ \t]*=")) return;
        File.WriteAllText(file, "optional = [\"online\"]\n" + text, new UTF8Encoding(false));
    }

    // The host's own FasterMP key, so that the server it starts counts the host among its admins: identity.key is
    // an Ed25519 key in PKCS#8, its public half in the last 32 bytes. Null before the game has made one.
    public static string? OwnKey()
    {
        try { return PublicKey(File.ReadAllBytes(Path.Combine(DataDir, "identity.key"))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? PublicKey(byte[] k) =>
        k.Length == 83 && k[0] == 0x30 && k[9] == 0x2b && k[10] == 0x65 && k[11] == 0x70 && k[48] == 0x81 && k[49] == 0x21 && k[50] == 0
            ? Convert.ToHexString(k, 51, 32).ToLowerInvariant() : null;

    // ---------------------------------------------------------------- the host's server

    static Process? _server;
    static readonly object Gate = new();

    public static bool Serving { get { lock (Gate) return _server is { HasExited: false }; } }

    // "friends": not on FasterMP's public list; "everyone" (a public game): on it, in F8 and in Solana's Publiques tab.
    // admin: the host's key (64 hex digits, as a fingerprint is).
    internal static string ServerArguments(string name, bool everyone = false, string? admin = null) =>
        $"--who {(everyone ? "everyone" : "friends")} --name \"{new string(name.Where(c => !char.IsControl(c) && c != '"' && c != '\\').Take(40).ToArray())}\" --max-players {MaxPlayers} --bind 0.0.0.0:{Port}"
        + (IsFingerprint(admin) ? " --admin " + admin : "");

    // Starts the server and answers its fingerprint once its certificate is there (made at its first start, kept
    // for the next ones: the invite code stays the same).
    public static string StartServer(string exe, string name, Action<string> log, int waitSeconds = 20, bool everyone = false, string language = "en")
    {
        lock (Gate)
        {
            StopServer();
            string dir = Directory.CreateDirectory(ServerDir).FullName, own = Path.Combine(dir, "sixm-server.exe"), cert = Path.Combine(dir, "sixm-server.cert");
            Orphans(own);
            File.Copy(exe, own, overwrite: true);
            var info = new ProcessStartInfo(own, ServerArguments(name))
            {
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,  // its console stays open, unread
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            var last = new List<string>();
            void Line(string? text) { if (string.IsNullOrWhiteSpace(text) || text.StartsWith("wrote ")) return; lock (last) { last.Add(text); if (last.Count > 6) last.RemoveAt(0); } log("server: " + Activity.Clean(text)); }
            // "init" writes what a server started with flags alone goes without: its default resources (the chat),
            // and brings them up to the release. It keeps what is there. A server that cannot is started all the same.
            using (var init = Process.Start(new ProcessStartInfo(own, "init")
            {
                WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            }))
            {
                if (init != null)
                {
                    init.StandardInput.Close();
                    init.OutputDataReceived += (_, e) => Line(e.Data);
                    init.ErrorDataReceived += (_, e) => Line(e.Data);
                    init.BeginOutputReadLine();
                    init.BeginErrorReadLine();
                    if (!init.WaitForExit(20_000)) { try { init.Kill(true); } catch (InvalidOperationException) { } log("server: init did not end"); }
                    else init.WaitForExit();
                }
            }
            WriteCheat(dir, language);
            EnableOnline(dir);
            string? admin = OwnKey();
            if (admin == null) log("server: no FasterMP key on this PC yet: the host is not an admin this time (Solana Cheat closed)");
            info.Arguments = ServerArguments(name, everyone, admin);
            var p = Process.Start(info) ?? throw new AppError("fmp_server");
            p.OutputDataReceived += (_, e) => Line(e.Data);
            p.ErrorDataReceived += (_, e) => Line(e.Data);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _server = p;
            for (var until = DateTime.UtcNow.AddSeconds(waitSeconds); DateTime.UtcNow < until && !p.HasExited && !File.Exists(cert);) Thread.Sleep(200);
            if (p.HasExited || !File.Exists(cert))
            {
                if (p.HasExited) p.WaitForExit(2000);  // what it said on the way out is read to the end
                StopServer();
                lock (last) throw new AppError("fmp_server", string.Join(" | ", last));
            }
            Thread.Sleep(300);  // the certificate is written in one go; this is for the listener behind it
            return Fingerprint(File.ReadAllBytes(cert));
        }
    }

    // shortcut: the server has no "stop" to type and no console of ours to send Ctrl+C to; killed, it leaves the
    // port it asked the router for open until the router's lease ends.
    public static void StopServer()
    {
        lock (Gate)
        {
            if (_server == null) return;
            try { if (!_server.HasExited) _server.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            _server.Dispose();
            _server = null;
        }
    }

    // A server Solana started and lost (the app closed while it hosted): only the program in Solana's own folder.
    public static void Orphans(string? own = null)
    {
        own ??= Path.Combine(ServerDir, "sixm-server.exe");
        foreach (var p in Process.GetProcessesByName("sixm-server"))
        {
            try { if (p.MainModule?.FileName is { } file && file.Equals(own, StringComparison.OrdinalIgnoreCase)) { p.Kill(true); p.WaitForExit(5000); } }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            finally { p.Dispose(); }
        }
    }
}
