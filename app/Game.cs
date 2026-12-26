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
    // A port with its own launcher is started by it, in its window: the port asks and reports there. Any other is
    // started by its program, with the command line VODKA's family shares:
    // run <game exe> --execute [--console series-s] [--stream-budget N] -- [-skipToIIS].
    public static LaunchPlan Plan(PortInfo port, PortPrefs prefs)
    {
        if (port.Def.Entry is { } launcher)
        {
            string entry = Path.Combine(port.Folder, launcher);
            return File.Exists(entry) ? new LaunchPlan(entry, "", port.Folder, new(), launcher) { Window = true } : throw new AppError("no_launcher", launcher);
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
        if (prefs.FgBackend == "streamline" && Catalog.ReadsFgBackend(port)) env["LARP_FG_BACKEND"] = "streamline";
        if (!prefs.Mods) env["LARP_NO_MODS"] = "1";
        bool sized = Resolutions(port).Contains(prefs.Resolution);
        if (sized) env["LARP_RESOLUTION"] = prefs.Resolution;
        // Since VODKA 0.9.0 not both: "Only Auto can delegate the display size" to VI-Ultrawide.
        if (Ultrawide(prefs) && !(sized && port.Def.Id != "bayside")) env["LARP_ULTRAWIDE"] = "1";
        string unlocker = Path.Combine(home, "mfg", "MFGUnlocker.dll");
        // Intel's frame generation, on any card (a Radeon's way to it): asked at start, and only with its files there
        // ("XeSS frame generation is unavailable. Enable it at startup with libxess_fg." otherwise).
        // LARP_FG_HUDLESS: named by BaysideVI 4.0.0's notes beside it; the others ignore it. Without the MFG Unlocker,
        // which serves DLSS: Tequila's own launcher gives one or the other.
        if (prefs.XessFg && Catalog.ExtraInstalled(port, Catalog.Xess)) { env["LARP_XESS_FG"] = "2"; env["LARP_FG_HUDLESS"] = "1"; }
        else if (prefs.MfgUnlocker && File.Exists(unlocker)) env["LARP_MFG_UNLOCKER"] = unlocker;
        return new LaunchPlan(port.Core, args, home, env, $"{Path.GetFileName(port.Core)} {args}");
    }

    // The output sizes a port takes (LARP_RESOLUTION).
    // shortcut: the lists written in VODKA 0.9 (Vodka Continued, Tequila) and 0.7 (BaysideVI); to read again when they change.
    public static string[] Resolutions(PortInfo port) => port.Def.Id == "bayside" ? Sizes07 : Sizes09;
    static readonly string[] Sizes09 =
    {
        "5120x2160", "5120x1440", "3840x2400", "3840x2160", "3840x1600", "3840x1080", "3440x1440", "2880x1920", "2880x1800", "2560x1600", "2560x1440", "2560x1080",
        "2160x1440", "1920x1200", "1920x1080", "1680x1050", "1664x936", "1600x1200", "1600x900", "1440x1080", "1440x900", "1280x960", "1280x800", "1280x720",
    };
    static readonly string[] Sizes07 = { "3840x2400", "3840x2160", "3440x1440", "2560x1600", "2560x1440", "1920x1200", "1920x1080", "1680x1050", "1664x936", "1280x800", "1280x720" };

    // The family draws 16:9 between black bars unless told to take the monitor's own shape (its built-in VI-Ultrawide):
    // on by itself on a screen wider than 16:9, unless the player chose.
    public static bool WiderThan16By9(int width, int height) => width * 9 > height * 16 * 1.05;
    public static bool Ultrawide(PortPrefs prefs) => prefs.Ultrawide ?? (Screen.PrimaryScreen is { Bounds: var b } && WiderThan16By9(b.Width, b.Height));

    // Starts the game hidden and hands every line it prints to log; done is called with the exit code.
    public static Process Start(PortInfo port, PortPrefs prefs, Action<string> log, Action<int> done)
    {
        var plan = Plan(port, prefs);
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
        proc.StandardInput.Close();  // nothing to type: a program that asks gets an end of input, not a hang
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return proc;
    }
}
