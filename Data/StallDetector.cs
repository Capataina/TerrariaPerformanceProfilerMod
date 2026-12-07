using System;
using System.Collections.Generic;
using System.Diagnostics;
using PerformanceProfiler.Data.Primitives;

namespace PerformanceProfiler.Data;

public sealed record StallEvent(
    int Id,
    int SecondOffset,
    long TickIndex,
    double DurationMs,
    double GcPauseMs,
    StallCause Cause,
    string Context,
    CulpritSlice[] Culprits);

/// <summary>
/// Cause-split stall detector distinguishing GC pauses, main-thread freezes, long frames,
/// and OS/alt-tab suspensions (via CPU delta + focus + 5s ceiling). Maintains a 60-tick
/// per-mod allocation lookback ring so every GC stall attributes its top allocators.
/// </summary>
public sealed class StallDetector
{
    public const int MaxRetainedStalls = 50;
    public const double StallThresholdMs = 100.0;
    public const double SuspendCeilingMs = 5000.0;
    public const double LongSuspendMultiplier = 50.0;
    public const int AllocLookbackTicks = 60;

    private readonly Process? _process;
    private readonly List<StallEvent> _stalls = new(MaxRetainedStalls + 1);
    private readonly Queue<double> _recentStallSec = new();

    // 60-tick flat ring of per-mod alloc bytes [slot * modCount + modId].
    private long[] _allocRing = Array.Empty<long>();
    private int _allocModCount;
    private int _allocRingHead;

    private int[] _modStallCount = Array.Empty<int>();
    private int[] _modGcCulpritCount = Array.Empty<int>();

    private TimeSpan _prevCpuTime;
    private double _prevGcPauseMs;
    private int _prevGen0, _prevGen1, _prevGen2;
    private bool _hasBaseline;
    private int _nextId = 1;

    public int TotalStallCount { get; private set; }
    public int GcStallCount { get; private set; }
    public int FreezeStallCount { get; private set; }
    public int AltTabsIgnoredCount { get; private set; }
    public StallCause LastGapCause { get; private set; }

    public StallDetector()
    {
        try { _process = Process.GetCurrentProcess(); }
        catch { _process = null; }
    }

    public void Reset(int modCount)
    {
        _stalls.Clear();
        _recentStallSec.Clear();
        _allocModCount = Math.Max(1, modCount);
        _allocRing = new long[AllocLookbackTicks * _allocModCount];
        _allocRingHead = 0;
        _modStallCount = new int[Math.Max(0, modCount)];
        _modGcCulpritCount = new int[Math.Max(0, modCount)];
        TotalStallCount = 0;
        GcStallCount = 0;
        FreezeStallCount = 0;
        AltTabsIgnoredCount = 0;
        LastGapCause = StallCause.None;
        _nextId = 1;
        CaptureSystemBaseline();
    }

    public void RecordTickAllocations(ReadOnlySpan<long> perModBytes)
    {
        int n = Math.Min(perModBytes.Length, _allocModCount);
        int offset = _allocRingHead * _allocModCount;
        for (int i = 0; i < n; i++)
            _allocRing[offset + i] = perModBytes[i];
        _allocRingHead = (_allocRingHead + 1) % AllocLookbackTicks;
    }

    public StallCause EvaluateGap(
        long tickIndex,
        int secondOffset,
        double wallMs,
        double baselineMs,
        bool focusHeldAcrossGap,
        string context,
        ReadOnlySpan<double> lastTickModMs,
        IReadOnlyList<string> modNames,
        int selfModId,
        out int gen0Delta,
        out int gen1Delta,
        out int gen2Delta)
    {
        ReadSystemDeltas(out double cpuDeltaMs, out double gcDeltaMs, out gen0Delta, out gen1Delta, out gen2Delta);
        return EvaluateGapWithMetrics(
            tickIndex, secondOffset, wallMs, baselineMs, cpuDeltaMs, gcDeltaMs,
            gen2Delta, focusHeldAcrossGap, context, lastTickModMs, modNames, selfModId);
    }

    /// <summary>Pure deterministic overload for unit & scenario tests.</summary>
    public StallCause EvaluateGapWithMetrics(
        long tickIndex,
        int secondOffset,
        double wallMs,
        double baselineMs,
        double cpuDeltaMs,
        double gcDeltaMs,
        int gen2Delta,
        bool focusHeldAcrossGap,
        string context,
        ReadOnlySpan<double> lastTickModMs,
        IReadOnlyList<string> modNames,
        int selfModId)
    {
        LastGapCause = StallCause.None;
        if (wallMs < StallThresholdMs)
            return StallCause.None;

        while (_recentStallSec.Count > 0 && secondOffset - _recentStallSec.Peek() > 5.0)
            _recentStallSec.Dequeue();

        StallCause cause = ClassifyCause(
            wallMs, gcDeltaMs, gen2Delta, cpuDeltaMs, _recentStallSec.Count,
            Math.Max(8.0, baselineMs), focusHeldAcrossGap);
        LastGapCause = cause;

        if (cause == StallCause.ProcessSuspended)
        {
            AltTabsIgnoredCount++;
            return cause;
        }

        _recentStallSec.Enqueue(secondOffset);
        TotalStallCount++;

        bool isGc = cause is StallCause.MajorGc or StallCause.MinorGc;
        if (isGc) GcStallCount++;
        else FreezeStallCount++;

        CulpritSlice[] culprits = isGc
            ? FindTopAllocators(modNames, selfModId)
            : FindTopCpuMods(lastTickModMs, modNames, selfModId, wallMs);

        if (culprits.Length > 0)
        {
            int topIdx = FindModIndex(modNames, culprits[0].ModName);
            if (topIdx >= 0 && topIdx < _modStallCount.Length)
            {
                _modStallCount[topIdx]++;
                if (isGc) _modGcCulpritCount[topIdx]++;
            }
        }

        var evt = new StallEvent(
            Id: _nextId++,
            SecondOffset: secondOffset,
            TickIndex: tickIndex,
            DurationMs: Math.Round(wallMs, 1),
            GcPauseMs: Math.Round(gcDeltaMs, 1),
            Cause: cause,
            Context: context,
            Culprits: culprits);

        InsertStall(evt);
        return cause;
    }

    public static StallCause ClassifyCause(
        double wallMs,
        double gcMs,
        int gen2Delta,
        double cpuMs,
        int recentStallsInLast5s,
        double baselineMs,
        bool focusHeldAcrossGap)
    {
        // Invariant: if the window lost focus or was paused at ANY point across this gap,
        // it is NEVER a real gameplay stall — even if background GC ran during a 10-minute alt-tab.
        if (!focusHeldAcrossGap)
            return StallCause.ProcessSuspended;

        // Require GC to account for a meaningful share of the actual pause so routine background GC
        // during a long OS suspend/sleep never gets mislabelled as a multi-minute GC stall.
        bool gcDominates = gcMs >= wallMs * 0.35 || (wallMs <= 1500.0 && gen2Delta > 0 && gcMs >= 50.0);
        if (gcDominates)
            return gen2Delta > 0 ? StallCause.MajorGc : StallCause.MinorGc;

        bool cpuActive = cpuMs >= wallMs * 0.25;
        if (wallMs >= SuspendCeilingMs)
            return cpuActive ? StallCause.MainThreadFreeze : StallCause.ProcessSuspended;

        bool cpuStarved = cpuMs < wallMs * 0.2;
        bool isLone = recentStallsInLast5s <= 2;

        if (cpuStarved && isLone && wallMs >= baselineMs * LongSuspendMultiplier)
            return StallCause.MainThreadFreeze;

        if (cpuStarved && isLone)
            return StallCause.MainThreadFreeze;

        return wallMs >= 200.0 ? StallCause.MainThreadFreeze : StallCause.LongFrame;
    }

    private CulpritSlice[] FindTopAllocators(IReadOnlyList<string> modNames, int selfModId)
    {
        int n = Math.Min(_allocModCount, modNames.Count);
        int t0 = -1, t1 = -1, t2 = -1;
        long v0 = 0, v1 = 0, v2 = 0;

        for (int m = 0; m < n; m++)
        {
            if (m == selfModId) continue;
            long sum = 0;
            for (int s = 0; s < AllocLookbackTicks; s++)
                sum += _allocRing[s * _allocModCount + m];

            if (sum > v0) { t2 = t1; v2 = v1; t1 = t0; v1 = v0; t0 = m; v0 = sum; }
            else if (sum > v1) { t2 = t1; v2 = v1; t1 = m; v1 = sum; }
            else if (sum > v2) { t2 = m; v2 = sum; }
        }

        var list = new List<CulpritSlice>(3);
        if (t0 >= 0 && v0 > 0) list.Add(new CulpritSlice(modNames[t0], 0, Math.Round(v0 / 1024.0, 1)));
        if (t1 >= 0 && v1 > 0) list.Add(new CulpritSlice(modNames[t1], 0, Math.Round(v1 / 1024.0, 1)));
        if (t2 >= 0 && v2 > 0) list.Add(new CulpritSlice(modNames[t2], 0, Math.Round(v2 / 1024.0, 1)));
        return list.ToArray();
    }

    private static CulpritSlice[] FindTopCpuMods(ReadOnlySpan<double> modMs, IReadOnlyList<string> modNames, int selfModId, double stallWallMs)
    {
        int n = Math.Min(modMs.Length, modNames.Count);
        int t0 = -1, t1 = -1, t2 = -1;
        double v0 = 0, v1 = 0, v2 = 0;

        for (int m = 0; m < n; m++)
        {
            if (m == selfModId) continue;
            double ms = modMs[m];
            if (ms > v0) { t2 = t1; v2 = v1; t1 = t0; v1 = v0; t0 = m; v0 = ms; }
            else if (ms > v1) { t2 = t1; v2 = v1; t1 = m; v1 = ms; }
            else if (ms > v2) { t2 = m; v2 = ms; }
        }

        // Require meaningful attribution evidence (>= 15 ms or >= 15% of stall) so steady small mods aren't falsely blamed for engine I/O stalls.
        double minPrimaryMs = Math.Min(15.0, stallWallMs * 0.15);
        if (t0 < 0 || v0 < minPrimaryMs)
            return Array.Empty<CulpritSlice>();

        var list = new List<CulpritSlice>(3);
        list.Add(new CulpritSlice(modNames[t0], Math.Round(v0, 2), 0));
        if (t1 >= 0 && v1 >= 5.0) list.Add(new CulpritSlice(modNames[t1], Math.Round(v1, 2), 0));
        if (t2 >= 0 && v2 >= 5.0) list.Add(new CulpritSlice(modNames[t2], Math.Round(v2, 2), 0));
        return list.ToArray();
    }

    private static int FindModIndex(IReadOnlyList<string> names, string target)
    {
        for (int i = 0; i < names.Count; i++)
            if (string.Equals(names[i], target, StringComparison.Ordinal))
                return i;
        return -1;
    }

    private void InsertStall(StallEvent evt)
    {
        if (_stalls.Count < MaxRetainedStalls)
        {
            _stalls.Add(evt);
            return;
        }

        int minIdx = 0;
        double minMs = _stalls[0].DurationMs;
        for (int i = 1; i < _stalls.Count; i++)
        {
            if (_stalls[i].DurationMs < minMs)
            {
                minMs = _stalls[i].DurationMs;
                minIdx = i;
            }
        }
        if (evt.DurationMs > minMs)
            _stalls[minIdx] = evt;
    }

    private void CaptureSystemBaseline()
    {
        try
        {
            _process?.Refresh();
            _prevCpuTime = _process?.TotalProcessorTime ?? TimeSpan.Zero;
        }
        catch { _prevCpuTime = TimeSpan.Zero; }

        try { _prevGcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds; }
        catch { _prevGcPauseMs = 0; }

        _prevGen0 = GC.CollectionCount(0);
        _prevGen1 = GC.CollectionCount(1);
        _prevGen2 = GC.CollectionCount(2);
        _hasBaseline = true;
    }

    private void ReadSystemDeltas(out double cpuDeltaMs, out double gcDeltaMs, out int g0, out int g1, out int g2)
    {
        int c0 = GC.CollectionCount(0);
        int c1 = GC.CollectionCount(1);
        int c2 = GC.CollectionCount(2);
        double gcNow = 0;
        try { gcNow = GC.GetTotalPauseDuration().TotalMilliseconds; } catch { }

        TimeSpan cpuNow = TimeSpan.Zero;
        try
        {
            _process?.Refresh();
            cpuNow = _process?.TotalProcessorTime ?? TimeSpan.Zero;
        }
        catch { }

        if (!_hasBaseline)
        {
            cpuDeltaMs = 0; gcDeltaMs = 0; g0 = 0; g1 = 0; g2 = 0;
        }
        else
        {
            cpuDeltaMs = Math.Max(0, (cpuNow - _prevCpuTime).TotalMilliseconds);
            gcDeltaMs = Math.Max(0, gcNow - _prevGcPauseMs);
            g0 = Math.Max(0, c0 - _prevGen0);
            g1 = Math.Max(0, c1 - _prevGen1);
            g2 = Math.Max(0, c2 - _prevGen2);
        }

        _prevCpuTime = cpuNow;
        _prevGcPauseMs = gcNow;
        _prevGen0 = c0;
        _prevGen1 = c1;
        _prevGen2 = c2;
        _hasBaseline = true;
    }

    public int GetModStallCount(int modId) => (uint)modId < (uint)_modStallCount.Length ? _modStallCount[modId] : 0;
    public int GetModGcCulpritCount(int modId) => (uint)modId < (uint)_modGcCulpritCount.Length ? _modGcCulpritCount[modId] : 0;

    public StallEvent[] SnapshotStalls()
    {
        var copy = _stalls.ToArray();
        Array.Sort(copy, (a, b) => b.SecondOffset.CompareTo(a.SecondOffset));
        return copy;
    }
}
