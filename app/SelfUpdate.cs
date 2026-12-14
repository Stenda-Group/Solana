using System.Diagnostics;
using System.Text.Json;

namespace Solana;

// Solana updates itself from its own site. At start, behind the page's splash (which shows how far the download is),
// a newer Solana.exe is downloaded, checked against the SHA-256 the site publishes for it, put in place of this exe,
// and started. Whatever goes wrong leaves the current exe as it is, and Solana opens.
// shortcut: the exe is not code-signed, so the site's SHA-256 over HTTPS is the only proof of origin; sign it and
// check the signature here if Solana is ever given out widely.
static class SelfUpdate
{
    // { "version": "1.2.3", "url": "<Site>download/Solana.exe", "sha256": "<64 hex>", "size": 12345 }
    public const string Feed = Api.Site + "download/version.json";
    public const string Asset = "Solana.exe";
    public const string RestartFlag = "--updated";  // given to the new exe: it does not look for an update again

    public sealed record Found(string Tag, string Url, string Digest, long Size);

    public static Version Current => typeof(SelfUpdate).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, v.Build) : new Version(0, 0, 0);

    // What to install from what the site announces: nothing unless it is newer, kept on Solana's own site, and
    // comes with its SHA-256 and its size.
    public static Found? Pick(JsonElement feed, Version current)
    {
        string tag = feed.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
        string url = feed.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
        string sha = feed.TryGetProperty("sha256", out var d) ? d.GetString() ?? "" : "";
        long size = feed.TryGetProperty("size", out var n) && n.TryGetInt64(out long bytes) ? bytes : 0;
        if (!System.Text.RegularExpressions.Regex.IsMatch(tag, @"\A\d+\.\d+\.\d+\z") || Catalog.ParseVersion(tag) <= current) return null;
        if (!url.StartsWith(Api.Site + "download/", StringComparison.Ordinal) || !System.Text.RegularExpressions.Regex.IsMatch(sha, @"\A[0-9a-fA-F]{64}\z") || size is < 1_000_000 or > 500_000_000) return null;
        return new Found(tag, url, sha.ToLowerInvariant(), size);
    }

    static JsonElement ReadFeed()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };  // without network Solana opens as usual
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Solana/" + Current.ToString(3));
        return JsonDocument.Parse(http.GetStringAsync(Feed).GetAwaiter().GetResult()).RootElement.Clone();
    }

    // A running exe cannot be overwritten, but it can be renamed: it steps aside and the new one takes its name.
    public static void Swap(string fresh, string target)
    {
        string old = target + ".old";
        File.Delete(old);
        File.Move(target, old);
        try { File.Move(fresh, target); }
        catch { File.Move(old, target); throw; }
    }

    // What an update left beside the exe: the previous exe, or a download that did not finish.
    public static void Clean(string target)
    {
        foreach (var suffix in new[] { ".old", ".new" })
            try { File.Delete(target + suffix); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // True when a newer version was installed and started: this process then ends. release frees what would keep
    // the new exe from opening (the single-instance lock); progress is given the version and the percent downloaded.
    // manual: asked from the settings, so a failure is said (AppError "update_failed") instead of passing quietly.
    public static bool Run(string[] args, Action release, Action<string, int> progress, bool manual = false)
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return false;
        Clean(exe);
        if (!manual && args.Contains(RestartFlag)) return false;
        try
        {
            if (Pick(ReadFeed(), Current) is not { } found) return false;
            progress(found.Tag, 0);
            Catalog.Download(found.Url, found.Digest, found.Size, exe + ".new", p => progress(found.Tag, p), minutes: 5);
            Swap(exe + ".new", exe);
            Note($"updated to {found.Tag}");
            release();
            // Through the shell, as a double-click would.
            Process.Start(new ProcessStartInfo(exe, RestartFlag) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is AppError or HttpRequestException or IOException or UnauthorizedAccessException
                                       or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            // No network, no release yet, a read-only folder: not worth a message, the next start tries again.
            Note("update skipped: " + (ex is AppError e ? $"{e.Code} {e.Detail}" : ex.Message));
            if (manual) throw new AppError("update_failed", ex is AppError a ? a.Code : ex.Message);
            Clean(exe);
            return false;
        }
    }

    static void Note(string text)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.AppFolder);
            File.AppendAllText(Path.Combine(AppSettings.AppFolder, "Solana.log"), $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  launcher: {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
