using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PerformanceProfiler.Data.Primitives;
using PerformanceProfiler.Insights;
using PerformanceProfiler.Profiling;
using PerformanceProfiler.Storage;

namespace PerformanceProfiler.Data;

/// <summary>
/// Bounded in-RAM session aggregator (~450 KB @ 12h) that folds 1-minute timeline buckets,
/// builds immutable SessionDocuments for 60s atomic JSON checkpoints, and swaps a lock-free
/// Volatile snapshot at 2 Hz for the loopback HTTP server (zero locks on the 60 Hz game thread).
/// </summary>
public sealed class SessionAggregator
{
    public const int MaxTimelineMinutes = 720; // 12 hours at 1 bucket/minute
    public const int MaxRecentSeconds = 30;  // 30-second live 1s bar stream

    private readonly List<TimelineMinuteDto> _minutes = new(64);
    private readonly List<RecentSecondDto> _recentSeconds = new(MaxRecentSeconds + 1);
    private string _sessionId = string.Empty;
    private DateTime _startedUtc;
    private string _worldName = "Unknown";
    private ProfiledModInfo[] _roster = Array.Empty<ProfiledModInfo>();
    private string _modlistHash = string.Empty;
    private string _modlistVersionHash = string.Empty;
    private List<SessionDocument> _history = new();

    // Per-minute accumulator.
    private int _currentMinuteIndex;
    private double _minFrameSum;
    private double _minUpdateSum;
    private double _minDrawSum;
    private int _minTicks;
    private int _minStalls;
    private int _minSpikes;
    private string _minBiome = "Forest";
    private string? _minBoss;
    private double[] _minModMs = Array.Empty<double>();
    private string? _minTopModName;

    // Per-second accumulator for the live 30s stream.
    private int _currentSecondOffset = -1;
    private double _secFrameSum;
    private double _secUpdateSum;
    private double _secDrawSum;
    private double _secVanillaSum;
    private long _secAllocBytes;
    private double _secLastRamMb;
    private int _secTicks;
    private bool _secHasSpike;
    private bool _secHasStall;

    // Lock-free published snapshot read by HTTP worker threads via Volatile.Read.
    private SessionDocument? _publishedSnapshot;
    private SelfHealthSnapshot? _publishedHealth;
    private RecentSecondDto[] _publishedRecentSeconds = Array.Empty<RecentSecondDto>();
    private MemorySnapshot _publishedMemory;

    public string SessionId => _sessionId;
    public SessionDocument? PublishedSnapshot => Volatile.Read(ref _publishedSnapshot);
    public SelfHealthSnapshot? PublishedHealth => Volatile.Read(ref _publishedHealth);
    public RecentSecondDto[] PublishedRecentSeconds => Volatile.Read(ref _publishedRecentSeconds);
    public MemorySnapshot PublishedMemory => _publishedMemory;
    public IReadOnlyList<SessionDocument> History => _history;

    public void StartSession(
        string sessionId,
        DateTime startedUtc,
        string worldName,
        ProfiledModInfo[] roster,
        string modlistHash,
        string modlistVersionHash,
        List<SessionDocument> history)
    {
        _sessionId = sessionId;
        _startedUtc = startedUtc;
        _worldName = string.IsNullOrWhiteSpace(worldName) ? "Unknown" : worldName;
        _roster = roster;
        _modlistHash = modlistHash;
        _modlistVersionHash = modlistVersionHash;
        _history = history;

        _minutes.Clear();
        _recentSeconds.Clear();
        Volatile.Write(ref _publishedRecentSeconds, Array.Empty<RecentSecondDto>());
        _currentMinuteIndex = 0;
        _currentSecondOffset = -1;
        _minModMs = new double[roster.Length];
        ResetMinuteBucket();
        ResetSecondBucket();
    }

    public bool RecordTickForTimeline(
        in TickFrame frame,
        int elapsedSeconds,
        string biome,
        string? boss,
        double ramMb,
        ReadOnlySpan<double> tickModMs,
        IReadOnlyList<string> modNames,
        int selfModId)
    {
        int minuteIdx = Math.Max(0, elapsedSeconds / 60);
        bool rolledMinute = false;

        if (minuteIdx > _currentMinuteIndex && _minTicks > 0)
        {
            FlushMinuteBucket(_currentMinuteIndex, ramMb, FindMinuteTopMod(modNames, selfModId));
            _currentMinuteIndex = minuteIdx;
            ResetMinuteBucket();
            rolledMinute = true;
        }

        if (!frame.IsPausedOrSuspended)
        {
            _minFrameSum += frame.RealFrameMs;
            _minUpdateSum += frame.UpdateMs;
            _minDrawSum += frame.DrawMs;
            _minTicks++;
            int n = Math.Min(tickModMs.Length, _minModMs.Length);
            for (int i = 0; i < n; i++)
                _minModMs[i] += tickModMs[i];
            _minTopModName = FindMinuteTopMod(modNames, selfModId);

            // Fold live 1-second bucket for the Overview 30s frame stream.
            if (_currentSecondOffset < 0)
                _currentSecondOffset = elapsedSeconds;
            else if (elapsedSeconds > _currentSecondOffset && _secTicks > 0)
            {
                FlushSecondBucket(_currentSecondOffset);
                _currentSecondOffset = elapsedSeconds;
                ResetSecondBucket();
            }

            double modUpdateMs = Math.Max(0.0, frame.AttributedModMs - frame.DrawMs);
            _secFrameSum += frame.RealFrameMs;
            _secUpdateSum += modUpdateMs;
            _secDrawSum += frame.DrawMs;
            _secVanillaSum += frame.UnattributedMs;
            _secAllocBytes += frame.AllocBytes;
            _secLastRamMb = ramMb;
            _secTicks++;
            if (frame.IsSpike) _secHasSpike = true;
            if (frame.IsStall) _secHasStall = true;
        }
        if (frame.IsStall) _minStalls++;
        if (frame.IsSpike) _minSpikes++;
        _minBiome = biome;
        if (!string.IsNullOrEmpty(boss)) _minBoss = boss;

        return rolledMinute;
    }

    private string? FindMinuteTopMod(IReadOnlyList<string> modNames, int selfModId)
    {
        int best = -1;
        double bestMs = 0.01;
        int n = Math.Min(_minModMs.Length, modNames.Count);
        for (int i = 0; i < n; i++)
        {
            if (i == selfModId) continue;
            if (_minModMs[i] > bestMs) { bestMs = _minModMs[i]; best = i; }
        }
        return best >= 0 ? modNames[best] : null;
    }

    public SessionDocument BuildAndPublishSnapshot(
        MetricCollector collector,
        MemorySnapshot memory,
        SelfHealthSnapshot health,
        Dictionary<string, ModRamEstimate> tmlRam,
        bool cleanExit,
        int? overrideDurationSeconds = null)
    {
        int duration = overrideDurationSeconds ?? (int)Math.Max(0, collector.ActivePlaySeconds);
        var (medianFps, p1Fps, avgFrameMs, p95FrameMs) = collector.ComputeWindowFrameStats();

        // Build per-mod rows.
        double totalNonSelfMs = 0;
        for (int i = 0; i < _roster.Length; i++)
            if (!_roster[i].IsSelf) totalNonSelfMs += collector.GetModAvgTotalMs(i);
        double shareDenom = Math.Max(0.01, totalNonSelfMs);

        var modRows = new List<ModSessionDto>(_roster.Length);
        double updateSum = 0, drawSum = 0, selfMs = 0;

        for (int i = 0; i < _roster.Length; i++)
        {
            ProfiledModInfo info = _roster[i];
            double upMs = collector.GetModAvgUpdateMs(i);
            double drMs = collector.GetModAvgDrawMs(i);
            double avgMs = upMs + drMs;
            double allocKb = collector.GetModAllocKbPerSec(i);
            double ramMb = tmlRam.TryGetValue(info.Name, out ModRamEstimate est) ? est.TotalMb : 0;
            int stalls = collector.Stalls.GetModStallCount(i);
            int spikes = collector.Spikes.GetModSpikeCount(i);
            ModUsageCounters u = collector.Usage.Get(i);

            if (info.IsSelf) selfMs = avgMs;
            else { updateSum += upMs; drawSum += drMs; }

            var usageDto = new ModUsageDto
            {
                ItemsHeldTicks = u.ItemsHeldTicks,
                EquippedTicks = u.EquippedTicks,
                BiomeTicks = u.BiomeTicks,
                ItemsCreated = u.ItemsCreated,
                NpcsSpawned = u.NpcsSpawned,
                NpcsKilled = u.NpcsKilled,
                BossesFought = u.BossesFought,
                BuffsApplied = u.BuffsApplied,
                UiTicks = u.UiTicks
            };

            var topHooks = collector.GetTopHooksForMod(i, 5)
                .Select(h => new HookCostDto(h.Name, h.AvgMs, h.Calls))
                .ToList();

            string tag = ComputeStatusTag(info, avgMs, allocKb, stalls, usageDto, duration, _history);

            modRows.Add(new ModSessionDto
            {
                Name = info.Name,
                DisplayName = info.DisplayName,
                Version = info.Version,
                Archetype = info.Archetype.ToString(),
                IsSelf = info.IsSelf,
                AvgMs = Math.Round(avgMs, 3),
                UpdateMs = Math.Round(upMs, 3),
                DrawMs = Math.Round(drMs, 3),
                SharePct = info.IsSelf ? 0 : Math.Round((avgMs / shareDenom) * 100.0, 1),
                AllocKbPerSec = Math.Round(allocKb, 1),
                RamMb = Math.Round(ramMb, 1),
                StallCount = stalls,
                SpikeCount = spikes,
                IdleAvgMs = Math.Round(collector.GetModIdleAvgMs(i), 3),
                BossAvgMs = Math.Round(collector.GetModBossAvgMs(i), 3),
                RosterTotal = info.Inventory.Total,
                StatusTag = tag,
                Usage = usageDto,
                TopHooks = topHooks,
                DependsOn = info.DependsOn.Length > 0 ? new List<string>(info.DependsOn) : new List<string>(),
                RequiredBy = info.RequiredBy.Length > 0 ? new List<string>(info.RequiredBy) : new List<string>()
            });
        }

        modRows.Sort((a, b) => b.AvgMs.CompareTo(a.AvgMs));

        var timelineCopy = new List<TimelineMinuteDto>(_minutes.Count + 1);
        timelineCopy.AddRange(_minutes);
        if (_minTicks > 0)
        {
            double curAvgMs = _minFrameSum / _minTicks;
            timelineCopy.Add(new TimelineMinuteDto(
                _currentMinuteIndex,
                Math.Round(Math.Min(60.0, 1000.0 / Math.Max(0.5, curAvgMs)), 1),
                Math.Round(curAvgMs, 2),
                Math.Round(_minUpdateSum / _minTicks, 2),
                Math.Round(_minDrawSum / _minTicks, 2),
                memory.ManagedHeapMb,
                _minBiome,
                _minBoss,
                _minStalls,
                _minSpikes,
                _minTopModName ?? modRows.FirstOrDefault(m => !m.IsSelf)?.Name));
        }

        var stallDtos = collector.Stalls.SnapshotStalls()
            .Select(s => new StallDto(
                s.Id,
                s.SecondOffset,
                s.DurationMs,
                s.GcPauseMs,
                s.Cause is StallCause.MajorGc or StallCause.MinorGc ? "GC" :
                s.Cause == StallCause.MainThreadFreeze ? "Freeze" : "LongFrame",
                s.Context,
                s.Culprits.Select(c => new CulpritDto(c.ModName, c.Ms, c.AllocKb)).ToList()))
            .ToList();

        // Compute VanillaResidualMs on the same lifetime window as per-mod lifetime averages.
        // Suspended alt-tab gaps are excluded upstream in MetricCollector, keeping SessionAvgFrameMs clean.
        double vanillaResidual = Math.Max(0, collector.SessionAvgFrameMs - totalNonSelfMs);
        var summary = new SessionSummaryDto
        {
            MedianFps = medianFps,
            P1Fps = p1Fps,
            RenderFps = Math.Round(collector.RenderFps, 1),
            AvgFrameMs = avgFrameMs,
            P95FrameMs = p95FrameMs,
            UpdateMs = Math.Round(updateSum, 2),
            DrawMs = Math.Round(drawSum, 2),
            VanillaResidualMs = Math.Round(vanillaResidual, 2),
            StallCount = collector.Stalls.TotalStallCount,
            GcStallCount = collector.Stalls.GcStallCount,
            FreezeStallCount = collector.Stalls.FreezeStallCount,
            AltTabsIgnored = collector.Stalls.AltTabsIgnoredCount,
            SpikeCount = collector.Spikes.TotalSpikeCount,
            RamStartMb = memory.StartHeapMb,
            RamEndMb = memory.ManagedHeapMb,
            WorkingSetMb = memory.WorkingSetMb,
            RamSlopeMbPerHr = memory.SlopeMbPerHour,
            ProfilerSelfMs = Math.Round(health.TotalSelfMs > 0 ? health.TotalSelfMs : selfMs + health.HarvestUsPerTick / 1000.0, 3),
            ProfilerRamMb = health.InstallRamDeltaMb
        };

        var draft = new SessionDocument
        {
            SchemaVersion = 1,
            SessionId = _sessionId,
            StartedUtc = _startedUtc,
            UpdatedUtc = DateTime.UtcNow,
            DurationSeconds = duration,
            WorldName = _worldName,
            CleanExit = cleanExit,
            ModlistHash = _modlistHash,
            ModlistVersionHash = _modlistVersionHash,
            ModCount = _roster.Count(m => !m.IsSelf),
            Summary = summary,
            Mods = modRows,
            TimelineMinutes = timelineCopy,
            Stalls = stallDtos
        };

        var interactions = InteractionAnalyzer.Analyze(
            collector.ModNames,
            collector.TotalTicks,
            collector.Spikes.SnapshotCoSpikes(),
            collector.SnapshotNestedEdges(),
            _history,
            draft);

        var withInteractions = draft with { Interactions = interactions };
        var insights = InsightsEngine.Evaluate(withInteractions, _history, collector.ConsecutiveSlowTicks);
        var finalDoc = withInteractions with { Insights = insights };

        _publishedMemory = memory;
        Volatile.Write(ref _publishedRecentSeconds, SnapshotRecentSeconds());
        Volatile.Write(ref _publishedHealth, health);
        Volatile.Write(ref _publishedSnapshot, finalDoc);
        return finalDoc;
    }

    private static string ComputeStatusTag(
        ProfiledModInfo info,
        double avgMs,
        double allocKb,
        int stalls,
        ModUsageDto usage,
        int durationSec,
        IReadOnlyList<SessionDocument> history)
    {
        if (info.IsSelf) return "Self";
        if (info.Archetype == ModArchetype.Utility)
            return avgMs >= 1.5 ? "Heavy" : "Utility";

        long totalUsage = usage.ContentInteractions;
        int runs = 1;
        foreach (SessionDocument h in history)
        {
            ModSessionDto? pm = h.Mods.FirstOrDefault(x => x.Name == info.Name);
            if (pm is null) continue;
            totalUsage += pm.Usage.ContentInteractions;
            runs++;
        }

        if (totalUsage == 0 && avgMs >= 0.35 && (runs >= 2 || durationSec >= InsightsEngine.LiveUnusedWarmingSeconds))
            return "Drop?";
        if (allocKb >= 500.0) return "GC";
        if (avgMs >= 2.0 || stalls >= 2) return "Heavy";
        if (totalUsage > 0) return "Active";
        return durationSec < InsightsEngine.WarmingSeconds ? "Warming" : "Light";
    }

    private void FlushMinuteBucket(int minuteIdx, double ramMb, string? topModName)
    {
        if (_minutes.Count >= MaxTimelineMinutes)
            _minutes.RemoveAt(0);
        double avgMs = _minFrameSum / Math.Max(1, _minTicks);
        _minutes.Add(new TimelineMinuteDto(
            minuteIdx,
            Math.Round(Math.Min(60.0, 1000.0 / Math.Max(0.5, avgMs)), 1),
            Math.Round(avgMs, 2),
            Math.Round(_minUpdateSum / Math.Max(1, _minTicks), 2),
            Math.Round(_minDrawSum / Math.Max(1, _minTicks), 2),
            ramMb,
            _minBiome,
            _minBoss,
            _minStalls,
            _minSpikes,
            topModName));
    }

    private void ResetMinuteBucket()
    {
        _minFrameSum = 0;
        _minUpdateSum = 0;
        _minDrawSum = 0;
        _minTicks = 0;
        _minStalls = 0;
        _minSpikes = 0;
        _minBoss = null;
        _minTopModName = null;
        if (_minModMs.Length > 0) Array.Clear(_minModMs);
    }

    private void FlushSecondBucket(int secOffset)
    {
        if (_recentSeconds.Count >= MaxRecentSeconds)
            _recentSeconds.RemoveAt(0);
        int t = Math.Max(1, _secTicks);
        double avgFrame = _secFrameSum / t;
        _recentSeconds.Add(new RecentSecondDto(
            SecondOffset: secOffset,
            Fps: Math.Round(Math.Min(60.0, 1000.0 / Math.Max(0.5, avgFrame)), 1),
            FrameMs: Math.Round(avgFrame, 2),
            UpdateMs: Math.Round(_secUpdateSum / t, 2),
            DrawMs: Math.Round(_secDrawSum / t, 2),
            VanillaMs: Math.Round(_secVanillaSum / t, 2),
            RamMb: Math.Round(_secLastRamMb, 1),
            AllocKbPerSec: Math.Round(_secAllocBytes / 1024.0, 1),
            HasSpike: _secHasSpike,
            HasStall: _secHasStall));
    }

    private RecentSecondDto[] SnapshotRecentSeconds()
    {
        int extra = _secTicks > 0 && _currentSecondOffset >= 0 ? 1 : 0;
        var list = new List<RecentSecondDto>(_recentSeconds.Count + extra);
        list.AddRange(_recentSeconds);
        if (extra == 1)
        {
            int t = Math.Max(1, _secTicks);
            double avgFrame = _secFrameSum / t;
            list.Add(new RecentSecondDto(
                SecondOffset: _currentSecondOffset,
                Fps: Math.Round(Math.Min(60.0, 1000.0 / Math.Max(0.5, avgFrame)), 1),
                FrameMs: Math.Round(avgFrame, 2),
                UpdateMs: Math.Round(_secUpdateSum / t, 2),
                DrawMs: Math.Round(_secDrawSum / t, 2),
                VanillaMs: Math.Round(_secVanillaSum / t, 2),
                RamMb: Math.Round(_secLastRamMb, 1),
                AllocKbPerSec: Math.Round(_secAllocBytes / 1024.0, 1),
                HasSpike: _secHasSpike,
                HasStall: _secHasStall));
        }
        if (list.Count > MaxRecentSeconds)
            list.RemoveRange(0, list.Count - MaxRecentSeconds);
        return list.ToArray();
    }

    private void ResetSecondBucket()
    {
        _secFrameSum = 0;
        _secUpdateSum = 0;
        _secDrawSum = 0;
        _secVanillaSum = 0;
        _secAllocBytes = 0;
        _secTicks = 0;
        _secHasSpike = false;
        _secHasStall = false;
    }
}
