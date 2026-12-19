using System.Globalization;
using System.Text.RegularExpressions;

namespace Solana;

// One setting of the game or of its launch. File: settings (settings.ini), menu (menu_style.ini), launch (options.ini).
// Free: any text is taken (a folder's path); Number: a number is taken beside the listed values (the stream budget).
sealed record GameOption(string File, string Key, string Label, string Description, string Note, string Section,
    string[] Values, string Value, bool Free = false, bool Number = false);

sealed record OptionChange(string File, string Key, string Original, string Value);

// One action of controls.ini and the keys that do it.
sealed record Binding(string Action, string[] Keys);

// Reads and writes the settings files of one port, for one data folder. Nothing is invented: the options of
// settings.ini are the ones the file documents itself (a comment, a "; Values:" line, then key = value).
sealed class GameConfig(PortInfo port, string dataDir, string store, Func<bool> playing)
{
    static readonly Regex Assignment = new(@"^\s*(?<key>[a-zA-Z0-9_]+)\s*=\s*(?<value>[^;#]*?)\s*(?:[;#].*)?$");
    static readonly Regex ValueList = new(@"^Values:\s*(?<choices>.*?)(?:\.\s+(?<note>.*)|\.$|$)", RegexOptions.IgnoreCase);

    // The keys of the two small files, which document no value list: the lists are the ones the port accepts
    // (bin\launch.ps1 checks frame_rate and stream_budget; the F10 menu writes the two others).
    static readonly Dictionary<string, string[]> Known = new()
    {
        ["frame_rate"] = new[] { "30", "40", "60" },
        ["stream_budget"] = new[] { "default", "2000", "2500", "3000", "3500", "4000", "5000" },
        ["display_mode"] = new[] { "windowed", "borderless" },
        ["fg_backend"] = new[] { "ngx", "streamline" },
    };

    public string? PathOf(string file)
    {
        string? title = Ports.TitleDir(dataDir);
        return file switch
        {
            "settings" => title == null ? null : Path.Combine(title, "settings.ini"),
            "menu" => title == null ? null : Path.Combine(title, "menu_style.ini"),
            "launch" => port.Script ? Path.Combine(port.Folder, "options.ini") : null,
            "controls" => port.Script ? Path.Combine(port.Folder, "controls.ini") : null,
            _ => throw new AppError("bad_path", file),
        };
    }

    public string Read(string file)
    {
        string? path = PathOf(file);
        return path != null && File.Exists(path) ? File.ReadAllText(path) : "";
    }

    public bool StreamlineInstalled => Catalog.StreamlineInstalled(port);

    public List<GameOption> LoadOptions()
    {
        var result = new List<GameOption>();
        foreach (var file in new[] { "launch", "menu" })
            foreach (var (key, value, comment) in Entries(Read(file)))
                if (Known.TryGetValue(key, out var values))
                    result.Add(new GameOption(file, key, key, string.Join(" ", comment), "", "launch",
                        values.Contains(value, StringComparer.OrdinalIgnoreCase) ? values : values.Append(value).ToArray(),
                        value, Number: key == "stream_budget"));
                // Each port has its own options.ini (Funk Larp: resolution, cores, dlss_preset...): a key Solana does
                // not know is still offered, as text, with the port's own comment for it.
                else if (file == "launch")
                    result.Add(new GameOption(file, key, key, string.Join(" ", comment), "", "launch", new[] { value }, value, Free: true));

        string section = "";
        var block = new List<string>();
        foreach (var raw in Read("settings").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith(';')) { block.Add(line.TrimStart(';', ' ')); continue; }
            var head = Regex.Match(line, @"^\[(\w+)\]$");
            if (head.Success) section = head.Groups[1].Value;
            var entry = Assignment.Match(line);
            var list = block.Count > 0 ? ValueList.Match(block[^1]) : Match.Empty;
            if (entry.Success && list.Success && entry.Groups["value"].Value.Length > 0)
            {
                string value = entry.Groups["value"].Value.Trim(), text = string.Join(" ", block.Take(block.Count - 1));
                int dot = text.IndexOf(". ", StringComparison.Ordinal);
                var (values, free) = Choices(list.Groups["choices"].Value);
                if (!values.Contains(value, StringComparer.OrdinalIgnoreCase)) values = values.Append(value).ToArray();
                result.Add(new GameOption("settings", entry.Groups["key"].Value,
                    dot > 0 ? text[..dot] : text.TrimEnd('.'), dot > 0 ? text[(dot + 2)..] : "",
                    list.Groups["note"].Value, section, values, value, free));
            }
            block.Clear();
        }
        return result;
    }

    // "default, off, 0 to 4, a folder's path" -> the values to offer, and whether any text is taken.
    static (string[] values, bool free) Choices(string raw)
    {
        var values = new List<string>();
        bool free = false;
        foreach (var item in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string part = Regex.Replace(item, @"\s*\(.*\)$", "");  // "default (off)" is written "default"
            var range = Regex.Match(part, @"\A(-?\d+) to (-?\d+)\z");
            if (range.Success && int.TryParse(range.Groups[1].Value, out int min) && int.TryParse(range.Groups[2].Value, out int max)
                && (long)max - min is >= 0 and <= 80)
                values.AddRange(Enumerable.Range(min, max - min + 1).Select(v => v.ToString(CultureInfo.InvariantCulture)));
            else if (part.StartsWith("a ", StringComparison.OrdinalIgnoreCase) || part.Contains(" to ", StringComparison.Ordinal)) free = true;
            else values.Add(part);
        }
        return (values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), free);
    }

    // key = value lines with the comment lines right above each.
    static IEnumerable<(string key, string value, List<string> comment)> Entries(string text)
    {
        var block = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith(';') || line.StartsWith('#')) { block.Add(line.TrimStart(';', '#', ' ')); continue; }
            var entry = Assignment.Match(line);
            if (entry.Success && entry.Groups["value"].Value.Length > 0)
                yield return (entry.Groups["key"].Value, entry.Groups["value"].Value.Trim(), block);
            block = new List<string>();
        }
    }

    // Writes the changed values, keeping every comment. Refused while the game runs or when a file changed since it was read.
    public void SaveOptions(IReadOnlyCollection<OptionChange> changes)
    {
        var options = LoadOptions().ToDictionary(o => (o.File, o.Key));
        var updates = new Dictionary<string, (string original, string updated)>();
        foreach (var group in changes.GroupBy(c => c.File))
        {
            string original = Read(group.Key), updated = original;
            foreach (var change in group)
            {
                if (!options.TryGetValue((change.File, change.Key), out var option)) throw new AppError("invalid_value", change.Key);
                if (!string.Equals(option.Value, change.Original, StringComparison.OrdinalIgnoreCase)) throw new AppError("changed_on_disk", change.Key);
                string value = change.Value.Trim();
                bool listed = option.Values.Contains(value, StringComparer.OrdinalIgnoreCase);
                bool number = option.Number && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int mb) && mb is > 0 and <= 9_999_999;
                bool text = option.Free && value.Length is > 0 and < 260 && value.IndexOfAny(new[] { ';', '#', '\r', '\n' }) < 0;
                if (!listed && !number && !text) throw new AppError("invalid_value", change.Key);
                if (change.Key == "fg_backend" && value == "streamline" && !StreamlineInstalled) throw new AppError("streamline_missing");
                updated = SetValue(updated, change.Key, value);
            }
            updates[group.Key] = (original, updated);
        }
        Save(updates);
    }

    // The lines of controls.ini that are settings, not keys.
    // shortcut: a setting the port adds later shows as an action until it is named here.
    static readonly HashSet<string> NotKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "profile", "sensitivity", "invert_y", "wheel_invert", "vehicle_auto_center", "keyboard_driving", "walk_scale",
        "lmb_melee", "ads_sensitivity", "stick_drag_range", "flight_mouse",
    };

    // Every "action = KEY, KEY" line, in the file's order; "none" is no key.
    public static List<Binding> Bindings(string text) =>
        text.Split('\n').Select(l => Assignment.Match(l.TrimEnd('\r'))).Where(m => m.Success && !NotKeys.Contains(m.Groups["key"].Value))
            .Select(m => new Binding(m.Groups["key"].Value, m.Groups["value"].Value.Split(',').Select(k => k.Trim().ToUpperInvariant())
                .Where(k => k.Length > 0 && k != "NONE").ToArray())).ToList();

    // The same text with new keys for some actions: only the value of their lines changes, comments and order stay.
    public static string SetBindings(string text, IReadOnlyDictionary<string, string[]> changes)
    {
        foreach (var keys in changes.Values)
            if (keys.Any(k => !Regex.IsMatch(k, @"\A[A-Z0-9]{1,16}\z"))) throw new AppError("invalid_value", string.Join(", ", keys));
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            var m = Assignment.Match(line);
            if (!m.Success || NotKeys.Contains(m.Groups["key"].Value) || !changes.TryGetValue(m.Groups["key"].Value, out var keys)) continue;
            var value = m.Groups["value"];
            lines[i] = line[..value.Index] + (keys.Length > 0 ? string.Join(", ", keys.Distinct()) : "none") + line[(value.Index + value.Length)..] + (lines[i].EndsWith('\r') ? "\r" : "");
        }
        return string.Join('\n', lines);
    }

    public void SaveControls(string previous, string text)
    {
        if (previous != Read("controls")) throw new AppError("changed_on_disk", "controls.ini");
        if (string.IsNullOrWhiteSpace(text)) throw new AppError("controls_empty");
        int n = 0;
        foreach (var line in text.Split('\n'))
        {
            n++;
            string t = line.Trim();
            if (t.Length > 0 && !t.StartsWith(';') && !t.StartsWith('#') && !Assignment.IsMatch(t)) throw new AppError("controls_invalid", n.ToString());
        }
        if (text.Length > 100_000) throw new AppError("controls_invalid", "100000");
        Save(new() { ["controls"] = (previous, text) });
    }

    void Save(Dictionary<string, (string original, string updated)> files)
    {
        var changed = files.Where(f => f.Value.original != f.Value.updated).ToList();
        if (changed.Count == 0) return;
        if (playing()) throw new AppError("game_running");
        string backup = Path.Combine(store, "Backups", $"Settings-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..40]);
        Directory.CreateDirectory(backup);
        var written = new List<(string path, string? copy)>();
        try
        {
            foreach (var (file, (original, updated)) in changed)
            {
                string path = PathOf(file) ?? throw new AppError("bad_path", file);
                if (playing()) throw new AppError("game_running");
                if (Read(file) != original) throw new AppError("changed_on_disk", Path.GetFileName(path));
                string? copy = File.Exists(path) ? Path.Combine(backup, Path.GetFileName(path)) : null;
                if (copy != null) File.Copy(path, copy);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Files.WriteText(path, updated);
                written.Add((path, copy));
            }
        }
        catch
        {
            foreach (var (path, copy) in written)
            {
                if (copy == null) File.Delete(path);
                else File.Copy(copy, path, overwrite: true);
            }
            throw;
        }
    }

    // The frame-generation backend the port starts with (ngx, or NVIDIA Streamline), kept with the F10 menu's choices.
    public string FgBackend => GetValue(Read("menu"), "fg_backend") ?? "ngx";

    public void SetFgBackend(string value)
    {
        if (PathOf("menu") == null) throw new AppError("no_title_dir");
        if (value == "streamline" && !StreamlineInstalled) throw new AppError("streamline_missing");
        string text = Read("menu");
        Save(new() { ["menu"] = (text, SetValue(text, "fg_backend", value)) });
    }

    // LarpCity's F10 switch "MFG Unlocker" (its LARP_MFG_UNLOCKER: 0, 1): the built-in unlocker on RTX 40/50, and an
    // external MFGUnlocker.dll found in bin\mfg.
    // shortcut: the key and its values are read from larp.exe and its docs, not seen written by the game itself.
    public bool MfgUnlocker => (GetValue(Read("menu"), "mfg_unlocker") ?? "0").ToLowerInvariant() is "1" or "true" or "on";

    public void SetMfgUnlocker(bool on)
    {
        if (PathOf("menu") == null) throw new AppError("no_title_dir");
        string text = Read("menu");
        Save(new() { ["menu"] = (text, SetValue(text, "mfg_unlocker", on ? "1" : "0")) });
    }

    // LarpCity's own output size ("default", 3440x1440...). While it is set, VI-Ultrawide leaves the picture to the port.
    public string Resolution => GetValue(Read("settings"), "resolution") ?? "default";

    public void SetResolution(string value)
    {
        if (!Regex.IsMatch(value, @"\A(default|auto|\d{3,5}x\d{3,5})\z")) throw new AppError("invalid_value", value);
        string text = Read("settings");
        if (text.Length > 0) Save(new() { ["settings"] = (text, SetValue(text, "resolution", value)) });
    }

    // VODKA 0.8's "PS5 Pro" console profile. Its launcher stores it as Series X plus these detail values in settings.ini
    // (launcher/src/graphics-presets.ts of VODKA 0.8.1, which adapted them from recompdev/tequila), and reads it back as
    // Pro when most of them hold. "12 GB+ VRAM", in VODKA's words. Only the keys the file already has are written.
    internal static readonly Dictionary<string, string> ProDetail = new()
    {
        ["bvh_quality"] = "ultra", ["rt_directional_shadows"] = "low", ["rt_lod_light_shadows"] = "on", ["rt_dynamic_shadows"] = "on",
        ["global_illumination_quality"] = "high", ["reflection_quality"] = "high", ["mirror_quality"] = "high",
        ["directional_shadow_quality"] = "high", ["local_shadow_quality"] = "high", ["shadow_soft_shadows"] = "high",
        ["directional_screen_space_shadow_quality"] = "2", ["lighting_quality"] = "high", ["particle_quality"] = "high",
        ["subsurface_scatter_quality"] = "high", ["tessellation"] = "high", ["texture_quality"] = "high", ["volumetrics_quality"] = "medium",
        ["water_quality"] = "high", ["async_compute_enabled"] = "on", ["damage_models_enabled"] = "on", ["decal_quality"] = "high",
        ["decoration_resolution_shift"] = "0", ["deepsurface_quality"] = "high", ["fur_display_quality"] = "high",
        ["hair_gpu_memory_budget"] = "high", ["hair_simulation_quality"] = "high", ["texture_streaming_quality"] = "medium",
        ["ped_max_texture_quality"] = "high", ["ped_prop_max_texture_quality"] = "high", ["pom_quality"] = "high",
        ["shadow_alpha_shadow_quality"] = "high", ["shadow_alpha_tinted_shadows"] = "on", ["shadow_grass_shadows"] = "high",
        ["shadow_long_shadows"] = "on", ["shadow_particle_shadows"] = "on", ["tree_tessellation_enabled"] = "off",
        ["vehicle_max_texture_quality"] = "ultra", ["vehicle_hd_count"] = "2", ["volumetrics_lighting_quality"] = "medium",
        ["volumetrics_raymarch_resolution_unclamped"] = "on", ["water_lighting_quality"] = "high", ["water_simulation_quality"] = "high",
        ["water_surface_wave_sim_quality"] = "high", ["weapon_max_texture_quality"] = "medium", ["map_msaa"] = "on", ["vrs_enabled"] = "on",
        ["timecycle_quality"] = "medium",
    };

    public bool IsPs5Pro()
    {
        string text = Read("settings");
        return text.Length > 0 && ProDetail.Count(kv => GetValue(text, kv.Key) == kv.Value) * 2 > ProDetail.Count;
    }

    // As VODKA's launcher does: Pro writes its values (on NVIDIA also Ray Reconstruction and Reflex Boost); leaving Pro
    // puts back to default each value Pro had set and is still there; leaving another profile changes nothing.
    public void SetPs5Pro(bool on, bool nvidia)
    {
        string text = Read("settings");
        if (text.Length == 0 || (!on && !IsPs5Pro())) return;
        bool dlss = nvidia && GetValue(text, "upscaler") is null or "default" or "dlss";
        var values = new Dictionary<string, string>(ProDetail) { ["ray_reconstruction"] = nvidia ? "on" : "default", ["reflex"] = nvidia ? "boost" : "default" };
        string updated = text;
        foreach (var (key, value) in values)
        {
            if (GetValue(text, key) is not { } now) continue;
            if (on) updated = SetValue(updated, key, value);
            else if (now == value) updated = SetValue(updated, key, key == "reflex" && dlss ? "on" : "default");
        }
        if (updated != text) Save(new() { ["settings"] = (text, updated) });
    }

    public static string? GetValue(string text, string key) =>
        Regex.Matches(text, $@"(?m)^[ \t]*{Regex.Escape(key)}[ \t]*=[ \t]*([^;#\r\n]+)").LastOrDefault()?.Groups[1].Value.Trim();

    // The value replaced in place: what follows it on the line (a comment) and every other line stay as they are.
    public static string SetValue(string text, string key, string value)
    {
        var regex = new Regex($@"(?m)^([ \t]*{Regex.Escape(key)}[ \t]*=[ \t]*)[^;#\r\n]*?(?=[ \t]*(?:[;#\r\n]|\z))");
        if (regex.IsMatch(text)) return regex.Replace(text, m => m.Groups[1].Value + value);
        string end = text.Contains("\r\n") || text.Length == 0 ? "\r\n" : "\n";
        return text + (text.Length == 0 || text.EndsWith('\n') ? "" : end) + $"{key} = {value}" + end;
    }
}
