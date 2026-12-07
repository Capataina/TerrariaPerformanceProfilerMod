using System;
using System.Collections.Generic;
using System.Diagnostics;
using PerformanceProfiler.Data.Primitives;
using PerformanceProfiler.Profiling;

namespace PerformanceProfiler.Data;

public sealed record NestedCallEdge(int CallerModId, int CalleeModId, long CallCount, double TotalMs);

/// <summary>
/// Central bounded in-RAM telemetry aggregator (pure C#, testable without Terraria).
/// Maintains:
/// - 60s rolling TickFrame ring (3,600 ticks, ~230 KB)
/// - Per-mod session totals + 30s EMA + boss-vs-idle cost tracking
/// - Per-hook session totals (sized only to lazily active hooks)
/// - Honest inter-frame cadence (Update FPS + Render FPS + Vanilla residual)
/// - Directed ModA -> ModB nested call totals
/// </summary>
public sealed class MetricCollector
{
    public const int RollingWindowTicks = 3600; // 60 seconds @ 60 Hz

    private readonly RingBuffer<TickFrame> _frames = new(RollingWindowTicks);
    private readonly SpikeDetector _spikes = new();
    private readonly StallDetector _stalls = new();
    private readonly UsageTracker _usage = new();

    private string[] _modNames = Array.Empty<string>();
    private int _selfModId = -1;

    // Scratch harvest buffers (pre-allocated, 0 alloc on 60 Hz hot path).
    private long[] _rawModUpdate = Array.Empty<long>();
    private long[] _rawModDraw = Array.Empty<long>();
    private long[] _rawModBytes = Array.Empty<long>();
    private long[] _rawModCalls = Array.Empty<long>();
    private long[] _rawModUiCalls = Array.Empty<long>();
    private double[] _tickModMs = Array.Empty<double>();
    private double[] _tickModAllocKb = Array.Empty<double>();
    private long[] _rawHookTicks = new long[512];
    private long[] _rawHookCalls = new long[512];
    private readonly long[] _rawLoaderSlotCalls = new long[512];
    private int _allocSampleStride = 1;
    private long[] _rawNestedCalls = Array.Empty<long>();
    private long[] _rawNestedTicks = Array.Empty<long>();

    // Per-mod running aggregates.
    private double[] _modEmaMs = Array.Empty<double>();
    private double[] _modTotalUpdateMs = Array.Empty<double>();
    private double[] _modTotalDrawMs = Array.Empty<double>();
    private double[] _modTotalAllocBytes = Array.Empty<double>();
    private double[] _modIdleMsSum = Array.Empty<double>();
    private long[] _modIdleTicks = Array.Empty<long>();
    private double[] _modBossMsSum = Array.Empty<double>();
    private long[] _modBossTicks = Array.Empty<long>();

    // Per-hook running aggregates (grown lazily to match active HookTable count).
    private double[] _hookTotalMs = new double[512];
    private long[] _hookTotalCalls = new long[512];

    // Cumulative nested ModA -> ModB edges.
    private int _matrixDim;
    private long[] _totalNestedCalls = Array.Empty<long>();
    private long[] _totalNestedTicks = Array.Empty<long>();

    // Cadence & frame timing.
    private long _sessionStartTs;
    private long _prevEndTs = -1;
    private long _tickStartTs = -1;
    private long _prevDrawTs = -1;
    private bool _hasDrawSample;
    private double _drawPeriodEmaMs = 16.667;
    private double _baselineFrameMs = 16.667;
    private double _activeElapsedMs;
    private int _consecutiveSlowTicks;
    private bool _focusHeldAcrossGap = true;
    private bool _observedUnfocused;
    private bool _observedGamePaused;

    public bool TickOpen => _tickStartTs >= 0;
    public long TotalTicks { get; private set; }
    public double SessionElapsedSeconds => _sessionStartTs > 0
        ? (Stopwatch.GetTimestamp() - _sessionStartTs) / (double)Stopwatch.Frequency
        : 0.0;
    /// <summary>Active gameplay seconds excluding alt-tab/pause gaps.</summary>
    public double ActivePlaySeconds => _activeElapsedMs / 1000.0;
    public double SecondsSinceLastTick => _prevEndTs >= 0
        ? (Stopwatch.GetTimestamp() - _prevEndTs) / (double)Stopwatch.Frequency
        : 0.0;
    public double SessionAvgFrameMs => TotalTicks > 0 ? _activeElapsedMs / TotalTicks : 16.67;
    public double RenderFps => _hasDrawSample && _drawPeriodEmaMs > 0.1 ? Math.Min(1000.0, 1000.0 / _drawPeriodEmaMs) : 0.0;
    public ReadOnlySpan<double> LastTickModMs => _tickModMs;
    public ReadOnlySpan<long> LastTickHookCalls => _rawHookCalls.AsSpan(0, Math.Min(_rawHookCalls.Length, HookTable.ActiveHookCount));
    public ReadOnlySpan<long> LastTickLoaderSlotCalls => _rawLoaderSlotCalls.AsSpan(0, Math.Min(_rawLoaderSlotCalls.Length, HookTable.LoaderSlotCount));
    public double BaselineFrameMs => _baselineFrameMs;
    public int ConsecutiveSlowTicks => _consecutiveSlowTicks;
    /// <summary>
    /// True only when Terraria's game loop is actually paused (Esc/menu pause, OR unfocused with no
    /// simulation ticks arriving for >1s). Unfocused Multiplayer/Host &amp; Play still ticks at 60 Hz and stays Live.
    /// </summary>
    public bool IsPausedUnfocused => _observedGamePaused || (_observedUnfocused && SecondsSinceLastTick > 1.0);
    public SpikeDetector Spikes => _spikes;
    public StallDetector Stalls => _stalls;
    public UsageTracker Usage => _usage;
    public RingBuffer<TickFrame> Frames => _frames;
    public string[] ModNames => _modNames;
    public int SelfModId => _selfModId;

    public void SetAllocSampleStride(int stride) => _allocSampleStride = Math.Max(1, stride);

    public void Reset(string[] modNames, int selfModId)
    {
        _modNames = modNames;
        _selfModId = selfModId;
        int n = modNames.Length;

        _frames.Clear();
        _spikes.Reset(n);
        _stalls.Reset(n);
        _usage.Reset(n);

        _rawModUpdate = new long[n];
        _rawModDraw = new long[n];
        _rawModBytes = new long[n];
        _rawModCalls = new long[n];
        _rawModUiCalls = new long[n];
        _tickModMs = new double[n];
        _tickModAllocKb = new double[n];

        _modEmaMs = new double[n];
        _modTotalUpdateMs = new double[n];
        _modTotalDrawMs = new double[n];
        _modTotalAllocBytes = new double[n];
        _modIdleMsSum = new double[n];
        _modIdleTicks = new long[n];
        _modBossMsSum = new double[n];
        _modBossTicks = new long[n];

        _rawHookTicks = new long[512];
        _rawHookCalls = new long[512];
        _hookTotalMs = new double[512];
        _hookTotalCalls = new long[512];

        _matrixDim = Math.Min(n, 256);
        _rawNestedCalls = new long[_matrixDim * _matrixDim];
        _rawNestedTicks = new long[_matrixDim * _matrixDim];
        _totalNestedCalls = new long[_matrixDim * _matrixDim];
        _totalNestedTicks = new long[_matrixDim * _matrixDim];

        _sessionStartTs = Stopwatch.GetTimestamp();
        _prevEndTs = -1;
        _tickStartTs = -1;
        _prevDrawTs = -1;
        _hasDrawSample = false;
        _drawPeriodEmaMs = 16.667;
        _baselineFrameMs = 16.667;
        _activeElapsedMs = 0;
        _consecutiveSlowTicks = 0;
        _focusHeldAcrossGap = true;
        _observedUnfocused = false;
        _observedGamePaused = false;
        TotalTicks = 0;
    }

    public void OnDrawFrame()
    {
        long now = Stopwatch.GetTimestamp();
        if (_prevDrawTs >= 0)
        {
            double dtMs = (now - _prevDrawTs) * Time.TicksToMs;
            if (dtMs > 0.5 && dtMs < StallDetector.SuspendCeilingMs)
            {
                _drawPeriodEmaMs = _hasDrawSample ? _drawPeriodEmaMs * 0.9 + dtMs * 0.1 : dtMs;
                _hasDrawSample = true;
            }
        }
        _prevDrawTs = now;
    }

    public void ObserveWindowState(bool hasFocus, bool isPausedOrMenu)
    {
        _observedUnfocused = !hasFocus;
        _observedGamePaused = isPausedOrMenu;
        if (!hasFocus || isPausedOrMenu)
            _focusHeldAcrossGap = false;
    }

    public void BeginTick(bool hasFocus, bool isPausedOrMenu = false)
    {
        long now = Stopwatch.GetTimestamp();
        _observedUnfocused = !hasFocus;
        _observedGamePaused = isPausedOrMenu;
        if (!hasFocus || isPausedOrMenu)
            _focusHeldAcrossGap = false;
        // When resuming after a long pause / alt-tab / game-menu gap (>250ms since previous EndTick),
        // discard draw/audio probes accumulated while Update wasn't ticking so they never spike tick N+1.
        if (_prevEndTs >= 0 && (now - _prevEndTs) * Time.TicksToMs > 250.0)
            PerModAttribution.Clear();
        _tickStartTs = now;
    }

    public TickFrame EndTick(
        long gameUpdateCount,
        string contextLabel,
        bool bossActive,
        out double harvestUs,
        out long probeCalls)
    {
        long harvestStart = Stopwatch.GetTimestamp();
        long now = harvestStart;
        double updateWindowMs = _tickStartTs >= 0 ? (now - _tickStartTs) * Time.TicksToMs : 0.0;
        // Measure the exact completed interval (prevEnd -> now) matching the harvested attribution counters.
        double realFrameMs = _prevEndTs >= 0 ? (now - _prevEndTs) * Time.TicksToMs : updateWindowMs;

        _prevEndTs = now;
        _tickStartTs = -1;

        int activeHooks = HookTable.ActiveHookCount;
        EnsureHookBuffers(activeHooks);

        PerModAttribution.HarvestAndClear(
            _rawModUpdate, _rawModDraw, _rawModBytes, _rawModCalls, _rawModUiCalls,
            _rawHookTicks, _rawHookCalls, activeHooks, out probeCalls);
        PerModAttribution.HarvestLoaderSlotCalls(_rawLoaderSlotCalls);

        if (_matrixDim > 0)
            PerModAttribution.HarvestNestedMatrix(_rawNestedCalls, _rawNestedTicks);

        // Compute per-tick mod attribution into scratch buffers first, then evaluate whether this
        // interval was a real gameplay frame or an alt-tab / pause / OS suspend gap.
        double attributedModMs = 0.0;
        double drawModMs = 0.0;
        long totalAllocBytes = 0;

        for (int i = 0; i < _modNames.Length; i++)
        {
            double upMs = _rawModUpdate[i] * Time.TicksToMs;
            double drMs = _rawModDraw[i] * Time.TicksToMs;
            double totMs = upMs + drMs;
            long bytes = _rawModBytes[i] * _allocSampleStride;
            _rawModBytes[i] = bytes;

            _tickModMs[i] = totMs;
            _tickModAllocKb[i] = bytes / 1024.0;
            if (i != _selfModId)
            {
                attributedModMs += totMs;
                drawModMs += drMs;
                totalAllocBytes += bytes;
            }
        }

        int secondOffset = (int)Math.Max(0, ActivePlaySeconds);
        bool focusHeld = _focusHeldAcrossGap && !_observedUnfocused && !_observedGamePaused;
        StallCause stallCause = _stalls.EvaluateGap(
            gameUpdateCount, secondOffset, realFrameMs, _baselineFrameMs,
            focusHeld, contextLabel, _tickModMs, _modNames, _selfModId,
            out int g0, out int g1, out int g2);
        // Reset latch for next interval based on current window state.
        _focusHeldAcrossGap = !_observedUnfocused && !_observedGamePaused;

        // Discard ONLY genuinely suspended intervals (long unfocused/paused gaps classified as ProcessSuspended,
        // or explicit simulation pause/menu) — never discard smooth 60 Hz ticks during unfocused Multiplayer/Host & Play.
        bool isSuspended = stallCause == StallCause.ProcessSuspended || _observedGamePaused;
        if (isSuspended)
        {
            harvestUs = (Stopwatch.GetTimestamp() - harvestStart) * Time.TicksToUs;
            return new TickFrame(
                TickIndex: gameUpdateCount,
                RealFrameMs: 0.0,
                UpdateMs: 0.0,
                DrawMs: 0.0,
                AttributedModMs: 0.0,
                UnattributedMs: 0.0,
                AllocBytes: 0,
                Gen0Delta: g0,
                Gen1Delta: g1,
                Gen2Delta: g2,
                IsSpike: false,
                IsStall: false,
                IsPausedOrSuspended: true);
        }

        if (_matrixDim > 0)
        {
            for (int i = 0; i < _rawNestedCalls.Length; i++)
            {
                _totalNestedCalls[i] += _rawNestedCalls[i];
                _totalNestedTicks[i] += _rawNestedTicks[i];
            }
        }

        for (int i = 0; i < _modNames.Length; i++)
        {
            double upMs = _rawModUpdate[i] * Time.TicksToMs;
            double drMs = _rawModDraw[i] * Time.TicksToMs;
            double totMs = _tickModMs[i];
            long bytes = _rawModBytes[i];

            _modTotalUpdateMs[i] += upMs;
            _modTotalDrawMs[i] += drMs;
            _modTotalAllocBytes[i] += bytes;
            _modEmaMs[i] = TotalTicks == 0 ? totMs : _modEmaMs[i] * 0.95 + totMs * 0.05;

            if (bossActive) { _modBossMsSum[i] += totMs; _modBossTicks[i]++; }
            else { _modIdleMsSum[i] += totMs; _modIdleTicks[i]++; }

            if (_rawModUiCalls[i] > 0)
                _usage.RecordUiTick(i);
        }

        _activeElapsedMs += realFrameMs;

        for (int h = 0; h < activeHooks; h++)
        {
            if (_rawHookCalls[h] > 0)
            {
                _hookTotalMs[h] += _rawHookTicks[h] * Time.TicksToMs;
                _hookTotalCalls[h] += _rawHookCalls[h];
            }
        }

        _stalls.RecordTickAllocations(_rawModBytes);

        // Update slow-motion streak (<90% of 60 FPS -> realFrameMs > 18.52 ms).
        if (realFrameMs > 18.52) _consecutiveSlowTicks++;
        else _consecutiveSlowTicks = 0;

        if (realFrameMs > 0.5 && realFrameMs < 200.0)
            _baselineFrameMs = TotalTicks == 0 ? realFrameMs : _baselineFrameMs * 0.98 + realFrameMs * 0.02;

        bool isSpike = _spikes.OnTick(
            gameUpdateCount, secondOffset, realFrameMs, _baselineFrameMs, contextLabel,
            _tickModMs, _modEmaMs, _tickModAllocKb, _modNames, _selfModId);

        double unattributedMs = Math.Max(0.0, realFrameMs - attributedModMs);
        var frame = new TickFrame(
            TickIndex: gameUpdateCount,
            RealFrameMs: realFrameMs,
            UpdateMs: updateWindowMs,
            DrawMs: drawModMs,
            AttributedModMs: attributedModMs,
            UnattributedMs: unattributedMs,
            AllocBytes: totalAllocBytes,
            Gen0Delta: g0,
            Gen1Delta: g1,
            Gen2Delta: g2,
            IsSpike: isSpike,
            IsStall: stallCause != StallCause.None,
            IsPausedOrSuspended: false);

        _frames.Push(frame);
        TotalTicks++;

        harvestUs = (Stopwatch.GetTimestamp() - harvestStart) * Time.TicksToUs;
        return frame;
    }

    /// <summary>Synthetic tick entry point for deterministic off-game scenario tests.</summary>
    public TickFrame RecordSyntheticTick(
        long tickIndex,
        int secondOffset,
        double realFrameMs,
        double cpuDeltaMs,
        double gcDeltaMs,
        int gen2Delta,
        bool focusHeld,
        bool bossActive,
        string contextLabel,
        ReadOnlySpan<double> perModUpdateMs,
        ReadOnlySpan<double> perModDrawMs,
        ReadOnlySpan<long> perModAllocBytes)
    {
        // Compute per-mod scratch values BEFORE stall evaluation; accumulate totals only for non-suspended ticks.
        double attributed = 0, drawSum = 0;
        long bytesSum = 0;
        for (int i = 0; i < _modNames.Length; i++)
        {
            double u = i < perModUpdateMs.Length ? perModUpdateMs[i] : 0;
            double d = i < perModDrawMs.Length ? perModDrawMs[i] : 0;
            long b = i < perModAllocBytes.Length ? perModAllocBytes[i] : 0;
            double tot = u + d;
            _tickModMs[i] = tot;
            _tickModAllocKb[i] = b / 1024.0;
            if (i != _selfModId) { attributed += tot; drawSum += d; bytesSum += b; }
        }

        StallCause cause = _stalls.EvaluateGapWithMetrics(
            tickIndex, secondOffset, realFrameMs, _baselineFrameMs, cpuDeltaMs, gcDeltaMs,
            gen2Delta, focusHeld, contextLabel, _tickModMs, _modNames, _selfModId);

        // Discard ONLY ProcessSuspended gaps (never smooth <100ms unfocused Multiplayer ticks).
        bool isSuspended = cause == StallCause.ProcessSuspended;
        if (isSuspended)
        {
            return new TickFrame(
                tickIndex, 0, 0, 0, 0, 0, 0, 0, 0, gen2Delta,
                IsSpike: false, IsStall: false, IsPausedOrSuspended: true);
        }

        for (int i = 0; i < _modNames.Length; i++)
        {
            double u = i < perModUpdateMs.Length ? perModUpdateMs[i] : 0;
            double d = i < perModDrawMs.Length ? perModDrawMs[i] : 0;
            long b = i < perModAllocBytes.Length ? perModAllocBytes[i] : 0;
            double tot = u + d;
            _modTotalUpdateMs[i] += u;
            _modTotalDrawMs[i] += d;
            _modTotalAllocBytes[i] += b;
            _modEmaMs[i] = TotalTicks == 0 ? tot : _modEmaMs[i] * 0.95 + tot * 0.05;
            if (bossActive) { _modBossMsSum[i] += tot; _modBossTicks[i]++; }
            else { _modIdleMsSum[i] += tot; _modIdleTicks[i]++; }
        }

        double effectiveFrameMs = realFrameMs;
        _activeElapsedMs += effectiveFrameMs;

        _stalls.RecordTickAllocations(perModAllocBytes);
        if (effectiveFrameMs > 18.52) _consecutiveSlowTicks++;
        else _consecutiveSlowTicks = 0;
        if (effectiveFrameMs > 0.5 && effectiveFrameMs < 200.0)
            _baselineFrameMs = TotalTicks == 0 ? effectiveFrameMs : _baselineFrameMs * 0.98 + effectiveFrameMs * 0.02;

        bool isSpike = _spikes.OnTick(
            tickIndex, secondOffset, effectiveFrameMs, _baselineFrameMs, contextLabel,
            _tickModMs, _modEmaMs, _tickModAllocKb, _modNames, _selfModId);

        var frame = new TickFrame(
            tickIndex, effectiveFrameMs, Math.Max(0, effectiveFrameMs - drawSum), drawSum,
            attributed, Math.Max(0, effectiveFrameMs - attributed), bytesSum,
            0, 0, gen2Delta, isSpike, cause != StallCause.None, false);
        _frames.Push(frame);
        TotalTicks++;
        return frame;
    }

    public double GetModAvgUpdateMs(int modId) => TotalTicks > 0 && (uint)modId < (uint)_modTotalUpdateMs.Length ? _modTotalUpdateMs[modId] / TotalTicks : 0;
    public double GetModAvgDrawMs(int modId) => TotalTicks > 0 && (uint)modId < (uint)_modTotalDrawMs.Length ? _modTotalDrawMs[modId] / TotalTicks : 0;
    public double GetModAvgTotalMs(int modId) => GetModAvgUpdateMs(modId) + GetModAvgDrawMs(modId);
    public double GetModEmaMs(int modId) => (uint)modId < (uint)_modEmaMs.Length ? _modEmaMs[modId] : 0;
    public double GetModAllocKbPerSec(int modId)
    {
        if (TotalTicks <= 0 || (uint)modId >= (uint)_modTotalAllocBytes.Length) return 0;
        double seconds = Math.Max(0.5, _activeElapsedMs / 1000.0);
        return (_modTotalAllocBytes[modId] / 1024.0) / seconds;
    }
    public double GetModIdleAvgMs(int modId) => (uint)modId < (uint)_modIdleTicks.Length && _modIdleTicks[modId] > 0 ? _modIdleMsSum[modId] / _modIdleTicks[modId] : 0;
    public double GetModBossAvgMs(int modId) => (uint)modId < (uint)_modBossTicks.Length && _modBossTicks[modId] > 0 ? _modBossMsSum[modId] / _modBossTicks[modId] : 0;

    public (string Name, double AvgMs, long Calls)[] GetTopHooksForMod(int modId, int limit = 5)
    {
        HookMetadata[] hooks = HookTable.SnapshotHooks();
        var list = new List<(string Name, double AvgMs, long Calls)>();
        long ticks = Math.Max(1, TotalTicks);
        int len = Math.Min(hooks.Length, _hookTotalMs.Length);
        for (int i = 0; i < len; i++)
        {
            if (hooks[i].ModId != modId || _hookTotalCalls[i] <= 0) continue;
            list.Add((hooks[i].DisplayName, Math.Round(_hookTotalMs[i] / ticks, 3), _hookTotalCalls[i]));
        }
        list.Sort((a, b) => b.AvgMs.CompareTo(a.AvgMs));
        if (list.Count > limit) list.RemoveRange(limit, list.Count - limit);
        return list.ToArray();
    }

    public NestedCallEdge[] SnapshotNestedEdges(long minCalls = 10)
    {
        var list = new List<NestedCallEdge>();
        int dim = _matrixDim;
        for (int a = 0; a < dim; a++)
        {
            if (a == _selfModId) continue;
            for (int b = 0; b < dim; b++)
            {
                if (b == a || b == _selfModId) continue;
                int idx = a * dim + b;
                long calls = _totalNestedCalls[idx];
                if (calls < minCalls) continue;
                list.Add(new NestedCallEdge(a, b, calls, Math.Round(_totalNestedTicks[idx] * Time.TicksToMs, 2)));
            }
        }
        list.Sort((x, y) => y.TotalMs.CompareTo(x.TotalMs));
        return list.ToArray();
    }

    public (double MedianFps, double P1Fps, double AvgFrameMs, double P95FrameMs) ComputeWindowFrameStats()
    {
        int count = _frames.Count;
        if (count == 0) return (60.0, 60.0, 16.67, 16.67);

        var ms = new double[count];
        int active = 0;
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            TickFrame fr = _frames[i];
            if (fr.IsPausedOrSuspended) continue;
            double f = Math.Max(0.5, fr.RealFrameMs);
            ms[active++] = f;
            sum += f;
        }
        if (active == 0) return (60.0, 60.0, 16.67, 16.67);

        Array.Sort(ms, 0, active);
        double medianMs = ms[active / 2];
        double p95Ms = ms[(int)Math.Min(active - 1, active * 0.95)];
        double p99Ms = ms[(int)Math.Min(active - 1, active * 0.99)];

        double medianFps = Math.Min(60.0, 1000.0 / Math.Max(0.5, medianMs));
        double p1Fps = Math.Min(60.0, 1000.0 / Math.Max(0.5, p99Ms));
        return (Math.Round(medianFps, 1), Math.Round(p1Fps, 1), Math.Round(sum / active, 2), Math.Round(p95Ms, 2));
    }

    private void EnsureHookBuffers(int required)
    {
        if (required <= _rawHookTicks.Length) return;
        int next = _rawHookTicks.Length;
        while (next < required) next *= 2;
        Array.Resize(ref _rawHookTicks, next);
        Array.Resize(ref _rawHookCalls, next);
        Array.Resize(ref _hookTotalMs, next);
        Array.Resize(ref _hookTotalCalls, next);
    }
}
