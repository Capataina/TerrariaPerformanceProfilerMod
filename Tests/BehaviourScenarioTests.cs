using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PerformanceProfiler.Data;
using PerformanceProfiler.Data.Primitives;
using PerformanceProfiler.Insights;
using PerformanceProfiler.Storage;
using Xunit;

namespace PerformanceProfiler.Tests;

public sealed class BehaviourScenarioTests
{
    [Fact]
    public void CpuAndVanillaResidualParity_SumsMatchRealFrameWithinTolerance()
    {
        var collector = new MetricCollector();
        collector.Reset(new[] { "CalModA", "CalModIdle", "PerformanceProfiler" }, selfModId: 2);

        TickFrame frame = collector.RecordSyntheticTick(
            tickIndex: 1,
            secondOffset: 1,
            realFrameMs: 16.0,
            cpuDeltaMs: 16.0,
            gcDeltaMs: 0,
            gen2Delta: 0,
            focusHeld: true,
            bossActive: false,
            contextLabel: "Forest · Day",
            perModUpdateMs: new[] { 3.0, 0.0, 0.05 },
            perModDrawMs: new[] { 1.0, 0.0, 0.0 },
            perModAllocBytes: new long[] { 500_000, 0, 0 });

        Assert.Equal(4.0, frame.AttributedModMs, 3);
        Assert.Equal(12.0, frame.UnattributedMs, 3);
        Assert.Equal(frame.RealFrameMs, frame.AttributedModMs + frame.UnattributedMs, 3);
        Assert.Equal(0.0, collector.GetModAvgTotalMs(1), 4); // Quiet mod absorbs zero neighbor time.
    }

    [Fact]
    public void UnusedHeavyMod_FlagsUnusedContentMod_ProtectsUtilityAndWarming()
    {
        var pastRun = MakeSession("s1", durationSec: 1800, mods: new[]
        {
            MakeMod("UnusedContent", "Content", avgMs: 2.1, interactions: 0, roster: 400),
            MakeMod("RecipeBrowser", "Utility", avgMs: 0.6, interactions: 0, roster: 0),
            MakeMod("ActiveMod", "Content", avgMs: 3.0, interactions: 500, roster: 800)
        });

        // Warming guard (S20): < 60s emits zero findings.
        var warmingDoc = MakeSession("s-warm", durationSec: 30, mods: pastRun.Mods);
        Assert.Empty(InsightsEngine.Evaluate(warmingDoc, new[] { pastRun }, consecutiveSlowTicks: 0));

        // Mature session: flags UnusedContent as Red, NEVER flags RecipeBrowser (Utility) or ActiveMod.
        var current = MakeSession("s2", durationSec: 900, avgFrameMs: 20.0, medianFps: 50.0, mods: pastRun.Mods);
        List<InsightDto> findings = InsightsEngine.Evaluate(current, new[] { pastRun }, consecutiveSlowTicks: 0);

        InsightDto? unused = findings.FirstOrDefault(f => f.Id == "unused-UnusedContent");
        Assert.NotNull(unused);
        Assert.Equal("red", unused!.Severity);
        Assert.Contains("Disable UnusedContent", unused.Headline);
        Assert.Contains("across 2 runs", unused.Summary);
        Assert.False(string.IsNullOrWhiteSpace(unused.Action));
        Assert.All(findings, f => Assert.False(string.IsNullOrWhiteSpace(f.Action)));

        Assert.DoesNotContain(findings, f => f.ModName == "RecipeBrowser");
        Assert.DoesNotContain(findings, f => f.Id == "unused-ActiveMod");

        // Library mod with RequiredBy surfaces its parent mod clearly in the recommendation headline & action.
        var heavyLib = MakeMod("SilkyUIFramework", "Utility", avgMs: 10.5, interactions: 0, roster: 0) with
        {
            DrawMs = 10.2,
            UpdateMs = 0.3,
            SharePct = 55.0,
            RequiredBy = new List<string> { "ImproveGame" }
        };
        var parentMod = MakeMod("ImproveGame", "Content", avgMs: 0.8, interactions: 100, roster: 69) with { DisplayName = "Quality of Terraria" };
        var libDoc = MakeSession("lib", durationSec: 300, avgFrameMs: 32.0, medianFps: 31.0, mods: new[] { heavyLib, parentMod });
        List<InsightDto> libFindings = InsightsEngine.Evaluate(libDoc, Array.Empty<SessionDocument>(), consecutiveSlowTicks: 0);
        InsightDto? libCard = libFindings.FirstOrDefault(f => f.Id == "draw-bound-SilkyUIFramework");
        Assert.NotNull(libCard);
        Assert.Contains("used by Quality of Terraria", libCard!.Headline);
        Assert.Contains("Quality of Terraria", libCard.Action);
    }

    [Fact]
    public void Stalls_ClassifiesGcAndFreeze_IgnoresAltTabSuspend()
    {
        var collector = new MetricCollector();
        collector.Reset(new[] { "AllocHog", "FreezeMod" }, selfModId: -1);

        // Seed 60 ticks of heavy allocations from AllocHog.
        for (int t = 0; t < 60; t++)
        {
            collector.RecordSyntheticTick(
                t, t / 60, 16.0, 16.0, 0, 0, true, false, "Forest · Day",
                new[] { 1.0, 0.2 }, new[] { 0.0, 0.0 }, new long[] { 600_000, 1_000 });
        }

        // 1. 400 ms Gen2 GC pause -> must classify GC and blame AllocHog.
        collector.RecordSyntheticTick(
            61, 2, 400.0, 380.0, 360.0, gen2Delta: 1, true, false, "Forest · Day",
            new[] { 1.0, 0.2 }, new[] { 0.0, 0.0 }, new long[] { 0, 0 });

        // 2. 300 ms main-thread freeze with focus held -> Freeze blaming FreezeMod.
        collector.RecordSyntheticTick(
            62, 3, 16.0, 16.0, 0, 0, true, false, "Boss (EoL)",
            new[] { 0.5, 18.0 }, new[] { 0.0, 0.0 }, new long[] { 0, 0 });
        collector.RecordSyntheticTick(
            63, 4, 300.0, 290.0, 0, 0, true, false, "Boss (EoL)",
            new[] { 0.5, 18.0 }, new[] { 0.0, 0.0 }, new long[] { 0, 0 });

        // 3. 6,000 ms unfocused alt-tab (low CPU) -> ProcessSuspended ignored (0 stalls added).
        collector.RecordSyntheticTick(
            64, 10, 6000.0, 15.0, 0, 0, focusHeld: false, false, "Forest · Day",
            new[] { 0.1, 0.1 }, new[] { 0.0, 0.0 }, new long[] { 0, 0 });

        // 4. 6,000 ms focused active-CPU freeze -> genuine MainThreadFreeze (NOT discarded as alt-tab!).
        collector.RecordSyntheticTick(
            65, 17, 6000.0, 5800.0, 0, 0, focusHeld: true, false, "Boss (EoL)",
            new[] { 1.0, 5500.0 }, new[] { 0.0, 0.0 }, new long[] { 0, 0 });

        Assert.Equal(3, collector.Stalls.TotalStallCount);
        Assert.Equal(1, collector.Stalls.GcStallCount);
        Assert.Equal(2, collector.Stalls.FreezeStallCount);
        Assert.Equal(1, collector.Stalls.AltTabsIgnoredCount);

        StallEvent[] stalls = collector.Stalls.SnapshotStalls();
        StallEvent gcEvt = stalls.Single(s => s.Cause == StallCause.MajorGc);
        Assert.Equal("AllocHog", gcEvt.Culprits[0].ModName);
        Assert.All(stalls.Where(s => s.Cause == StallCause.MainThreadFreeze), s => Assert.Equal("FreezeMod", s.Culprits[0].ModName));
    }

    [Fact]
    public void AltTabWithBackgroundGc_NeverCreatesZeroFpsOrInflatedFrameBudget()
    {
        // Real bug regression: 10-minute alt-tab (599,930 ms) with 1,031 ms background Gen2 GC
        // must classify as ProcessSuspended and leave FPS, Frame Budget, and Stalls untouched.
        var collector = new MetricCollector();
        collector.Reset(new[] { "SilkyUIFramework", "CalamityMod" }, selfModId: -1);

        // 120 steady 30 FPS ticks (33.3 ms each -> ~4s active play).
        for (int t = 0; t < 120; t++)
        {
            collector.RecordSyntheticTick(
                t, t / 30, realFrameMs: 33.3, cpuDeltaMs: 30.0, gcDeltaMs: 0, gen2Delta: 0,
                focusHeld: true, bossActive: false, "Forest · Day",
                new[] { 1.0, 2.0 }, new[] { 9.0, 5.0 }, new long[] { 2_000, 10_000 });
        }

        // Simulate 10-minute alt-tab with background Gen2 GC (1,031 ms across 599,930 ms gap) + unfocused draw time.
        long ticksBefore = collector.TotalTicks;
        double modDrawBefore = collector.GetModAvgDrawMs(0);
        TickFrame resumed = collector.RecordSyntheticTick(
            121, 604, realFrameMs: 599_930.0, cpuDeltaMs: 1200.0, gcDeltaMs: 1031.6, gen2Delta: 2,
            focusHeld: false, bossActive: false, "Forest · Day",
            new[] { 0.0, 0.0 }, new[] { 400.0, 200.0 }, new long[] { 0, 0 });

        Assert.True(resumed.IsPausedOrSuspended);
        Assert.False(resumed.IsStall);
        Assert.Equal(ticksBefore, collector.TotalTicks);
        Assert.Equal(modDrawBefore, collector.GetModAvgDrawMs(0), 4);
        Assert.Equal(0, collector.Stalls.TotalStallCount);
        Assert.Equal(1, collector.Stalls.AltTabsIgnoredCount);

        // Active play time stays ~4s (NOT 604s), FPS stays ~30 (NOT 0), and AvgFrameMs stays ~33.3 ms (NOT 300+ ms).
        Assert.InRange(collector.ActivePlaySeconds, 3.5, 4.5);
        var (medianFps, _, avgFrameMs, _) = collector.ComputeWindowFrameStats();
        Assert.InRange(medianFps, 29.0, 31.0);
        Assert.InRange(avgFrameMs, 32.0, 35.0);

        // Unfocused Multiplayer / Host & Play ticking smoothly at 60 Hz (16.7 ms) MUST STILL BE RECORDED!
        TickFrame mpTick = collector.RecordSyntheticTick(
            122, 4, realFrameMs: 16.7, cpuDeltaMs: 14.0, gcDeltaMs: 0, gen2Delta: 0,
            focusHeld: false, bossActive: false, "Forest · Day",
            new[] { 1.0, 2.0 }, new[] { 4.0, 3.0 }, new long[] { 1_000, 2_000 });
        Assert.False(mpTick.IsPausedOrSuspended);
        Assert.Equal(ticksBefore + 1, collector.TotalTicks);

        // Exercise production ObserveWindowState -> BeginTick -> EndTick focus latch path directly.
        var liveCollector = new MetricCollector();
        liveCollector.Reset(new[] { "ModA" }, selfModId: -1);
        liveCollector.BeginTick(hasFocus: true, isPausedOrMenu: false);
        liveCollector.EndTick(1, "Forest · Day", false, out _, out _);
        Assert.Equal(1, liveCollector.TotalTicks);
        // Simulate game paused via Esc/menu observed on DoDraw:
        liveCollector.ObserveWindowState(hasFocus: true, isPausedOrMenu: true);
        Assert.True(liveCollector.IsPausedUnfocused);
        liveCollector.BeginTick(hasFocus: true, isPausedOrMenu: true);
        TickFrame pausedTick = liveCollector.EndTick(2, "Forest · Day", false, out _, out _);
        Assert.True(pausedTick.IsPausedOrSuspended);
        Assert.Equal(1, liveCollector.TotalTicks);

        // Also verify unfocused-with-0.15% GC even if focus flag wasn't cleared (e.g., OS sleep):
        StallCause osSleepWithTinyGc = StallDetector.ClassifyCause(
            wallMs: 225_581.9, gcMs: 369.1, gen2Delta: 1, cpuMs: 500.0,
            recentStallsInLast5s: 0, baselineMs: 33.3, focusHeldAcrossGap: true);
        Assert.Equal(StallCause.ProcessSuspended, osSleepWithTinyGc);
    }

    [Fact]
    public void CoSpikes_DetectsSimultaneousSurge_IgnoresSteadyHighBossLoad()
    {
        var spikes = new SpikeDetector();
        spikes.Reset(3);
        string[] names = { "MagicStorage", "RecipeBrowser", "SteadyBossMod" };
        double[] baseline = { 0.4, 0.3, 4.0 };
        double[] alloc = { 10, 10, 10 };

        // 5 shared spike ticks where MagicStorage & RecipeBrowser both surge >4x baseline,
        // while SteadyBossMod stays at 1.1x its normal high cost.
        for (int t = 1; t <= 5; t++)
        {
            spikes.OnTick(
                t * 60, t, frameMs: 65.0, baselineFrameMs: 14.0, "Forest · Day",
                perModMs: new[] { 2.5, 1.8, 4.4 },
                perModBaselineMs: baseline,
                perModAllocKb: alloc,
                names, selfModId: -1);
        }

        CoSpikePair[] pairs = spikes.SnapshotCoSpikes(minSharedSpikes: 3);
        Assert.Single(pairs);
        Assert.Equal(0, pairs[0].ModA);
        Assert.Equal(1, pairs[0].ModB);
        Assert.Equal(5, pairs[0].SharedSpikeCount);
    }

    [Fact]
    public void HeapLeakGuard_FiresOnSteadyClimb_IgnoresTemporaryBossSpike()
    {
        // Steady climb: 2000 -> 2600 MB (+120 MB/hr over 10 min) -> must fire.
        var leakingMinutes = Enumerable.Range(0, 10)
            .Select(i => new TimelineMinuteDto(i, 58, 15, 10, 5, 2000 + i * 65, "Forest", null, 0, 0, "ModA"))
            .ToList();
        var leakingDoc = MakeSession("leak", 600, ramStart: 2000, ramEnd: 2585, ramSlope: 390, minutes: leakingMinutes);
        var leakFindings = InsightsEngine.Evaluate(leakingDoc, Array.Empty<SessionDocument>(), 0);
        Assert.Contains(leakFindings, f => f.Id == "heap-leak");

        // Temporary spike that GC'd back down: 2000 -> 2500 -> 2010 MB -> must NOT fire.
        double[] spikeCurve = { 2000, 2010, 2020, 2480, 2520, 2400, 2050, 2010, 2005, 2010 };
        var temporaryMinutes = spikeCurve
            .Select((ram, i) => new TimelineMinuteDto(i, 58, 15, 10, 5, ram, "Forest", "Boss", 0, 0, "ModA"))
            .ToList();
        var tempDoc = MakeSession("temp", 600, ramStart: 2000, ramEnd: 2010, ramSlope: 5, minutes: temporaryMinutes);
        var tempFindings = InsightsEngine.Evaluate(tempDoc, Array.Empty<SessionDocument>(), 0);
        Assert.DoesNotContain(tempFindings, f => f.Id == "heap-leak");
    }

    [Fact]
    public void UnusedHeavyMod_IgnoresPassiveUiTicksOnContentMods()
    {
        // A Content mod that registers passive ModifyInterfaceLayers/PostDrawInterface hooks
        // racks up thousands of UiTicks with zero real item/NPC/biome interaction — must still be flagged Unused!
        var passiveContent = MakeMod("ThoriumMod", "Content", avgMs: 1.4, interactions: 0, roster: 2900) with
        {
            Usage = new ModUsageDto { UiTicks = 36_000 }
        };
        var past = MakeSession("p1", durationSec: 900, mods: new[] { passiveContent });
        var cur = MakeSession("p2", durationSec: 900, avgFrameMs: 20.0, medianFps: 50.0, mods: new[] { passiveContent });

        Assert.Equal(0, passiveContent.Usage.ContentInteractions);
        Assert.Equal(0, passiveContent.Usage.InteractionsForArchetype("Content"));
        Assert.Equal(36_000, passiveContent.Usage.InteractionsForArchetype("Utility"));

        List<InsightDto> findings = InsightsEngine.Evaluate(cur, new[] { past }, consecutiveSlowTicks: 0);
        Assert.Contains(findings, f => f.Id == "unused-ThoriumMod");
    }

    [Fact]
    public void SourceCodeFormatStrings_ContainNoLiteralDigitDecimalTypos()
    {
        // Regression guard against .NET custom format typos like ":0.1" or ":0.2" (which print literal '1'/'2' instead of 1/2 decimal places).
        string? repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        Assert.True(Directory.Exists(repoRoot), $"Could not locate repo root from {AppContext.BaseDirectory}");

        var badPattern = new Regex(@":0\.[1-9]\b", RegexOptions.Compiled);
        var offenders = new List<string>();
        foreach (string file in Directory.EnumerateFiles(repoRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}Tests{Path.DirectorySeparatorChar}"))
                continue;
            string text = File.ReadAllText(file);
            if (badPattern.IsMatch(text))
                offenders.Add(Path.GetRelativePath(repoRoot, file));
        }

        Assert.Empty(offenders);
    }

    private static ModSessionDto MakeMod(string name, string archetype, double avgMs, long interactions, int roster) => new()
    {
        Name = name,
        DisplayName = name,
        Version = "1.0.0",
        Archetype = archetype,
        AvgMs = avgMs,
        UpdateMs = avgMs * 0.7,
        DrawMs = avgMs * 0.3,
        SharePct = 20.0,
        RosterTotal = roster,
        Usage = new ModUsageDto { ItemsHeldTicks = interactions }
    };

    private static SessionDocument MakeSession(
        string id,
        int durationSec,
        double avgFrameMs = 14.0,
        double medianFps = 58.0,
        double ramStart = 2000,
        double ramEnd = 2020,
        double ramSlope = 0,
        IEnumerable<ModSessionDto>? mods = null,
        List<TimelineMinuteDto>? minutes = null) => new()
    {
        SessionId = id,
        StartedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
        DurationSeconds = durationSec,
        WorldName = "TestWorld",
        CleanExit = true,
        ModlistHash = "h1",
        ModlistVersionHash = "v1",
        Mods = mods?.ToList() ?? new List<ModSessionDto>(),
        TimelineMinutes = minutes ?? new List<TimelineMinuteDto>(),
        Summary = new SessionSummaryDto
        {
            MedianFps = medianFps,
            AvgFrameMs = avgFrameMs,
            RamStartMb = ramStart,
            RamEndMb = ramEnd,
            RamSlopeMbPerHr = ramSlope
        }
    };
}
