using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Terraria.ModLoader;

namespace PerformanceProfiler.Profiling;

public readonly record struct ModRamEstimate(
    string ModName,
    double ManagedMb,
    double CodeMb,
    double TexturesMb,
    double SoundsMb)
{
    public double TotalMb => ManagedMb + CodeMb + TexturesMb + SoundsMb;
}

public readonly record struct MemorySnapshot(
    double WorkingSetMb,
    double ManagedHeapMb,
    double SlopeMbPerHour,
    double StartHeapMb,
    double MinHeapMb,
    double PeakHeapMb,
    int SampleCount,
    bool ReloadLeakSuspected,
    double LastReloadDeltaMb);

/// <summary>
/// Tracks process working set, managed heap trend (OLS linear slope MB/hr),
/// tModLoader's per-mod RAM estimates, and cross-reload heap arms.
/// </summary>
public sealed class MemoryMonitor
{
    private const double BytesToMb = 1.0 / (1024.0 * 1024.0);
    private const int MaxSamples = 720; // 12 hours at 1 sample/minute

    private readonly Process? _process;
    private readonly List<(double Hours, double HeapMb, int EntityCount)> _samples = new(64);
    private double _startHeapMb;
    private double _minHeapMb = double.MaxValue;
    private double _peakHeapMb;
    private double _workingSetMb;
    private double _managedHeapMb;
    private double _slopeMbPerHour;

    // Persisted in static field across in-process tML reloads (process stays alive).
    private static double _previousInstallHeapMb = -1;
    private static double _lastReloadDeltaMb;

    public MemoryMonitor()
    {
        try { _process = Process.GetCurrentProcess(); }
        catch { _process = null; }
    }

    public static double RecordInstallArm(double currentManagedHeapMb)
    {
        double delta = _previousInstallHeapMb >= 0 ? currentManagedHeapMb - _previousInstallHeapMb : 0;
        _previousInstallHeapMb = currentManagedHeapMb;
        _lastReloadDeltaMb = delta;
        return delta;
    }

    public void ResetSession()
    {
        _samples.Clear();
        _minHeapMb = double.MaxValue;
        _peakHeapMb = 0;
        _slopeMbPerHour = 0;
        Sample(elapsedSeconds: 0, entityCount: 0, recordMinute: true);
        _startHeapMb = _managedHeapMb;
    }

    public void Sample(double elapsedSeconds, int entityCount, bool recordMinute)
    {
        _managedHeapMb = GC.GetTotalMemory(forceFullCollection: false) * BytesToMb;
        try
        {
            if (_process is not null)
            {
                _process.Refresh();
                _workingSetMb = _process.WorkingSet64 * BytesToMb;
            }
        }
        catch { }

        if (_managedHeapMb < _minHeapMb) _minHeapMb = _managedHeapMb;
        if (_managedHeapMb > _peakHeapMb) _peakHeapMb = _managedHeapMb;

        if (recordMinute)
        {
            if (_samples.Count >= MaxSamples)
                _samples.RemoveAt(0);
            _samples.Add((elapsedSeconds / 3600.0, _managedHeapMb, entityCount));
            _slopeMbPerHour = ComputeLinearSlope(_samples);
        }
    }

    public MemorySnapshot Snapshot() => new(
        WorkingSetMb: Math.Round(_workingSetMb, 1),
        ManagedHeapMb: Math.Round(_managedHeapMb, 1),
        SlopeMbPerHour: Math.Round(_slopeMbPerHour, 1),
        StartHeapMb: Math.Round(_startHeapMb, 1),
        MinHeapMb: _minHeapMb == double.MaxValue ? 0 : Math.Round(_minHeapMb, 1),
        PeakHeapMb: Math.Round(_peakHeapMb, 1),
        SampleCount: _samples.Count,
        ReloadLeakSuspected: _lastReloadDeltaMb > 100.0,
        LastReloadDeltaMb: Math.Round(_lastReloadDeltaMb, 1));

    /// <summary>Pure OLS slope helper (MB per hour); testable offline.</summary>
    public static double ComputeLinearSlope(IReadOnlyList<(double Hours, double HeapMb, int EntityCount)> pts)
    {
        int n = pts.Count;
        if (n < 3) return 0.0;

        double sumX = 0, sumY = 0, sumXY = 0, sumX2 = 0;
        for (int i = 0; i < n; i++)
        {
            double x = pts[i].Hours;
            double y = pts[i].HeapMb;
            sumX += x;
            sumY += y;
            sumXY += x * y;
            sumX2 += x * x;
        }

        double denom = n * sumX2 - sumX * sumX;
        if (Math.Abs(denom) < 1e-9) return 0.0;
        return (n * sumXY - sumX * sumY) / denom;
    }

    public static Dictionary<string, ModRamEstimate> ReadTmlModRamEstimates()
    {
        var result = new Dictionary<string, ModRamEstimate>(StringComparer.Ordinal);
        try
        {
            Assembly tml = typeof(Mod).Assembly;
            Type? tracking = tml.GetType("Terraria.ModLoader.Core.MemoryTracking");
            Type? usage = tml.GetType("Terraria.ModLoader.Core.ModMemoryUsage");
            FieldInfo? dictField = tracking?.GetField("modMemoryUsageEstimates", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo? managedF = usage?.GetField("managed", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo? codeF = usage?.GetField("code", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo? texF = usage?.GetField("textures", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo? sndF = usage?.GetField("sounds", BindingFlags.NonPublic | BindingFlags.Instance);

            if (dictField?.GetValue(null) is not IDictionary dict ||
                managedF is null || codeF is null || texF is null || sndF is null)
                return result;

            foreach (DictionaryEntry entry in dict)
            {
                if (entry.Key is not string name || entry.Value is null) continue;
                double m = Convert.ToInt64(managedF.GetValue(entry.Value)) * BytesToMb;
                double c = Convert.ToInt64(codeF.GetValue(entry.Value)) * BytesToMb;
                double tx = Convert.ToInt64(texF.GetValue(entry.Value)) * BytesToMb;
                double s = Convert.ToInt64(sndF.GetValue(entry.Value)) * BytesToMb;
                result[name] = new ModRamEstimate(name, Math.Round(m, 2), Math.Round(c, 2), Math.Round(tx, 2), Math.Round(s, 2));
            }
        }
        catch
        {
            // Safe degradation if tML internals rename.
        }
        return result;
    }
}
