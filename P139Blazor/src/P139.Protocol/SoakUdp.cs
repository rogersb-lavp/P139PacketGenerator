using System.Net;
using System.Net.Sockets;
using System.Text;

namespace P139.Protocol.Soak;

/// <summary>
/// The soak test over a cable: UDP port 13901, kept apart from the packet port (13900).
/// The sender sends a 25-byte frame and waits for one line of text back (see <see cref="ReceiverVerdict"/>).
/// Text messages <c>BEGIN &lt;run&gt;</c> and <c>END</c> start and finish a run; the receiver answers
/// <c>READY &lt;dedup settings&gt;</c> and <c>SUMMARY &lt;counts&gt;</c>.
/// </summary>
public static class SoakWire
{
    public const int DefaultPort = 13901;
    public static byte[] Text(string s) => Encoding.ASCII.GetBytes(s + "\n");
    public static string Text(byte[] b) => Encoding.ASCII.GetString(b).TrimEnd('\n', '\r', ' ');
    /// <summary>A control message: never 25 bytes long, so a P139 frame can't be mistaken for one.</summary>
    public static bool IsText(byte[] b, string word) =>
        b.Length != P139Codec.PacketSize && b.Length >= word.Length && Encoding.ASCII.GetString(b, 0, word.Length) == word;
}

/// <summary>The receiving PC's side: answers every frame on the soak port with a verdict.</summary>
public sealed class UdpSoakResponder(SoakReceiver receiver, int port = SoakWire.DefaultPort) : IAsyncDisposable
{
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public SoakReceiver Receiver { get; } = receiver;
    public int Port { get; private set; } = port;
    public string? Error { get; private set; }
    public string? CurrentRun { get; private set; }
    /// <summary>Supplies RSSI/SNR for the frame just received, once a radio is attached; null on a cable.</summary>
    public Func<(double? Rssi, double? Snr)>? Signal { get; set; }
    /// <summary>Raised after each frame or control message: the verdict (null for control) and the text sent back.</summary>
    public event Action<ReceiverVerdict?, string, IPEndPoint>? Answered;

    public void Start()
    {
        _cts = new CancellationTokenSource();
        try
        {
            _udp = new UdpClient(AddressFamily.InterNetwork);
            _udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
            Port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
            Error = null;
        }
        catch (SocketException e)
        {
            Error = $"Can't use UDP port {Port} for soak tests: {e.Message}";
            return;
        }
        _loop = Task.Run(() => LoopAsync(_udp, _cts.Token));
    }

    private async Task LoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; } // e.g. ICMP port unreachable from an earlier reply
            catch (ObjectDisposedException) { break; }

            string reply;
            ReceiverVerdict? verdict = null;
            if (SoakWire.IsText(r.Buffer, "BEGIN"))
            {
                CurrentRun = SoakWire.Text(r.Buffer)[5..].Trim();
                Receiver.Reset();
                reply = "READY " + Receiver.Dedup.Describe();
            }
            else if (SoakWire.IsText(r.Buffer, "END"))
            {
                reply = "SUMMARY " + Receiver.Summary();
            }
            else
            {
                var (rssi, snr) = Signal?.Invoke() ?? (null, null);
                verdict = Receiver.Accept(r.Buffer, DateTime.UtcNow, rssi, snr);
                reply = verdict.ToLine();
            }
            try { await udp.SendAsync(SoakWire.Text(reply), r.RemoteEndPoint, ct); }
            catch (Exception e) when (e is SocketException or OperationCanceledException) { }
            try { Answered?.Invoke(verdict, reply, r.RemoteEndPoint); } catch { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        _udp?.Dispose();
        if (_loop is not null) { try { await _loop; } catch { } }
    }
}

/// <summary>The sending PC's side of the cable: stop-and-wait, one frame then its verdict.</summary>
public sealed class UdpSoakLink : ISoakLink, IDisposable
{
    private readonly UdpClient _udp = new(AddressFamily.InterNetwork);
    private readonly IPEndPoint _to;

    public UdpSoakLink(string host, int port = SoakWire.DefaultPort, int timeoutMs = 1500)
    {
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        var addr = IPAddress.TryParse(host, out var a) ? a
            : Dns.GetHostAddresses(host).First(x => x.AddressFamily == AddressFamily.InterNetwork);
        _to = new IPEndPoint(addr, port);
        TimeoutMs = timeoutMs;
        // Windows reports an ICMP "port unreachable" as an error on the next receive; switch that off.
        if (OperatingSystem.IsWindows()) { try { _udp.Client.IOControl(-1744830452, [0], null); } catch { } }
    }

    public int TimeoutMs { get; }
    public string Name => $"Cable, UDP to {_to}";

    private void Drain()
    {
        while (_udp.Available > 0)
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            try { _udp.Receive(ref any); } catch (SocketException) { break; }
        }
    }

    /// <summary>Sends and waits for a reply starting with <paramref name="want"/> (or any verdict when null).</summary>
    private async Task<string?> AskAsync(byte[] data, string? want, int timeoutMs, CancellationToken ct)
    {
        Drain();
        await _udp.SendAsync(data, _to, ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeoutMs);
        while (true)
        {
            try
            {
                var r = await _udp.ReceiveAsync(limit.Token);
                var text = SoakWire.Text(r.Buffer);
                if (want is null ? ReceiverVerdict.Parse(text) is not null : text.StartsWith(want)) return text;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
            catch (SocketException) { /* ICMP noise; keep waiting */ }
        }
    }

    public async Task<string?> BeginAsync(string runId, CancellationToken ct)
    {
        for (var i = 0; i < 3; i++)
            if (await AskAsync(SoakWire.Text("BEGIN " + runId), "READY", 1500, ct) is { } r) return r[5..].Trim();
        return null;
    }

    public async Task<ReceiverVerdict?> SendAsync(byte[] frame, CancellationToken ct) =>
        await AskAsync(frame, null, TimeoutMs, ct) is { } line ? ReceiverVerdict.Parse(line) : null;

    public async Task<string?> EndAsync(CancellationToken ct)
    {
        for (var i = 0; i < 3; i++)
            if (await AskAsync(SoakWire.Text("END"), "SUMMARY", 1500, ct) is { } r) return r[7..].Trim();
        return null;
    }

    public void Dispose() => _udp.Dispose();
}
