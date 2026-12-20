using P139.Protocol;
using P139.Protocol.Soak;

namespace P139.Tests;

public class SoakTests
{
    private static async Task<SoakRun> Run(SoakSettings s, DedupSettings? dedup = null, ISoakLink? link = null)
    {
        link ??= new LoopbackLink(new SoakReceiver(dedup), seed: s.Seed);
        var run = new SoakRun(s, link, TextWriter.Null);
        await run.RunAsync(CancellationToken.None);
        return run;
    }

    [Fact]
    public void Verdict_line_round_trips_with_and_without_signal()
    {
        var v = new ReceiverVerdict(Verdict.Pass, new string('A', 50), 12, -87.25, 7.5);
        Assert.Equal("PASS " + new string('A', 50) + " 12 rssi=-87.3 snr=7.5", v.ToLine());
        var back = ReceiverVerdict.Parse(v.ToLine())!;
        Assert.Equal(Verdict.Pass, back.Status);
        Assert.Equal(12, back.ReceiverSeq);
        Assert.Equal(-87.3, back.Rssi);
        Assert.Equal(7.5, back.Snr);
        // The WinForms receiver's reply format (no signal fields) still parses.
        var old = ReceiverVerdict.Parse("DUP 2001ABCD 7")!;
        Assert.Equal(Verdict.Dup, old.Status);
        Assert.Null(old.Rssi);
        Assert.Null(ReceiverVerdict.Parse("READY something"));
    }

    [Theory]
    [InlineData("AA", 0xAA)]
    [InlineData("0x55", 0x55)]
    [InlineData("10010110", 0x96)]
    [InlineData("10000001", 0x81)]
    [InlineData("cc", 0xCC)]
    public void Patterns_parse_like_the_winforms_tool(string text, int expected) =>
        Assert.Equal((byte)expected, SoakSettings.ParsePattern(text));

    [Fact]
    public void Dedup_drops_a_repeat_inside_the_window_and_forgets_it_after()
    {
        var frame = P139Codec.Encode(SoakRun.TestPacket(0, 1_757_540_000));
        var cache = new DedupCache(new DedupSettings { WindowMs = 2000 });
        var t0 = DateTime.UtcNow;
        Assert.False(cache.SeenBefore(frame, t0));
        Assert.True(cache.SeenBefore(frame, t0.AddMilliseconds(500)));
        Assert.False(cache.SeenBefore(frame, t0.AddMilliseconds(2600)));
    }

    [Fact]
    public void Dedup_cache_is_capped_first_in_first_out()
    {
        var cache = new DedupCache(new DedupSettings { MaxEntries = 16, WindowMs = 10_000 });
        var t = DateTime.UtcNow;
        for (var i = 0; i < 40; i++) cache.SeenBefore(P139Codec.Encode(SoakRun.TestPacket(i, 1_757_540_000)), t);
        Assert.Equal(16, cache.Count);
        Assert.False(cache.SeenBefore(P139Codec.Encode(SoakRun.TestPacket(0, 1_757_540_000)), t)); // pushed out
        Assert.True(cache.SeenBefore(P139Codec.Encode(SoakRun.TestPacket(39, 1_757_540_000)), t));
    }

    [Fact]
    public void Dedup_settings_are_clamped_like_the_winforms_fields()
    {
        var d = new DedupSettings { WindowMs = 50, MaxEntries = 1_000_000 }.Clamped();
        Assert.Equal(500, d.WindowMs);
        Assert.Equal(100_000, d.MaxEntries);
    }

    [Fact]
    public void Receiver_applies_the_reference_checks()
    {
        var good = P139Codec.Encode(SoakRun.TestPacket(3, 1_757_540_000));
        Assert.True(SoakReceiver.PassesReferenceChecks(good));
        var badCrc = (byte[])good.Clone(); badCrc[24] ^= 1;
        Assert.False(SoakReceiver.PassesReferenceChecks(badCrc));
        var badVersion = (byte[])good.Clone(); badVersion[0] = (byte)(0x30 | (badVersion[0] & 0x0F)); badVersion[24] = P139Codec.Crc8(badVersion.AsSpan(0, 24));
        Assert.False(SoakReceiver.PassesReferenceChecks(badVersion));
        Assert.False(SoakReceiver.PassesReferenceChecks(good.AsSpan(0, 24)));
    }

    [Fact]
    public async Task Clean_run_passes_every_packet_and_verifies_every_payload()
    {
        var run = await Run(new SoakSettings { PacketCount = 300, Corrupt = false, DuplicateBursts = false, Seed = 1 });
        var t = run.Totals;
        Assert.Equal(300, t.Sent);
        Assert.Equal(300, t.Passed);
        Assert.Equal(0, t.CrcErrors + t.SilentCorruption + t.PayloadMismatch + t.Lost);
        Assert.All(run.Records(), r => Assert.True(r.PayloadVerified));
    }

    [Fact]
    public void Composite_key_can_mistake_two_different_packets_for_one()
    {
        // Found by the test below: in this run packets #717 and #1353 have different session IDs (500716, 501352)
        // that hash to the same 16 bits, were sent in the same second, and happen to share a CRC-8. The delivered
        // key (session hash + timestamp + CRC-8) drops #1353 as a "duplicate"; the whole-frame key does not.
        var a = SoakRun.TestPacket(716, 1_757_540_000);
        var b = SoakRun.TestPacket(1352, 1_757_540_000);
        Assert.Equal(P139Codec.HashSession(a.SessionId), P139Codec.HashSession(b.SessionId));
        var fa = P139Codec.Encode(a);
        var fb = P139Codec.Encode(b);
        Assert.NotEqual(Convert.ToHexString(fa), Convert.ToHexString(fb));

        var t = DateTime.UtcNow;
        var whole = new DedupCache(new DedupSettings { Key = DedupKey.WholeFrame });
        Assert.False(whole.SeenBefore(fa, t));
        Assert.False(whole.SeenBefore(fb, t));
        Assert.True(whole.SeenBefore(fb, t));

        // With the composite key the pair collides whenever their CRC-8s match too (1 time in 256).
        var composite = new DedupCache(new DedupSettings { Key = DedupKey.Composite });
        composite.SeenBefore(fa, t);
        Assert.Equal(fa[24] == fb[24], composite.SeenBefore(fb, t));
    }

    [Fact]
    public async Task Every_duplicate_copy_is_suppressed_with_dedup_on_and_none_with_it_off()
    {
        var s = new SoakSettings { PacketCount = 2000, Corrupt = false, DuplicatePercent = 25, Seed = 7 };
        var on = await Run(s, new DedupSettings { Enabled = true, Key = DedupKey.WholeFrame });
        var extraCopies = on.Records().Count(r => r.Copy > 0);
        Assert.True(on.Totals.DuplicateBursts > 300);
        Assert.Equal(extraCopies, on.Totals.DedupSuppressed);
        Assert.All(on.Records().Where(r => r.Copy > 0), r => Assert.Equal("DUP", r.Status));
        Assert.All(on.Records().Where(r => r.Copy == 0), r => Assert.Equal("PASS", r.Status));

        // The delivered composite key also drops every copy, plus the one false match described above.
        var composite = await Run(s, new DedupSettings { Enabled = true, Key = DedupKey.Composite });
        Assert.InRange(composite.Totals.DedupSuppressed - extraCopies, 0, 2);

        var off = await Run(s, new DedupSettings { Enabled = false });
        Assert.Equal(0, off.Totals.DedupSuppressed);
        Assert.Equal(off.Records().Count, off.Totals.Passed);
    }

    [Fact]
    public async Task Drop_bursts_include_the_forced_boundaries_and_each_is_followed_by_a_reacquisition_check()
    {
        var run = await Run(new SoakSettings { PacketCount = 400, Drop = true, DropPercent = 5, Corrupt = false, DuplicateBursts = false, Seed = 3 });
        var recs = run.Records();
        Assert.Equal("DROPPED", recs[0].Status);
        Assert.Contains("start of run", recs[0].BurstNote);
        Assert.All(recs.TakeLast(4), r => Assert.Equal("DROPPED", r.Status));
        Assert.Contains(recs, r => r.BurstNote.Contains("BACK-TO-BACK"));

        // Every switch from dropped to sent is a reacquisition check, and nothing else is.
        var expected = 0;
        for (var i = 1; i < recs.Count; i++) if (recs[i - 1].Status == "DROPPED" && recs[i].Status != "DROPPED") expected++;
        Assert.Equal(expected, run.Totals.Reacquisitions);
        Assert.All(recs.Where(r => r.Reacquisition), r => Assert.Equal("PASS", r.Status));
        Assert.Equal(400, run.Totals.Sent);
        Assert.Equal(400, run.Totals.Dropped + run.Totals.Passed);
    }

    [Fact]
    public async Task Ten_thousand_packet_soak_with_noise_accounts_for_every_frame()
    {
        var run = await Run(new SoakSettings { PacketCount = 10_000, Drop = true, BitFlip = true, Seed = 42 }, new DedupSettings { Key = DedupKey.WholeFrame });
        var t = run.Totals;
        var recs = run.Records();
        Assert.Equal(10_000, t.Sent);
        Assert.Equal(t.Frames, t.Passed + t.CrcErrors + t.DedupSuppressed + t.Lost);
        Assert.Equal(0, t.Lost);
        // With bit flips on, every frame carries noise, so a PASS is either a CRC-8 miss (silent corruption)
        // and the harness must flag every such miss.
        // (Two flips of the same bit cancel out, so a few frames go out clean.)
        Assert.All(recs.Where(r => r.Status == "PASS" && r.Noise.Count > 0), r => Assert.True(r.SilentCorruption));
        Assert.Equal(recs.Count(r => r.Status == "PASS" && r.Noise.Count > 0), t.SilentCorruption);
        Assert.All(recs.Where(r => r.Status == "PASS" && r.Noise.Count == 0), r => Assert.True(r.PayloadVerified));
        // A silent corruption always shows up as a payload mismatch unless only the type-group nibble changed.
        Assert.True(t.PayloadMismatch <= t.SilentCorruption);
        // CRC-8 lets roughly 1 in 256 random corruptions through.
        Assert.InRange(t.SilentCorruption / (double)(t.Passed + t.CrcErrors), 0.0005, 0.02);
    }

    [Fact]
    public async Task Same_seed_gives_the_same_run()
    {
        var s = new SoakSettings { PacketCount = 500, Drop = true, Seed = 99 };
        var a = (await Run(s)).Records().Select(r => (r.Seq, r.Copy, r.Status, r.Noise.Count)).ToList();
        var b = (await Run(s)).Records().Select(r => (r.Seq, r.Copy, r.Status, r.Noise.Count)).ToList();
        Assert.Equal(a, b);
    }

    [Fact]
    public async Task Simulated_signal_fills_rssi_and_snr()
    {
        var run = await Run(new SoakSettings { PacketCount = 50, Seed = 5 }, link: new LoopbackLink(new SoakReceiver(), simulateSignal: true, seed: 5));
        Assert.All(run.Records(), r => Assert.NotNull(r.Rssi));
        Assert.NotNull(run.Totals.AvgRssi);
        Assert.InRange(run.Totals.AvgRssi!.Value, -115, -70);
    }

    [Fact]
    public async Task Log_has_one_block_per_frame_and_the_totals()
    {
        var w = new StringWriter();
        var run = new SoakRun(new SoakSettings { PacketCount = 20, Drop = true, Seed = 11 }, new LoopbackLink(new SoakReceiver(), seed: 11), w);
        await run.RunAsync(CancellationToken.None);
        var text = w.ToString();
        Assert.Equal(run.Records().Count, text.Split("Receiver Status:").Length - 1);
        Assert.Contains("Transmission complete: 20 packets sent.", text);
        Assert.Contains("Totals: dropped=", text);
        Assert.Contains("seed 11", text);
        Assert.Contains("BOUNDARY: forced burst at start of run", text);
    }

    [Fact]
    public async Task Stop_ends_the_run_early()
    {
        using var cts = new CancellationTokenSource();
        var run = new SoakRun(new SoakSettings { PacketCount = 1000, Delay = true, DelayMs = 20, JitterMs = 0, Seed = 1 }, new LoopbackLink(new SoakReceiver()), TextWriter.Null);
        cts.CancelAfter(200);
        await run.RunAsync(cts.Token);
        Assert.True(run.StoppedEarly);
        Assert.True(run.Totals.Sent < 1000);
        Assert.True(run.Finished);
    }

    [Fact]
    public async Task Works_over_real_udp_on_this_machine()
    {
        var rx = new SoakReceiver(new DedupSettings { Enabled = true, Key = DedupKey.WholeFrame });
        await using var responder = new UdpSoakResponder(rx, 0);
        responder.Start();
        Assert.Null(responder.Error);
        using var link = new UdpSoakLink("127.0.0.1", responder.Port);
        var run = await Run(new SoakSettings { PacketCount = 500, Drop = true, BitFlip = false, Seed = 21 }, link: link);
        var t = run.Totals;
        Assert.Null(run.Error);
        Assert.Contains("Active dedup: ON", run.ReceiverSetup);
        Assert.Equal(0, t.Lost);
        Assert.Equal(t.Frames, t.Passed + t.CrcErrors + t.DedupSuppressed);
        Assert.Equal(run.Records().Count(r => r.Copy > 0), t.DedupSuppressed);
        Assert.Equal(rx.FramesSeen, t.Frames);
        Assert.Contains($"{rx.FramesSeen} raw frames arrived", run.ReceiverSummary);
        Assert.All(run.Records().Where(r => r.ReceivedHex.Length > 0), r => Assert.Empty(r.WireDiffs));
    }

    [Fact]
    public async Task A_missing_receiver_shows_as_lost_not_as_a_pass()
    {
        using var link = new UdpSoakLink("127.0.0.1", 1, timeoutMs: 100); // nothing listens on port 1
        var run = await Run(new SoakSettings { PacketCount = 3, Corrupt = false, DuplicateBursts = false, Seed = 1 }, link: link);
        Assert.Null(run.ReceiverSetup);
        Assert.Equal(3, run.Totals.Lost);
        Assert.Equal(0, run.Totals.Passed);
    }
}
