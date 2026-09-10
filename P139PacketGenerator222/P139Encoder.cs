using System;

public static class P139Encoder
{
    public const byte PROTOCOL_VERSION = 0x02;

    private static readonly byte[] CRC8_TABLE = new byte[]
    {
        // same table as TS version (copy values directly)
        0x00,0x07,0x0E,0x09,0x1C,0x1B,0x12,0x15,
        // ... fill in full table from encoder.ts ...
    };

    private static byte CalculateCrc8(byte[] data, int length)
    {
        byte crc = 0x00;
        for (int i = 0; i < length; i++)
        {
            crc = CRC8_TABLE[crc ^ data[i]];
        }
        return crc;
    }

    private static int CoordToE7(double coord) => (int)Math.Round(coord * 10000000.0);

    private static double E7ToCoord(int e7) => e7 / 10000000.0;

    private static bool IsHazard(MessageType type) => (byte)type >= 0x10 && (byte)type <= 0x3F;

    private static ushort HashSessionId(uint sessionId)
    {
        uint h = sessionId & 0xFFFFFFFF;
        h = ((h >> 16) ^ h) * 0x45D9F3B;
        h = ((h >> 16) ^ h) * 0x45D9F3B;
        h = (h >> 16) ^ h;
        return (ushort)(h & 0xFFFF);
    }

    public static byte[] EncodePacketV2(P139PacketInput input)
    {
        var bytes = new byte[25];

        var messageType = input.MessageType;
        bool isHazard = IsHazard(messageType);

        bytes[0] = (byte)((PROTOCOL_VERSION << 4) | (((byte)messageType >> 4) & 0x0F));
        bytes[1] = (byte)messageType;

        ushort hashed = HashSessionId(input.SessionId);
        BitConverter.GetBytes(hashed).CopyTo(bytes, 2); // little-endian

        BitConverter.GetBytes(CoordToE7(input.Latitude)).CopyTo(bytes, 4);
        BitConverter.GetBytes(CoordToE7(input.Longitude)).CopyTo(bytes, 8);

        uint ts = input.Timestamp ?? (uint)(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        BitConverter.GetBytes(ts).CopyTo(bytes, 12);

        BitConverter.GetBytes(input.StatusFlags).CopyTo(bytes, 16);

        if (isHazard)
        {
            bytes[18] = input.Severity ?? (byte)Severity.ADVISORY;
            BitConverter.GetBytes(input.RadiusMeters ?? 0).CopyTo(bytes, 19);
            BitConverter.GetBytes(input.DurationMinutes ?? 0).CopyTo(bytes, 21);
        }
        else
        {
            bytes[18] = input.VelocityKnots ?? 0;
            BitConverter.GetBytes(input.Heading ?? 0).CopyTo(bytes, 19);
            BitConverter.GetBytes(input.AltitudeMeters ?? 0).CopyTo(bytes, 21);
        }

        bytes[23] = input.Reserved;

        bytes[24] = CalculateCrc8(bytes, 24);

        return bytes;
    }

    public static byte[] EncodeAckPacket(ushort originalHashedSessionId, uint? timestamp = null)
    {
        var bytes = new byte[25];

        bytes[0] = (byte)((PROTOCOL_VERSION << 4) | (((byte)MessageType.ACK >> 4) & 0x0F));
        bytes[1] = (byte)MessageType.ACK;

        BitConverter.GetBytes(originalHashedSessionId).CopyTo(bytes, 2);

        BitConverter.GetBytes(0).CopyTo(bytes, 4);
        BitConverter.GetBytes(0).CopyTo(bytes, 8);

        uint ts = timestamp ?? (uint)(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        BitConverter.GetBytes(ts).CopyTo(bytes, 12);

        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 16);
        bytes[18] = 0;
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 19);
        BitConverter.GetBytes((short)0).CopyTo(bytes, 21);
        bytes[23] = 0;

        bytes[24] = CalculateCrc8(bytes, 24);

        return bytes;
    }
}
