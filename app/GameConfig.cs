using System.Globalization;
using System.Text.RegularExpressions;

namespace Solana;

// One setting of the game. Free: any text is taken (a folder's path).
sealed record GameOption(string Key, string Label, string Description, string Note, string Section, string[] Values, string Value, bool Free = false);

sealed record OptionChange(string Key, string Original, string Value);

// Reads and writes the settings.ini of one data folder. Nothing is invented: its options are the ones the file
// documents itself (a comment, a "; Values:" line, then key = value).
sealed class GameConfig(string dataDir, string store, Func<bool> playing)
{
    static readonly Regex Assignment = new(@"^\s*(?<key>[a-zA-Z0-9_]+)\s*=\s*(?<value>[^;#]*?)\s*(?:[;#].*)?$");
    static readonly Regex ValueList = new(@"^Values:\s*(?<choices>.*?)(?:\.\s+(?<note>.*)|\.$|$)", RegexOptions.IgnoreCase);

    public string? File => Ports.TitleDir(dataDir) is { } title ? Path.Combine(title, "settings.ini") : null;

    public string Read() => File is { } path && System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "";

    public List<GameOption> LoadOptions()
    {
        var result = new List<GameOption>();
        string section = "";
        var block = new List<string>();
        foreach (var raw in Read().Split('\n'))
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
                result.Add(new GameOption(entry.Groups["key"].Value,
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

    // Writes the changed values, keeping every comment. Refused while the game runs or when the file changed since it was read.
    public void SaveOptions(IReadOnlyCollection<OptionChange> changes)
    {
        var options = LoadOptions().ToDictionary(o => o.Key);
        string original = Read(), updated = original;
        foreach (var change in changes)
        {
            if (!options.TryGetValue(change.Key, out var option)) throw new AppError("invalid_value", change.Key);
            if (!string.Equals(option.Value, change.Original, StringComparison.OrdinalIgnoreCase)) throw new AppError("changed_on_disk", change.Key);
            string value = change.Value.Trim();
            bool listed = option.Values.Contains(value, StringComparer.OrdinalIgnoreCase);
            bool text = option.Free && value.Length is > 0 and < 260 && value.IndexOfAny(new[] { ';', '#', '\r', '\n' }) < 0;
            if (!listed && !text) throw new AppError("invalid_value", change.Key);
            updated = SetValue(updated, change.Key, value);
        }
        Save(original, updated);
    }

    // The file as it was is copied beside Solana's settings first.
    void Save(string original, string updated)
    {
        if (updated == original) return;
        if (playing()) throw new AppError("game_running");
        string path = File ?? throw new AppError("no_title_dir");
        if (Read() != original) throw new AppError("changed_on_disk", Path.GetFileName(path));
        string backup = Path.Combine(store, "Backups", $"Settings-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..40]);
        Directory.CreateDirectory(backup);
        if (System.IO.File.Exists(path)) System.IO.File.Copy(path, Path.Combine(backup, Path.GetFileName(path)));
        Files.WriteText(path, updated);  // written beside, then put in place at once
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
        string text = Read();
        return text.Length > 0 && ProDetail.Count(kv => GetValue(text, kv.Key) == kv.Value) * 2 > ProDetail.Count;
    }

    // As VODKA's launcher does: Pro writes its values (on NVIDIA also Ray Reconstruction and Reflex Boost); leaving Pro
    // puts back to default each value Pro had set and is still there; leaving another profile changes nothing.
    public void SetPs5Pro(bool on, bool nvidia)
    {
        string text = Read();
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
        if (updated != text) Save(text, updated);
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
