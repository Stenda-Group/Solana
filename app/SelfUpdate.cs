using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.Json;

namespace Solana;

// Solana updates itself from its own site. At start, before the main window, a newer Solana.exe is downloaded in a
// small window, checked against the SHA-256 the site publishes for it, put in place of this exe, and started.
// Whatever goes wrong leaves the current exe as it is, and Solana opens.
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
    // the new exe from opening (the single-instance lock).
    public static bool Run(string[] args, Action release)
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return false;
        Clean(exe);
        if (args.Contains(RestartFlag)) return false;
        try
        {
            if (Pick(ReadFeed(), Current) is not { } found) return false;
            using var window = new UpdateWindow(found, exe + ".new");
            Application.Run(window);
            if (window.Failure != null) throw window.Failure;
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
            Clean(exe);
            return false;
        }
    }

    static void Note(string text)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.AppFolder);
            File.AppendAllText(Path.Combine(AppSettings.AppFolder, "launcher.log"), $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  launcher: {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // The interface's language, as the page picks it: the one chosen in the launcher, else the system's, else English.
    static string Language()
    {
        string chosen = AppSettings.Load().Language, system = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Texts.ContainsKey(chosen) ? chosen : Texts.ContainsKey(system) ? system : "en";
    }

    static readonly Dictionary<string, (string Title, string Download, string Install)> Texts = new()
    {
        ["fr"] = ("Mise à jour {0}", "Téléchargement… {0} %", "Installation…"),
        ["en"] = ("Update {0}", "Downloading… {0}%", "Installing…"),
        ["es"] = ("Actualización {0}", "Descargando… {0} %", "Instalando…"),
        ["it"] = ("Aggiornamento {0}", "Download… {0}%", "Installazione…"),
        ["ru"] = ("Обновление {0}", "Загрузка… {0} %", "Установка…"),
    };

    // The window shown while the new version comes down: no button, it closes by itself.
    sealed class UpdateWindow : Form
    {
        static readonly Color Ink = Color.FromArgb(244, 239, 252), Mute = Color.FromArgb(169, 159, 192);
        readonly (string Title, string Download, string Install) _text = Texts[Language()];
        readonly Found _found;
        readonly string _destination;
        int _percent;
        bool _finished;  // the download ended: the window closes by itself, which is not the user giving up
        public Exception? Failure { get; private set; }

        public UpdateWindow(Found found, string destination)
        {
            (_found, _destination) = (found, destination);
            Text = "Solana";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;  // Esc gives the update up: the launcher opens as it is
            ClientSize = new Size(460 * DeviceDpi / 96, 170 * DeviceDpi / 96);
            BackColor = Color.FromArgb(18, 12, 34);
            using var icon = typeof(SelfUpdate).Assembly.GetManifestResourceStream("www/img/icon.ico");
            if (icon != null) Icon = new Icon(icon);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Task.Run(() =>
            {
                try { Catalog.Download(_found.Url, _found.Digest, _found.Size, _destination, p => Post(() => { _percent = p; Invalidate(); }), minutes: 5); }
                catch (Exception ex) { Failure ??= ex; }
                Post(() => { _finished = true; Close(); });
            });
        }

        // The window may be gone (Esc) while the download still reports.
        void Post(Action action)
        {
            try { if (IsHandleCreated) BeginInvoke(action); } catch (InvalidOperationException) { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Close() reports UserClosing too: only a window closed before the download ended was given up.
            if (!_finished) Failure ??= new OperationCanceledException("closed by the user");
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float s = DeviceDpi / 96f;
            int w = ClientSize.Width, h = ClientSize.Height;
            using (var border = new Pen(Color.FromArgb(70, 255, 255, 255))) g.DrawRectangle(border, 0, 0, w - 1, h - 1);
            using var small = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var title = new Font("Segoe UI", 17f, FontStyle.Bold);
            using var body = new Font("Segoe UI", 10f);
            using var gold = new SolidBrush(Color.FromArgb(255, 209, 102));
            using var ink = new SolidBrush(Ink);
            using var mute = new SolidBrush(Mute);
            g.DrawString("SOLANA", small, gold, 28 * s, 26 * s);
            g.DrawString(string.Format(_text.Title, _found.Tag), title, ink, 26 * s, 46 * s);
            g.DrawString(_percent >= 100 ? _text.Install : string.Format(_text.Download, _percent), body, mute, 28 * s, 92 * s);
            // The progress bar, in the launcher's sunset colours.
            var track = new RectangleF(28 * s, 128 * s, w - 56 * s, 8 * s);
            using (var back = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(back, track);
            if (_percent <= 0) return;
            var fill = new RectangleF(track.X, track.Y, track.Width * Math.Min(_percent, 100) / 100f, track.Height);
            using var sunset = new LinearGradientBrush(track, Color.FromArgb(255, 179, 71), Color.FromArgb(162, 75, 255), 0f);
            sunset.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(255, 179, 71), Color.FromArgb(255, 95, 143), Color.FromArgb(162, 75, 255) },
                Positions = new[] { 0f, .52f, 1f },
            };
            g.FillRectangle(sunset, fill);
        }
    }
}
