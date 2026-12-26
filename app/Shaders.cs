using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Solana;

// Shaders prepared before playing, so that the first minutes of a game do not stutter: "<program> prepare-shaders
// <game folder> --pipelines" (the Full mode of the ports' own launchers), which prints "PROGRESS <done>/<total>";
// stopping it is safe, what is done is kept. LarpMoreBetter does it in its own launcher.
static class Shaders
{
    public static bool Can(PortInfo port) => port.Def.Vodka;

    // VODKA 0.8.0: "Pass --console to offline shader preparation so Series S prepares the same pipelines it uses in game".
    // Vodka Continued has it; Tequila 0.7.1's prepare-shaders takes no console, BaysideVI is built on an older VODKA.
    static bool AsSeriesS(PortInfo port, PortPrefs prefs) => prefs.SeriesS && port.Def.Id == "continued";

    // What "prepared" was said of: this program, this driver and, where the port prepares for it, Series S. Another of
    // any makes them again.
    public static string Stamp(PortInfo port, Gpu gpu, PortPrefs prefs)
    {
        try { var core = new FileInfo(port.Core); return $"{core.Length}-{core.LastWriteTimeUtc.Ticks}-{gpu.Driver}" + (AsSeriesS(port, prefs) ? "-series-s" : ""); }
        catch (IOException) { return ""; }
    }

    // "none" (the port has no way Solana knows), "never", "ready" or "stale" (the port or the driver has changed since).
    // A port whose cache already holds shaders (prepared by its own launcher, or by playing: every port makes them by
    // itself) is not "never": Solana only knows what it prepared itself, and asked a player to prepare shaders his PC
    // had for weeks (19/12/2026). Preparing through Solana is a choice, never a requirement.
    // shortcut: "some shaders", not "all of them"; a port makes the missing ones as it plays.
    public static string State(PortInfo port, PortPrefs prefs, Gpu gpu) =>
        !Can(port) ? "none"
        : prefs.ShadersFor.Length == 0 ? (HasCache(port) ? "ready" : "never")
        : prefs.ShadersFor == Stamp(port, gpu, prefs) ? "ready" : "stale";

    internal static bool HasCache(PortInfo port)
    {
        var all = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try { return Ports.CacheDirs(port).Any(d => Directory.EnumerateFiles(d, "*", all).Any()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static LaunchPlan Plan(PortInfo port, PortPrefs prefs)
    {
        string home = Path.GetDirectoryName(port.Core)!;
        var env = new Dictionary<string, string> { ["LARP_GAME_DIR"] = prefs.GameDir, ["NO_COLOR"] = "1" };
        if (Directory.Exists(Path.Combine(home, "shader-replace"))) env["LARP_SHADER_REPLACE"] = Path.Combine(home, "shader-replace");
        string console = AsSeriesS(port, prefs) ? " --console series-s" : "";
        return new LaunchPlan(port.Core, $"prepare-shaders \"{prefs.GameDir}\" --pipelines{console}", home, env, $"{Path.GetFileName(port.Core)} prepare-shaders --pipelines{console}");
    }

    // "PROGRESS 128/9000" -> 1; null for any other line. Colours a port may print are dropped first.
    internal static int? Percent(string line)
    {
        var m = Regex.Match(Plain(line), @"\APROGRESS\s+(\d+)/(\d+)");
        return m.Success && long.Parse(m.Groups[2].Value) is > 0 and var total ? (int)Math.Min(100, long.Parse(m.Groups[1].Value) * 100 / total) : null;
    }

    internal static string Plain(string line) => Regex.Replace(line, @"\x1B\[[0-9;]*m", "").TrimEnd();

    // Runs the preparation to its end and returns the program's exit code. started is handed the process, so that
    // the caller can stop it.
    public static int Run(PortInfo port, PortPrefs prefs, Action<int> progress, Action<string> log, Action<Process> started)
    {
        var plan = Plan(port, prefs);
        var info = new ProcessStartInfo(plan.File, plan.Arguments)
        {
            WorkingDirectory = plan.WorkingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,  // a folder's accents
        };
        foreach (var (k, v) in plan.Env) info.Environment[k] = v;
        log("> " + plan.Display);
        using var proc = new Process { StartInfo = info };
        void Line(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (Percent(text) is { } percent) progress(percent);  // one every two seconds: not for the log
            else if (!Plain(text).StartsWith("containers   scanning", StringComparison.Ordinal)) log(Plain(text));  // nor its count of files, a line each
        }
        proc.OutputDataReceived += (_, e) => Line(e.Data);
        proc.ErrorDataReceived += (_, e) => Line(e.Data);
        if (!proc.Start()) throw new AppError("no_launcher");
        started(proc);
        proc.StandardInput.Close();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        proc.WaitForExit();
        return proc.ExitCode;
    }
}
