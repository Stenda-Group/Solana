using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Solana;

// A simulated second player, to test with a single game: it joins the host, then walks along the positions the
// host sends it, staying 1.5 m behind. Only spots the host stood on, so it is always on the ground.
sealed class FakePlayer : IDisposable
{
    readonly UdpClient _udp = new(0);
    readonly IPEndPoint _host;
    readonly CancellationTokenSource _stop = new();
    readonly Queue<Protocol.PoseData> _trail = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    Protocol.PoseData _latest, _lastQueued;
    Protocol.PoseData? _shown;
    ushort _seq;
    public int PosesReceived;
    public string HostName = "";
    ulong _hostModel;

    public FakePlayer(string address, int port)
    {
        _host = new IPEndPoint(Dns.GetHostAddresses(address).First(a => a.AddressFamily == AddressFamily.InterNetwork), port);
        _ = Task.Run(Receive);
        _ = Task.Run(Send);
    }

    async Task Receive()
    {
        while (!_stop.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await _udp.ReceiveAsync(_stop.Token); }
            catch (SocketException) { continue; }  // Windows reports here that the host's port closed (a restart): keep listening
            catch { return; }
            byte type = Protocol.Read(r.Buffer, out var pose, out var name, out var model);
            if (type == Protocol.Hello) { HostName = name; _hostModel = model; }
            if (r.Buffer.Length > 5 && r.Buffer[5] is Protocol.State or Protocol.Shot)  // carries what you carry, shoots where you shoot
                await _udp.SendAsync(r.Buffer, _host);
            if (Protocol.ReadChat(r.Buffer) is { } said)  // answers, so the console's chat can be tried alone
                await _udp.SendAsync(Protocol.ChatPacket("> " + said, _seq++), _host);
            if (type != Protocol.Pose) continue;
            Interlocked.Increment(ref PosesReceived);
            lock (_trail)
            {
                if (Far(pose, _lastQueued, 0.1f) || pose.Vehicle != _lastQueued.Vehicle) _trail.Enqueue(_lastQueued = pose);  // a host standing still adds nothing
                _latest = pose;
            }
        }
    }

    async Task Send()
    {
        long nextHello = 0;
        while (!_stop.IsCancellationRequested)
        {
            long t = _clock.ElapsedMilliseconds;
            if (t >= nextHello)
            {
                // The other lead than the host's, in light blue: what a real partner looks like by default.
                await _udp.SendAsync(Protocol.HelloPacket("Test player", _hostModel == Protocol.Lucia ? Protocol.Jason : Protocol.Lucia, 0x5AC8FAFF, _seq++), _host);
                nextHello = t + 1000;
            }
            // Nothing is shown until the host has moved 1.5 m (12 m in a vehicle, a car's length and a gap): on the
            // host's own spot the body would hide inside them.
            lock (_trail)
                while (_trail.Count > 0 && Far(_trail.Peek(), _latest, _latest.Vehicle != 0 || _trail.Peek().Vehicle != 0 ? 12f : 1.5f))
                    _shown = _trail.Dequeue();
            if (_shown is { } shown)
                await _udp.SendAsync(Protocol.PosePacket(shown with { TimeMs = (uint)t }, _seq++), _host);
            try { await Task.Delay(50, _stop.Token); } catch { return; }
        }
    }

    static bool Far(Protocol.PoseData a, Protocol.PoseData b, float metres) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) >= metres * metres;

    public void Dispose()
    {
        _stop.Cancel();
        try { _udp.Send(Protocol.ByePacket(_seq++), _host); } catch { }
        _udp.Dispose();
    }
}
