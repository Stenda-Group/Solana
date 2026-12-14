using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Solana;

// "Help improve multiplayer": the plugin writes SolanaSession.log (its measures once a second and its log lines,
// under the game's id), and this sends it to Solana's server a minute at a time, the rest at once when the game
// has ended. Only with the player's consent (OnlineSettings.ShareSession). A part the server already has is
// ignored there, so a restart of the app that sends the file again from its start does no harm.
static class SessionLog
{
    const string FileName = "SolanaSession.log";
    const int PartBytes = 40000;  // under the server's 64 KB a request, JSON escaping included

    static string _session = "", _role = "";
    static long _offset;
    static int _part;
    static DateTime _next;
    static readonly object _lock = new();

    public static void Send(PortInfo port, string token, bool running, string version)
    {
        lock (_lock)
        {
            if (running && DateTime.UtcNow < _next) return;
            string path = Path.Combine(Ports.ModsDir(port), FileName);
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = Regex.Match(ReadLine(stream, out long headerBytes), @"^# session ([0-9a-f]{16}) role (host|guest)$");
            if (!header.Success) return;
            if (header.Groups[1].Value != _session)  // a new game
            {
                _session = header.Groups[1].Value;
                _role = header.Groups[2].Value;
                _offset = headerBytes;
                _part = 0;
            }
            long until = stream.Length;  // what the game had written: the lines it adds meanwhile wait for the next minute
            for (int sent = 0; sent < 4 && _offset < until; ++sent)  // more than a minute's worth: caught up
            {
                var buffer = new byte[Math.Min(PartBytes, until - _offset)];
                stream.Seek(_offset, SeekOrigin.Begin);
                int n = stream.Read(buffer, 0, buffer.Length);
                int end = Array.LastIndexOf(buffer, (byte)'\n', n - 1) + 1;  // whole lines only
                if (end == 0) break;
                string text = Mask(Encoding.UTF8.GetString(buffer, 0, end));
                Api.Call("netLog", new JsonObject { ["session"] = _session, ["role"] = _role, ["part"] = _part, ["version"] = version, ["text"] = text }, token);
                _offset += end;
                ++_part;
            }
            _next = DateTime.UtcNow.AddSeconds(60);
        }
    }

    // The plugin masks addresses already; this is the second net, as the file leaves the PC.
    public static string Mask(string text) => Regex.Replace(text, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b", "x.x.x.x");

    static string ReadLine(FileStream stream, out long bytes)
    {
        var line = new List<byte>();
        int b;
        while ((b = stream.ReadByte()) >= 0 && b != '\n' && line.Count < 200) line.Add((byte)b);
        bytes = stream.Position;
        return Encoding.UTF8.GetString(line.ToArray()).TrimEnd('\r');
    }
}
