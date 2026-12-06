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
    int OrigSitesExcludedCount,
    int ModCallCount,
    int ActiveLazyHookCount,
    double InstallRamDeltaMb,
    double InstallDurationMs,
    double HarvestUsPerTick,
    long ProbeCallsPerTick,
    double MeasuredNsPerProbe,
    double EstimatedProbeOverheadMs,
    double TotalSelfMs,
    string OverheadStatus, // "ok" | "elevated" | "high"
    double AttributionRatio,
    string? AttributionWarning,
    AutoPausedHookInfo[] AutoPausedHooks,
    double RssMb);

/// <summary>
/// Tracks profiler self-cost (including micro-calibrated probe overhead), loader IL match
/// results, generic OverheadGovernor auto-paused hooks, and runtime attribution-integrity
/// alarms (flagging Σ ModMs > RealFrameMs × 1.15 openly in the UI).
/// </summary>
public sealed class ProfilerSelfHealth
{
    public const double ElevatedSelfMs = 1.0;
    public const double HighSelfMs = 2.5;
    public const long ElevatedProbeCalls = 5000;
    public const double AttributionOverCountRatio = 1.15;

    private long _installStartHeap;
    private long _installStartTs;
    private double _installDeltaMb;
    private double _installDurationMs;
    private string[] _matched = Array.Empty<string>();
    private string[] _skipped = Array.Empty<string>();
    private int _onCount;
    private int _origExcludedCount;
    private int _modCallCount;
    private string? _degradedReason;
    private double _harvestUsEma;
    private double _probeCallsEma;
    private long _lastProbeCalls;
    private double _measuredNsPerProbe = 180.0;
    private double _lastAttributionRatio;
    private string? _attributionWarning;
    private AutoPausedHookInfo[] _autoPaused = Array.Empty<AutoPausedHookInfo>();

    public double MeasuredNsPerProbe => _measuredNsPerProbe;

    /// <summary>
    /// Runs a ~1 ms startup micro-calibration loop on this CPU/runtime (including Rosetta)
    /// to measure real per-probe Enter+Leave timing &amp; 1-in-4 alloc sampling cost honestly.
    /// </summary>
    public double CalibrateProbeCost()
    {
        const int iterations = 4000;
        // Warmup JIT paths.
        long sink = 0;
        for (int i = 0; i < 200; i++)
        {
            sink ^= Stopwatch.GetTimestamp();
            if ((i & 3) == 0) sink ^= GC.GetAllocatedBytesForCurrentThread();
        }

        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            long a = Stopwatch.GetTimestamp();
            long b = Stopwatch.GetTimestamp();
            sink += (b - a);
            if ((i & 3) == 0)
            {
                long m0 = GC.GetAllocatedBytesForCurrentThread();
                long m1 = GC.GetAllocatedBytesForCurrentThread();
                sink += (m1 - m0);
            }
        }
        long elapsed = Stopwatch.GetTimestamp() - t0;
        if (sink == long.MinValue) _measuredNsPerProbe = 180.0; // prevent dead-code elimination

        double nsPerIter = (elapsed * 1_000_000_000.0) / (Stopwatch.Frequency * (double)iterations);
        // Include ~1.35x multiplier for ProbeStack array frame push/pop + HookTable lookup.
        _measuredNsPerProbe = Math.Clamp(Math.Round(nsPerIter * 1.35, 1), 25.0, 25_000.0);
        return _measuredNsPerProbe;
    }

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
        int origSitesExcluded = 0,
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
        _origExcludedCount = origSitesExcluded;
        _modCallCount = modCalls;
        _degradedReason = degradedReason;
    }

    public void MarkDegraded(string reason)
    {
        _degradedReason = reason;
    }

    public void RecordTickHarvest(
        double harvestUs,
        long probeCalls,
        AutoPausedHookInfo[]? autoPaused = null)
    {
        _harvestUsEma = _harvestUsEma == 0 ? harvestUs : _harvestUsEma * 0.9 + harvestUs * 0.1;
        _probeCallsEma = _probeCallsEma == 0 ? probeCalls : _probeCallsEma * 0.85 + probeCalls * 0.15;
        _lastProbeCalls = probeCalls;
        if (autoPaused is not null)
            _autoPaused = autoPaused;
    }

    /// <summary>
    /// Evaluates the runtime attribution-parity invariant: Σ non-self mod CPU cannot exceed
    /// real frame time by >15%. Flags over-counting visibly instead of showing impossible numbers.
    /// </summary>
    public void UpdateAttributionIntegrity(double totalNonSelfModMs, double avgFrameMs, long totalTicks)
    {
        if (totalTicks < 60 || avgFrameMs < 1.0)
        {
            _lastAttributionRatio = 0;
            _attributionWarning = null;
            return;
        }

        double ratio = totalNonSelfModMs / avgFrameMs;
        _lastAttributionRatio = Math.Round(ratio, 2);
        if (ratio > AttributionOverCountRatio)
        {
            _attributionWarning =
                $"Attributed mod time ({totalNonSelfModMs:0.0} ms/t) exceeds real frame time ({avgFrameMs:0.0} ms/t, {ratio:0.00}x) — possible nested/orig double-counting.";
        }
        else
        {
            _attributionWarning = null;
        }
    }

    public double ComputeEstimatedProbeOverheadMs()
    {
        double calls = Math.Max(_probeCallsEma, _lastProbeCalls * 0.5);
        return (calls * _measuredNsPerProbe) / 1_000_000.0;
    }

    public SelfHealthSnapshot Snapshot(double rssMb, double selfModMs = 0.0)
    {
        double estProbeMs = ComputeEstimatedProbeOverheadMs();
        double totalSelfMs = selfModMs + (_harvestUsEma / 1000.0) + estProbeMs;
        string overheadStatus =
            totalSelfMs >= HighSelfMs ? "high" :
            (totalSelfMs >= ElevatedSelfMs || _lastProbeCalls > ElevatedProbeCalls) ? "elevated" :
            "ok";

        bool healthy = _degradedReason is null && _matched.Length > 0 && overheadStatus != "high" && _attributionWarning is null;

        return new SelfHealthSnapshot(
            Healthy: healthy,
            DegradedReason: _degradedReason,
            MatchedLoaderCount: _matched.Length,
            SkippedLoaderCount: _skipped.Length,
            MatchedLoaders: _matched,
            SkippedLoaders: _skipped,
            OnDetourCount: _onCount,
            OrigSitesExcludedCount: _origExcludedCount,
            ModCallCount: _modCallCount,
            ActiveLazyHookCount: HookTable.ActiveHookCount,
            InstallRamDeltaMb: Math.Round(_installDeltaMb, 2),
            InstallDurationMs: Math.Round(_installDurationMs, 1),
            HarvestUsPerTick: Math.Round(_harvestUsEma, 1),
            ProbeCallsPerTick: _lastProbeCalls,
            MeasuredNsPerProbe: _measuredNsPerProbe,
            EstimatedProbeOverheadMs: Math.Round(estProbeMs, 3),
            TotalSelfMs: Math.Round(totalSelfMs, 3),
            OverheadStatus: overheadStatus,
            AttributionRatio: _lastAttributionRatio,
            AttributionWarning: _attributionWarning,
            AutoPausedHooks: _autoPaused,
            RssMb: Math.Round(rssMb, 1));
    }
}
