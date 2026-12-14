using System.Buffers.Binary;
using System.Text;

namespace Solana;

// UDP packet format: the same as plugin/protocol.h. Change both together.
static class Protocol
{
    public const uint Magic = 0x4E4F444C;  // "LDON"
    public const byte Version = 5;
    public const byte Hello = 1, Pose = 2, Bye = 3, Query = 4, Info = 5, Chat = 6, State = 7, Shot = 8, Punch = 9, Hit = 10, World = 11, Ping = 12;
    public const int NameMax = 32, ChatMax = 96;
    const int HeaderSize = 8, PoseSize = 62, HelloSize = NameMax + 12;
    public const ulong Lucia = 0x6B13B6B43F959856, Jason = 0xFBF1DAE41545B75D;  // the game's two leads

    public record struct PoseData(uint TimeMs, float X, float Y, float Z, float Heading, byte Flags, ulong Vehicle, float Pitch, float Roll);

    static byte[] Header(byte type, ushort seq, int payload)
    {
        var b = new byte[HeaderSize + payload];
        BinaryPrimitives.WriteUInt32LittleEndian(b, Magic);
        b[4] = Version;
        b[5] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), seq);
        return b;
    }

    public static byte[] HelloPacket(string name, ulong model, uint color, ushort seq)
    {
        var b = Header(Hello, seq, HelloSize);
        var bytes = Encoding.UTF8.GetBytes(name);
        Array.Copy(bytes, 0, b, HeaderSize, Math.Min(bytes.Length, NameMax - 1));
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(HeaderSize + NameMax), model);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(HeaderSize + NameMax + 8), color);
        return b;
    }

    public static byte[] PosePacket(PoseData p, ushort seq)
    {
        var b = Header(Pose, seq, PoseSize);
        var s = b.AsSpan(HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(s, p.TimeMs);
        BinaryPrimitives.WriteSingleLittleEndian(s[4..], p.X);
        BinaryPrimitives.WriteSingleLittleEndian(s[8..], p.Y);
        BinaryPrimitives.WriteSingleLittleEndian(s[12..], p.Z);
        BinaryPrimitives.WriteSingleLittleEndian(s[16..], p.Heading);
        s[20] = p.Flags;
        BinaryPrimitives.WriteUInt64LittleEndian(s[21..], p.Vehicle);
        BinaryPrimitives.WriteSingleLittleEndian(s[29..], p.Pitch);
        BinaryPrimitives.WriteSingleLittleEndian(s[33..], p.Roll);  // shortcut: no velocity nor aim (bytes 37-61 zero): the fake player is pulled along by its gaps
        return b;
    }

    public static byte[] ChatPacket(string text, ushort seq)
    {
        var b = Header(Chat, seq, ChatMax);
        var bytes = Encoding.UTF8.GetBytes(text);
        Array.Copy(bytes, 0, b, HeaderSize, Math.Min(bytes.Length, ChatMax - 1));
        return b;
    }

    // The text of a chat packet, or null.
    public static string? ReadChat(byte[] b)
    {
        if (b.Length < HeaderSize + ChatMax || b[5] != Chat) return null;
        var s = b.AsSpan(HeaderSize, ChatMax);
        int end = s.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? s : s[..end]);
    }

    public static byte[] ByePacket(ushort seq) => Header(Bye, seq, 0);

    public static byte[] QueryPacket(ushort seq) => Header(Query, seq, 0);

    // A host's answer to a query: its name and how many players it holds.
    public static bool ReadInfo(ReadOnlySpan<byte> b, out ushort seq, out string name, out int players, out int maxPlayers)
    {
        seq = 0; name = ""; players = maxPlayers = 0;
        if (b.Length < HeaderSize + NameMax + 3 || BinaryPrimitives.ReadUInt32LittleEndian(b) != Magic || b[4] != Version || b[5] != Info) return false;
        seq = BinaryPrimitives.ReadUInt16LittleEndian(b[6..]);
        var s = b[HeaderSize..];
        int end = s[..NameMax].IndexOf((byte)0);
        name = Encoding.UTF8.GetString(s[..(end < 0 ? NameMax : end)]);
        players = s[NameMax];
        maxPlayers = s[NameMax + 1];
        return true;
    }

    // The packet type, or 0 when it is not ours.
    public static byte Read(ReadOnlySpan<byte> b, out PoseData pose, out string name, out ulong model)
    {
        pose = default;
        name = "";
        model = 0;
        if (b.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(b) != Magic || b[4] != Version) return 0;
        var s = b[HeaderSize..];
        switch (b[5])
        {
            case Pose when s.Length >= PoseSize:
                pose = new PoseData(BinaryPrimitives.ReadUInt32LittleEndian(s), BinaryPrimitives.ReadSingleLittleEndian(s[4..]),
                    BinaryPrimitives.ReadSingleLittleEndian(s[8..]), BinaryPrimitives.ReadSingleLittleEndian(s[12..]),
                    BinaryPrimitives.ReadSingleLittleEndian(s[16..]), s[20], BinaryPrimitives.ReadUInt64LittleEndian(s[21..]),
                    BinaryPrimitives.ReadSingleLittleEndian(s[29..]), BinaryPrimitives.ReadSingleLittleEndian(s[33..]));
                return Pose;
            case Hello when s.Length >= HelloSize:
                int end = s[..NameMax].IndexOf((byte)0);
                name = Encoding.UTF8.GetString(s[..(end < 0 ? NameMax : end)]);
                model = BinaryPrimitives.ReadUInt64LittleEndian(s[NameMax..]);
                return Hello;
            case Bye:
                return Bye;
        }
        return 0;
    }
}
