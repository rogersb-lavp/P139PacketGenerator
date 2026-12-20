using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using P139.Protocol.Soak;

namespace P139.Web.Services;

/// <summary>Node: runs on a PC next to the cable or radio. Dashboard: runs in the cloud, shows runs and simulated tests.</summary>
public enum AppRole { Node, Dashboard }

public enum LinkKind { Cable, Simulated }

/// <summary>A run as it is shown and shared: on the page, in the runs list, and when a node sends it to the dashboard.</summary>
public sealed record RunSnapshot
{
    public string Id { get; init; } = "";
    public string Node { get; init; } = "";
    public string Link { get; init; } = "";
    public DateTimeOffset Started { get; init; }
    public DateTimeOffset? Ended { get; init; }
    public DateTimeOffset Updated { get; init; } = DateTimeOffset.Now;
    public bool Finished { get; init; }
    public bool StoppedEarly { get; init; }
    public string? Error { get; init; }
    public int Seed { get; init; }
    public SoakSettings Settings { get; init; } = new();
    public SoakTotals Totals { get; init; } = new();
    public string? ReceiverSetup { get; init; }
    public string? ReceiverSummary { get; init; }
    /// <summary>The last frames (up to 300); the full detail is in the log file on the node.</summary>
    public IReadOnlyList<SoakRecord> Records { get; init; } = [];
    /// <summary>Log file name on the machine that ran it; empty for runs received from another node.</summary>
    public string LogName { get; init; } = "";
    public bool FromOtherNode { get; init; }

    public string State => Error is not null ? "Error" : !Finished ? "Running" : StoppedEarly ? "Stopped" : "Complete";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
}

/// <summary>Runs kept on this machine: its own, and those sent in by nodes. Saved as JSON so a restart keeps them.</summary>
public sealed class RunStore
{
    private const int Keep = 200;
    private readonly ConcurrentDictionary<string, RunSnapshot> _runs = new();
    private readonly string _folder;
    private readonly ILogger<RunStore> _log;

    public RunStore(IConfiguration config, IWebHostEnvironment env, ILogger<RunStore> log)
    {
        _log = log;
        _folder = Path.Combine(config["P139:DataFolder"] is { Length: > 0 } f ? f : Path.Combine(env.ContentRootPath, "data"), "runs");
        Directory.CreateDirectory(_folder);
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<RunSnapshot>(File.ReadAllText(file), RunSnapshot.Json) is { } r) _runs[Key(r)] = r;
            }
            catch (Exception e) { _log.LogWarning("Skipped unreadable run file {File}: {Message}", file, e.Message); }
        }
    }

    public event Action? Changed;

    private static string Key(RunSnapshot r) => $"{r.Node}_{r.Id}";
    private static string Safe(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-'));

    public IReadOnlyList<RunSnapshot> All() => _runs.Values.OrderByDescending(r => r.Started).ToList();
    public RunSnapshot? Get(string node, string id) => _runs.GetValueOrDefault($"{node}_{id}");

    public void Put(RunSnapshot r)
    {
        _runs[Key(r)] = r;
        if (r.Finished)
        {
            try { File.WriteAllText(Path.Combine(_folder, Safe(Key(r)) + ".json"), JsonSerializer.Serialize(r, RunSnapshot.Json)); }
            catch (Exception e) { _log.LogWarning("Could not save run {Id}: {Message}", r.Id, e.Message); }
        }
        foreach (var old in _runs.Values.OrderByDescending(x => x.Started).Skip(Keep).ToList())
        {
            _runs.TryRemove(Key(old), out _);
            try { File.Delete(Path.Combine(_folder, Safe(Key(old)) + ".json")); } catch { }
        }
        try { Changed?.Invoke(); } catch { }
    }
}

/// <summary>
/// The soak test on this machine. As PC1 it runs tests (over the cable, or simulated); as PC2 it answers them on
/// UDP 13901, whether or not a page is open. On a node with a dashboard address set, each run is also sent to the
/// dashboard while it runs and when it ends.
/// </summary>
public sealed class SoakService : IHostedService, IAsyncDisposable
{
    private readonly ILogger<SoakService> _log;
    private readonly RunStore _store;
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    private UdpSoakResponder? _responder;
    private CancellationTokenSource? _runCts;
    private readonly Lock _gate = new();
    private readonly List<(DateTimeOffset At, ReceiverVerdict? Verdict, string Reply, string From)> _answers = [];

    public SoakService(ILogger<SoakService> log, RunStore store, IHttpClientFactory http, IConfiguration config, IWebHostEnvironment env)
    {
        _log = log; _store = store; _http = http; _config = config;
        Role = Enum.TryParse<AppRole>(config["P139:Role"], true, out var role) ? role : AppRole.Node;
        NodeName = config["P139:NodeName"] is { Length: > 0 } n ? n : Role == AppRole.Dashboard ? "Cloud demo" : Environment.MachineName;
        SoakPort = int.TryParse(config["P139:SoakPort"], out var p) ? p : SoakWire.DefaultPort;
        TargetSoakPort = int.TryParse(config["P139:TargetSoakPort"], out var tp) ? tp : SoakPort;
        LogFolder = config["P139:LogFolder"] is { Length: > 0 } lf ? lf : Path.Combine(env.ContentRootPath, "logs");
        DashboardUrl = config["P139:DashboardUrl"] is { Length: > 0 } u ? u.TrimEnd('/') : null;
        Directory.CreateDirectory(LogFolder);
        Link = Role == AppRole.Dashboard ? LinkKind.Simulated : LinkKind.Cable;
    }

    public AppRole Role { get; }
    public string NodeName { get; }
    /// <summary>UDP port this PC answers soak tests on.</summary>
    public int SoakPort { get; }
    /// <summary>UDP port PC2 answers on (the same as <see cref="SoakPort"/> unless set).</summary>
    public int TargetSoakPort { get; set; }
    public string LogFolder { get; }
    public string? DashboardUrl { get; set; }
    public string? DashboardStatus { get; private set; }

    // ---- sending side (PC1)
    public SoakSettings Settings { get; set; } = new() { PacketCount = 50 };
    public LinkKind Link { get; set; }
    public bool SimulateSignal { get; set; } = true;
    /// <summary>Dedup for the simulated receiver (a real PC2 uses its own settings).</summary>
    public DedupSettings SimDedup { get; set; } = new();
    public SoakRun? Current { get; private set; }
    public string? CurrentLogName { get; private set; }
    public bool Running => Current is { Finished: false };

    // ---- answering side (PC2)
    public DedupSettings ReceiverDedup { get; private set; } = new();
    public SoakReceiver? Receiver => _responder?.Receiver;
    public string? ResponderError => _responder?.Error;
    public string? ReceiverRun => _responder?.CurrentRun;
    public DateTimeOffset? LastAnswerAt { get; private set; }

    public event Action? Changed;
    private void Notify() { try { Changed?.Invoke(); } catch (Exception e) { _log.LogDebug(e, "Page update failed"); } }

    public Task StartAsync(CancellationToken ct)
    {
        if (Role != AppRole.Node) return Task.CompletedTask;
        _responder = new UdpSoakResponder(new SoakReceiver(ReceiverDedup), SoakPort);
        _responder.Answered += (v, reply, from) =>
        {
            lock (_gate)
            {
                _answers.Add((DateTimeOffset.Now, v, reply, from.ToString()));
                if (_answers.Count > 500) _answers.RemoveRange(0, _answers.Count - 500);
            }
            LastAnswerAt = DateTimeOffset.Now;
            Notify();
        };
        _responder.Start();
        if (_responder.Error is { } e) _log.LogWarning("{Error}", e);
        else _log.LogInformation("Answering soak tests on UDP {Port}", _responder.Port);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        Stop();
        if (_responder is not null) await _responder.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_responder is not null) await _responder.DisposeAsync();
    }

    /// <summary>New dedup settings for answering; they apply from the next frame, and the counters start again.</summary>
    public void SetReceiverDedup(DedupSettings d)
    {
        ReceiverDedup = d.Clamped();
        _responder?.Receiver.Reset(ReceiverDedup);
        lock (_gate) _answers.Clear();
        Notify();
    }

    public List<(DateTimeOffset At, ReceiverVerdict? Verdict, string Reply, string From)> Answers(int last)
    {
        lock (_gate) return _answers.TakeLast(last).Reverse().ToList();
    }

    public RunSnapshot? Snapshot(SoakRun? run = null)
    {
        run ??= Current;
        if (run is null) return null;
        return new RunSnapshot
        {
            Id = run.RunId, Node = NodeName, Link = run.LinkName, Started = run.Started, Ended = run.Ended,
            Finished = run.Finished, StoppedEarly = run.StoppedEarly, Error = run.Error, Seed = run.Seed,
            Settings = run.Settings, Totals = run.Totals, ReceiverSetup = run.ReceiverSetup, ReceiverSummary = run.ReceiverSummary,
            Records = run.Records(300), LogName = run == Current ? CurrentLogName ?? "" : "",
        };
    }

    /// <summary>Starts a run with the current settings. Returns an error message, or null when it started.</summary>
    public string? Start(string targetHost)
    {
        if (Running) return "A test is already running.";
        if (Role == AppRole.Dashboard) Link = LinkKind.Simulated;
        if (Settings.PacketCount is < 1 or > 1_000_000) return "Packet count must be from 1 to 1,000,000.";

        ISoakLink link;
        try
        {
            link = Link == LinkKind.Simulated
                ? new LoopbackLink(new SoakReceiver(SimDedup), SimulateSignal, Settings.Seed)
                : new UdpSoakLink(targetHost, TargetSoakPort);
        }
        catch (Exception e) { return $"Can't reach {targetHost}: {e.Message}"; }

        var runId = SoakRun.NewRunId();
        var logName = $"P139_TestLog_{runId}.txt";
        for (var n = 2; File.Exists(Path.Combine(LogFolder, logName)); n++) logName = $"P139_TestLog_{runId}_{n}.txt";
        var path = Path.Combine(LogFolder, logName);
        StreamWriter writer;
        try { writer = new StreamWriter(path, append: false) { AutoFlush = false }; }
        catch (Exception e) { (link as IDisposable)?.Dispose(); return $"Can't write the log in {LogFolder}: {e.Message}"; }

        var run = new SoakRun(Settings, link, writer, runId);
        Current = run;
        CurrentLogName = logName;
        var cts = _runCts = new CancellationTokenSource();
        var lastPage = DateTime.MinValue;
        run.Recorded += _ =>
        {
            // Pages redraw at most ten times a second however fast frames go.
            if ((DateTime.UtcNow - lastPage).TotalMilliseconds < 100) return;
            lastPage = DateTime.UtcNow;
            Notify();
        };

        _ = Task.Run(async () =>
        {
            using var publish = new CancellationTokenSource();
            var publisher = DashboardUrl is null ? Task.CompletedTask : PublishWhileRunningAsync(run, publish.Token);
            try { await run.RunAsync(cts.Token); }
            catch (Exception e) { _log.LogError(e, "Soak run failed"); }
            finally
            {
                await writer.DisposeAsync();
                (link as IDisposable)?.Dispose();
                publish.Cancel();
                try { await publisher; } catch { }
                var snap = Snapshot(run)! with { LogName = logName };
                _store.Put(snap);
                if (DashboardUrl is not null) await PublishAsync(snap);
                Notify();
            }
        });
        Notify();
        return null;
    }

    public void Stop() => _runCts?.Cancel();

    /// <summary>The Connect button: asks PC2 whether it is answering. Returns a line for the Data Traffic box.</summary>
    public async Task<(bool Ok, string Message)> CheckReceiverAsync(string host)
    {
        try
        {
            using var link = new UdpSoakLink(host, TargetSoakPort);
            var reply = await link.BeginAsync("connect-check", CancellationToken.None);
            return reply is null
                ? (false, $"No answer from {host}:{TargetSoakPort}. Is PC2 running the app with \"This is PC2\" picked, and is UDP {TargetSoakPort} open in its firewall?")
                : (true, $"PC2 at {host}:{TargetSoakPort} is answering. {reply}");
        }
        catch (Exception e) { return (false, $"Can't reach {host}: {e.Message}"); }
    }

    private async Task PublishWhileRunningAsync(SoakRun run, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                if (!run.Finished && Snapshot(run) is { } s) await PublishAsync(s);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Sends a run to the dashboard. Failures are shown on the page and never stop a test.</summary>
    public async Task PublishAsync(RunSnapshot snap)
    {
        if (DashboardUrl is null) return;
        try
        {
            var client = _http.CreateClient("dashboard");
            using var req = new HttpRequestMessage(HttpMethod.Post, DashboardUrl + "/api/runs")
            {
                Content = JsonContent.Create(snap with { LogName = "" }, options: RunSnapshot.Json),
            };
            if (_config["P139:DashboardKey"] is { Length: > 0 } key) req.Headers.Add("X-P139-Key", key);
            using var res = await client.SendAsync(req);
            DashboardStatus = res.IsSuccessStatusCode ? $"Sent to dashboard at {DateTime.Now:HH:mm:ss}"
                : $"Dashboard refused the run: {(int)res.StatusCode} {res.ReasonPhrase}";
        }
        catch (Exception e) { DashboardStatus = $"Dashboard not reachable: {e.Message}"; }
    }
}
