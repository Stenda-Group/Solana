using System.Diagnostics;
using System.Globalization;

namespace Solana;

// How the game is started: the program, its arguments, the variables it is given.
sealed record LaunchPlan(string File, string Arguments, string WorkingDirectory, Dictionary<string, string> Env, string Display)
{
    public bool Window { get; init; }  // shown in its own window (a port's own launcher): nothing to read from it
}

static class Game
{
    const string ProfileScript = @"bin\launch-profile.ps1";

    static string PowerShell => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    // A script port is started by its own bin\launch.ps1, exactly as its series-x.cmd and series-s.cmd do: the port
    // decides the rest (cache, frame rate, DLSS and FSR folders...). Any other port is started by its program, with
    // the command line the family shares: run <game exe> --execute [--console series-s] [--stream-budget N] -- [-skipToIIS].
    public static LaunchPlan Plan(PortInfo port, PortPrefs prefs)
    {
        if (port.Def.Launch == "entry")
        {
            // What its author tells people to double-click, in its own window: the port asks and reports there.
            string entry = Path.Combine(port.Folder, port.Def.Entry!);
            if (!File.Exists(entry)) throw new AppError("no_launcher", port.Def.Entry!);
            return entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? new LaunchPlan(entry, "", port.Folder, new(), port.Def.Entry!) { Window = true }
                : new LaunchPlan(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c \"\"{entry}\"\"", port.Folder, new(), port.Def.Entry!) { Window = true };
        }
        if (port.Script)
        {
            var switches = Ports.ScriptSwitches(port);
            bool other = OtherProfile(port, prefs) || prefs.Coop;
            // Only LarpCity's script is known well enough to be rewritten (another data folder, no mods).
            bool rewrite = port.Def.Profiles && (other || !prefs.Mods);
            string script = rewrite ? ProfileScript : port.Def.Script!;
            string tail = (prefs.SeriesS && switches.Contains("SeriesS") ? " -SeriesS" : "") + (prefs.Intro && switches.Contains("Intro") ? " -Intro" : "");
            return new LaunchPlan(PowerShell, $"-NoProfile -ExecutionPolicy Bypass -File \"{Path.Combine(port.Folder, script)}\"{tail}",
                port.Folder, new(), $"powershell -NoProfile -ExecutionPolicy Bypass -File {script}{tail}" + (rewrite && other ? $"   [{(prefs.Coop ? CoopFolder : prefs.Profile)}]" : "") + (rewrite && !prefs.Mods ? "   [LARP_NO_MODS=1]" : ""));
        }
        string exe = Path.Combine(prefs.GameDir, Ports.GameExe);
        string args = $"run \"{exe}\" --execute" + (prefs.SeriesS ? " --console series-s" : "")
            + (int.TryParse(prefs.StreamBudget, NumberStyles.None, CultureInfo.InvariantCulture, out int mb) && mb > 0 ? $" --stream-budget {mb}" : "")
            + " --" + (prefs.Intro ? "" : " -skipToIIS");
        // The folders its README names, when its downloader has filled them.
        string home = Path.GetDirectoryName(port.Core)!;
        var env = new Dictionary<string, string> { ["LARP_GAME_DIR"] = prefs.GameDir };
        foreach (var (variable, folder) in new[] { ("LARP_DLSS_PATH", "dlss"), ("LARP_FSR_PATH", "fsr"), ("LARP_STREAMLINE_DIR", "streamline") })
            if (Directory.Exists(Path.Combine(home, folder))) env[variable] = Path.Combine(home, folder);
        if (prefs.FgBackend == "streamline") env["LARP_FG_BACKEND"] = "streamline";
        if (!prefs.Mods) env["LARP_NO_MODS"] = "1";
        bool sized = Resolutions(port).Contains(prefs.Resolution);
        if (sized) env["LARP_RESOLUTION"] = prefs.Resolution;
        // VODKA 0.9.0's launcher no longer asks for both: "Only Auto can delegate the display size" to VI-Ultrawide.
        if (Ultrawide(port, prefs) && !(sized && Vodka09(port))) env["LARP_ULTRAWIDE"] = "1";
        if (prefs.Coop) env["LARP_DATA_DIR"] = CoopDir(port);
        string unlocker = Path.Combine(home, "mfg", "MFGUnlocker.dll");
        if (prefs.MfgUnlocker && File.Exists(unlocker)) env["LARP_MFG_UNLOCKER"] = unlocker;
        // Intel's frame generation, on any card (a Radeon's way to it): asked at start, and only with its files there
        // ("XeSS frame generation is unavailable. Enable it at startup with libxess_fg." otherwise).
        // LARP_FG_HUDLESS: named by BaysideVI 4.0.0's notes beside it; vodka.exe 0.7.5 holds no such name and ignores it.
        if (prefs.XessFg && Catalog.ReadsXess(port) && Catalog.ExtraInstalled(port, Catalog.Xess)) { env["LARP_XESS_FG"] = "2"; env["LARP_FG_HUDLESS"] = "1"; }
        return new LaunchPlan(port.Core, args, home, env, $"{Path.GetFileName(port.Core)} {args}");
    }

    // VODKA draws 16:9 between black bars unless told to take the monitor's own shape (its built-in VI-Ultrawide);
    // LarpCity does it by itself.
    // The output sizes a port without script takes (LarpCity keeps its own list in settings.ini).
    // shortcut: the lists written in vodka.exe 0.7.0 and 0.9.0, whose settings.ini has no such line; to read again when
    // VODKA changes them. BaysideVI (VODKA 0.7.3 underneath) keeps the first.
    public static string[] Resolutions(PortInfo port) => Vodka09(port) ? Sizes09 : Sizes07;
    static bool Vodka09(PortInfo port) => port.Def.Id == "vodka" && Ports.VersionKey(port.Version) >= new Version(0, 9, 0);
    static readonly string[] Sizes09 =
    {
        "5120x2160", "5120x1440", "3840x2400", "3840x2160", "3840x1600", "3840x1080", "3440x1440", "2880x1920", "2880x1800", "2560x1600", "2560x1440", "2560x1080",
        "2160x1440", "1920x1200", "1920x1080", "1680x1050", "1664x936", "1600x1200", "1600x900", "1440x1080", "1440x900", "1280x960", "1280x800", "1280x720",
    };
    static readonly string[] Sizes07 = { "3840x2400", "3840x2160", "3440x1440", "2560x1600", "2560x1440", "1920x1200", "1920x1080", "1680x1050", "1664x936", "1280x800", "1280x720" };

    // A multiplayer game is played on Solana's reference save, in a data folder of its own: the player's saves are
    // never touched, and the folder is deleted when the game stops. Beside the script for a port started by one (its script names a
    // folder there), in Solana's own folder otherwise (LARP_DATA_DIR).
    // shortcut: LarpCity's family and VODKA only; elsewhere a player plays on its own save.
    public const string CoopFolder = "coop-data";
    public static bool CanCoopData(PortInfo port) => port.Script ? port.Def.Profiles : port.Def.Vodka;
    public static string CoopDir(PortInfo port) => Path.Combine(port.Script ? port.Folder : AppSettings.AppFolder, CoopFolder);

    public static bool ReadsUltrawide(PortInfo port) => port.Def.Vodka;
    public static bool WiderThan16By9(int width, int height) => width * 9 > height * 16 * 1.05;
    public static bool Ultrawide(PortInfo port, PortPrefs prefs) =>
        ReadsUltrawide(port) && (prefs.Ultrawide ?? (Screen.PrimaryScreen is { Bounds: var b } && WiderThan16By9(b.Width, b.Height)));

    static bool OtherProfile(PortInfo port, PortPrefs prefs) =>
        !prefs.Profile.Equals("data", StringComparison.OrdinalIgnoreCase) && Ports.Profiles(port).Contains(prefs.Profile, StringComparer.OrdinalIgnoreCase);

    // The port's launch script names its data folder itself and clears every LARP_* variable first: to start on
    // another data folder or without the mods, the game goes through a copy of the script that says so, written at
    // each launch.
    public static void WriteProfileScript(PortInfo port, PortPrefs prefs)
    {
        string text = File.ReadAllText(port.ScriptPath), ours = text;
        if (OtherProfile(port, prefs) || prefs.Coop)
        {
            ours = text.Replace("Join-Path $here 'data'", $"Join-Path $here '{(prefs.Coop ? CoopFolder : prefs.Profile)}'");
            if (ours == text) throw new AppError("no_profile_hook", prefs.Profile);
        }
        if (!prefs.Mods)
        {
            // Before the first variable the script sets itself, so after the line that clears them all.
            var first = System.Text.RegularExpressions.Regex.Match(ours, @"(?m)^\$env:LARP_DATA_DIR\s*=");
            if (!first.Success) throw new AppError("no_mods_hook");
            ours = ours.Insert(first.Index, "$env:LARP_NO_MODS = '1'\r\n");
        }
        Files.WriteText(Files.Guarded(port.Folder, ProfileScript), ours);
    }

    // Starts the game hidden and hands every line it prints to log; done is called with the exit code.
    public static Process Start(PortInfo port, PortPrefs prefs, Action<string> log, Action<int> done)
    {
        var plan = Plan(port, prefs);
        if (prefs.LaunchJoin) plan.Env["SIXM_LAUNCH_JOIN"] = "1";  // that game only, as FasterMP asks
        if (port.Script && plan.Arguments.Contains(ProfileScript)) WriteProfileScript(port, prefs);
        if (plan.Window)
        {
            log("> " + plan.Display);
            var shown = new Process { StartInfo = new ProcessStartInfo(plan.File, plan.Arguments) { WorkingDirectory = plan.WorkingDirectory, UseShellExecute = false }, EnableRaisingEvents = true };
            foreach (var (k, v) in plan.Env) shown.StartInfo.Environment[k] = v;
            shown.Exited += (_, _) => { int code = -1; try { code = shown.ExitCode; } catch { } done(code); };
            if (!shown.Start()) throw new AppError("no_launcher");
            return shown;
        }
        var info = new ProcessStartInfo(plan.File, plan.Arguments)
        {
            WorkingDirectory = plan.WorkingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        foreach (var (k, v) in plan.Env) info.Environment[k] = v;
        log("> " + plan.Display);
        var proc = new Process { StartInfo = info, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data.TrimEnd()); };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data.TrimEnd()); };
        proc.Exited += (_, _) => { int code = -1; try { code = proc.ExitCode; } catch { } done(code); };
        if (!proc.Start()) throw new AppError("no_launcher");
        proc.StandardInput.Close();  // nothing to type: a script that asks gets an end of input, not a hang
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return proc;
    }
}
