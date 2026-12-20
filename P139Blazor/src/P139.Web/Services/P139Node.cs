using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using P139.Protocol;

namespace P139.Web.Services;

public enum NodeMode { Receiver, Sender }

public sealed class P139Settings
{
    public NodeMode Mode { get; set; } = NodeMode.Receiver;
    /// <summary>UDP port this PC listens on (for packets, or for ACKs in Sender mode).</summary>
    public int LocalPort { get; set; } = P139Codec.DefaultPort;
    /// <summary>Where Sender mode sends: the other PC's address on the cable.</summary>
    public string TargetHost { get; set; } = "192.168.50.2";
    public int TargetPort { get; set; } = P139Codec.DefaultPort;
    /// <summary>Receiver answers every valid packet with an ACK (otherwise only those flagged ACK_REQUIRED).</summary>
    public bool AckEverything { get; set; }
}

public sealed record ReceivedPacket(long Seq, DateTimeOffset At, IPEndPoint From, P139Packet Packet, string Hex, bool AckSent);
public sealed record SentPacket(long Seq, DateTimeOffset At, string To, P139Input Input, P139Packet Packet, string Hex)
{
    public DateTimeOffset? AckedAt { get; set; }
}
public sealed record TrackPoint(DateTimeOffset At, double Latitude, double Longitude, MessageType Type);

public sealed class SessionTrack(ushort hash)
{
    public ushort Hash { get; } = hash;
    public List<TrackPoint> Points { get; } = [];
    public int Packets { get; set; }
    public MessageType LastType { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>
/// One UDP socket on <see cref="P139Settings.LocalPort"/>, used by both modes. Runs as a hosted service, so the PC
/// keeps listening (and keeps sending bursts) whether or not a browser page is open.
/// Receiver: decodes and checks every datagram, keeps a track per session, answers with ACKs.
/// Sender: sends packets to the target, and matches ACKs that come back to what was sent.
/// </summary>
public sealed class P139Node(ILogger<P139Node> log, IConfiguration config) : BackgroundService
{
    private const int Keep = 2000;
    private readonly Lock _gate = new();
    private UdpClient? _udp;
    private CancellationTokenSource? _rebind;
    private long _seq;

    public P139Settings Settings { get; } = config.GetSection("P139").Get<P139Settings>() ?? new();
    public string? SocketError { get; private set; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;

    // ---- what the pages show
    public List<ReceivedPacket> Received { get; } = [];
    public List<SentPacket> Sent { get; } = [];
    public Dictionary<ushort, SessionTrack> Tracks { get; } = [];
    public int ReceivedCount { get; private set; }
    public int RejectedCount { get; private set; }
    public int AcksSent { get; private set; }
    public int AcksReceived { get; private set; }
    public DateTimeOffset? LastPacketAt { get; private set; }

    // ---- sender state, kept here so bursts and movement carry on with no page open
    public P139Input Draft { get; set; } = new()
    {
        Type = MessageType.SOS, SessionId = 1001, Latitude = 38.0406, Longitude = -84.5037,
        Flags = StatusFlags.SOS | StatusFlags.ACK_REQUIRED, SpeedKnots = 12, HeadingDegrees = 90,
    };
    public bool Bursting { get; private set; }
    public double BurstSeconds { get; set; } = 3;
    public bool Moving { get; private set; }
    private CancellationTokenSource? _burst;
    private MovementSimulator? _sim;

    /// <summary>Raised after anything changes; pages re-render on it.</summary>
    public event Action? Changed;
    private void Notify() { try { Changed?.Invoke(); } catch (Exception e) { log.LogDebug(e, "Page update failed"); } }

    public static IReadOnlyList<string> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => $"{a.Address} ({n.Name})"))
            .ToList();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            _rebind = CancellationTokenSource.CreateLinkedTokenSource(stop);
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Settings.LocalPort));
                _udp = udp;
                SocketError = null;
                log.LogInformation("P139 listening on UDP {Port}", Settings.LocalPort);
                Notify();
                while (!_rebind.IsCancellationRequested)
                {
                    var r = await udp.ReceiveAsync(_rebind.Token);
                    await HandleAsync(udp, r.Buffer, r.RemoteEndPoint);
                }
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { /* port changed: bind again */ }
            catch (OperationCanceledException) { break; }
            catch (SocketException e)
            {
                SocketError = $"Can't use UDP port {Settings.LocalPort}: {e.Message}";
                log.LogWarning("{Error}", SocketError);
                Notify();
                try { await Task.Delay(3000, _rebind.Token); } catch (OperationCanceledException) { }
            }
            finally { _udp = null; }
        }
    }

    /// <summary>Listen on a different port.</summary>
    public void Rebind(int port)
    {
        Settings.LocalPort = port;
        _rebind?.Cancel();
    }

    private async Task HandleAsync(UdpClient udp, byte[] data, IPEndPoint from)
    {
        var p = P139Codec.Decode(data);
        var ackSent = false;
        var now = DateTimeOffset.Now;

        if (p.IsValid && p.Type == MessageType.ACK)
        {
            lock (_gate)
            {
                AcksReceived++;
                var match = Sent.LastOrDefault(s => s.AckedAt is null && s.Packet.SessionHash == p.SessionHash);
                if (match is not null) match.AckedAt = now;
            }
        }
        else if (p.IsValid && Settings.Mode == NodeMode.Receiver && (Settings.AckEverything || p.Flags.HasFlag(StatusFlags.ACK_REQUIRED)))
        {
            await udp.SendAsync(P139Codec.EncodeAck(p.SessionHash), from);
            ackSent = true;
        }

        lock (_gate)
        {
            ReceivedCount++;
            if (!p.IsValid) RejectedCount++;
            if (ackSent) AcksSent++;
            LastPacketAt = now;
            Received.Add(new ReceivedPacket(++_seq, now, from, p, Convert.ToHexString(data), ackSent));
            if (Received.Count > Keep) Received.RemoveRange(0, Received.Count - Keep);
            if (p.IsValid && p.Type != MessageType.ACK)
            {
                if (!Tracks.TryGetValue(p.SessionHash, out var t)) Tracks[p.SessionHash] = t = new SessionTrack(p.SessionHash);
                t.Packets++;
                t.LastType = p.Type;
                t.LastSeen = now;
                t.Points.Add(new TrackPoint(now, p.Latitude, p.Longitude, p.Type));
                if (t.Points.Count > Keep) t.Points.RemoveAt(0);
            }
        }
        Notify();
    }

    /// <summary>Sends one packet to the target; returns what was sent.</summary>
    public async Task<SentPacket> SendAsync(P139Input input)
    {
        var udp = _udp ?? throw new InvalidOperationException(SocketError ?? "The UDP port isn't open yet.");
        var input2 = input with { Timestamp = input.Timestamp ?? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        var bytes = P139Codec.Encode(input2);
        var to = $"{Settings.TargetHost}:{Settings.TargetPort}";
        await udp.SendAsync(bytes, Settings.TargetHost, Settings.TargetPort);
        var sent = new SentPacket(++_seq, DateTimeOffset.Now, to, input2, P139Codec.Decode(bytes), Convert.ToHexString(bytes));
        lock (_gate)
        {
            Sent.Add(sent);
            if (Sent.Count > Keep) Sent.RemoveRange(0, Sent.Count - Keep);
        }
        Notify();
        return sent;
    }

    /// <summary>Sends the draft every <see cref="BurstSeconds"/>; with movement on, the position advances first.</summary>
    public void StartBurst(bool move)
    {
        StopBurst();
        Bursting = true;
        Moving = move;
        _sim = move ? new MovementSimulator(Draft.Latitude, Draft.Longitude, Draft.SpeedKnots, Draft.HeadingDegrees) : null;
        var cts = _burst = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            var interval = TimeSpan.FromSeconds(Math.Max(0.1, BurstSeconds));
            using var timer = new PeriodicTimer(interval);
            try
            {
                do
                {
                    if (_sim is { } sim)
                    {
                        sim.SpeedKnots = Draft.SpeedKnots;
                        sim.HeadingDegrees = Draft.HeadingDegrees;
                        sim.Step(interval.TotalSeconds);
                        Draft = Draft with { Latitude = Math.Round(sim.Latitude, 7), Longitude = Math.Round(sim.Longitude, 7) };
                    }
                    try { await SendAsync(Draft with { Timestamp = null }); }
                    catch (Exception e) { log.LogWarning("Burst send failed: {Message}", e.Message); }
                }
                while (await timer.WaitForNextTickAsync(cts.Token));
            }
            catch (OperationCanceledException) { }
        });
        Notify();
    }

    public void StopBurst()
    {
        _burst?.Cancel();
        _burst = null;
        Bursting = Moving = false;
        _sim = null;
        Notify();
    }

    public void Clear()
    {
        lock (_gate)
        {
            Received.Clear(); Sent.Clear(); Tracks.Clear();
            ReceivedCount = RejectedCount = AcksSent = AcksReceived = 0;
            LastPacketAt = null;
        }
        Notify();
    }

    /// <summary>A copy of the lists for a page to render without holding the lock.</summary>
    public (List<ReceivedPacket> Received, List<SentPacket> Sent, List<SessionTrack> Tracks) Snapshot()
    {
        lock (_gate)
            return (Received.ToList(), Sent.ToList(),
                Tracks.Values.Select(t => { var c = new SessionTrack(t.Hash) { Packets = t.Packets, LastType = t.LastType, LastSeen = t.LastSeen }; c.Points.AddRange(t.Points); return c; }).ToList());
    }
}
