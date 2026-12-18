using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Solana;

// One thing of this PC a port depends on. Level: "ok", "warn" or "bad". Text and Bytes are what was read, for the page
// to show in its own language.
sealed record PcFinding(string Id, string Level, string Text, long Bytes = 0);

// What the ports' guides tell people to check before blaming the port (VODKA's "PC Setup", LarpCity's troubleshooting):
// read-only, nothing is changed here.
static class PcCheck
{
    const long Gb = 1024L * 1024 * 1024;
    // Programs the guides name: controller remappers and overlays that hook the game's window.
    static readonly string[] Meddlers = { "ds4windows", "dsx", "rewasd", "rewasdengine", "x360ce", "joytokey", "antimicrox", "rtss", "msiafterburner" };
    static readonly string[] GameFiles = { "appdata0.rpf", @"data\ttdb\graphics\ttdb_graphics.ttpf" };

    public static List<PcFinding> Run(Gpu gpu, PortInfo? port, string gameDir)
    {
        var found = new List<PcFinding>();
        long ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

        // NVIDIA's driver number is the last five digits of the Windows one ("32.0.15.7283" is 572.83).
        if (gpu.Vendor == "nvidia" && NvidiaDriver(gpu.Driver) is { } nv) found.Add(new("driver", nv < 572.16m ? "warn" : "ok", nv.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        else if (gpu.Driver.Length > 0) found.Add(new("driver", "ok", gpu.Driver));

        found.Add(Pagefile(ReadPagingFiles(), ram, FreeOn));
        if (gpu.Rtx) found.Add(new("hags", Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null) is 2 ? "ok" : "warn", ""));
        found.Add(new("ram", ram < 15 * Gb ? "warn" : "ok", "", ram));
        if (port != null)
        {
            string cache = Ports.CacheDirs(port).FirstOrDefault(Directory.Exists) ?? port.Folder;
            long free = FreeOn(cache);
            if (free >= 0) found.Add(new("disk", free < 20 * Gb ? "warn" : "ok", Path.GetPathRoot(cache) ?? "", free));
        }
        found.Add(new("avx2", System.Runtime.Intrinsics.X86.Avx2.IsSupported ? "ok" : "bad", ""));
        var running = Process.GetProcesses().Select(p => { using (p) return p.ProcessName; }).Where(n => Meddlers.Contains(n, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        found.Add(new("apps", running.Count > 0 ? "warn" : "ok", string.Join(", ", running)));
        if (Ports.GameDirValid(gameDir))
        {
            var missing = GameFiles.Where(f => !File.Exists(Path.Combine(gameDir, f))).ToList();
            found.Add(new("files", missing.Count > 0 ? "bad" : "ok", string.Join(", ", missing)));
        }
        return found;
    }

    internal static decimal? NvidiaDriver(string windows)
    {
        string digits = Regex.Replace(string.Join("", windows.Split('.').TakeLast(2)), @"\D", "");
        return digits.Length >= 5 && windows.Count(c => c == '.') == 3 ? decimal.Parse(digits[^5..]) / 100 : null;
    }

    static string[] ReadPagingFiles() =>
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles", null) as string[] ?? Array.Empty<string>();

    static long FreeOn(string path)
    {
        try { return Path.GetPathRoot(path) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : -1; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return -1; }
    }

    // "?:\pagefile.sys" or "C:\pagefile.sys 0 0": Windows sizes it, which is right with 20 GB free on that drive.
    // "C:\pagefile.sys 4096 8192": a fixed size, right when its maximum reaches 36 GB less the memory, 16 GB at least.
    // Text: "auto", "fixed" or "none"; Bytes: the free space of its drive, or its maximum.
    internal static PcFinding Pagefile(string[] entries, long ram, Func<string, long> freeOn)
    {
        var lines = entries.Where(e => !string.IsNullOrWhiteSpace(e)).ToList();
        if (lines.Count == 0) return new("pagefile", "bad", "none");
        long most = 0, free = -1;
        bool auto = false;
        foreach (var line in lines)
        {
            var m = Regex.Match(line.Trim(), @"\A(\S.*?)(?:\s+(\d+)\s+(\d+))?\z");
            long max = m.Groups[3].Success ? long.Parse(m.Groups[3].Value) : 0;
            if (max == 0)
            {
                auto = true;
                string drive = m.Groups[1].Value.StartsWith('?') ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : m.Groups[1].Value;
                free = Math.Max(free, freeOn(drive));
            }
            else most += max * 1024 * 1024;
        }
        if (auto) return new("pagefile", free >= 0 && free < 20 * Gb ? "warn" : "ok", "auto", Math.Max(free, 0));
        return new("pagefile", most < Math.Max(36 * Gb - ram, 16 * Gb) ? "warn" : "ok", "fixed", most);
    }

    // Why the game stopped, read in what it printed last and its exit code; null when nothing is recognised.
    // The table is the one of VODKA's launcher (the codes are Windows' and Direct3D's, the offsets its own).
    public static string? Crash(int code, IEnumerable<string> lastLines)
    {
        string text = string.Join("\n", lastLines);
        bool Has(string pattern) => Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase);
        if (Has(@"0x887A000[567]|host GPU failure")) return "gpu";
        if (Has(@"os error 1455|commit limit reached|LLVM ERROR: out of memory")) return "memory";
        if (Has(@"0x887E0003")) return "agility";
        if (code == 78) return "dxr";
        if (Has(@"0xC000001D")) return "avx2";
        if (Has(@"0xC0000005.*amdxc64\.dll")) return "amd";
        if (Has(@"0xC0000005.*(nvwgf2umx|sl\.interposer|mfgunlocker)\.dll")) return "framegen";
        if (Has(@"0x80000003.*\+0x(3e42541|2237178|2237320)\b")) return "files";
        if (Has(@"0x80000003.*\+0x2219650\b")) return "native";
        if (Has(@"\+0x(2215c35|23cf683)\b")) return "watchdog";
        if (Has(@"0xC0000005")) return "access";
        if (code == 101 || Has(@"panicked at")) return "internal";
        return null;
    }
}
