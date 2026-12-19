using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Solana;

// Shaders prepared before playing, so that the first minutes of a game do not stutter. Each port has its own way:
//   VODKA, BaysideVI: "vodka.exe prepare-shaders <game folder> --pipelines" (the Full mode of VODKA's own launcher),
//     which prints "PROGRESS <done>/<total>"; stopping it is safe, what is done is kept.
//   a port whose launch script has a -Preload switch (Funk Larp: 0 done, 2 failed, 3 incomplete): the script, with it;
//   LarpCity: "LARP_PRELOAD=1" on a normal start makes the pipelines the earlier games listed, then leaves; its
//     script clears every LARP_* variable, so it goes through a copy of the script (as another data folder does);
//   Darner: "darner preload", in its own window.
// Clancy and Jaxe do it in their own launcher. All but VODKA only know what an earlier game has shown them.
static class Shaders
{
    const string PreloadScript = @"bin\launch-preload.ps1";

    public static string? Way(PortInfo port) =>
        port.Def.Vodka ? "vodka"
        : port.Def.Id == "darner" ? "darner"
        : port.Script && Ports.ScriptSwitches(port).Contains("Preload") ? "switch"
        : port.Script && port.Def.Profiles ? "larp"
        : null;

    // VODKA 0.8.0: "Pass --console to offline shader preparation so Series S prepares the same pipelines it uses in game".
    // shortcut: VODKA itself only; BaysideVI (VODKA 0.7.3 underneath) gets it once its own version says it is built on 0.8.
    internal static bool ConsoleAware(PortInfo port) => port.Def.Id == "vodka" && Ports.VersionKey(port.Version) >= new Version(0, 8, 0);
    static bool AsSeriesS(PortInfo port, PortPrefs prefs) => prefs.SeriesS && ConsoleAware(port);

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
        Way(port) == null ? "none"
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
        string home = Path.GetDirectoryName(port.Core)!, dir = Ports.GameDir(port, prefs);
        switch (Way(port))
        {
            case "vodka":
                var env = new Dictionary<string, string> { ["LARP_GAME_DIR"] = dir, ["NO_COLOR"] = "1" };
                if (Directory.Exists(Path.Combine(home, "shader-replace"))) env["LARP_SHADER_REPLACE"] = Path.Combine(home, "shader-replace");
                string console = AsSeriesS(port, prefs) ? " --console series-s" : "";
                return new LaunchPlan(port.Core, $"prepare-shaders \"{dir}\" --pipelines{console}", home, env, $"{Path.GetFileName(port.Core)} prepare-shaders --pipelines{console}");
            case "darner":
                return new LaunchPlan(port.Core, "preload", port.Folder, new() { ["DARNER_GAME_DIR"] = dir }, "darner.exe preload") { Window = true };
            case "switch":
            case "larp":
                bool own = Way(port) == "switch";
                string script = own ? port.Def.Script! : PreloadScript;
                string tail = (own ? " -Preload" : "") + (prefs.SeriesS && Ports.ScriptSwitches(port).Contains("SeriesS") ? " -SeriesS" : "");
                return new LaunchPlan(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    $"-NoProfile -ExecutionPolicy Bypass -File \"{Path.Combine(port.Folder, script)}\"{tail}", port.Folder, new(),
                    $"powershell -NoProfile -ExecutionPolicy Bypass -File {script}{tail}");
            default: throw new AppError("unexpected", "shaders");
        }
    }

    // LarpCity's script with LARP_PRELOAD set, before the first variable it sets itself (so after it has cleared them).
    internal static string PreloadCopy(string script)
    {
        var first = Regex.Match(script, @"(?m)^\$env:LARP_DATA_DIR\s*=");
        if (!first.Success) throw new AppError("no_preload_hook");
        return script.Insert(first.Index, "$env:LARP_PRELOAD = '1'\r\n");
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
        if (Way(port) == "larp") Files.WriteText(Files.Guarded(port.Folder, PreloadScript), PreloadCopy(File.ReadAllText(port.ScriptPath)));
        var info = new ProcessStartInfo(plan.File, plan.Arguments) { WorkingDirectory = plan.WorkingDirectory, UseShellExecute = false };
        if (!plan.Window) (info.CreateNoWindow, info.RedirectStandardOutput, info.RedirectStandardError, info.RedirectStandardInput) = (true, true, true, true);
        // VODKA writes UTF-8 (a folder's accents); a script writes in the console's own code page.
        if (Way(port) == "vodka") info.StandardOutputEncoding = info.StandardErrorEncoding = System.Text.Encoding.UTF8;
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
        if (!plan.Window)
        {
            proc.StandardInput.Close();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
        }
        proc.WaitForExit();
        return proc.ExitCode;
    }
}
