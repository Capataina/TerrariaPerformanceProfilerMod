using System;
using System.Collections.Generic;

namespace PerformanceProfiler.Profiling;

public sealed record AutoPausedHookInfo(
    string HookName,
    string Kind,
    long PeakCallsPerTick,
    double EstimatedSavedMs,
    string Reason);

/// <summary>
/// Generic runtime observer-overhead governor across BOTH Door 1 (*Loader doorways) and
/// Door 2 (On.* / Mod.Call detours). Zero hardcoded game method names: inspects live
/// per-tick call rates and measured ns/probe, physically unapplying runaway ILHooks
/// via Undo() so residual cost drops to 0 ns while logging every shed hook openly.
/// </summary>
public sealed class OverheadGovernor
{
    public const long FixedHookSustainedLimit = 350;
    public const long FixedHookBurstLimit = 1500;
    public const long LoaderSlotSustainedLimit = 1200;
    public const long LoaderSlotBurstLimit = 4000;
    public const int SustainedTicksToTrip = 3;
    public const double TotalOverheadBudgetMs = 0.50;
    public const int BudgetTicksToShed = 5;
    public const long MinCallsForBudgetShed = 100;

    private sealed class TrackedHook
    {
        public required int Id;
        public required string Label;
        public required string Kind; // "On.*" | "Mod.Call" | "*Loader"
        public required bool IsLoaderSlot;
        public required Action UndoAction;
        public int ConsecutiveHotTicks;
        public long PeakCalls;
        public bool Paused;
    }

    private readonly object _sync = new();
    private readonly List<TrackedHook> _fixedHooks = new();
    private readonly List<TrackedHook> _loaderHooks = new();
    private readonly List<AutoPausedHookInfo> _paused = new();
    private int _consecutiveOverBudgetTicks;

    public void Reset()
    {
        lock (_sync)
        {
            _fixedHooks.Clear();
            _loaderHooks.Clear();
            _paused.Clear();
            _consecutiveOverBudgetTicks = 0;
        }
    }

    public void RegisterFixedHook(int hookId, string label, string kind, Action undoAction)
    {
        lock (_sync)
        {
            _fixedHooks.Add(new TrackedHook
            {
                Id = hookId,
                Label = label,
                Kind = kind,
                IsLoaderSlot = false,
                UndoAction = undoAction
            });
        }
    }

    public void RegisterLoaderSlotHook(int slotId, string label, Action undoAction)
    {
        lock (_sync)
        {
            _loaderHooks.Add(new TrackedHook
            {
                Id = slotId,
                Label = label,
                Kind = "*Loader",
                IsLoaderSlot = true,
                UndoAction = undoAction
            });
        }
    }

    /// <summary>
    /// Evaluates one tick's harvested call counts and physically unhooks any runaway
    /// frequency offenders or top call-rate hooks when total observer cost exceeds budget.
    /// Returns the number of hooks newly auto-paused on this tick.
    /// </summary>
    public int EvaluateTick(
        ReadOnlySpan<long> hookCalls,
        ReadOnlySpan<long> loaderSlotCalls,
        long totalProbeCalls,
        double measuredNsPerProbe,
        double frameScale = 1.0)
    {
        double scale = Math.Max(1.0, frameScale);
        List<TrackedHook>? toUndo = null;

        lock (_sync)
        {
            // 1. Per-hook frequency circuit breaker (Door 2: On.* / Mod.Call).
            for (int i = 0; i < _fixedHooks.Count; i++)
            {
                TrackedHook h = _fixedHooks[i];
                if (h.Paused || (uint)h.Id >= (uint)hookCalls.Length) continue;
                long rawCalls = hookCalls[h.Id];
                long calls = (long)(rawCalls / scale);
                if (calls > h.PeakCalls) h.PeakCalls = calls;

                if (calls >= FixedHookBurstLimit)
                {
                    MarkPausedLocked(h, calls, measuredNsPerProbe, $"Burst {calls:N0} calls/tick (limit {FixedHookBurstLimit:N0})");
                    (toUndo ??= new List<TrackedHook>()).Add(h);
                }
                else if (calls >= FixedHookSustainedLimit)
                {
                    h.ConsecutiveHotTicks++;
                    if (h.ConsecutiveHotTicks >= SustainedTicksToTrip)
                    {
                        MarkPausedLocked(h, calls, measuredNsPerProbe, $"Sustained {calls:N0} calls/tick for {SustainedTicksToTrip} ticks");
                        (toUndo ??= new List<TrackedHook>()).Add(h);
                    }
                }
                else
                {
                    h.ConsecutiveHotTicks = 0;
                }
            }

            // 2. Per-doorway frequency circuit breaker (Door 1: *Loader slots).
            for (int i = 0; i < _loaderHooks.Count; i++)
            {
                TrackedHook h = _loaderHooks[i];
                if (h.Paused || (uint)h.Id >= (uint)loaderSlotCalls.Length) continue;
                long rawCalls = loaderSlotCalls[h.Id];
                long calls = (long)(rawCalls / scale);
                if (calls > h.PeakCalls) h.PeakCalls = calls;

                if (calls >= LoaderSlotBurstLimit)
                {
                    MarkPausedLocked(h, calls, measuredNsPerProbe, $"Burst {calls:N0} calls/tick (limit {LoaderSlotBurstLimit:N0})");
                    (toUndo ??= new List<TrackedHook>()).Add(h);
                }
                else if (calls >= LoaderSlotSustainedLimit)
                {
                    h.ConsecutiveHotTicks++;
                    if (h.ConsecutiveHotTicks >= SustainedTicksToTrip)
                    {
                        MarkPausedLocked(h, calls, measuredNsPerProbe, $"Sustained {calls:N0} calls/tick for {SustainedTicksToTrip} ticks");
                        (toUndo ??= new List<TrackedHook>()).Add(h);
                    }
                }
                else
                {
                    h.ConsecutiveHotTicks = 0;
                }
            }

            // 3. Total observer-budget governor: if combined probe cost still exceeds 0.50 ms/tick,
            // shed the single highest-call-rate active hook until we are safely under budget.
            double estOverheadMs = ((totalProbeCalls / scale) * Math.Max(1.0, measuredNsPerProbe)) / 1_000_000.0;
            if (estOverheadMs > TotalOverheadBudgetMs)
            {
                _consecutiveOverBudgetTicks++;
                if (_consecutiveOverBudgetTicks >= BudgetTicksToShed)
                {
                    _consecutiveOverBudgetTicks = 0;
                    TrackedHook? worst = null;
                    long worstCalls = MinCallsForBudgetShed - 1;

                    for (int i = 0; i < _fixedHooks.Count; i++)
                    {
                        TrackedHook h = _fixedHooks[i];
                        if (h.Paused || (uint)h.Id >= (uint)hookCalls.Length) continue;
                        if (hookCalls[h.Id] > worstCalls) { worstCalls = hookCalls[h.Id]; worst = h; }
                    }
                    for (int i = 0; i < _loaderHooks.Count; i++)
                    {
                        TrackedHook h = _loaderHooks[i];
                        if (h.Paused || (uint)h.Id >= (uint)loaderSlotCalls.Length) continue;
                        if (loaderSlotCalls[h.Id] > worstCalls) { worstCalls = loaderSlotCalls[h.Id]; worst = h; }
                    }

                    if (worst is not null)
                    {
                        MarkPausedLocked(
                            worst,
                            worstCalls,
                            measuredNsPerProbe,
                            $"Total probe overhead {estOverheadMs:0.00} ms/t exceeded {TotalOverheadBudgetMs:0.00} ms budget");
                        (toUndo ??= new List<TrackedHook>()).Add(worst);
                    }
                }
            }
            else
            {
                _consecutiveOverBudgetTicks = 0;
            }
        }

        if (toUndo is null)
            return 0;

        // Execute ILHook.Undo() outside lock so MonoMod detour teardown never contends on _sync.
        for (int i = 0; i < toUndo.Count; i++)
        {
            try { toUndo[i].UndoAction(); } catch { }
        }
        return toUndo.Count;
    }

    private void MarkPausedLocked(TrackedHook h, long calls, double nsPerProbe, string reason)
    {
        h.Paused = true;
        double savedMs = Math.Round((calls * Math.Max(1.0, nsPerProbe)) / 1_000_000.0, 2);
        _paused.Add(new AutoPausedHookInfo(h.Label, h.Kind, Math.Max(h.PeakCalls, calls), savedMs, reason));
    }

    public AutoPausedHookInfo[] SnapshotPaused()
    {
        lock (_sync)
            return _paused.Count == 0 ? Array.Empty<AutoPausedHookInfo>() : _paused.ToArray();
    }
}
