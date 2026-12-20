using System.Globalization;
using P139.Protocol;

namespace P139.Tests;

public class ProtocolTests
{
    /// <summary>630 packets built by P139PacketGenerator's own encoder (21 types x 5 sessions x 6 positions).</summary>
    public static IEnumerable<object[]> Vectors() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "p139-test-vectors-630.csv")).Skip(1)
            .Select(l => new object[] { l });

    private static (P139Input Input, string Hex) Parse(string line)
    {
        var f = line.Split(',');
        var type = (MessageType)byte.Parse(f[0]);
        var ci = CultureInfo.InvariantCulture;
        var hazard = P139Codec.IsHazard(type);
        var input = new P139Input
        {
            Type = type, SessionId = uint.Parse(f[1]), Latitude = double.Parse(f[2], ci), Longitude = double.Parse(f[3], ci),
            Timestamp = uint.Parse(f[4]), Flags = (StatusFlags)ushort.Parse(f[5]), Reserved = byte.Parse(f[9]),
            SpeedKnots = hazard ? (byte)0 : byte.Parse(f[6]),
            HeadingDegrees = hazard ? (ushort)0 : ushort.Parse(f[7]),
            AltitudeMeters = hazard ? (short)0 : short.Parse(f[8]),
            Severity = hazard ? (Severity)byte.Parse(f[6]) : Severity.ADVISORY,
            RadiusMeters = hazard ? ushort.Parse(f[7]) : (ushort)0,
            DurationMinutes = hazard ? short.Parse(f[8]) : (short)0,
        };
        return (input, f[10]);
    }

    [Theory, MemberData(nameof(Vectors))]
    public void Encodes_the_same_bytes_as_the_original_generator(string line)
    {
        var (input, hex) = Parse(line);
        Assert.Equal(hex, Convert.ToHexString(P139Codec.Encode(input)));
    }

    [Theory, MemberData(nameof(Vectors))]
    public void Decodes_every_field_back(string line)
    {
        var (i, hex) = Parse(line);
        var p = P139Codec.Decode(Convert.FromHexString(hex));
        Assert.True(p.IsValid, string.Join("; ", p.Problems));
        Assert.Equal(2, p.Version);
        Assert.Equal(i.Type, p.Type);
        Assert.Equal(P139Codec.HashSession(i.SessionId), p.SessionHash);
        Assert.Equal(i.Latitude, p.Latitude, 7);
        Assert.Equal(i.Longitude, p.Longitude, 7);
        Assert.Equal(i.Timestamp, p.Timestamp);
        Assert.Equal(i.Flags, p.Flags);
        Assert.Equal(i.Reserved, p.Reserved);
        if (p.IsHazard)
        {
            Assert.Equal((byte)i.Severity, p.VelocityOrSeverity);
            Assert.Equal(i.RadiusMeters, p.HeadingOrRadius);
            Assert.Equal(i.DurationMinutes, p.AltitudeOrDuration);
        }
        else
        {
            Assert.Equal(i.SpeedKnots, p.VelocityOrSeverity);
            Assert.Equal(i.HeadingDegrees, p.HeadingOrRadius);
            Assert.Equal(i.AltitudeMeters, p.AltitudeOrDuration);
        }
    }

    [Theory]
    [InlineData(1u, 7079)]
    [InlineData(123456u, 65197)]
    [InlineData(987654321u, 38277)]
    [InlineData(4000000000u, 2776)]
    public void Session_hash_wraps_at_32_bits(uint session, int hash) => Assert.Equal(hash, P139Codec.HashSession(session));

    [Fact]
    public void Crc8_is_the_standard_polynomial_7_check_value() =>
        Assert.Equal(0xF4, P139Codec.Crc8("123456789"u8)); // CRC-8/SMBUS check value

    [Fact]
    public void A_flipped_bit_is_rejected()
    {
        var b = P139Codec.Encode(new P139Input { Type = MessageType.SOS, SessionId = 42, Latitude = 38.04, Longitude = -84.50 });
        b[6] ^= 0x01;
        var p = P139Codec.Decode(b);
        Assert.False(p.IsValid);
        Assert.Contains(p.Problems, x => x.StartsWith("Checksum"));
    }

    [Fact]
    public void A_wrong_version_is_rejected()
    {
        var b = P139Codec.Encode(new P139Input { Type = MessageType.FIRE });
        b[0] = (byte)((3 << 4) | (b[0] & 0x0F));
        b[24] = P139Codec.Crc8(b.AsSpan(0, 24));
        Assert.Contains(P139Codec.Decode(b).Problems, x => x.StartsWith("Version"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    [InlineData(26)]
    public void A_wrong_length_is_rejected(int n) => Assert.False(P139Codec.Decode(new byte[n]).IsValid);

    [Fact]
    public void An_ack_echoes_the_session_hash()
    {
        var ack = P139Codec.Decode(P139Codec.EncodeAck(4242));
        Assert.True(ack.IsValid);
        Assert.Equal(MessageType.ACK, ack.Type);
        Assert.Equal(4242, ack.SessionHash);
    }

    [Theory]
    [InlineData(0, 1, 0)]    // north: latitude goes up
    [InlineData(90, 0, 1)]   // east: longitude goes up
    [InlineData(180, -1, 0)] // south
    [InlineData(270, 0, -1)] // west
    public void Movement_follows_the_heading(double heading, int dLat, int dLon)
    {
        var sim = new MovementSimulator(0, 0, 10, heading);
        sim.Step(3600); // 10 knots for an hour = 10 nautical miles = 1/6 degree on the equator
        Assert.Equal(dLat / 6.0, sim.Latitude, 3);
        Assert.Equal(dLon / 6.0, sim.Longitude, 3);
    }
}
