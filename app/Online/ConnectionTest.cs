using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Solana;

// Before joining: does the host's game answer from here? The same way the guest's game will reach it, with no port
// to open: this socket's public address asked to a STUN server, left for the host through Solana's server
// (serverKnock), the host's game then opens its router to it (PACKET_PUNCH), and answers our QUERY with an INFO.
// A host on the local network or on a game VPN answers the QUERY straight away.
static class ConnectionTest
{
    public record Result(bool Ok, string Why, int Ping, string Name, string Tunnel = "");  // Why: ok, address, not_found, no_answer; Tunnel: the host's relay

    static readonly (string host, int port)[] Stun = { ("stun.l.google.com", 19302), ("stun.cloudflare.com", 3478) };

    public static Result Run(string address, int port, string token, Action<string> log)
    {
        IPAddress ip;
        try
        {
            ip = IPAddress.TryParse(address, out var parsed) ? parsed
                : Dns.GetHostAddresses(address).First(a => a.AddressFamily == AddressFamily.InterNetwork);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException or InvalidOperationException) { return new(false, "address", 0, ""); }

        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        udp.Client.ReceiveTimeout = 100;
        bool found = false, knocked = false;
        string tunnel = "";
        if (token.Length > 0 && !IsLocal(ip) && PublicEndpoint(udp) is { } mine)
        {
            try
            {
                var knock = Api.Call("serverKnock", new System.Text.Json.Nodes.JsonObject { ["address"] = $"{address}:{port}", ["endpoint"] = mine }, token);
                found = knock["found"]?.GetValue<bool>() == true;
                tunnel = knock["tunnel"]?.GetValue<string>() ?? "";
                knocked = true;
            }
            catch (AppError e) { log("connection test: knock refused: " + e.Code); }
        }
        // The host's Solana looks for knocks every 6 s and its game reads them each second: up to 8 s, more is spare.
        int waitMs = found ? 12000 : 3000;
        var target = new IPEndPoint(ip, port);
        var sent = new Dictionary<ushort, long>();
        var clock = Stopwatch.StartNew();
        long nextQuery = 0;
        ushort seq = 0;
        bool punched = false;
        while (clock.ElapsedMilliseconds < waitMs)
        {
            if (clock.ElapsedMilliseconds >= nextQuery)
            {
                sent[++seq] = clock.ElapsedMilliseconds;
                var query = Protocol.QueryPacket(seq);
                try { udp.Send(query, query.Length, target); } catch (SocketException) { }
                nextQuery = clock.ElapsedMilliseconds + 500;
            }
            try
            {
                IPEndPoint? from = null;
                var data = udp.Receive(ref from);
                if (from == null || !from.Address.Equals(ip)) continue;
                if (Protocol.ReadInfo(data, out ushort s, out var name, out _, out _))
                {
                    int ping = sent.TryGetValue(s, out long at) ? (int)(clock.ElapsedMilliseconds - at) : 0;
                    log($"connection test: {address}:{port} answers in {ping} ms{(punched ? " (after opening its router)" : "")}");
                    return new(true, "ok", ping, name);
                }
                punched |= data.Length >= 6 && data[5] == 9;  // PACKET_PUNCH: the host's router is open to us
            }
            catch (SocketException) { }  // nothing yet, or "unreachable" from a closed port
        }
        log($"connection test: {address}:{port} did not answer (known to the server: {(knocked ? found ? "yes" : "no" : "not asked")}, router opened: {punched})");
        return new(false, knocked && !found ? "not_found" : "no_answer", 0, "", tunnel);
    }

    // A local network, a game VPN (100.64/10) or this PC: no router between the two games.
    static bool IsLocal(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] < 128);
    }

    // This socket's address as the internet sees it, "a.b.c.d:port" (RFC 5389, as plugin/rendezvous.h), or null.
    static string? PublicEndpoint(UdpClient udp)
    {
        var request = new byte[20];
        request[1] = 0x01;
        new byte[] { 0x21, 0x12, 0xA4, 0x42 }.CopyTo(request, 4);
        Random.Shared.NextBytes(request.AsSpan(8));
        foreach (var (host, port) in Stun)
        {
            try
            {
                var server = new IPEndPoint(Dns.GetHostAddresses(host).First(a => a.AddressFamily == AddressFamily.InterNetwork), port);
                var clock = Stopwatch.StartNew();
                udp.Send(request, request.Length, server);
                while (clock.ElapsedMilliseconds < 1500)
                {
                    try
                    {
                        IPEndPoint? from = null;
                        var answer = udp.Receive(ref from);
                        if (server.Equals(from) && ParseStun(answer, request) is { } seen) return seen;
                    }
                    catch (SocketException) { }
                }
            }
            catch (Exception ex) when (ex is SocketException or InvalidOperationException) { }
        }
        return null;
    }

    // The XOR-MAPPED-ADDRESS of a binding answer to this request.
    public static string? ParseStun(byte[] p, byte[] request)
    {
        if (p.Length < 20 || p[0] != 0x01 || p[1] != 0x01 || !p.AsSpan(4, 16).SequenceEqual(request.AsSpan(4, 16))) return null;
        int end = Math.Min(p.Length, 20 + ((p[2] << 8) | p[3]));
        for (int i = 20; i + 4 <= end;)
        {
            int type = (p[i] << 8) | p[i + 1], len = (p[i + 2] << 8) | p[i + 3];
            if (i + 4 + len > end) break;
            if (type == 0x0020 && len >= 8 && p[i + 5] == 0x01)
                return $"{p[i + 8] ^ 0x21}.{p[i + 9] ^ 0x12}.{p[i + 10] ^ 0xA4}.{p[i + 11] ^ 0x42}:{((p[i + 6] << 8) | p[i + 7]) ^ 0x2112}";
            i += 4 + ((len + 3) & ~3);
        }
        return null;
    }
}
