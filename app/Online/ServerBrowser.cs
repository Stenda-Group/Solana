using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Solana;

// One line of the server list. Online is false for a saved server that did not answer.
sealed record ServerRow(string Address, int Port, string Name, int Players, int MaxPlayers, int Ping, bool Online);

// Asks hosts who they are: one QUERY packet each, answered by the plugin of a hosting game with an INFO packet.
static class ServerBrowser
{
    // Queries the given servers, and the local network when broadcastPorts is given. Takes waitMs.
    public static List<ServerRow> Query(IReadOnlyList<(string address, int port)> targets, IEnumerable<int>? broadcastPorts, int waitMs = 700)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        var asked = new Dictionary<IPEndPoint, (string address, int port)>();
        foreach (var t in targets)
        {
            try
            {
                var ip = IPAddress.TryParse(t.address, out var parsed) ? parsed
                    : Dns.GetHostAddresses(t.address).First(a => a.AddressFamily == AddressFamily.InterNetwork);
                asked[new IPEndPoint(ip, t.port)] = t;
            }
            catch { }  // an unknown name is simply offline
        }
        var query = Protocol.QueryPacket(1);
        var clock = Stopwatch.StartNew();
        foreach (var ep in asked.Keys) TrySend(udp, query, ep);
        if (broadcastPorts != null)
            foreach (int port in broadcastPorts.Distinct())
                foreach (var b in BroadcastAddresses().Append(IPAddress.Broadcast).Distinct())
                    TrySend(udp, query, new IPEndPoint(b, port));

        var answers = new Dictionary<IPEndPoint, ServerRow>();
        udp.Client.ReceiveTimeout = 50;
        while (clock.ElapsedMilliseconds < waitMs)
        {
            try
            {
                IPEndPoint? from = null;
                var data = udp.Receive(ref from);
                if (from == null || answers.ContainsKey(from) || !Protocol.ReadInfo(data, out _, out var name, out int players, out int max)) continue;
                string address = asked.TryGetValue(from, out var t) ? t.address : from.Address.ToString();
                answers[from] = new ServerRow(address, from.Port, name, players, max, (int)clock.ElapsedMilliseconds, true);
            }
            catch (SocketException) { }  // timeout, or a closed port answering "unreachable"
        }

        var rows = new List<ServerRow>();
        foreach (var (ep, t) in asked)
            rows.Add(answers.Remove(ep, out var row) ? row : new ServerRow(t.address, t.port, "", 0, 0, 0, false));
        // The same host answers once per network card it hears us on: keep one line per name and port.
        rows.AddRange(answers.Values.GroupBy(r => (r.Name, r.Port)).Select(g => g.OrderBy(r => r.Ping).First()));
        return rows;
    }

    static void TrySend(UdpClient udp, byte[] packet, IPEndPoint to)
    {
        try { udp.Send(packet, packet.Length, to); } catch { }
    }

    static IEnumerable<IPAddress> BroadcastAddresses()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
            foreach (var a in n.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                byte[] ip = a.Address.GetAddressBytes(), mask = a.IPv4Mask.GetAddressBytes();
                yield return new IPAddress(ip.Select((b, i) => (byte)(b | ~mask[i])).ToArray());
            }
    }
}
