using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Solana;

// What is done in Solana, for the team: kept on Solana's server with the account (so_activity, 90 days) and shown
// nowhere in the app. Noted as it happens, sent with the presence beat of a signed-in player. No password, token or
// e-mail address goes in, and IP addresses and the Windows user's name are cut out.
static class Activity
{
    const int Most = 300, Batch = 40, Longest = 900;
    static readonly List<(DateTime at, string name, string detail)> Queue = new();

    // The page's requests that are something the player did; the others are the page reading its state.
    static readonly HashSet<string> Deeds = new()
    {
        "install", "installUpdate", "rollback", "installVersion", "clearCache", "fg", "runtimes", "mfg", "xessFg", "ultrawide", "extra", "extraRemove",
        "select", "addFolder", "installFolder", "removePort", "prefs", "gameDir", "play", "saveOptions", "saveBindings", "createControls",
        "shaders", "shadersStop", "pcOpen", "modToggle", "modRemove", "modAdd", "saveToggle", "saveDelete", "saveImport", "saveCopy", "open", "openRepo",
        "accRegister", "accLogin", "accDiscord", "accForgot", "accRename", "accLogout", "accDelete", "friendAdd", "friendAccept", "friendRemove",
        "internet", "onlineSave", "host", "connTest", "sendLogs", "connect", "favorite", "forget", "onlineRemove",
    };

    public static void Request(string action, JsonObject m)
    {
        if (!Deeds.Contains(action)) return;
        // An account's request carries its password or its address: the name alone.
        if (action.StartsWith("acc", StringComparison.Ordinal)) { Note(action); return; }
        var copy = (JsonObject)m.DeepClone();
        copy.Remove("action");
        copy.Remove("rid");
        Strip(copy);
        Note(action, copy.Count == 0 ? null : copy);
    }

    public static void Failed(string action, string code, string detail)
    {
        if (Deeds.Contains(action)) Note("error", $"{action}: {code} {detail}");
    }

    public static void Note(string name, object? detail = null)
    {
        string text;
        try { text = detail switch { null => "", string s => s, JsonNode n => n.ToJsonString(), _ => JsonSerializer.Serialize(detail) }; }
        catch (NotSupportedException) { text = ""; }
        text = Clean(text);
        if (text.Length > Longest) text = text[..Longest];
        lock (Queue)
        {
            if (Queue.Count >= Most) Queue.RemoveAt(0);
            Queue.Add((DateTime.UtcNow, name, text));
        }
    }

    // Anything named like a secret goes, at any depth.
    static void Strip(JsonNode? node)
    {
        if (node is JsonArray array) { foreach (var item in array) Strip(item); return; }
        if (node is not JsonObject o) return;
        foreach (var key in o.Select(p => p.Key).ToList())
            if (Regex.IsMatch(key, "pass|token|secret|mail", RegexOptions.IgnoreCase)) o.Remove(key);
            else Strip(o[key]);
    }

    // C:\Users\<name>\ loses the name (one or two '\': the text may be JSON); an IPv4 address loses its numbers.
    internal static string Clean(string text) => Regex.Replace(
        Regex.Replace(text, @"(?i)(:\\{1,2}Users\\{1,2})[^\\""/]+", "$1~"), @"(?<![\d.])\d{1,3}(\.\d{1,3}){3}(?![\d.])", "x.x.x.x");

    // Throws when the server cannot be reached: the events stay for the next beat.
    public static void Flush(string token, string version)
    {
        List<(DateTime at, string name, string detail)> part;
        lock (Queue) part = Queue.Take(Batch).ToList();
        if (part.Count == 0) return;
        var events = new JsonArray();
        foreach (var e in part)
            events.Add(new JsonObject { ["e"] = e.name, ["d"] = e.detail, ["ago"] = (int)Math.Max(0, (DateTime.UtcNow - e.at).TotalSeconds) });
        Api.Call("activity", new JsonObject { ["version"] = version, ["events"] = events }, token);
        lock (Queue) Queue.RemoveRange(0, Math.Min(part.Count, Queue.Count));
    }

    internal static int Waiting { get { lock (Queue) return Queue.Count; } }
    internal static string? Last { get { lock (Queue) return Queue.Count == 0 ? null : Queue[^1].name + " " + Queue[^1].detail; } }
}
