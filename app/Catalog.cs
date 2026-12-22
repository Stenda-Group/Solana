using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Solana;

// The graphics card of this PC. Vendor: nvidia, amd, intel or other. Series: 20, 30, 40, 50 for a GeForce RTX, else 0.
sealed record Gpu(string Name, string Vendor, int VramMb, int Series)
{
    public bool Rtx => Series > 0;
    // The LarpCity package made for this card.
    public string Variant => Vendor switch { "amd" => "amd", "intel" => "arc", _ => "nvidia" };
    public string Driver { get; init; } = "";  // its driver's version as Windows writes it ("32.0.15.7283"), "" when unread
}

// A port that can be downloaded: one archive of one GitHub release, with the SHA-256 GitHub publishes for it.
sealed record Offer(string Id, string Name, string Tag, string Variant, bool Prerelease, string Url, string Digest,
    long Size, string Page, bool Supported, bool Recommended)
{
    public string Notes { get; init; } = "";  // the release's own text (Markdown), shown before an install
}

// What is published on GitHub for each port, what suits this PC, and how to install it.
// Nothing here is the launcher's opinion: the rules are the projects' own (their README and release notes).
//   LarpCity (larpcity/larp): one FULL archive per card family - NVIDIA in the stable release, AMD beside it,
//     Intel Arc as a test pre-release. "series-s for 8-12 GB of video memory, series-x for 16 GB and more."
//   VODKA (git.vodka.build/skuza/vodka): "built and tested on NVIDIA only", a GeForce RTX is required.
//   CNF's original larp publishes source code only: there is nothing to download, it is only detected.
static class Catalog
{
    const string StreamlineRepo = "NVIDIA-RTX/Streamline";
    public static readonly string[] StreamlineFiles =
        { "sl.interposer.dll", "sl.common.dll", "sl.dlss_g.dll", "sl.reflex.dll", "sl.pcl.dll", "nvngx_dlssg.dll" };
    static readonly HttpClient Http = Client();
    static readonly object CacheLock = new();
    static (DateTime at, string variant, List<Offer> offers, List<string> failed)? _cache;

    static HttpClient Client()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Solana/1.0");
        return http;
    }

    // ---------------------------------------------------------------- this PC

    // Read from the display adapters' registry keys (no WMI): the card with the most video memory.
    public static Gpu DetectGpu()
    {
        Gpu best = new("", "other", 0, 0);
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var name in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (!Regex.IsMatch(name, @"\A\d{4}\z")) continue;
                using var key = cls!.OpenSubKey(name);
                if (key?.GetValue("DriverDesc") is not string desc) continue;
                long bytes = key.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l, int i => (uint)i, byte[] { Length: >= 8 } b => BitConverter.ToInt64(b, 0), _ => 0,
                };
                var gpu = Describe(desc, (int)(bytes / 1048576)) with { Driver = key.GetValue("DriverVersion") as string ?? "" };
                if (best.Name.Length == 0 || gpu.VramMb > best.VramMb) best = gpu;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return best;
    }

    public static Gpu Describe(string name, int vramMb)
    {
        string vendor = Regex.IsMatch(name, "nvidia|geforce|rtx|gtx", RegexOptions.IgnoreCase) ? "nvidia"
            : Regex.IsMatch(name, @"\bamd\b|radeon", RegexOptions.IgnoreCase) ? "amd"
            : Regex.IsMatch(name, @"intel|\barc\b", RegexOptions.IgnoreCase) ? "intel" : "other";
        var rtx = Regex.Match(name, @"RTX\s*(\d)0\d\d", RegexOptions.IgnoreCase);
        return new Gpu(name, vendor, vramMb, vendor == "nvidia" && rtx.Success ? int.Parse(rtx.Groups[1].Value) * 10 : 0);
    }

    // The console the game is told it runs on: LarpCity's guide gives Series X to cards with 16 GB and more.
    // 15.5 GB: a "16 GB" card reports a little less.
    public static bool AdviseSeriesS(Gpu gpu) => gpu.VramMb > 0 && gpu.VramMb < 15_872;

    // LarpCity's frame-generation table: what works on which card without adding anything.
    public static string AdviseFrameGeneration(Gpu gpu) => gpu.Series switch { >= 50 => "dlss6", 40 => "dlss2", _ => "fsr" };

    // ---------------------------------------------------------------- what GitHub publishes

    // How this PC's card gets on with a family, by its own README: "ok", "experimental", "untested" or "no".
    //   LarpCity: one package per card family (NVIDIA, AMD, Intel Arc).
    //   VODKA: "built and tested on NVIDIA only", a GeForce RTX is required.
    //   VIctory Bogdy 2.1: "AMD Radeon is tested in play; NVIDIA is experimental".
    //   Clancy: NVIDIA (with its shader-heap step), AMD and Intel.
    //   Funk Larp: built and tuned on a GeForce RTX; nothing said of the other cards.
    //   larp-amd: "runs well on AMD Radeon cards (RX 6000, RX 7000, RX 9000), and it works on NVIDIA and Intel
    //     too"; "RX 5000, Vega or GTX 10 cards: not supported: mesh shaders are needed (RX 6000 / RTX 2000 or newer)".
    public static string Fit(PortDef def, Gpu gpu) => def.Id switch
    {
        "larpcity" => gpu.Vendor is "nvidia" or "amd" or "intel" ? "ok" : "untested",
        // VODKA 0.7.0: "Experimental AMD Radeon support", for Radeon RDNA 2 and newer.
        // shortcut: every Radeon is told "experimental", those older than the RX 6000 too; read the model if one asks.
        "vodka" => gpu.Rtx ? "ok" : gpu.Vendor == "amd" ? "experimental" : "no",
        // BaysideVI 4.0.0: VODKA 0.7.3 with fixes for the RX 9000, measured by its author on an RX 9070 XT only.
        "bayside" => gpu.Vendor == "amd" ? (Regex.IsMatch(gpu.Name, @"\bRX\s*9\d{3}", RegexOptions.IgnoreCase) ? "ok" : "experimental") : gpu.Rtx ? "untested" : "no",
        "victory" => gpu.Vendor == "amd" ? "ok" : gpu.Vendor == "nvidia" ? "experimental" : "untested",
        "clancy" => gpu.Vendor is "nvidia" or "amd" or "intel" ? "ok" : "untested",
        "funk" => gpu.Rtx ? "ok" : "untested",
        // LarpMoreBetter 0.8: made on NVIDIA RTX (DLSS, Ray Reconstruction); FSR and XeSS are in its package and its
        // guides carry Radeon and Arc fixes, but promise nothing on them.
        "lmb" => gpu.Rtx ? "ok" : gpu.Vendor is "amd" or "intel" ? "experimental" : "untested",
        // Jaxe: "tuned for AMD Radeon cards (RX 6000 and newer)", with an NVIDIA profile in its launcher.
        "jaxe" => gpu.Vendor == "amd" ? (Regex.Match(gpu.Name, @"\bRX\s*(\d)\d{3}\b", RegexOptions.IgnoreCase) is { Success: true } j && j.Groups[1].Value[0] >= '6' ? "ok" : "untested") : "untested",
        "larpamd" => gpu.Rtx || (gpu.Vendor == "intel" && Regex.IsMatch(gpu.Name, @"\bArc\b", RegexOptions.IgnoreCase)) ? "ok"
            : Regex.IsMatch(gpu.Name, @"\bVega\b|\bGTX\s*10\d\d", RegexOptions.IgnoreCase) ? "no"
            : gpu.Vendor == "amd" && Regex.Match(gpu.Name, @"\bRX\s*(\d{3,4})", RegexOptions.IgnoreCase) is { Success: true } rx ? (rx.Groups[1].Value is { Length: 4 } n && n[0] >= '6' ? "ok" : "no")
            : "untested",
        _ => "untested",
    };

    // The archive of a release to install for this PC: the family's Windows package (LarpCity: the card's own).
    internal static Regex AssetOf(PortDef def, Gpu gpu, string kind = "FULL") => new(def.Id switch
    {
        "larpcity" => gpu.Variant == "nvidia" ? $@"\Alarp-v[\d.]+-windows(-nvidia)?-{kind}\.zip\z" : $@"\Alarp-v[\d.]+-{gpu.Variant}-windows-{gpu.Variant}-{kind}\.zip\z",
        "vodka" => @"\Avodka-win64\.zip\z",
        "victory" => @"\Avictory-bogdy-v[\w.]+-windows-x64[\w.-]*\.zip\z",
        "clancy" => @"\AClancy-[\d.]+\.zip\z",
        // Funk Larp 1.6.2: "AMD users: grab the -amd- zip"; the longest name that suits is the one taken (Pick).
        "funk" => gpu.Vendor == "amd" ? @"\Afunk-larp-v[\w.]+?(-amd)?-win64\.zip\z" : @"\Afunk-larp-v[\w.]+-win64\.zip\z",
        "larpamd" => @"\Alarp-amd-[\d.]+\.zip\z",
        "bayside" => @"\ABaysideVI-v([4-9]|\d\d)\.[\d.]+-win64\.zip\z",  // from 4.0.0: before, it was larp-amd's layout
        "lmb" => @"\ALarpMoreBetter-[\d.]+\.zip\z",  // not the "-dropin-from-..." one, which is no whole package
        "jaxe" => @"\Ajaxe-v[\d.]+\.zip\z",
        _ => @"\A\z",
    }, RegexOptions.IgnoreCase);

    // The order the page shows them in. Left out since December 2026: larp-amd (closed with GitHub's copy of
    // LarpCity, published nowhere else) and VIctory Bogdy (now a split archive behind its own launcher); a folder
    // of theirs already on the PC is still recognised and started.
    public static readonly string[] Listed = { "larpcity", "vodka", "lmb", "clancy", "funk", "jaxe", "bayside" };

    // Where a family publishes: GitHub ("owner/name") or a forge of its own ("host/owner/name": Forgejo, where the
    // projects went when GitHub closed LarpCity and its forks in December 2026). Several, apart by '|', are asked
    // in that order: VODKA is on its own forge since GitHub closed it (22 December 2026), GTAHub keeps a mirror.
    internal sealed record Source(string Host, string Path)
    {
        public bool GitHub => Host == "github.com";
        public string Web => $"https://{Host}/{Path}";
        public string Api(bool latest) => GitHub
            ? $"https://api.github.com/repos/{Path}/releases" + (latest ? "/latest" : "?per_page=12")
            : $"https://{Host}/api/v1/repos/{Path}/releases" + (latest ? "/latest" : "?limit=12");
    }

    internal static Source[] Sources(PortDef def) => def.Repo.Split('|', StringSplitOptions.RemoveEmptyEntries)
        .Select(r => r.Count(c => c == '/') >= 2 ? new Source(r[..r.IndexOf('/')], r[(r.IndexOf('/') + 1)..]) : new Source("github.com", r)).ToArray();

    // The project's own page, "" for a family that publishes nothing.
    public static string Page(PortDef def) => Sources(def).FirstOrDefault()?.Web ?? "";

    // A family's releases from the first place that answers; when none does, the last answer one of them gave.
    internal static (JsonElement feed, Source source) Feed(PortDef def, bool latest)
    {
        var sources = Sources(def);
        Exception? error = null;
        foreach (var s in sources)
            try { return (Get(s.Api(latest), stale: false), s); }
            catch (Exception ex) when (ex is AppError or HttpRequestException or IOException or JsonException or OperationCanceledException) { error = ex; }
        foreach (var s in sources)
            if (Saved(FeedFile(s.Api(latest))) is { } last) return (last, s);
        throw error ?? new AppError("feed", def.Name);
    }

    // Of a release's files, the one for this PC: where two suit (Funk Larp's plain and -amd- archives for a Radeon),
    // the longer name is the more specific.
    static (string url, string digest, long size)? Pick(JsonElement release, Regex pattern, Source source, string tag) =>
        release.GetProperty("assets").EnumerateArray().Where(a => pattern.IsMatch(a.GetProperty("name").GetString() ?? ""))
            .OrderByDescending(a => a.GetProperty("name").GetString()!.Length).Select(a => Asset(source, tag, a, release)).FirstOrDefault(a => a != null);

    // The latest stable release of one family, or null when it carries nothing for this PC.
    public static Offer? Latest(PortDef def, Gpu gpu)
    {
        var (release, source) = Feed(def, latest: true);
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        if (Pick(release, AssetOf(def, gpu), source, tag) is not { } a) return null;
        return new Offer(def.Id, def.Name, tag, gpu.Variant, false, a.url, a.digest, a.size, $"{source.Web}/releases/tag/{tag}",
            Fit(def, gpu) != "no", false) { Notes = release.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "" };
    }

    // Every family's latest release. One that cannot be read (GitHub down, a renamed archive) is left out and named
    // in failed: the others still show. Kept 20 minutes: GitHub allows 60 questions an hour to an anonymous PC.
    public static (List<Offer> offers, List<string> failed) Offers(Gpu gpu)
    {
        lock (CacheLock)
            if (_cache is { } c && c.variant == gpu.Variant && DateTime.UtcNow - c.at < TimeSpan.FromMinutes(20)) return (c.offers, c.failed);
        var offers = new List<Offer>();
        var failed = new List<string>();
        foreach (var def in Listed.Select(Ports.DefById))
        {
            try { if (Latest(def, gpu) is { } offer) offers.Add(offer); else failed.Add(def.Name); }
            catch (Exception ex) when (ex is AppError or HttpRequestException or IOException or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException) { failed.Add(def.Name); }
        }
        // The first family that suits the card is the one advised.
        if (offers.FindIndex(o => Fit(Ports.DefById(o.Id), gpu) == "ok") is >= 0 and var best) offers[best] = offers[best] with { Recommended = true };
        lock (CacheLock) if (offers.Count > 0) _cache = (DateTime.UtcNow, gpu.Variant, offers, failed);
        return (offers, failed);
    }

    public static Offer? Offer(string id, Gpu gpu) => Offers(gpu).offers.FirstOrDefault(o => o.Id == id);

    // ---------------------------------------------------------------- earlier versions

    // One release of a family. Offer: its package for this PC, or null when it has none or when GitHub publishes no
    // SHA-256 for it (older releases): what cannot be verified is not installed, as for the latest one.
    public sealed record Release(string Tag, string Date, bool Prerelease, Offer? Offer);

    // The family's recent releases, newest first. Asked only when the user opens the list, and kept 20 minutes (Api).
    public static List<Release> Releases(PortDef def, Gpu gpu)
    {
        try { var (feed, source) = Feed(def, latest: false); return ReadReleases(def, gpu, feed, source); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException)
        {
            throw new AppError("feed", def.Name);
        }
    }

    internal static List<Release> ReadReleases(PortDef def, Gpu gpu, JsonElement feed, Source? from = null)
    {
        var source = from ?? Sources(def)[0];
        var pattern = AssetOf(def, gpu);
        var list = new List<Release>();
        foreach (var release in feed.EnumerateArray())
        {
            string tag = release.GetProperty("tag_name").GetString() ?? "";
            // A tag is written in the port's stamp and shown: only the plain ones are taken.
            if (!Regex.IsMatch(tag, @"\A[\w.-]{1,40}\z") || (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)) continue;
            bool pre = release.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
            Offer? offer = Pick(release, pattern, source, tag) is { } a
                ? new Offer(def.Id, def.Name, tag, gpu.Variant, pre, a.url, a.digest, a.size, $"{source.Web}/releases/tag/{tag}", Fit(def, gpu) != "no", false) : null;
            list.Add(new Release(tag, release.TryGetProperty("published_at", out var date) ? date.GetString() ?? "" : "", pre, offer));
        }
        return list;
    }

    // "v0.7.3" and "0.7.3" are one version.
    public static bool SameVersion(string tag, string version) =>
        version.Length > 0 && (tag.TrimStart('v').Equals(version.TrimStart('v'), StringComparison.OrdinalIgnoreCase)
            || (ParseVersion(tag) is var v && v == ParseVersion(version) && v != new Version(0, 0, 0)));

    // After the user installs a version by hand: the tag the automatic update must not put back by itself. It is the
    // latest release while the chosen one is older; choosing the latest (or a newer pre-release) holds nothing.
    public static string HoldAfter(string installed, string latest) =>
        latest.Length > 0 && ParseVersion(installed) < ParseVersion(latest) ? latest : "";

    // The version the port was before its last change: each update names its backup folder <Kind>-<version>-<date>.
    public static string PreviousVersion(string backups, string kind, string installed)
    {
        try
        {
            return Directory.GetDirectories(backups).Select(d => Regex.Match(Path.GetFileName(d), $@"\A{Regex.Escape(kind)}-(.+)-(\d{{8}}-\d{{6}})\z"))
                .Where(m => m.Success && !SameVersion(m.Groups[1].Value, installed)).OrderByDescending(m => m.Groups[2].Value, StringComparer.Ordinal)
                .Select(m => m.Groups[1].Value).FirstOrDefault() ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // What GitHub last answered to a question, kept in the app's folder; within: only if it is that recent.
    internal static JsonElement? Saved(string file, TimeSpan? within = null)
    {
        try
        {
            if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > within) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // GitHub allows 60 questions an hour to an anonymous address: an answer is kept 20 minutes, from one start of
    // Solana to the next, and when GitHub refuses or is away the last one it gave is used.
    internal static JsonElement Api(string path, int seconds = 30) => Get("https://api.github.com/repos/" + path, stale: true, seconds);

    static string FeedFile(string url, string ext = ".json") => Path.Combine(AppSettings.AppFolder, "feeds",
        Regex.Replace(Regex.Replace(url, @"\Ahttps://(api\.github\.com/repos/)?", ""), "[^A-Za-z0-9.-]", "_") + ext);

    // stale: when the place does not answer, its last answer will do (a family with several places asks the next first).
    internal static JsonElement Get(string url, bool stale, int seconds = 30)
    {
        string file = FeedFile(url);
        if (Saved(file, TimeSpan.FromMinutes(20)) is { } recent) return recent;
        try
        {
            byte[] body = Fetch(url, seconds, 8 * 1024 * 1024);
            using var doc = JsonDocument.Parse(body);
            Keep(file, body);
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (stale && ex is AppError or HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            if (stale && Saved(file) is { } last) return last;
            throw;
        }
    }

    internal static byte[] Fetch(string url, int seconds, int most)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd(url.StartsWith("https://api.github.com/", StringComparison.Ordinal) ? "application/vnd.github+json" : "*/*");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var response = Http.Send(request, deadline.Token);
        // 451 is GitHub's answer for a project closed on a rights holder's notice.
        if (!response.IsSuccessStatusCode) throw new AppError("feed", $"{request.RequestUri!.Host} {(int)response.StatusCode}");
        byte[] body = response.Content.ReadAsByteArrayAsync(deadline.Token).GetAwaiter().GetResult();
        if (body.Length > most) throw new AppError("feed", "larger than expected");
        return body;
    }

    static void Keep(string file, byte[] body)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file, body); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // An archive is taken only from the release it belongs to, and only with the SHA-256 GitHub computed for it.
    internal static (string url, string digest, long size)? Asset(string repo, string tag, JsonElement asset)
    {
        string name = asset.GetProperty("name").GetString() ?? "", url = asset.GetProperty("browser_download_url").GetString() ?? "";
        string? digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
        long size = asset.GetProperty("size").GetInt64();
        if (url != $"https://github.com/{repo}/releases/download/{tag}/{name}" || digest == null ||
            !Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z", RegexOptions.IgnoreCase) || size is <= 0 or > 1024L * 1024 * 1024) return null;
        return (url, digest[7..], size);
    }

    // The same on a forge, which computes nothing: the SHA-256 is the one the release lists for the file
    // (SHA256SUMS.txt beside it). A file its list does not name, or a release with no list, is refused.
    internal static (string url, string digest, long size)? Asset(Source source, string tag, JsonElement asset, JsonElement release, Func<string, string>? read = null)
    {
        if (source.GitHub) return Asset(source.Path, tag, asset);
        string name = asset.GetProperty("name").GetString() ?? "", url = asset.GetProperty("browser_download_url").GetString() ?? "";
        long size = asset.GetProperty("size").GetInt64();
        string home = $"{source.Web}/releases/download/{tag}/";
        if (url != home + name || size is <= 0 or > 1024L * 1024 * 1024) return null;
        var list = release.GetProperty("assets").EnumerateArray().FirstOrDefault(a => Regex.IsMatch(a.GetProperty("name").GetString() ?? "", @"sha256.*\.txt\z", RegexOptions.IgnoreCase)
            && a.GetProperty("browser_download_url").GetString() == home + a.GetProperty("name").GetString());
        if (list.ValueKind == JsonValueKind.Undefined) return null;
        string text;
        try { text = (read ?? Text)(list.GetProperty("browser_download_url").GetString()!); }
        catch (Exception ex) when (ex is AppError or HttpRequestException or IOException or OperationCanceledException) { return null; }
        return ReadSums(text).TryGetValue(name, out var digest) ? (url, digest, size) : null;
    }

    // A small text a release publishes (its SHA-256 list), kept like a feed.
    static string Text(string url)
    {
        string file = FeedFile(url, ".txt");
        try { if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(20)) return File.ReadAllText(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        byte[] body = Fetch(url, 30, 256 * 1024);
        Keep(file, body);
        return System.Text.Encoding.UTF8.GetString(body);
    }

    // "<64 hex digits>  <file name>" a line (sha256sum's format, a '*' before the name for binary mode).
    internal static Dictionary<string, string> ReadSums(string text)
    {
        var sums = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
            if (Regex.Match(line, @"\A\s*([0-9A-Fa-f]{64})\s+\*?(.+?)\s*\z") is { Success: true } m) sums[m.Groups[2].Value] = m.Groups[1].Value;
        return sums;
    }

    // ---------------------------------------------------------------- download and install

    // Where a package is taken from: the family's mirrors, then the place that announced it. VODKA's own forge gave
    // 7 KB/s the day GitHub closed the project, its mirror 12 MB/s; whoever sends it, the SHA-256 is the announced one.
    internal static string[] PackageUrls(Offer offer) => Sources(Ports.DefById(offer.Id)).Skip(1)
        .Select(s => $"{s.Web}/releases/download/{offer.Tag}/{offer.Url[(offer.Url.LastIndexOf('/') + 1)..]}").Append(offer.Url).Distinct().ToArray();

    static void Download(Offer offer, string destination, Action<int> progress)
    {
        var urls = PackageUrls(offer);
        foreach (var url in urls[..^1])
            try { Download(url, offer.Digest, offer.Size, destination, progress); return; }
            catch (Exception ex) when (ex is AppError or HttpRequestException or IOException or OperationCanceledException) { File.Delete(destination); }
        Download(urls[^1], offer.Digest, offer.Size, destination, progress);
    }

    public static void Download(string url, string digest, long size, string destination, Action<int> progress, int minutes = 30)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(minutes));
        using var response = Http.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (!response.IsSuccessStatusCode) throw new AppError("download", $"{(int)response.StatusCode}");
        using var remote = response.Content.ReadAsStream(deadline.Token);
        using var local = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[256 * 1024];
        long total = 0;
        int count, last = -1;
        while ((count = remote.Read(buffer, 0, buffer.Length)) != 0)
        {
            total += count;
            if (total > size) throw new AppError("download", "larger than announced");
            hash.AppendData(buffer, 0, count);
            local.Write(buffer, 0, count);
            int percent = (int)(total * 100 / size);
            if (percent != last) progress(last = percent);
        }
        Activity.Note("download", new { url, size, complete = total == size });
        if (total != size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new AppError("download", "the file is not the one published");
    }

    // Unpacks an archive into an empty folder. An archive that is one folder (Larp\...) gives that folder's content.
    // Names that would leave the folder, links and oversized archives are refused.
    public static void Extract(string zip, string target)
    {
        using var archive = ZipFile.OpenRead(zip);
        if (archive.Entries.Count > 20_000 || archive.Entries.Sum(e => e.Length) > 4L * 1024 * 1024 * 1024) throw new AppError("archive", "larger than expected");
        // Some packages are zipped by a Windows tool that writes '\' between folders (Funk Larp 1.6.2): the same thing.
        static string Name(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');
        var files = archive.Entries.Where(e => !Name(e).EndsWith('/')).ToList();
        // One folder, perhaps with a text note beside it (INSTALL-UPDATE.txt): the folder is the package.
        var folders = files.Where(e => Name(e).Contains('/')).Select(e => Name(e).Split('/')[0]).Distinct().ToList();
        var loose = files.Where(e => !Name(e).Contains('/')).ToList();
        string? prefix = folders.Count == 1 && (loose.Count == 0 || (loose.Count == 1 && loose[0].FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            ? folders[0] + "/" : null;
        Directory.CreateDirectory(target);
        foreach (var entry in files)
        {
            string name = Name(entry);
            if (name.Contains(':') || name.Split('/').Any(part => part is "" or "." or "..") ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new AppError("archive", name);
            if (prefix != null) { if (!name.StartsWith(prefix)) continue; name = name[prefix.Length..]; }
            string path = Files.Guarded(target, name.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: false);
        }
    }

    // Downloads the port into a new folder under parent and returns that folder.
    public static string Install(Offer offer, string parent, Action<int> progress)
    {
        string target = Path.Combine(parent, offer.Name);
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) target = Path.Combine(parent, $"{offer.Name}-{offer.Tag}");
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) throw new AppError("folder_taken", target);
        string zip = Path.Combine(Path.GetTempPath(), $"solana-{Guid.NewGuid():N}.zip");
        try
        {
            Download(offer, zip, progress);
            progress(100);
            Extract(zip, target);
        }
        finally { File.Delete(zip); }
        if (Ports.Inspect(target) == null) throw new AppError("archive", "no port inside");
        Ports.WriteStamp(target, offer.Id, offer.Tag);
        return target;
    }

    // ---------------------------------------------------------------- optional extras (MFG Unlocker, Intel XeSS)

    public sealed record Extra(string Id, string Label, string Folder, string Url, string ZipSha, long Size, (string Name, string Source, string Sha)[] Files);

    // No port ships these (their licences forbid it): each comes from its publisher's own release, on request.
    // Releases and SHA-256 are the ones VODKA's scripts\get-runtimes.ps1 pins; LarpCity's frame-generation.md names
    // the same MFG Unlocker. The unlocker's DLL is unsigned: its SHA-256 is the only check there is.
    // shortcut: pinned releases (MFG Unlocker 1.7.3, XeSS SDK 3.0.2), change these lines when the ports name newer ones.
    public static readonly Extra Mfg = new("mfg", "MFG Unlocker 1.7.3", "mfg",
        "https://github.com/dashdogy/MFG-Unlocker/releases/download/v1.7.3/MFGUnlocker-v1.7.3.zip",
        "004A22747FD00AA0EA906B5D9A6F2F7EF35578631B7F3849DA73CBA811CD1222", 5_365_303,
        new[] { ("MFGUnlocker.dll", "MFGUnlocker.dll", "AE31D1D40AD47C017E7A61C94B40EE828475EBC544BF4A84711C70B7FA46DB7C") });

    public static readonly Extra Xess = new("xess", "Intel XeSS 3.0.2", "xess",
        "https://github.com/intel/xess/releases/download/v3.0.2/XeSS_SDK_3.0.2.zip",
        "88B8A373F30E33F3558A77A93E634F11B8132FC3047EA1A8EDEEAD32B8471990", 76_839_749,
        new[]
        {
            ("libxess.dll", "bin/libxess.dll", "251659DD84A3E84DE67C886A4186E01F3ECA49B00641906FE38BB6B807E5D5B7"),
            ("libxess_fg.dll", "bin/libxess_fg.dll", "EC5E0C65E075570C6EDE72618BB666D0BE0C2E10B2EA9762C0FE8CB8E375AB27"),
            ("libxell.dll", "bin/libxell.dll", "D2030DCD694FDA8F2EC7E044B13E6DB8F0B56D4BA9113A5EFAD334E3F3DED8C7"),
            ("LICENSE.txt", "LICENSE.txt", "784BE42C39A4A4D03CF85D88E15E59D75828FCA773CE45B8DBFFFBD7EAF208DF"),
        });

    // DLSS 5 Neural Rendering (VODKA 0.7.3 and later): the model no port ships. Archive, files and SHA-256 are the
    // ones VODKA's own launcher pins behind "Get Runtimes". RTX 50: NVIDIA's signed model, in dlss\. RTX 20/30/40:
    // the unsigned openNR build, in dlss-nr-compat\ (VODKA checks its SHA-256 again before loading it).
    // shortcut: the whole 711 MB archive is downloaded for one file, as VODKA does; a ranged read would skip its SHA-256.
    const string NrUrl = "https://github.com/ShyVortex/dlss-unlocked/releases/download/NR-v0.10.11/dlss-unlocked-standalone-NR-v0.10.11.zip";
    const string NrSha = "CCDAEED76F8A1CF4247909B11635B79AA23A727012A7BAF867C8B4796F7488E4";
    public static readonly Extra Nr = new("nr", "DLSS 5 Neural Rendering 310.9.16", "dlss", NrUrl, NrSha, 745_405_590,
        new[] { ("nvngx_dlssnr.dll", "*dlssnr.dll", "2BC19BC09A7B89DD44F73E2AC0108FCC586E2154BDD0830F242F4F040E28789F") });
    // "*": the archive holds three files of that name (the signed one under OptiScaler/streamline); the SHA-256
    // VODKA pins says which is which, so no place in the archive is trusted.
    public static readonly Extra NrCompat = new("nr", "DLSS 5 Neural Rendering 310.9.16 (openNR)", "dlss-nr-compat", NrUrl, NrSha, 745_405_590,
        new[] { ("nvngx_dlssnr.dll", "*dlssnr.dll", "CDFA6C1EC784867182164C7836F324F087B5C9F374D0C9FE46F54999FEABF3ED") });
    public static Extra NrFor(Gpu gpu) => gpu.Series >= 50 ? Nr : NrCompat;

    // Offered where it can work: a GeForce RTX, and a VODKA whose program names the file it would load.
    public static bool ReadsNr(PortInfo port, Gpu gpu) =>
        port.Def.Vodka && gpu.Rtx && Mentions(port.Core, gpu.Series >= 50 ? "nvngx_dlssnr.dll" : "dlss-nr-compat");

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Mentioned = new();
    static bool Mentions(string program, string name)
    {
        try
        {
            var info = new FileInfo(program);
            return Mentioned.GetOrAdd($"{program}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{name}",
                _ => File.ReadAllBytes(program).AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(name)) >= 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Where the ports look: mfg\ and xess\ beside their program (LarpCity: bin\mfg, VODKA: mfg and xess).
    public static string ExtraDir(PortInfo port, Extra extra) => Path.Combine(Path.GetDirectoryName(port.Core)!, extra.Folder);

    public static bool ExtraInstalled(PortInfo port, Extra extra) => extra.Files.All(f => File.Exists(Path.Combine(ExtraDir(port, extra), f.Name)));

    // shortcut: by name. Only VODKA reads XeSS (upscaler and frame generation); larp.exe 1.3.0 holds no XeSS code.
    public static bool ReadsXess(PortInfo port) => port.Def.Vodka;

    public static void InstallExtra(PortInfo port, Extra extra, Action<int> progress, Action<string> log)
    {
        if (ExtraInstalled(port, extra)) return;
        string zip = Path.Combine(Path.GetTempPath(), $"solana-{Guid.NewGuid():N}.zip"), stage = zip + ".d";
        try
        {
            // The time allowed follows the size: half an hour, or what a 1 Mbit/s line needs.
            Download(extra.Url, extra.ZipSha, extra.Size, zip, progress, minutes: (int)Math.Max(30, extra.Size / (8L << 20)));
            Unpack(zip, extra, stage);
            string dir = ExtraDir(port, extra);
            Directory.CreateDirectory(dir);
            foreach (var (name, _, _) in extra.Files) File.Copy(Path.Combine(stage, name), Path.Combine(dir, name), overwrite: true);
            log($"{extra.Label} -> {dir}");
        }
        finally
        {
            File.Delete(zip);
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    // Each file of an extra out of its archive, kept only with the SHA-256 pinned for it.
    internal static void Unpack(string zip, Extra extra, string stage)
    {
        Directory.CreateDirectory(stage);
        using var archive = ZipFile.OpenRead(zip);
        foreach (var (name, source, sha) in extra.Files)
        {
            // "*suffix": any entry that ends so; the SHA-256 says which one it is.
            var entries = archive.Entries.Where(e => source.StartsWith('*') ? e.FullName.EndsWith(source[1..], StringComparison.OrdinalIgnoreCase) : e.FullName == source);
            string staged = Path.Combine(stage, name);
            bool found = false;
            foreach (var entry in entries)
            {
                entry.ExtractToFile(staged, overwrite: true);
                if (found = Files.Hash(staged).Equals(sha, StringComparison.OrdinalIgnoreCase)) break;
            }
            if (!found) throw new AppError("archive", name);
        }
    }

    // Takes an extra's own files out, and its folder with them when nothing else is left in it.
    public static void RemoveExtra(PortInfo port, Extra extra)
    {
        string dir = ExtraDir(port, extra);
        if (!Directory.Exists(dir)) return;
        foreach (var (name, _, _) in extra.Files) File.Delete(Path.Combine(dir, name));
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }

    // ---------------------------------------------------------------- VI-Ultrawide (menus and HUD on a screen that is not 16:9)

    // outcome's mod, one dxgi.dll beside the port's program (VODKA has it built in). Its repository names no licence,
    // so it is never shipped: it comes from the author's latest release, at the user's request, with GitHub's SHA-256.
    const string UltrawideRepo = "outcome/VI-Ultrawide";
    public static string UltrawideDll(PortInfo port) => Path.Combine(Path.GetDirectoryName(port.Core)!, "dxgi.dll");

    // Off: the DLL steps aside under another name, nothing is deleted. On: the one put aside comes back, whatever
    // its version (it may be the user's own); only without it is the latest release downloaded.
    public static void SetUltrawideDll(PortInfo port, bool on, Action<int> progress, Action<string> log)
    {
        string dll = UltrawideDll(port), aside = dll + ".off";
        if (!on) { if (File.Exists(dll)) File.Move(dll, aside, overwrite: true); return; }
        if (File.Exists(dll)) return;
        if (File.Exists(aside)) { File.Move(aside, dll); return; }
        var release = Api(UltrawideRepo + "/releases/latest");
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
            if (asset.GetProperty("name").GetString() == "dxgi.dll" && Asset(UltrawideRepo, tag, asset) is { } a)
            {
                string part = dll + ".part";
                File.Delete(part);
                try { Download(a.url, a.digest, a.size, part, progress, minutes: 5); File.Move(part, dll); }
                finally { File.Delete(part); }
                log($"VI-Ultrawide {tag} -> {dll}");
                return;
            }
        throw new AppError("download", "VI-Ultrawide");
    }

    // ---------------------------------------------------------------- NVIDIA Streamline (frame generation through Streamline)

    public static string StreamlineDir(PortInfo port) => Path.Combine(Path.GetDirectoryName(port.Core)!, "streamline");

    public static bool StreamlineInstalled(PortInfo port) => StreamlineFiles.All(n => File.Exists(Path.Combine(StreamlineDir(port), n)));

    // The six NVIDIA files, from NVIDIA's own release: no port may ship them. VODKA has its own verified downloader
    // (scripts\get-runtimes.ps1); for the others the launcher takes them out of NVIDIA's Streamline SDK archive.
    public static void InstallStreamline(PortInfo port, Action<int> progress, Action<string> log)
    {
        if (StreamlineInstalled(port)) return;
        if (HasRuntimeScript(port)) { GetRuntimes(port, "Streamline", log); return; }
        var release = Api(StreamlineRepo + "/releases/latest");
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        var sdk = release.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == $"streamline-sdk-{tag}.zip")
            .Select(a => Asset(StreamlineRepo, tag, a)).FirstOrDefault(a => a != null) ?? throw new AppError("feed", "Streamline");
        string zip = Path.Combine(Path.GetTempPath(), $"solana-{Guid.NewGuid():N}.zip"), stage = zip + ".d";
        try
        {
            Download(sdk.url, sdk.digest, sdk.size, zip, progress);
            Directory.CreateDirectory(stage);
            using (var archive = ZipFile.OpenRead(zip))
                foreach (var name in StreamlineFiles)
                {
                    var entry = archive.GetEntry("bin/x64/" + name) ?? throw new AppError("archive", name);
                    string staged = Path.Combine(stage, name);
                    entry.ExtractToFile(staged);
                    // shortcut: the signer's name is read, the signature chain is not verified here (the archive's
                    // SHA-256 was, and larp verifies sl.interposer.dll itself before loading it).
#pragma warning disable SYSLIB0057
                    string signer = "";
                    try { signer = X509Certificate.CreateFromSignedFile(staged).Subject; } catch (CryptographicException) { }
#pragma warning restore SYSLIB0057
                    if (!signer.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) throw new AppError("archive", name + " is not signed by NVIDIA");
                }
            string dir = StreamlineDir(port);
            Directory.CreateDirectory(dir);
            foreach (var name in StreamlineFiles) File.Copy(Path.Combine(stage, name), Path.Combine(dir, name), overwrite: true);
            log($"NVIDIA Streamline {tag} -> {dir}");
        }
        finally
        {
            File.Delete(zip);
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    // ---------------------------------------------------------------- VODKA: its runtimes and its updates

    static string RuntimeScript(PortInfo port) => Path.Combine(Path.GetDirectoryName(port.Core)!, @"scripts\get-runtimes.ps1");
    public static bool HasRuntimeScript(PortInfo port) => File.Exists(RuntimeScript(port));

    // What the launcher asks VODKA's script for, and the main file of each: one of them absent and the port's card
    // offers the download. shortcut: presence only, the script checks the SHA-256 it pins and runs at each install and update.
    public const string BaseRuntimes = "D3D12,DLSS,FSR,SDL3";
    static readonly string[] BaseRuntimeFiles = { @"D3D12\D3D12Core.dll", @"dlss\nvngx_dlss.dll", @"fsr\amd_fidelityfx_upscaler_dx12.dll", "SDL3.dll" };
    public static bool RuntimesMissing(PortInfo port) =>
        HasRuntimeScript(port) && BaseRuntimeFiles.Any(f => !File.Exists(Path.Combine(Path.GetDirectoryName(port.Core)!, f)));

    // VODKA's own downloader: it fetches each runtime from its publisher and checks the SHA-256 it pins for each.
    public static void GetRuntimes(PortInfo port, string components, Action<string> log)
    {
        if (!Regex.IsMatch(components, @"\A[A-Za-z0-9]+(,[A-Za-z0-9]+)*\z")) throw new AppError("bad_path", components);
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            // -Command, not -File: -File hands "A,B" over as one word, which the script's list of components refuses.
            $"-NoProfile -ExecutionPolicy Bypass -Command \"& '{RuntimeScript(port).Replace("'", "''")}' -Components {components}; exit $LASTEXITCODE\"")
        { WorkingDirectory = Path.GetDirectoryName(port.Core)!, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var proc = Process.Start(info) ?? throw new AppError("runtimes");
        proc.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data.TrimEnd()); };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data.TrimEnd()); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        if (!proc.WaitForExit(30 * 60 * 1000)) { try { proc.Kill(true); } catch { } throw new AppError("runtimes", "timeout"); }
        if (proc.ExitCode != 0) throw new AppError("runtimes", $"exit {proc.ExitCode}");
    }

    // NVIDIA Reflex 2 Frame Warp (VODKA 0.7.5): one NVIDIA-signed file, optional, that VODKA's script fetches into
    // dlss\ on request. The option itself is VODKA's own (frame_warp in settings.ini, or F10): it has no launch variable.
    public const string FrameWarpComponent = "DLSSLATEWARP";
    public static string FrameWarpDll(PortInfo port) => Path.Combine(Path.GetDirectoryName(port.Core)!, @"dlss\nvngx_latewarp.dll");
    public static bool FrameWarpInstalled(PortInfo port) => File.Exists(FrameWarpDll(port));

    // Offered where it can work: a VODKA whose script names the component (an older one refuses it), on a GeForce RTX.
    public static bool ReadsFrameWarp(PortInfo port, Gpu gpu)
    {
        if (!port.Def.Vodka || !gpu.Rtx || !HasRuntimeScript(port)) return false;
        try { return File.ReadAllText(RuntimeScript(port)).Contains(FrameWarpComponent, StringComparison.Ordinal); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // A newer VODKA is its whole package again: each file it brings replaces the one in place, which is kept in
    // backup first; nothing else in the folder is touched (downloaded runtimes, caches, the user's files).
    // In a port's folder, the user's own: an update never replaces one that exists.
    static readonly HashSet<string> UserOwned = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "cache", "logs", "mods", "options.ini", "controls.ini", "settings.ini", "game-dir.txt", "game-folder.txt", "user.ps1", "user.env", Ports.Stamp,
        "launcher.ini", @"bin\controls.ini",  // larp-amd: its launcher's choices, and the keys it also reads beside larp.exe
        @"bin\bindings.ini",  // Jaxe: the keys the player set
        "lmb.toml",  // LarpMoreBetter: every choice of its launcher and of its F10 menu
    };
    static bool Owned(string name) => UserOwned.Contains(name.Split('\\')[0]) || UserOwned.Contains(name);

    // leaving: the package of the version being left, when an older one is installed over it (see Lay).
    public static void UpdateOver(PortInfo port, Offer offer, string backups, Action<int> progress, Offer? leaving = null)
    {
        string zip = Path.Combine(Path.GetTempPath(), $"solana-{Guid.NewGuid():N}.zip"), stage = zip + ".d", old = zip + ".old";
        string backup = Path.Combine(backups, $"{port.Kind}-{port.Version}-{DateTime.Now:yyyyMMdd-HHmmss}");
        try
        {
            // Everything is downloaded and unpacked before the first file of the port is touched.
            Download(offer, zip, leaving == null ? progress : p => progress(p / 2));
            Extract(zip, stage);
            if (Ports.Inspect(stage) == null) throw new AppError("archive", "no port inside");
            if (leaving != null)
            {
                Download(leaving.Url, leaving.Digest, leaving.Size, old, p => progress(50 + p / 2));
                Extract(old, old + ".d");
            }
            Lay(port.Folder, stage, backup, leaving == null ? null : old + ".d");
        }
        finally
        {
            File.Delete(zip);
            File.Delete(old);
            foreach (var dir in new[] { stage, old + ".d" }) if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // The file part of an update: each file of the unpacked package (stage) replaces the one in place, kept in backup.
    // leaving: the unpacked package of the version being left, for an older version laid over a newer one. What
    // that package brought and this one does not have would stay behind (VODKA refuses a shader-replace that is not
    // its own): such a file is moved to the backup, and only while it is still byte for byte the package's own.
    // Nothing else is ever removed: a file no package is known to have brought is somebody's.
    internal static void Lay(string root, string stage, string backup, string? leaving = null)
    {
        var replaced = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetRelativePath(stage, file), live = Files.Guarded(root, name), kept = Files.Guarded(backup, name);
                // What the user set or made stays as it is, whatever the archive brings (a fresh options.ini...).
                if (Owned(name) && File.Exists(live)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                Directory.CreateDirectory(Path.GetDirectoryName(live)!);
                if (File.Exists(live)) File.Copy(live, kept);
                replaced.Add(name);
                File.Copy(file, live, overwrite: true);
            }
            if (leaving == null) return;
            foreach (var file in Directory.EnumerateFiles(leaving, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetRelativePath(leaving, file), live = Files.Guarded(root, name), kept = Files.Guarded(backup, name);
                if (File.Exists(Path.Combine(stage, name)) || !File.Exists(live) || Owned(name) || Files.Hash(live) != Files.Hash(file)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                File.Copy(live, kept);
                replaced.Add(name);
                File.Delete(live);
            }
        }
        catch
        {
            // Back to the files as they were: the ones that existed are restored, the new ones removed.
            foreach (var name in replaced)
            {
                string live = Path.Combine(root, name), kept = Path.Combine(backup, name);
                if (File.Exists(kept)) File.Copy(kept, live, overwrite: true);
                else File.Delete(live);
            }
            throw;
        }
    }

    public static Version ParseVersion(string text)
    {
        var m = Regex.Match(text, @"(\d+\.\d+)(\.\d+)?");  // two numbers too: larp-amd's "amd-4.7" is 4.7.0
        return m.Success ? Version.Parse(m.Groups[1].Value + (m.Groups[2].Success ? m.Groups[2].Value : ".0")) : new Version(0, 0, 0);
    }
}
