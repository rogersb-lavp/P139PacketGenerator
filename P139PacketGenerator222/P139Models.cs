public enum MessageType : byte
{
    SOS = 0x01,
    MAN_OVERBOARD = 0x02,
    CRASH = 0x03,
    MEDICAL = 0x04,
    FLOOD = 0x10,
    FIRE = 0x11,
    AVALANCHE = 0x12,
    WEATHER = 0x13,
    DAM = 0x20,
    HAZMAT = 0x21,
    STRUCTURE = 0x22,
    ICE = 0x23,
    VOLCANIC = 0x30,
    WILDLIFE = 0x31,
    CIVIL = 0x32,
    RESPONDING = 0x40,
    ACK = 0x41,
    CANCEL = 0x42,
    HEARTBEAT = 0x43,
    ALL_CLEAR = 0x50,
    ESCALATE = 0x51,
}

[Flags]
public enum StatusFlags : ushort
{
    SOS = 0x01,
    MAN_OVERBOARD = 0x02,
    LOW_BATTERY = 0x04,
    CRASH = 0x08,
    ANCHOR = 0x10,
    CRUISING = 0x20,
    HIGH_SPEED = 0x40,
    ACK_REQUIRED = 0x80,
    VERIFIED = 0x100,
    ESCALATED = 0x200,
}

public enum Severity : byte
{
    ADVISORY = 0x01,
    WATCH = 0x02,
    WARNING = 0x03,
    EXTREME = 0x04,
}

public class P139PacketInput
{
    public MessageType MessageType { get; set; } = MessageType.HEARTBEAT;
    public uint SessionId { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public uint? Timestamp { get; set; }
    public ushort StatusFlags { get; set; }
    public byte? VelocityKnots { get; set; }
    public ushort? Heading { get; set; }
    public short? AltitudeMeters { get; set; }
    public byte? Severity { get; set; }
    public ushort? RadiusMeters { get; set; }
    public short? DurationMinutes { get; set; }
    public byte Reserved { get; set; }
}
