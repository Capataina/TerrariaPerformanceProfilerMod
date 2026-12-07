using System;
using System.Collections.Generic;
using System.Linq;
using PerformanceProfiler.Storage;

namespace PerformanceProfiler.Insights;

/// <summary>
/// 9 focused, high-signal actionable intelligence detectors with warming (S20) and QoL (S11) guards.
/// Pure C#: takes live SessionDocument + historical SessionDocuments and emits grouped findings
/// with plain-English headlines and structured statistical evidence.
/// </summary>
public static class InsightsEngine
{
    public const int WarmingSeconds = 60;
    public const int LiveUnusedWarmingSeconds = 300; // 5 min before preliminary live unused verdict

    public static List<InsightDto> Evaluate(
        SessionDocument current,
        IReadOnlyList<SessionDocument> history,
        int consecutiveSlowTicks)
    {
        var findings = new List<InsightDto>();

        // Warming guard (S20): hold off insights during the first 60s so minute-1 calibration never screams false verdicts.
        if (current.DurationSeconds < WarmingSeconds)
            return findings;

        EvaluateUnusedHeavyMods(current, history, findings);
        EvaluateModInteractions(current, findings);
        EvaluateModlistRegression(current, history, findings);
        EvaluatePeakSpikeCulprit(current, findings);
        EvaluateGcPauseCulprit(current, findings);
        EvaluateAllocationBurst(current, findings);
        EvaluateHeapLeak(current, findings);
        EvaluateSustainedSlowness(current, consecutiveSlowTicks, findings);
        EvaluateDrawBoundMod(current, findings);

        // Sort: red -> orange -> amber -> info, then high -> medium -> low.
        findings.Sort((a, b) =>
        {
            int s = SeverityRank(a.Severity).CompareTo(SeverityRank(b.Severity));
            if (s != 0) return s;
            return ConfidenceRank(a.Confidence).CompareTo(ConfidenceRank(b.Confidence));
        });

        return findings;
    }

    // 1. Unused Heavy Mod (flagship feature + QoL/Utility S11 guard)
    private static void EvaluateUnusedHeavyMods(
        SessionDocument current,
        IReadOnlyList<SessionDocument> history,
        List<InsightDto> findings)
    {
        double totalModMs = Math.Max(0.1, current.Mods.Where(m => !m.IsSelf).Sum(m => m.AvgMs));

        foreach (ModSessionDto mod in current.Mods)
        {
            if (mod.IsSelf) continue;
            string modLabel = LabelOf(mod);

            // QoL / Utility Guard (S11): Utility mods (0 registered items/NPCs/biomes) are NEVER flagged "Unused".
            if (string.Equals(mod.Archetype, "Utility", StringComparison.OrdinalIgnoreCase))
            {
                if (mod.AvgMs >= 1.5 && mod.SharePct >= 15.0)
                {
                    string depHint = FormatRequiredByHint(mod, current);
                    string depAction = mod.RequiredBy.Count > 0
                        ? $" (required by {FormatRequiredByList(mod, current)} — disable those together if you remove it)"
                        : "";
                    string action = mod.DrawMs > mod.UpdateMs
                        ? $"Open {modLabel}'s Mod Config and turn down visual effects, blur, or HUD overlays{depAction}."
                        : $"Open {modLabel}'s Mod Config and check for background scan or auto-feature toggles{depAction}.";
                    findings.Add(new InsightDto(
                        Id: $"heavy-utility-{mod.Name}",
                        Category: "UnusedOverhead",
                        Severity: "amber",
                        Confidence: "medium",
                        ModName: mod.Name,
                        Headline: $"{modLabel}{depHint} is taking {mod.SharePct:0}% of your mod load ({mod.AvgMs:0.0} ms)",
                        Summary: $"Helper/library mod using {mod.UpdateMs:0.0} ms on gameplay and {mod.DrawMs:0.0} ms on graphics every frame.",
                        Evidence: $"Archetype=Utility (protected from Unused flag); avg={mod.AvgMs:0.00} ms/t, alloc={mod.AllocKbPerSec:0} KB/s.",
                        Action: action));
                }
                continue;
            }

            // Content mod: aggregate real gameplay engagement (excluding passive HUD UiTicks) across current + prior sessions.
            long lifetimeInteractions = mod.Usage.ContentInteractions;
            int runsSeen = 1;
            int totalSeconds = current.DurationSeconds;
            double weightedMsSum = mod.AvgMs * current.DurationSeconds;

            foreach (SessionDocument past in history)
            {
                if (past.SessionId == current.SessionId || past.DurationSeconds < 60) continue;
                ModSessionDto? pm = past.Mods.FirstOrDefault(x => x.Name == mod.Name);
                if (pm is null) continue;
                lifetimeInteractions += pm.Usage.ContentInteractions;
                runsSeen++;
                totalSeconds += past.DurationSeconds;
                weightedMsSum += pm.AvgMs * past.DurationSeconds;
            }

            double lifetimeAvgMs = weightedMsSum / Math.Max(1, totalSeconds);
            bool isExpensive = lifetimeAvgMs >= 0.35 || (mod.AvgMs / totalModMs) >= 0.08;
            if (!isExpensive || lifetimeInteractions > 0)
                continue;

            bool multiRunConfirmed = runsSeen >= 2 && totalSeconds >= 600;
            bool livePreliminary = runsSeen == 1 && current.DurationSeconds >= LiveUnusedWarmingSeconds && mod.AvgMs >= 0.5;
            if (!multiRunConfirmed && !livePreliminary)
                continue;

            double estFpsGain = EstimateFpsGain(current.Summary.AvgFrameMs, lifetimeAvgMs);
            string hoursText = totalSeconds >= 3600 ? $"{totalSeconds / 3600.0:0.0}h" : $"{totalSeconds / 60}m";
            string gainText = estFpsGain >= 0.5 ? $" (+{estFpsGain:0.0} FPS)" : "";

            findings.Add(new InsightDto(
                Id: $"unused-{mod.Name}",
                Category: "UnusedOverhead",
                Severity: multiRunConfirmed && lifetimeAvgMs >= 0.8 ? "red" : "orange",
                Confidence: multiRunConfirmed ? "high" : "medium",
                ModName: mod.Name,
                Headline: $"Disable {modLabel} to save {lifetimeAvgMs:0.0} ms/frame{gainText}",
                Summary: $"You haven't used any of its items, bosses, or biomes across {runsSeen} {(runsSeen == 1 ? "run" : "runs")} ({hoursText}), yet it still runs in the background.",
                Evidence: $"Archetype=Content ({mod.RosterTotal} registered entries); 0 items/NPCs/biomes/bosses touched across {runsSeen} runs ({totalSeconds}s); avg={lifetimeAvgMs:0.00} ms/t.",
                Action: $"Turn off {modLabel} in tModLoader → Workshop → Manage Mods if you aren't using its content."));
        }
    }

    // 2. Mod x Mod Interactions
    private static void EvaluateModInteractions(SessionDocument current, List<InsightDto> findings)
    {
        foreach (InteractionDto inter in current.Interactions.Take(3))
        {
            string labelA = LabelByName(inter.ModA, current);
            string labelB = LabelByName(inter.ModB, current);
            string sev = inter.Kind == "co-spike" && inter.Count >= 5 ? "orange" : "amber";
            string headline = inter.Kind switch
            {
                "co-spike" => $"{labelA} + {labelB} co-spiked on {inter.Count} lag events",
                "nested-call" => $"{labelA} → {labelB} heavy cross-mod calls ({inter.Strength:0.00} ms/t)",
                _ => $"{labelA} runs {inter.Strength:0.0}× heavier alongside {labelB}"
            };

            findings.Add(new InsightDto(
                Id: $"interact-{inter.Kind}-{inter.ModA}-{inter.ModB}",
                Category: "Interactions",
                Severity: sev,
                Confidence: inter.Count >= 5 ? "high" : "medium",
                ModName: inter.ModA,
                Headline: headline,
                Summary: inter.Detail,
                Evidence: $"Kind={inter.Kind}; pair=({inter.ModA}, {inter.ModB}); strength={inter.Strength:0.00}; samples={inter.Count}.",
                Action: $"Check {labelA} and {labelB}'s configs for overlapping features, or test disabling one to see if the spikes stop."));
        }
    }

    // 3. Modlist Regression (A/B diff against previous substantial session)
    private static void EvaluateModlistRegression(
        SessionDocument current,
        IReadOnlyList<SessionDocument> history,
        List<InsightDto> findings)
    {
        SessionDocument? prev = history
            .Where(h => h.SessionId != current.SessionId && h.DurationSeconds >= 60)
            .OrderByDescending(h => h.StartedUtc)
            .FirstOrDefault();

        if (prev is null) return;
        if (string.Equals(prev.ModlistVersionHash, current.ModlistVersionHash, StringComparison.Ordinal))
            return;

        ModlistDiffDto diff = ModlistDiff.Compare(prev, current);
        if (diff.FpsDeltaPct > -12.0 && diff.FrameMsDeltaPct < 20.0)
            return;

        string diffSummary = string.Join(", ", diff.Changes.Take(3).Select(c => c.Change switch
        {
            "added" => $"+{c.Name}",
            "removed" => $"-{c.Name}",
            "updated" => $"↑{c.Name} {c.OldVersion}→{c.NewVersion}",
            _ => $"{c.Name} ({c.DeltaMs:+0.00;-0.00}ms)"
        }));

        findings.Add(new InsightDto(
            Id: $"regression-{prev.SessionId}",
            Category: "Interactions",
            Severity: diff.FpsDeltaPct <= -20.0 ? "red" : "orange",
            Confidence: "high",
            ModName: diff.Changes.FirstOrDefault()?.Name,
            Headline: $"Recent mod changes dropped FPS {diff.FpsA:0} → {diff.FpsB:0} ({diff.FpsDeltaPct:0}%)",
            Summary: $"Changes since previous session: {diffSummary}. Frame time rose {diff.FrameMsA:0.0} → {diff.FrameMsB:0.0} ms.",
            Evidence: $"Prev={prev.SessionId} ({prev.ModCount} mods); Cur={current.SessionId} ({current.ModCount} mods); Δframe={diff.FrameMsDeltaPct:+0.0;-0.0}%.",
            Action: "Open the Sessions tab and compare your last two runs to pinpoint which added or updated mod caused the drop."));
    }

    // 4. Peak Spike Culprit
    private static void EvaluatePeakSpikeCulprit(SessionDocument current, List<InsightDto> findings)
    {
        if (current.Summary.SpikeCount < 3) return;
        ModSessionDto? top = current.Mods
            .Where(m => !m.IsSelf && m.SpikeCount >= 3)
            .OrderByDescending(m => m.SpikeCount)
            .FirstOrDefault();
        if (top is null) return;

        double share = (top.SpikeCount / (double)current.Summary.SpikeCount) * 100.0;
        if (share < 35.0) return;

        string topLabel = LabelOf(top);
        findings.Add(new InsightDto(
            Id: $"spike-{top.Name}",
            Category: "LagAndMemory",
            Severity: share >= 60.0 ? "orange" : "amber",
            Confidence: top.SpikeCount >= 6 ? "high" : "medium",
            ModName: top.Name,
            Headline: $"{topLabel} caused {top.SpikeCount} of {current.Summary.SpikeCount} lag spikes ({share:0}%)",
            Summary: $"Repeatedly led your worst lag spikes this run (avg {top.AvgMs:0.0} ms/frame, boss fights {top.BossAvgMs:0.0} ms).",
            Evidence: $"SpikeAttribution={top.SpikeCount}/{current.Summary.SpikeCount} ({share:0.0}%); spikes > max(50ms, 2.5x baseline).",
            Action: $"Open {topLabel}'s Mod Config and turn down heavy visual, AI, or spawning options."));
    }

    // 5. GC Pause Culprit
    private static void EvaluateGcPauseCulprit(SessionDocument current, List<InsightDto> findings)
    {
        var gcStalls = current.Stalls.Where(s => s.Cause == "GC" && s.Culprits.Count > 0).ToList();
        if (gcStalls.Count == 0) return;

        var byMod = gcStalls
            .GroupBy(s => s.Culprits[0].ModName, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .First();

        double worstMs = byMod.Max(s => s.DurationMs);
        double avgKb = byMod.Average(s => s.Culprits[0].AllocKb);
        string modLabel = LabelByName(byMod.Key, current);
        findings.Add(new InsightDto(
            Id: $"gc-{byMod.Key}",
            Category: "LagAndMemory",
            Severity: worstMs >= 250.0 ? "red" : "orange",
            Confidence: byMod.Count() >= 2 ? "high" : "medium",
            ModName: byMod.Key,
            Headline: $"{modLabel} caused {byMod.Count()} memory stutter{(byMod.Count() == 1 ? "" : "s")} (worst {worstMs / 1000.0:0.00}s)",
            Summary: $"Rapid memory churn from {modLabel} forced the game to pause briefly to clean up RAM.",
            Evidence: $"GCStalls={gcStalls.Count}; top60TickAllocator={byMod.Key}; worstPause={worstMs:0.0} ms; burst~{avgKb:0} KB/s.",
            Action: $"Check for a {modLabel} update, or lower its active search, UI, or particle settings to cut freezes."));
    }

    // 6. Allocation Burst
    private static void EvaluateAllocationBurst(SessionDocument current, List<InsightDto> findings)
    {
        double totalAlloc = current.Mods.Where(m => !m.IsSelf).Sum(m => m.AllocKbPerSec);
        if (totalAlloc < 400.0) return;

        ModSessionDto? top = current.Mods
            .Where(m => !m.IsSelf && m.AllocKbPerSec >= 350.0)
            .OrderByDescending(m => m.AllocKbPerSec)
            .FirstOrDefault();
        if (top is null) return;

        double share = (top.AllocKbPerSec / totalAlloc) * 100.0;
        if (share < 35.0) return;

        string topLabel = LabelOf(top);
        findings.Add(new InsightDto(
            Id: $"alloc-{top.Name}",
            Category: "LagAndMemory",
            Severity: top.AllocKbPerSec >= 1500.0 ? "orange" : "amber",
            Confidence: "high",
            ModName: top.Name,
            Headline: $"{topLabel} is causing heavy memory churn ({share:0}% of all mods)",
            Summary: "Creating lots of temporary data every second triggers periodic stutter freezes over longer play sessions.",
            Evidence: $"AllocRate={top.AllocKbPerSec:0.0} KB/s vs total={totalAlloc:0.0} KB/s ({share:0.0}%).",
            Action: $"Check {topLabel}'s Mod Config for background scans or visual effects, and restart tModLoader between long runs."));
    }

    // 7. Heap Leak Guard (steady positive slope, not a temporary boss spike)
    private static void EvaluateHeapLeak(SessionDocument current, List<InsightDto> findings)
    {
        if (current.TimelineMinutes.Count < 5) return;
        double slope = current.Summary.RamSlopeMbPerHr;
        double startMb = Math.Max(100.0, current.Summary.RamStartMb);
        double ratio = current.Summary.RamEndMb / startMb;

        // Verify the last third of the session stayed higher than the first third (rejects temporary spikes that GC'd back down).
        int n = current.TimelineMinutes.Count;
        int slice = Math.Max(1, n / 3);
        double earlyAvg = current.TimelineMinutes.Take(slice).Average(m => m.RamMb);
        double lateAvg = current.TimelineMinutes.Skip(n - slice).Average(m => m.RamMb);
        if (lateAvg <= earlyAvg + 20.0) return;

        if (slope >= 25.0 && ratio >= 1.15)
        {
            findings.Add(new InsightDto(
                Id: "heap-leak",
                Category: "LagAndMemory",
                Severity: slope >= 100.0 ? "red" : "amber",
                Confidence: n >= 10 ? "high" : "medium",
                ModName: null,
                Headline: $"Game memory is steadily climbing (+{slope:0} MB/hr)",
                Summary: $"RAM grew from {current.Summary.RamStartMb:0} MB to {current.Summary.RamEndMb:0} MB without dropping back down.",
                Evidence: $"OLS slope=+{slope:0.0} MB/hr over {n} min; earlyMean={earlyAvg:0} MB, lateMean={lateAvg:0} MB.",
                Action: "Save and restart tModLoader after long sessions to reclaim memory and prevent late-game freezes."));
        }
    }

    // 8. Sustained Slowness (<90% game speed for >= 30s)
    private static void EvaluateSustainedSlowness(SessionDocument current, int consecutiveSlowTicks, List<InsightDto> findings)
    {
        if (consecutiveSlowTicks < 1800 && current.Summary.MedianFps >= 54.0)
            return;
        if (current.Summary.AvgFrameMs < 18.5)
            return;

        var top3 = current.Mods.Where(m => !m.IsSelf && m.AvgMs > 0.2).OrderByDescending(m => m.AvgMs).Take(3).ToList();
        string culprits = top3.Count > 0 ? string.Join(", ", top3.Select(m => $"{LabelOf(m)} ({m.AvgMs:0.0}ms)")) : "vanilla/unattributed work";

        string slowAction = top3.Count > 0
            ? $"Start by checking {LabelOf(top3[0])}'s config settings (or test disabling it), and try lowering Video Settings → Lighting / Wave Quality."
            : "Lower Terraria's Video Settings (Lighting, Wave Quality, Parallax, or resolution) — most of the load is coming from base graphics.";

        findings.Add(new InsightDto(
            Id: "sustained-slowness",
            Category: "LagAndMemory",
            Severity: current.Summary.MedianFps < 45.0 ? "red" : "orange",
            Confidence: "high",
            ModName: top3.FirstOrDefault()?.Name,
            Headline: $"Game running in slow-motion ({current.Summary.MedianFps:0} FPS — target is 60)",
            Summary: $"Frames take {current.Summary.AvgFrameMs:0.0} ms instead of 16.7 ms. Biggest culprits: {culprits}.",
            Evidence: $"MedianFPS={current.Summary.MedianFps:0.0}; AvgFrame={current.Summary.AvgFrameMs:0.00} ms; VanillaResidual={current.Summary.VanillaResidualMs:0.00} ms.",
            Action: slowAction));
    }

    // 9. Draw-Bound Mod
    private static void EvaluateDrawBoundMod(SessionDocument current, List<InsightDto> findings)
    {
        foreach (ModSessionDto mod in current.Mods)
        {
            if (mod.IsSelf || mod.AvgMs < 0.5) continue;
            double drawShare = mod.DrawMs / Math.Max(0.01, mod.AvgMs);
            if (drawShare < 0.60) continue;

            string modLabel = LabelOf(mod);
            string depHint = FormatRequiredByHint(mod, current);
            bool isUtility = string.Equals(mod.Archetype, "Utility", StringComparison.OrdinalIgnoreCase);
            string depAction = mod.RequiredBy.Count > 0
                ? $" ({(isUtility ? "this library is " : "")}required by {FormatRequiredByList(mod, current)})"
                : "";
            findings.Add(new InsightDto(
                Id: $"draw-bound-{mod.Name}",
                Category: "LagAndMemory",
                Severity: mod.DrawMs >= 2.0 ? "orange" : "info",
                Confidence: "high",
                ModName: mod.Name,
                Headline: $"{modLabel}{depHint} is heavy on graphics ({drawShare * 100:0}% visual effects · {mod.DrawMs:0.0} ms)",
                Summary: "Almost all of this mod's lag comes from screen drawing, shaders, blur, or overlays rather than world simulation.",
                Evidence: $"Draw={mod.DrawMs:0.00} ms/t vs Update={mod.UpdateMs:0.00} ms/t ({drawShare * 100:0.0}% draw).",
                Action: $"Open {modLabel}'s Mod Config and turn down shaders, blur, lighting, or particle effects{depAction}."));
        }
    }

    private static string LabelOf(ModSessionDto mod) =>
        string.IsNullOrWhiteSpace(mod.DisplayName) ? mod.Name : mod.DisplayName;

    private static string LabelByName(string modName, SessionDocument doc)
    {
        ModSessionDto? found = doc.Mods.FirstOrDefault(x => string.Equals(x.Name, modName, StringComparison.Ordinal));
        return found is not null ? LabelOf(found) : modName;
    }

    private static string FormatRequiredByList(ModSessionDto mod, SessionDocument doc)
    {
        var names = mod.RequiredBy.Take(2).Select(r =>
        {
            ModSessionDto? found = doc.Mods.FirstOrDefault(x => x.Name == r);
            return found is not null && !string.IsNullOrWhiteSpace(found.DisplayName) ? found.DisplayName : r;
        });
        string extra = mod.RequiredBy.Count > 2 ? $" +{mod.RequiredBy.Count - 2}" : "";
        return $"{string.Join(", ", names)}{extra}";
    }

    private static string FormatRequiredByHint(ModSessionDto mod, SessionDocument doc) =>
        mod.RequiredBy.Count == 0 ? "" : $" (used by {FormatRequiredByList(mod, doc)})";

    private static double EstimateFpsGain(double currentFrameMs, double modMs)
    {
        if (currentFrameMs <= 16.7) return 0; // Already capped at 60 FPS.
        double curFps = Math.Min(60.0, 1000.0 / currentFrameMs);
        double newFps = Math.Min(60.0, 1000.0 / Math.Max(16.667, currentFrameMs - modMs));
        return Math.Max(0, newFps - curFps);
    }

    private static int SeverityRank(string s) => s switch
    {
        "red" => 0,
        "orange" => 1,
        "amber" => 2,
        _ => 3
    };

    private static int ConfidenceRank(string c) => c switch
    {
        "high" => 0,
        "medium" => 1,
        _ => 2
    };
}
