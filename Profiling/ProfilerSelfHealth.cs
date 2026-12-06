using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PerformanceProfiler.Profiling;

public sealed record SelfHealthSnapshot(
    bool Healthy,
    string? DegradedReason,
    int MatchedLoaderCount,
    int SkippedLoaderCount,
    string[] MatchedLoaders,
    string[] SkippedLoaders,
    int OnDetourCount,
    int ModCallCount,
    int ActiveLazyHookCount,
    double InstallRamDeltaMb,
    double InstallDurationMs,
    double HarvestUsPerTick,
    long ProbeCallsPerTick,
    double RssMb);

/// <summary>
/// Tracks profiler self-cost, loader IL match results, and abort-clean status (S29).
/// Feeds both the Health Drawer and GET /api/debug/loaders.
/// </summary>
public sealed class ProfilerSelfHealth
{
    private long _installStartHeap;
    private long _installStartTs;
    private double _installDeltaMb;
    private double _installDurationMs;
    private string[] _matched = Array.Empty<string>();
    private string[] _skipped = Array.Empty<string>();
    private int _onCount;
    private int _modCallCount;
    private string? _degradedReason;
    private double _harvestUsEma;
    private long _probeCalls;

    public void MarkInstallStart()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        _installStartHeap = GC.GetTotalMemory(true);
        _installStartTs = Stopwatch.GetTimestamp();
    }

    public void MarkInstallEnd(
        IReadOnlyList<string> matched,
        IReadOnlyList<string> skipped,
        int onDetours,
        int modCalls,
        string? degradedReason = null)
    {
        _installDurationMs = (Stopwatch.GetTimestamp() - _installStartTs) * 1000.0 / Stopwatch.Frequency;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        long endHeap = GC.GetTotalMemory(true);
        _installDeltaMb = Math.Max(0, (endHeap - _installStartHeap) / (1024.0 * 1024.0));
        MemoryMonitor.RecordInstallArm(endHeap / (1024.0 * 1024.0));

        _matched = matched is string[] ma ? ma : new List<string>(matched).ToArray();
        _skipped = skipped is string[] sa ? sa : new List<string>(skipped).ToArray();
        _onCount = onDetours;
        _modCallCount = modCalls;
        _degradedReason = degradedReason;
    }

    public void MarkDegraded(string reason)
    {
        _degradedReason = reason;
    }

    public void RecordTickHarvest(double harvestUs, long probeCalls)
    {
        _harvestUsEma = _harvestUsEma == 0 ? harvestUs : _harvestUsEma * 0.9 + harvestUs * 0.1;
        _probeCalls = probeCalls;
    }

    public SelfHealthSnapshot Snapshot(double rssMb) => new(
        Healthy: _degradedReason is null && _matched.Length > 0,
        DegradedReason: _degradedReason,
        MatchedLoaderCount: _matched.Length,
        SkippedLoaderCount: _skipped.Length,
        MatchedLoaders: _matched,
        SkippedLoaders: _skipped,
        OnDetourCount: _onCount,
        ModCallCount: _modCallCount,
        ActiveLazyHookCount: HookTable.ActiveHookCount,
        InstallRamDeltaMb: Math.Round(_installDeltaMb, 2),
        InstallDurationMs: Math.Round(_installDurationMs, 1),
        HarvestUsPerTick: Math.Round(_harvestUsEma, 1),
        ProbeCallsPerTick: _probeCalls,
        RssMb: Math.Round(rssMb, 1));
}
