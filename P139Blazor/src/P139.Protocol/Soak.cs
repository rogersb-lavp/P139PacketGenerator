using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace P139.Protocol.Soak;

// The P139 Telemetry UI test harness (WinForms, Sept 2026), moved into a library so any front end can run it:
// the channel emulator on the sending PC, active dedup on the receiving PC, and the per-packet verdict that the
// receiver sends back so the sender's log has one line per packet with both sides on it.

/// <summary>What the sending PC does to the traffic before it goes on the wire.</summary>
public sealed record SoakSettings
{
    public int PacketCount { get; init; } = 50;

    /// <summary>Overwrite 1–3 random bytes (0–23) with one of <see cref="Patterns"/> on this share of packets.</summary>
    public bool Corrupt { get; init; } = true;
    public double CorruptPercent { get; init; } = 30;
    /// <summary>Byte patterns: hex ("AA", "0x55") or 8 binary digits ("10010110").</summary>
    public IReadOnlyList<string> Patterns { get; init; } = ["AA", "CC", "55", "10010110", "10000001"];

    /// <summary>Flip 1–3 random bits in bytes 0–23 of every packet.</summary>
    public bool BitFlip { get; init; }

    /// <summary>Drop bursts of 3–5 packets, started with this chance per packet; also forces the boundary bursts.</summary>
    public bool Drop { get; init; }
    public double DropPercent { get; init; } = 15;

    public bool Delay { get; init; }
    public int DelayMs { get; init; } = 100;
    public int JitterMs { get; init; } = 30;

    /// <summary>Send 2–3 byte-identical copies of this share of packets (a second bearer delivering the same frame).</summary>
    public bool DuplicateBursts { get; init; } = true;
    public double DuplicatePercent { get; init; } = 10;

    /// <summary>Same seed, same run. Null picks one at random (it is written in the log so a run can be repeated).</summary>
    public int? Seed { get; init; }

    public string Describe() =>
        string.Create(CultureInfo.InvariantCulture,
            $"Emulator: Corrupt={(Corrupt ? $"{CorruptPercent}% of packets, 1-3 bytes from patterns [{string.Join(", ", Patterns)}]" : "OFF")}, " +
            $"Delay={(Delay ? $"{DelayMs}ms +/- {JitterMs}ms" : "OFF")}, " +
            $"Drop={(Drop ? $"{DropPercent}% burst-trigger chance, 3-5 consecutive" : "OFF")}, " +
            $"BitFlip={(BitFlip ? "ON" : "OFF")}, " +
            $"DuplicateBurst={(DuplicateBursts ? $"ON ({DuplicatePercent}% chance per packet, 2-3 byte-identical copies)" : "OFF")}, " +
            $"BoundaryBursts={(Drop ? "ON (burst at start of run, burst ending at last packet, one zero-gap back-to-back burst)" : "OFF (needs Drop)")}");

    public static byte ParsePattern(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return 0;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return Convert.ToByte(text[2..], 16);
        if (text.Length == 8 && text.All(c => c is '0' or '1')) return Convert.ToByte(text, 2);
        return Convert.ToByte(text, 16);
    }

    public IReadOnlyList<byte> PatternBytes()
    {
        var list = new List<byte>();
        foreach (var p in Patterns)
        {
            try { if (p.Trim().Length > 0) list.Add(ParsePattern(p)); } catch (FormatException) { } catch (OverflowException) { }
        }
        return list.Count == 0 ? [0x00] : list;
    }
}

/// <summary>What makes two frames "the same" for dedup.</summary>
public enum DedupKey
{
    /// <summary>Session hash + timestamp + CRC-8, as in the delivered WinForms harness. Two different packets can
    /// share it: the 16-bit session hash and the 8-bit CRC can both collide in the same second.</summary>
    Composite,
    /// <summary>All 25 bytes. A duplicate-burst copy is byte-identical, so this never mistakes two packets for one.</summary>
    WholeFrame,
}

/// <summary>Active dedup on the receiving PC.</summary>
public sealed record DedupSettings
{
    public DedupKey Key { get; init; } = DedupKey.Composite;
    public const int WindowMin = 500, WindowMax = 10_000, EntriesMin = 16, EntriesMax = 100_000;
    public bool Enabled { get; init; } = true;
    public int WindowMs { get; init; } = 2000;
    public int MaxEntries { get; init; } = 1024;

    public DedupSettings Clamped() => this with
    {
        WindowMs = Math.Clamp(WindowMs, WindowMin, WindowMax),
        MaxEntries = Math.Clamp(MaxEntries, EntriesMin, EntriesMax),
    };

    public string KeyName => Key == DedupKey.WholeFrame ? "all 25 bytes" : "SessionIdHash+Timestamp+CRC8";

    public string Describe() => Enabled
        ? $"Active dedup: ON -- window={WindowMs}ms, max cache entries={MaxEntries} (FIFO drop when exceeded), key={KeyName}"
        : "Active dedup: OFF -- every frame is counted as received, no suppression (baseline/raw mode)";
}

/// <summary>P139 has no sequence or message ID, so a repeat is recognised by its key (see <see cref="DedupKey"/>)
/// seen again inside a sliding time window. The cache is FIFO and capped.</summary>
public sealed class DedupCache(DedupSettings settings)
{
    private readonly DedupSettings _s = settings.Clamped();
    private readonly Queue<(UInt128 Key, DateTime Seen)> _keys = new();

    public int Count => _keys.Count;

    public static (ushort Session, uint Time, byte Crc) KeyOf(ReadOnlySpan<byte> frame) =>
        frame.Length < P139Codec.PacketSize
            ? ((ushort)0, 0u, (byte)0)
            : (BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]), BinaryPrimitives.ReadUInt32LittleEndian(frame[12..]), frame[24]);

    private UInt128 Key(ReadOnlySpan<byte> frame)
    {
        if (_s.Key == DedupKey.Composite)
        {
            var (session, time, crc) = KeyOf(frame);
            return ((UInt128)session << 40) | ((UInt128)time << 8) | crc;
        }
        // Whole frame: 25 bytes don't fit 128 bits, so keep a strong hash of them.
        Span<byte> h = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(frame, h);
        return BinaryPrimitives.ReadUInt128LittleEndian(h);
    }

    /// <summary>True when the frame repeats one seen inside the window; otherwise remembers it and returns false.</summary>
    public bool SeenBefore(ReadOnlySpan<byte> frame, DateTime nowUtc)
    {
        if (!_s.Enabled) return false;
        var window = TimeSpan.FromMilliseconds(_s.WindowMs);
        while (_keys.Count > 0 && nowUtc - _keys.Peek().Seen > window) _keys.Dequeue();
        var k = Key(frame);
        if (_keys.Any(x => x.Key == k)) return true;
        _keys.Enqueue((k, nowUtc));
        while (_keys.Count > _s.MaxEntries) _keys.Dequeue();
        return false;
    }
}

public enum Verdict { Pass, Fail, Dup }

/// <summary>
/// The receiving PC's answer to one frame, sent back as one line of text:
/// <c>PASS|FAIL|DUP &lt;50 hex chars as received&gt; &lt;receiver's count&gt; [rssi=-87.0 snr=7.5]</c>.
/// RSSI and SNR are filled in once a radio supplies them.
/// </summary>
public sealed record ReceiverVerdict(Verdict Status, string ReceivedHex, int ReceiverSeq, double? Rssi = null, double? Snr = null)
{
    public string ToLine()
    {
        var sb = new StringBuilder($"{Status.ToString().ToUpperInvariant()} {ReceivedHex} {ReceiverSeq}");
        if (Rssi is { } r) sb.Append(CultureInfo.InvariantCulture, $" rssi={r:0.0}");
        if (Snr is { } s) sb.Append(CultureInfo.InvariantCulture, $" snr={s:0.0}");
        return sb.ToString();
    }

    public static ReceiverVerdict? Parse(string line)
    {
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !Enum.TryParse<Verdict>(parts[0], ignoreCase: true, out var v)) return null;
        var seq = parts.Length >= 3 && int.TryParse(parts[2], out var n) ? n : 0;
        double? rssi = null, snr = null;
        foreach (var p in parts.Skip(3))
        {
            if (p.StartsWith("rssi=") && double.TryParse(p[5..], NumberStyles.Float, CultureInfo.InvariantCulture, out var r)) rssi = r;
            if (p.StartsWith("snr=") && double.TryParse(p[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) snr = s;
        }
        return new ReceiverVerdict(v, parts[1].ToUpperInvariant(), seq, rssi, snr);
    }
}

/// <summary>The receiving PC: dedup, then the reference checks (length, CRC-8, version), then a verdict.</summary>
public sealed class SoakReceiver
{
    private readonly Lock _gate = new();
    private DedupCache _cache;

    public SoakReceiver(DedupSettings? dedup = null)
    {
        Dedup = (dedup ?? new()).Clamped();
        _cache = new DedupCache(Dedup);
    }

    public DedupSettings Dedup { get; private set; }
    public int FramesSeen { get; private set; }
    public int Suppressed { get; private set; }
    /// <summary>Frames counted as received (not duplicates).</summary>
    public int Received { get; private set; }
    public int Passed { get; private set; }
    public int Failed { get; private set; }

    /// <summary>Starts a new run: clears the counters and the cache, with these dedup settings.</summary>
    public void Reset(DedupSettings? dedup = null)
    {
        lock (_gate)
        {
            if (dedup is not null) Dedup = dedup.Clamped();
            _cache = new DedupCache(Dedup);
            FramesSeen = Suppressed = Received = Passed = Failed = 0;
        }
    }

    /// <summary>The reference decoder's three checks, in its order: length, CRC-8 over bytes 0–23, version.</summary>
    public static bool PassesReferenceChecks(ReadOnlySpan<byte> frame) =>
        frame.Length == P139Codec.PacketSize
        && P139Codec.Crc8(frame[..24]) == frame[24]
        && frame[0] >> 4 == P139Codec.ProtocolVersion;

    public ReceiverVerdict Accept(ReadOnlySpan<byte> frame, DateTime nowUtc, double? rssi = null, double? snr = null)
    {
        lock (_gate)
        {
            FramesSeen++;
            var hex = Convert.ToHexString(frame);
            if (_cache.SeenBefore(frame, nowUtc))
            {
                Suppressed++;
                return new ReceiverVerdict(Verdict.Dup, hex, Received, rssi, snr);
            }
            Received++;
            var ok = PassesReferenceChecks(frame);
            if (ok) Passed++; else Failed++;
            return new ReceiverVerdict(ok ? Verdict.Pass : Verdict.Fail, hex, Received, rssi, snr);
        }
    }

    public string Summary() => Dedup.Enabled
        ? $"Active dedup: {FramesSeen} raw frames arrived, {Suppressed} suppressed as duplicates (key: {Dedup.KeyName}, {Dedup.WindowMs}ms sliding cache, max {Dedup.MaxEntries} entries FIFO), {Received} counted as received ({Passed} pass, {Failed} fail)."
        : $"Dedup OFF this run: {FramesSeen} raw frames arrived, all {Received} counted as received ({Passed} pass, {Failed} fail).";
}

/// <summary>How the sending PC reaches the receiver: a cable, a radio, or a stand-in in the same process.</summary>
public interface ISoakLink
{
    string Name { get; }
    /// <summary>Tells the receiver a run is starting; returns its dedup description, or null if it didn't answer.</summary>
    Task<string?> BeginAsync(string runId, CancellationToken ct);
    /// <summary>Sends one frame and waits for the verdict; null when no verdict came back in time.</summary>
    Task<ReceiverVerdict?> SendAsync(byte[] frame, CancellationToken ct);
    /// <summary>Tells the receiver the run is over; returns its summary line, or null.</summary>
    Task<string?> EndAsync(CancellationToken ct);
}

/// <summary>No network: the receiver runs in this process. Used for the cloud demo and the tests.
/// With <paramref name="simulateSignal"/> it makes up RSSI and SNR figures, marked as simulated in the log.</summary>
public sealed class LoopbackLink(SoakReceiver receiver, bool simulateSignal = false, int? seed = null) : ISoakLink
{
    private readonly Random _rng = seed is { } s ? new Random(s ^ 0x5A5A) : new Random();
    public SoakReceiver Receiver { get; } = receiver;
    public string Name => simulateSignal ? "Simulated (no hardware, simulated RSSI/SNR)" : "Simulated (no hardware)";

    public Task<string?> BeginAsync(string runId, CancellationToken ct)
    {
        Receiver.Reset();
        return Task.FromResult<string?>(Receiver.Dedup.Describe());
    }

    public Task<ReceiverVerdict?> SendAsync(byte[] frame, CancellationToken ct)
    {
        double? rssi = null, snr = null;
        if (simulateSignal)
        {
            rssi = Math.Round(-70 - _rng.NextDouble() * 45, 1);
            snr = Math.Round(9 - _rng.NextDouble() * 16, 1);
        }
        return Task.FromResult<ReceiverVerdict?>(Receiver.Accept(frame, DateTime.UtcNow, rssi, snr));
    }

    public Task<string?> EndAsync(CancellationToken ct) => Task.FromResult<string?>(Receiver.Summary());
}

/// <summary>One frame of a run as the sending PC logged it.</summary>
public sealed record SoakRecord
{
    public required int Seq { get; init; }
    /// <summary>0 for the original, 1 or 2 for duplicate-burst copies.</summary>
    public int Copy { get; init; }
    public int Copies { get; init; } = 1;
    /// <summary>PASS, FAIL, DUP, DROPPED (never sent), LOST (no verdict came back), STOPPED.</summary>
    public required string Status { get; init; }
    public string SentHex { get; init; } = "";
    public string CleanHex { get; init; } = "";
    public string ReceivedHex { get; init; } = "";
    /// <summary>Bytes the emulator changed: "byte[7] 0x3C->0xAA".</summary>
    public IReadOnlyList<string> Noise { get; init; } = [];
    /// <summary>Bytes that differ between what was sent and what the receiver got (transport damage).</summary>
    public IReadOnlyList<string> WireDiffs { get; init; } = [];
    /// <summary>The receiver said PASS but the emulator had changed the frame: CRC-8 missed it.</summary>
    public bool SilentCorruption { get; init; }
    /// <summary>Decoded fields that differ from what was meant to be sent, on a frame that passed.</summary>
    public IReadOnlyList<string> PayloadMismatch { get; init; } = [];
    public bool PayloadVerified { get; init; }
    /// <summary>First frame after a drop burst: the stateless protocol has to decode it on its own.</summary>
    public bool Reacquisition { get; init; }
    public string BurstNote { get; init; } = "";
    public int? DelayMs { get; init; }
    public int ReceiverSeq { get; init; }
    public double? Rssi { get; init; }
    public double? Snr { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;

    public bool IsAlert => SilentCorruption || PayloadMismatch.Count > 0 || Status is "LOST";
}

public sealed record SoakTotals
{
    public int Planned { get; init; }
    public int Sent { get; init; }
    public int Dropped { get; init; }
    public int Frames { get; init; }
    public int Passed { get; init; }
    public int CrcErrors { get; init; }
    public int SilentCorruption { get; init; }
    public int PayloadMismatch { get; init; }
    public int DuplicateBursts { get; init; }
    public int DedupSuppressed { get; init; }
    public int Reacquisitions { get; init; }
    public int Lost { get; init; }
    public int Noisy { get; init; }
    public double? AvgRssi { get; init; }
    public double? AvgSnr { get; init; }

    public string Describe() =>
        $"Totals: dropped={Dropped}, crcErrors={CrcErrors}, silentCorruption={SilentCorruption}, payloadMismatch={PayloadMismatch}, " +
        $"duplicateBursts={DuplicateBursts} (each sent as 2-3 byte-identical copies), dedupSuppressed={DedupSuppressed}, " +
        $"reacquisitionChecks={Reacquisitions}, lost={Lost}" +
        (AvgRssi is { } r ? string.Create(CultureInfo.InvariantCulture, $", avgRssi={r:0.0} dBm, avgSnr={AvgSnr:0.0} dB") : "") + ".";
}

/// <summary>
/// Runs a soak test from the sending PC. Same order of events as the WinForms harness: build the packet, add noise,
/// decide on a drop burst, then send the frame (and any duplicate copies) and log the receiver's verdict against
/// what was meant to be sent. Every frame is written to <paramref name="log"/> in full.
/// </summary>
public sealed class SoakRun(SoakSettings settings, ISoakLink link, TextWriter log, string? runId = null)
{
    private static readonly MessageType[] Types = [MessageType.SOS, MessageType.MAN_OVERBOARD, MessageType.CRASH, MessageType.MEDICAL, MessageType.HEARTBEAT];

    private readonly List<SoakRecord> _records = [];
    private readonly Lock _gate = new();
    private SoakTotals _totals = new() { Planned = settings.PacketCount };
    private readonly List<double> _rssi = [], _snr = [];

    public string RunId { get; } = runId ?? NewRunId();
    public static string NewRunId() => DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
    public int Seed { get; } = settings.Seed ?? Random.Shared.Next();
    public SoakSettings Settings => settings;
    public string LinkName => link.Name;
    public string? ReceiverSetup { get; private set; }
    public string? ReceiverSummary { get; private set; }
    public bool Finished { get; private set; }
    public bool StoppedEarly { get; private set; }
    public string? Error { get; private set; }
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
    public DateTimeOffset? Ended { get; private set; }

    public SoakTotals Totals { get { lock (_gate) return _totals; } }
    /// <summary>Called after each frame (from the run's thread).</summary>
    public event Action<SoakRecord>? Recorded;

    public IReadOnlyList<SoakRecord> Records(int last = int.MaxValue)
    {
        lock (_gate) return _records.Count <= last ? _records.ToList() : _records.GetRange(_records.Count - last, last);
    }

    /// <summary>The packet the harness sends as number <paramref name="i"/> (0-based), as in the WinForms tool.</summary>
    public static P139Input TestPacket(int i, uint timestamp) => new()
    {
        Type = Types[i % Types.Length],
        SessionId = (uint)(500000 + i),
        Latitude = Math.Round(39.6403 + i * 0.0005, 7),
        Longitude = Math.Round(-106.3742 - i * 0.0005, 7),
        Timestamp = timestamp,
        Flags = (StatusFlags)(i % 3),
        SpeedKnots = (byte)(i % 4),
        HeadingDegrees = (ushort)(i * 11 % 360),
        AltitudeMeters = (short)(i * 5 % 3000),
    };

    private static List<string> Diff(byte[] a, byte[] b)
    {
        var d = new List<string>();
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i]) d.Add($"byte[{i}] 0x{a[i]:X2}->0x{b[i]:X2}");
        return d;
    }

    private static List<string> FieldDiffs(P139Packet want, P139Packet got)
    {
        var d = new List<string>();
        if (got.Type != want.Type) d.Add("MessageType");
        if (got.SessionHash != want.SessionHash) d.Add("SessionIdHash");
        if (got.Latitude != want.Latitude) d.Add("Latitude");
        if (got.Longitude != want.Longitude) d.Add("Longitude");
        if (got.Timestamp != want.Timestamp) d.Add("Timestamp");
        if (got.Flags != want.Flags) d.Add("StatusFlags");
        if (got.VelocityOrSeverity != want.VelocityOrSeverity) d.Add("VelocityOrSeverity");
        if (got.HeadingOrRadius != want.HeadingOrRadius) d.Add("HeadingOrRadius");
        if (got.AltitudeOrDuration != want.AltitudeOrDuration) d.Add("AltitudeOrDuration");
        if (got.Reserved != want.Reserved) d.Add("Reserved");
        return d;
    }

    private static string Block(int seq, P139Input p) => string.Create(CultureInfo.InvariantCulture,
        $"Packet #{seq}\n  MessageType         = {(byte)p.Type} ({p.Type})\n  SessionId           = {p.SessionId}\n" +
        $"  Latitude            = {p.Latitude:F7}\n  Longitude           = {p.Longitude:F7}\n  Timestamp           = {p.Timestamp}\n" +
        $"  StatusFlags         = 0x{(ushort)p.Flags:X4}\n  VelocityOrSeverity  = {p.SpeedKnots}\n  HeadingOrRadius     = {p.HeadingDegrees}\n" +
        $"  AltitudeOrDuration  = {p.AltitudeMeters}\n  Reserved            = {p.Reserved}\n");

    private void Add(SoakRecord r, string text)
    {
        log.Write(text.Replace("\n", Environment.NewLine));
        lock (_gate)
        {
            _records.Add(r);
            if (_records.Count > 20_000) _records.RemoveRange(0, 5_000);
            if (r.Rssi is { } x) _rssi.Add(x);
            if (r.Snr is { } y) _snr.Add(y);
            var t = _totals;
            _totals = t with
            {
                Frames = t.Frames + (r.Status is "DROPPED" or "STOPPED" ? 0 : 1),
                Passed = t.Passed + (r.Status == "PASS" ? 1 : 0),
                CrcErrors = t.CrcErrors + (r.Status == "FAIL" ? 1 : 0),
                DedupSuppressed = t.DedupSuppressed + (r.Status == "DUP" ? 1 : 0),
                Lost = t.Lost + (r.Status == "LOST" ? 1 : 0),
                SilentCorruption = t.SilentCorruption + (r.SilentCorruption ? 1 : 0),
                PayloadMismatch = t.PayloadMismatch + (r.PayloadMismatch.Count > 0 ? 1 : 0),
                Reacquisitions = t.Reacquisitions + (r.Reacquisition ? 1 : 0),
                AvgRssi = _rssi.Count > 0 ? Math.Round(_rssi.Average(), 1) : null,
                AvgSnr = _snr.Count > 0 ? Math.Round(_snr.Average(), 1) : null,
            };
        }
        try { Recorded?.Invoke(r); } catch { /* a page that fails to draw must not stop the run */ }
    }

    private void Count(Func<SoakTotals, SoakTotals> f) { lock (_gate) _totals = f(_totals); }

    public async Task RunAsync(CancellationToken ct)
    {
        var rng = new Random(Seed);
        var patterns = settings.PatternBytes();
        var n = settings.PacketCount;
        var nl = Environment.NewLine;

        log.WriteLine("P139 Telemetry (Blazor) - soak test");
        log.WriteLine(DateTime.Now.ToString("yyyy MMMM d, HH:mm:ss zzz", CultureInfo.InvariantCulture));
        log.WriteLine($"Run {RunId}, seed {Seed}, link: {link.Name}");
        log.WriteLine(new string('-', 50));
        log.WriteLine(settings.Describe());

        try
        {
            ReceiverSetup = await link.BeginAsync(RunId, ct);
            log.WriteLine("Receiver: " + (ReceiverSetup ?? "did not answer the start message (an older receiver, or the link is down); carrying on"));
            log.WriteLine();

            var burstRemaining = 0;
            bool startDone = false, backToBackDone = false, backToBackNext = false, previousDropped = false;
            const int endBurst = 4;

            for (var i = 0; i < n; i++)
            {
                if (ct.IsCancellationRequested) { StoppedEarly = true; break; }
                var seq = i + 1;
                Count(t => t with { Sent = t.Sent + 1 });

                var input = TestPacket(i, (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                var clean = P139Codec.Encode(input);
                var wire = (byte[])clean.Clone();

                if (settings.Corrupt && rng.NextDouble() * 100 < settings.CorruptPercent)
                {
                    var k = rng.Next(1, 4);
                    for (var j = 0; j < k; j++) wire[rng.Next(0, 24)] = patterns[rng.Next(patterns.Count)];
                }
                if (settings.BitFlip)
                {
                    var k = rng.Next(1, 4);
                    for (var j = 0; j < k; j++) wire[rng.Next(0, 24)] ^= (byte)(1 << rng.Next(0, 8));
                }
                var noise = Diff(clean, wire);
                if (noise.Count > 0) Count(t => t with { Noisy = t.Noisy + 1 });
                var noiseLine = noise.Count == 0
                    ? "  Emulated Noise this packet: none (sent clean)"
                    : $"  Emulated Noise this packet: {noise.Count} byte(s) changed: " + string.Join(", ", noise);

                // ---- drop bursts, including the three forced boundary cases
                var dropped = false;
                var origin = "";
                if (settings.Drop)
                {
                    if (burstRemaining > 0)
                    {
                        dropped = true;
                        burstRemaining--;
                        if (burstRemaining == 0 && !backToBackDone && i > n / 4 && i < 3 * n / 4) { backToBackNext = true; backToBackDone = true; }
                    }
                    else
                    {
                        var forceStart = !startDone && i == 0;
                        var forceEnd = n > endBurst && i == n - endBurst;
                        var forceHere = backToBackNext;
                        backToBackNext = false;
                        if (forceStart || forceEnd || forceHere || rng.NextDouble() * 100 < settings.DropPercent)
                        {
                            dropped = true;
                            burstRemaining = (forceEnd ? endBurst : rng.Next(3, 6)) - 1;
                            origin = forceStart ? " [BOUNDARY: forced burst at start of run]"
                                : forceEnd ? " [BOUNDARY: forced burst ending at last packet]"
                                : forceHere ? " [BACK-TO-BACK: forced burst, zero gap after previous burst]" : "";
                            if (forceStart) startDone = true;
                        }
                    }
                }

                if (dropped)
                {
                    Count(t => t with { Dropped = t.Dropped + 1 });
                    previousDropped = true;
                    var note = (burstRemaining > 0 ? $" (burst, {burstRemaining} more queued)" : " (burst end)") + origin;
                    Add(new SoakRecord { Seq = seq, Status = "DROPPED", SentHex = Convert.ToHexString(wire), CleanHex = Convert.ToHexString(clean), Noise = noise, BurstNote = note.Trim() },
                        Block(seq, input) + noiseLine + "\n  Receiver Status: DROPPED (channel emulator, never sent)" + note + "\n\n");
                    continue;
                }

                var copies = 0;
                if (settings.DuplicateBursts && rng.NextDouble() * 100 < settings.DuplicatePercent) copies = rng.Next(1, 3);
                if (copies > 0) Count(t => t with { DuplicateBursts = t.DuplicateBursts + 1 });
                var want = P139Codec.Decode(clean);

                for (var copy = 0; copy <= copies; copy++)
                {
                    int? delay = null;
                    try
                    {
                        if (settings.Delay)
                        {
                            delay = copy > 0 ? rng.Next(5, 50) : Math.Max(0, settings.DelayMs + rng.Next(-settings.JitterMs, settings.JitterMs + 1));
                            await Task.Delay(delay.Value, ct);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        Add(new SoakRecord { Seq = seq, Status = "STOPPED", SentHex = Convert.ToHexString(wire), CleanHex = Convert.ToHexString(clean), Noise = noise },
                            Block(seq, input) + noiseLine + "\n  Receiver Status: STOPPED BY USER (not sent)\n\n");
                        StoppedEarly = true;
                        break;
                    }

                    ReceiverVerdict? v;
                    try { v = await link.SendAsync(wire, ct); }
                    catch (OperationCanceledException) { StoppedEarly = true; break; }

                    var reacq = copy == 0 && previousDropped;
                    if (reacq) previousDropped = false;
                    var sb = new StringBuilder(Block(seq, input)).Append(noiseLine).Append('\n');
                    if (reacq) sb.Append("  >>>> REACQUISITION CHECK: first frame after a drop-burst -- stateless protocol, no handshake, decoded on its own merits (see status below)\n");
                    if (copy > 0) sb.Append($"  DUPLICATE BURST: copy {copy + 1} of {copies + 1}, byte-identical resend of packet #{seq} (simulated alternate bearer path)\n");
                    else if (copies > 0) sb.Append($"  DUPLICATE BURST: original packet, {copies} more identical copy(ies) queued right behind it\n");

                    if (v is null)
                    {
                        sb.Append("  >>>> LOST: no verdict came back from the receiver in time\n  Receiver Status: LOST\n\n");
                        Add(new SoakRecord { Seq = seq, Copy = copy, Copies = copies + 1, Status = "LOST", SentHex = Convert.ToHexString(wire), CleanHex = Convert.ToHexString(clean), Noise = noise, Reacquisition = reacq, DelayMs = delay }, sb.ToString());
                        continue;
                    }

                    var got = v.ReceivedHex.Length == 50 ? Convert.FromHexString(v.ReceivedHex) : [];
                    var wireDiffs = got.Length == 25 ? Diff(wire, got) : [];
                    sb.Append(got.Length == 25
                        ? (wireDiffs.Count == 0 ? "  Sent vs. receiver-received (wire/transport integrity): identical, 0 byte(s) differ\n"
                            : $"  Sent vs. receiver-received (wire/transport integrity): {wireDiffs.Count} byte(s) differ: {string.Join(", ", wireDiffs)}\n")
                        : "  >>>> Sent vs. receiver-received: skipped (the receiver's reply was incomplete)\n");

                    var silent = v.Status == Verdict.Pass && noise.Count > 0;
                    if (silent) sb.Append("  >>>> ALERT CRC8 Passed w/emulated noise\n");
                    List<string> mismatch = [];
                    var verified = false;
                    if (v.Status == Verdict.Pass && got.Length == 25)
                    {
                        mismatch = FieldDiffs(want, P139Codec.Decode(got));
                        verified = mismatch.Count == 0;
                        sb.Append(verified ? "  Payload Verified: all decoded fields match transmitted values\n"
                            : $"  >>>> ALERT Payload MISMATCH despite CRC pass -- {mismatch.Count} field(s) differ: {string.Join(", ", mismatch)}\n");
                    }
                    if (v.Status == Verdict.Dup)
                        sb.Append("  >>>> RECEIVER ACTIVE DEDUP: recognized as duplicate (SessionIdHash+Timestamp+CRC8 match inside the window) -- dropped, not counted as received\n");
                    if (delay is { } dm) sb.Append(string.Create(CultureInfo.InvariantCulture, $"  Delay applied: {dm}ms (base {settings.DelayMs}ms +/- {settings.JitterMs}ms jitter)\n"));
                    if (v.Rssi is { } rs) sb.Append(string.Create(CultureInfo.InvariantCulture, $"  Signal: RSSI {rs:0.0} dBm, SNR {v.Snr:0.0} dB{(link is LoopbackLink ? " (simulated)" : "")}\n"));
                    sb.Append($"  Sequence Reconcile: sender #{seq}  ->  receiver counted it as #{v.ReceiverSeq}\n");
                    sb.Append($"  Receiver Status: {v.Status.ToString().ToUpperInvariant()}\n\n");

                    Add(new SoakRecord
                    {
                        Seq = seq, Copy = copy, Copies = copies + 1, Status = v.Status.ToString().ToUpperInvariant(),
                        SentHex = Convert.ToHexString(wire), CleanHex = Convert.ToHexString(clean), ReceivedHex = v.ReceivedHex,
                        Noise = noise, WireDiffs = wireDiffs, SilentCorruption = silent, PayloadMismatch = mismatch, PayloadVerified = verified,
                        Reacquisition = reacq, DelayMs = delay, ReceiverSeq = v.ReceiverSeq, Rssi = v.Rssi, Snr = v.Snr,
                    }, sb.ToString());
                }
                if (StoppedEarly) break;
            }

            try { ReceiverSummary = await link.EndAsync(CancellationToken.None); } catch (Exception e) { ReceiverSummary = "Receiver summary not available: " + e.Message; }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = e.Message;
            log.WriteLine($"{nl}>>>> RUN STOPPED BY AN ERROR: {e.Message}");
        }

        var t = Totals;
        log.WriteLine();
        log.WriteLine(StoppedEarly ? $">>>> Transmission stopped by user after {t.Sent} of {n} packet(s)." : $"Transmission complete: {t.Sent} packets sent.");
        log.WriteLine(t.Describe());
        if (ReceiverSummary is not null) log.WriteLine("Receiver: " + ReceiverSummary);
        log.Flush();
        Ended = DateTimeOffset.Now;
        Finished = true;
    }
}
