using System;
using System.Collections.Generic;

namespace PerformanceProfiler.Data;

public sealed record CulpritSlice(string ModName, double Ms, double AllocKb);

public sealed record SpikeEvent(
    int SecondOffset,
    long TickIndex,
    double FrameMs,
    string Context,
    CulpritSlice[] Culprits);

public sealed record CoSpikePair(int ModA, int ModB, int SharedSpikeCount, double AvgSurgeRatio);

/// <summary>
/// Detects per-tick lag spikes, retains Top-50 worst spikes, and records same-tick
/// co-spike pairs (two mods simultaneously surging >3x their running baseline).
/// </summary>
public sealed class SpikeDetector
{
    public const int MaxRetainedSpikes = 50;
    public const double AbsoluteSpikeMs = 50.0;
    public const double RelativeSpikeFactor = 2.5;
    public const double MinBaselineForRelativeMs = 8.0;
    public const double CoSpikeSurgeFactor = 3.0;
    public const double CoSpikeMinTickMs = 0.5;

    private readonly List<SpikeEvent> _worstSpikes = new(MaxRetainedSpikes + 1);
    private readonly Dictionary<long, (int Count, double RatioSum)> _coSpikes = new();
    private int[] _modSpikeCount = Array.Empty<int>();

    public int TotalSpikeCount { get; private set; }
    public int SpikesInLast30s { get; private set; }
    private readonly Queue<long> _recentSpikeTicks = new();

    public void Reset(int modCount)
    {
        _worstSpikes.Clear();
        _coSpikes.Clear();
        _recentSpikeTicks.Clear();
        _modSpikeCount = new int[Math.Max(0, modCount)];
        TotalSpikeCount = 0;
        SpikesInLast30s = 0;
    }

    public bool OnTick(
        long tickIndex,
        int secondOffset,
        double frameMs,
        double baselineFrameMs,
        string context,
        ReadOnlySpan<double> perModMs,
        ReadOnlySpan<double> perModBaselineMs,
        ReadOnlySpan<double> perModAllocKb,
        IReadOnlyList<string> modNames,
        int selfModId)
    {
        // Prune 30s sliding window (~1800 ticks).
        while (_recentSpikeTicks.Count > 0 && tickIndex - _recentSpikeTicks.Peek() > 1800)
            _recentSpikeTicks.Dequeue();

        double threshold = Math.Max(AbsoluteSpikeMs, Math.Max(MinBaselineForRelativeMs, baselineFrameMs) * RelativeSpikeFactor);
        if (frameMs < threshold)
        {
            SpikesInLast30s = _recentSpikeTicks.Count;
            return false;
        }

        TotalSpikeCount++;
        _recentSpikeTicks.Enqueue(tickIndex);
        SpikesInLast30s = _recentSpikeTicks.Count;

        // Find top-3 culprit mods & surging mods for co-spike detection.
        int n = Math.Min(perModMs.Length, modNames.Count);
        int t0 = -1, t1 = -1, t2 = -1;
        double v0 = 0, v1 = 0, v2 = 0;

        Span<int> surging = stackalloc int[16];
        Span<double> surgeRatios = stackalloc double[16];
        int surgeCount = 0;

        for (int i = 0; i < n; i++)
        {
            if (i == selfModId) continue;
            double ms = perModMs[i];
            if (ms > v0) { t2 = t1; v2 = v1; t1 = t0; v1 = v0; t0 = i; v0 = ms; }
            else if (ms > v1) { t2 = t1; v2 = v1; t1 = i; v1 = ms; }
            else if (ms > v2) { t2 = i; v2 = ms; }

            double baseMs = i < perModBaselineMs.Length ? Math.Max(0.05, perModBaselineMs[i]) : 0.05;
            double ratio = ms / baseMs;
            if (ms >= CoSpikeMinTickMs && ratio >= CoSpikeSurgeFactor && surgeCount < surging.Length)
            {
                surging[surgeCount] = i;
                surgeRatios[surgeCount] = ratio;
                surgeCount++;
            }
        }

        if (t0 >= 0 && t0 < _modSpikeCount.Length && v0 >= frameMs * 0.25)
            _modSpikeCount[t0]++;

        // Record pairwise co-spikes on this tick.
        for (int a = 0; a < surgeCount; a++)
        {
            for (int b = a + 1; b < surgeCount; b++)
            {
                int mA = Math.Min(surging[a], surging[b]);
                int mB = Math.Max(surging[a], surging[b]);
                long key = ((long)mA << 32) | (uint)mB;
                double pairRatio = Math.Min(surgeRatios[a], surgeRatios[b]);
                if (_coSpikes.TryGetValue(key, out var cur))
                    _coSpikes[key] = (cur.Count + 1, cur.RatioSum + pairRatio);
                else
                    _coSpikes[key] = (1, pairRatio);
            }
        }

        var culprits = new List<CulpritSlice>(3);
        if (t0 >= 0 && v0 > 0.01) culprits.Add(new CulpritSlice(modNames[t0], Math.Round(v0, 2), Math.Round(t0 < perModAllocKb.Length ? perModAllocKb[t0] : 0, 1)));
        if (t1 >= 0 && v1 > 0.01) culprits.Add(new CulpritSlice(modNames[t1], Math.Round(v1, 2), Math.Round(t1 < perModAllocKb.Length ? perModAllocKb[t1] : 0, 1)));
        if (t2 >= 0 && v2 > 0.01) culprits.Add(new CulpritSlice(modNames[t2], Math.Round(v2, 2), Math.Round(t2 < perModAllocKb.Length ? perModAllocKb[t2] : 0, 1)));

        var evt = new SpikeEvent(secondOffset, tickIndex, Math.Round(frameMs, 2), context, culprits.ToArray());
        InsertTopSpike(evt);
        return true;
    }

    private void InsertTopSpike(SpikeEvent evt)
    {
        if (_worstSpikes.Count < MaxRetainedSpikes)
        {
            _worstSpikes.Add(evt);
            return;
        }

        int minIdx = 0;
        double minMs = _worstSpikes[0].FrameMs;
        for (int i = 1; i < _worstSpikes.Count; i++)
        {
            if (_worstSpikes[i].FrameMs < minMs)
            {
                minMs = _worstSpikes[i].FrameMs;
                minIdx = i;
            }
        }

        if (evt.FrameMs > minMs)
            _worstSpikes[minIdx] = evt;
    }

    public int GetModSpikeCount(int modId) =>
        (uint)modId < (uint)_modSpikeCount.Length ? _modSpikeCount[modId] : 0;

    public SpikeEvent[] SnapshotWorstSpikes()
    {
        var copy = _worstSpikes.ToArray();
        Array.Sort(copy, (a, b) => b.FrameMs.CompareTo(a.FrameMs));
        return copy;
    }

    public CoSpikePair[] SnapshotCoSpikes(int minSharedSpikes = 3)
    {
        var list = new List<CoSpikePair>();
        foreach (var kv in _coSpikes)
        {
            if (kv.Value.Count < minSharedSpikes) continue;
            int mA = (int)(kv.Key >> 32);
            int mB = (int)(kv.Key & 0xFFFFFFFF);
            list.Add(new CoSpikePair(mA, mB, kv.Value.Count, Math.Round(kv.Value.RatioSum / kv.Value.Count, 2)));
        }
        list.Sort((a, b) => b.SharedSpikeCount.CompareTo(a.SharedSpikeCount));
        return list.ToArray();
    }
}
