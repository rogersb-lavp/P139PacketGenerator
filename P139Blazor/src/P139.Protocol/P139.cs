using System.Buffers.Binary;

namespace P139.Protocol;

/// <summary>P139 message types. 0x10–0x3F are hazards; the rest carry movement.</summary>
public enum MessageType : byte
{
    SOS = 0x01, MAN_OVERBOARD = 0x02, CRASH = 0x03, MEDICAL = 0x04,
    FLOOD = 0x10, FIRE = 0x11, AVALANCHE = 0x12, WEATHER = 0x13,
    DAM = 0x20, HAZMAT = 0x21, STRUCTURE = 0x22, ICE = 0x23,
    VOLCANIC = 0x30, WILDLIFE = 0x31, CIVIL = 0x32,
    RESPONDING = 0x40, ACK = 0x41, CANCEL = 0x42, HEARTBEAT = 0x43,
    ALL_CLEAR = 0x50, ESCALATE = 0x51,
}

[Flags]
public enum StatusFlags : ushort
{
    None = 0,
    SOS = 0x01, MAN_OVERBOARD = 0x02, LOW_BATTERY = 0x04, CRASH = 0x08,
    ANCHOR = 0x10, CRUISING = 0x20, HIGH_SPEED = 0x40, ACK_REQUIRED = 0x80,
    VERIFIED = 0x100, ESCALATED = 0x200,
}

public enum Severity : byte { ADVISORY = 0x01, WATCH = 0x02, WARNING = 0x03, EXTREME = 0x04 }

/// <summary>What to send. Hazard types use Severity/Radius/Duration; all others use Speed/Heading/Altitude.</summary>
public sealed record P139Input
{
    public MessageType Type { get; init; } = MessageType.HEARTBEAT;
    public uint SessionId { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    /// <summary>Unix seconds; null = now.</summary>
    public uint? Timestamp { get; init; }
    public StatusFlags Flags { get; init; }
    public byte SpeedKnots { get; init; }
    public ushort HeadingDegrees { get; init; }
    public short AltitudeMeters { get; init; }
    public Severity Severity { get; init; } = Severity.ADVISORY;
    public ushort RadiusMeters { get; init; }
    public short DurationMinutes { get; init; }
    public byte Reserved { get; init; }
}

/// <summary>A decoded packet. <see cref="Problems"/> is empty when the packet is valid.</summary>
public sealed record P139Packet
{
    public int Version { get; init; }
    public int TypeGroup { get; init; }
    public MessageType Type { get; init; }
    public ushort SessionHash { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public uint Timestamp { get; init; }
    public StatusFlags Flags { get; init; }
    /// <summary>Byte 18: speed in knots, or severity for hazards.</summary>
    public byte VelocityOrSeverity { get; init; }
    /// <summary>Bytes 19–20: heading in degrees, or radius in metres for hazards.</summary>
    public ushort HeadingOrRadius { get; init; }
    /// <summary>Bytes 21–22: altitude in metres, or duration in minutes for hazards.</summary>
    public short AltitudeOrDuration { get; init; }
    public byte Reserved { get; init; }
    public byte Crc { get; init; }
    public byte ExpectedCrc { get; init; }
    public IReadOnlyList<string> Problems { get; init; } = [];

    public bool IsValid => Problems.Count == 0;
    public bool IsHazard => P139Codec.IsHazard(Type);
    public DateTimeOffset Time => DateTimeOffset.FromUnixTimeSeconds(Timestamp);
}

/// <summary>
/// P139 version 2: a fixed 25-byte, little-endian frame.
/// <code>
/// 0      version (high 4 bits) | type group (low 4 bits)
/// 1      message type
/// 2-3    session ID hashed to 16 bits
/// 4-7    latitude  x 10^7 (int32)
/// 8-11   longitude x 10^7 (int32)
/// 12-15  Unix time, seconds
/// 16-17  status flags
/// 18     speed (knots)       | hazard: severity
/// 19-20  heading (degrees)   | hazard: radius (m)
/// 21-22  altitude (m)        | hazard: duration (min)
/// 23     reserved
/// 24     CRC-8 (poly 0x07) of bytes 0-23
/// </code>
/// Byte-compatible with P139PacketGenerator's P139Encoder and the Rust reference library.
/// </summary>
public static class P139Codec
{
    public const int PacketSize = 25;
    public const byte ProtocolVersion = 0x02;
    public const int DefaultPort = 13900;

    private static readonly byte[] CrcTable = BuildCrcTable();

    private static byte[] BuildCrcTable()
    {
        var t = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var c = (byte)i;
            for (var b = 0; b < 8; b++) c = (byte)((c & 0x80) != 0 ? (c << 1) ^ 0x07 : c << 1);
            t[i] = c;
        }
        return t;
    }

    public static byte Crc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (var b in data) crc = CrcTable[crc ^ b];
        return crc;
    }

    public static bool IsHazard(MessageType t) => (byte)t is >= 0x10 and <= 0x3F;

    /// <summary>32-bit session ID to 16 bits. Unsigned 32-bit arithmetic that wraps, as in C, C# and Rust.</summary>
    public static ushort HashSession(uint sessionId)
    {
        unchecked
        {
            var h = sessionId;
            h = ((h >> 16) ^ h) * 0x45D9F3B;
            h = ((h >> 16) ^ h) * 0x45D9F3B;
            h = (h >> 16) ^ h;
            return (ushort)(h & 0xFFFF);
        }
    }

    public static int ToE7(double degrees) => (int)Math.Round(degrees * 10_000_000.0);

    public static byte[] Encode(P139Input p)
    {
        var b = new byte[PacketSize];
        var hazard = IsHazard(p.Type);
        b[0] = (byte)((ProtocolVersion << 4) | (((byte)p.Type >> 4) & 0x0F));
        b[1] = (byte)p.Type;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), HashSession(p.SessionId));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), ToE7(p.Latitude));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), ToE7(p.Longitude));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), p.Timestamp ?? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(16), (ushort)p.Flags);
        if (hazard)
        {
            b[18] = (byte)p.Severity;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(19), p.RadiusMeters);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(21), p.DurationMinutes);
        }
        else
        {
            b[18] = p.SpeedKnots;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(19), p.HeadingDegrees);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(21), p.AltitudeMeters);
        }
        b[23] = p.Reserved;
        b[24] = Crc8(b.AsSpan(0, 24));
        return b;
    }

    /// <summary>An ACK echoes the hashed session of the packet it answers.</summary>
    public static byte[] EncodeAck(ushort sessionHash, uint? timestamp = null)
    {
        var b = new byte[PacketSize];
        b[0] = (byte)((ProtocolVersion << 4) | (((byte)MessageType.ACK >> 4) & 0x0F));
        b[1] = (byte)MessageType.ACK;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), sessionHash);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), timestamp ?? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        b[24] = Crc8(b.AsSpan(0, 24));
        return b;
    }

    /// <summary>
    /// Decodes any datagram. Never throws: a wrong length, checksum, version or unknown type is listed in
    /// <see cref="P139Packet.Problems"/>, and the fields are still filled in where the bytes allow.
    /// </summary>
    public static P139Packet Decode(ReadOnlySpan<byte> d)
    {
        if (d.Length != PacketSize)
            return new P139Packet { Problems = [$"Length is {d.Length} bytes, not {PacketSize}"] };

        var problems = new List<string>();
        var expected = Crc8(d[..24]);
        if (expected != d[24]) problems.Add($"Checksum is 0x{d[24]:X2}, expected 0x{expected:X2}");
        var version = d[0] >> 4;
        if (version != ProtocolVersion) problems.Add($"Version is {version}, expected {ProtocolVersion}");
        var type = (MessageType)d[1];
        if (!Enum.IsDefined(type)) problems.Add($"Unknown message type 0x{d[1]:X2}");
        else if ((d[0] & 0x0F) != (d[1] >> 4)) problems.Add("Type group in byte 0 does not match the message type");

        return new P139Packet
        {
            Version = version,
            TypeGroup = d[0] & 0x0F,
            Type = type,
            SessionHash = BinaryPrimitives.ReadUInt16LittleEndian(d[2..]),
            Latitude = BinaryPrimitives.ReadInt32LittleEndian(d[4..]) / 10_000_000.0,
            Longitude = BinaryPrimitives.ReadInt32LittleEndian(d[8..]) / 10_000_000.0,
            Timestamp = BinaryPrimitives.ReadUInt32LittleEndian(d[12..]),
            Flags = (StatusFlags)BinaryPrimitives.ReadUInt16LittleEndian(d[16..]),
            VelocityOrSeverity = d[18],
            HeadingOrRadius = BinaryPrimitives.ReadUInt16LittleEndian(d[19..]),
            AltitudeOrDuration = BinaryPrimitives.ReadInt16LittleEndian(d[21..]),
            Reserved = d[23],
            Crc = d[24],
            ExpectedCrc = expected,
            Problems = problems,
        };
    }
}

/// <summary>Moves a position at a set speed along a set heading (0 = north, 90 = east).</summary>
public sealed class MovementSimulator(double latitude, double longitude, double speedKnots, double headingDegrees)
{
    private const double EarthRadiusM = 6_371_000;
    public double Latitude { get; private set; } = latitude;
    public double Longitude { get; private set; } = longitude;
    public double SpeedKnots { get; set; } = speedKnots;
    public double HeadingDegrees { get; set; } = headingDegrees;

    /// <summary>Advances by the distance covered in <paramref name="seconds"/>, along a great circle.</summary>
    public void Step(double seconds)
    {
        var distance = SpeedKnots * 0.514444 * seconds;
        var d = distance / EarthRadiusM;
        var brg = HeadingDegrees * Math.PI / 180;
        var lat1 = Latitude * Math.PI / 180;
        var lon1 = Longitude * Math.PI / 180;
        var lat2 = Math.Asin(Math.Sin(lat1) * Math.Cos(d) + Math.Cos(lat1) * Math.Sin(d) * Math.Cos(brg));
        var lon2 = lon1 + Math.Atan2(Math.Sin(brg) * Math.Sin(d) * Math.Cos(lat1), Math.Cos(d) - Math.Sin(lat1) * Math.Sin(lat2));
        Latitude = lat2 * 180 / Math.PI;
        Longitude = (lon2 * 180 / Math.PI + 540) % 360 - 180;
    }
}
