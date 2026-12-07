using System;
using System.Collections.Generic;
using System.Linq;
using PerformanceProfiler.Storage;

namespace PerformanceProfiler.Insights;

/// <summary>
/// Computes instant A/B modlist & performance diff between any two <see cref="SessionDocument"/>s.
/// </summary>
public static class ModlistDiff
{
    public static ModlistDiffDto Compare(SessionDocument older, SessionDocument newer)
    {
        var oldMods = older.Mods
            .Where(m => !m.IsSelf)
            .ToDictionary(m => m.Name, StringComparer.Ordinal);
        var newMods = newer.Mods
            .Where(m => !m.IsSelf)
            .ToDictionary(m => m.Name, StringComparer.Ordinal);

        var changes = new List<ModDiffEntryDto>();

        foreach (var kv in newMods)
        {
            if (!oldMods.TryGetValue(kv.Key, out ModSessionDto? prev))
            {
                changes.Add(new ModDiffEntryDto(
                    kv.Key, "added", null, kv.Value.Version,
                    0, kv.Value.AvgMs, Math.Round(kv.Value.AvgMs, 2)));
            }
            else if (!string.Equals(prev.Version, kv.Value.Version, StringComparison.Ordinal))
            {
                changes.Add(new ModDiffEntryDto(
                    kv.Key, "updated", prev.Version, kv.Value.Version,
                    prev.AvgMs, kv.Value.AvgMs, Math.Round(kv.Value.AvgMs - prev.AvgMs, 2)));
            }
            else if (Math.Abs(kv.Value.AvgMs - prev.AvgMs) >= 0.35)
            {
                changes.Add(new ModDiffEntryDto(
                    kv.Key, "shifted", prev.Version, kv.Value.Version,
                    prev.AvgMs, kv.Value.AvgMs, Math.Round(kv.Value.AvgMs - prev.AvgMs, 2)));
            }
        }

        foreach (var kv in oldMods)
        {
            if (!newMods.ContainsKey(kv.Key))
            {
                changes.Add(new ModDiffEntryDto(
                    kv.Key, "removed", kv.Value.Version, null,
                    kv.Value.AvgMs, 0, Math.Round(-kv.Value.AvgMs, 2)));
            }
        }

        changes.Sort((a, b) => Math.Abs(b.DeltaMs).CompareTo(Math.Abs(a.DeltaMs)));

        double fpsA = older.Summary.MedianFps;
        double fpsB = newer.Summary.MedianFps;
        double fpsDeltaPct = fpsA > 0.1 ? Math.Round(((fpsB - fpsA) / fpsA) * 100.0, 1) : 0;

        double msA = older.Summary.AvgFrameMs;
        double msB = newer.Summary.AvgFrameMs;
        double msDeltaPct = msA > 0.1 ? Math.Round(((msB - msA) / msA) * 100.0, 1) : 0;

        return new ModlistDiffDto(
            SessionAId: older.SessionId,
            SessionBId: newer.SessionId,
            FpsA: fpsA,
            FpsB: fpsB,
            FpsDeltaPct: fpsDeltaPct,
            FrameMsA: msA,
            FrameMsB: msB,
            FrameMsDeltaPct: msDeltaPct,
            RamA: older.Summary.WorkingSetMb,
            RamB: newer.Summary.WorkingSetMb,
            Changes: changes);
    }
}
