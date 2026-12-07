using System;
using System.Collections.Generic;
using System.Linq;
using PerformanceProfiler.Data;
using PerformanceProfiler.Storage;

namespace PerformanceProfiler.Insights;

/// <summary>
/// Detects real, measurable Mod x Mod interactions from three grounded signals:
/// 1. Same-tick co-spikes (both mods surging >3x baseline on >=3 shared spike ticks).
/// 2. Causal nested call chains (Mod A invoking Mod B through ProbeStack / Mod.Call).
/// 3. Cross-session co-occurrence (Mod A costing >=2x more when Mod B is also enabled).
/// </summary>
public static class InteractionAnalyzer
{
    public static List<InteractionDto> Analyze(
        IReadOnlyList<string> modNames,
        long totalTicks,
        CoSpikePair[] coSpikes,
        NestedCallEdge[] nestedEdges,
        IReadOnlyList<SessionDocument> history,
        SessionDocument? currentDraft = null)
    {
        var results = new List<InteractionDto>();

        // 1. Same-tick co-spikes (frame-hurting combinations surging together during real lag spikes).
        foreach (CoSpikePair pair in coSpikes)
        {
            if ((uint)pair.ModA >= (uint)modNames.Count || (uint)pair.ModB >= (uint)modNames.Count)
                continue;
            double estExtra = Math.Round(Math.Max(0.5, pair.AvgSurgeRatio * 1.2), 1);
            results.Add(new InteractionDto(
                ModA: modNames[pair.ModA],
                ModB: modNames[pair.ModB],
                Kind: "co-spike",
                Strength: pair.AvgSurgeRatio,
                Count: pair.SharedSpikeCount,
                Detail: $"Both surged {pair.AvgSurgeRatio:0.0}× above normal on {pair.SharedSpikeCount} lag spikes",
                EstimatedExtraMs: estExtra));
        }

        // 2. Direct heavy causal ModA -> ModB calls (strictly Mod.Call or direct *Loader -> mod calls >= 0.30 ms/t).
        double tickDiv = Math.Max(1.0, totalTicks);
        foreach (NestedCallEdge edge in nestedEdges)
        {
            if ((uint)edge.CallerModId >= (uint)modNames.Count || (uint)edge.CalleeModId >= (uint)modNames.Count)
                continue;
            double msPerTick = edge.TotalMs / tickDiv;
            if (msPerTick < 0.30)
                continue;
            results.Add(new InteractionDto(
                ModA: modNames[edge.CallerModId],
                ModB: modNames[edge.CalleeModId],
                Kind: "nested-call",
                Strength: Math.Round(msPerTick, 3),
                Count: edge.CallCount,
                Detail: $"{modNames[edge.CallerModId]} directly triggers {modNames[edge.CalleeModId]} ({msPerTick:0.0} ms/frame across {edge.CallCount:N0} calls)",
                EstimatedExtraMs: Math.Round(msPerTick, 2)));
        }

        // 3. Cross-session co-occurrence (requires >= 4 total sessions with distinct modlists).
        var allSessions = new List<SessionDocument>(history.Count + 1);
        allSessions.AddRange(history);
        if (currentDraft is not null && currentDraft.DurationSeconds >= 60)
            allSessions.Add(currentDraft);

        if (allSessions.Count >= 4)
            DetectCrossSessionCoOccurrence(allSessions, results);

        results.Sort((a, b) => b.Strength.CompareTo(a.Strength));
        if (results.Count > 15)
            results.RemoveRange(15, results.Count - 15);
        return results;
    }

    private static void DetectCrossSessionCoOccurrence(List<SessionDocument> sessions, List<InteractionDto> results)
    {
        var modToSessions = new Dictionary<string, List<(SessionDocument Doc, double AvgMs)>>(StringComparer.Ordinal);
        var sessionModSets = new List<HashSet<string>>(sessions.Count);

        foreach (SessionDocument s in sessions)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (ModSessionDto m in s.Mods)
            {
                if (m.IsSelf) continue;
                set.Add(m.Name);
                if (!modToSessions.TryGetValue(m.Name, out var list))
                {
                    list = new List<(SessionDocument, double)>();
                    modToSessions[m.Name] = list;
                }
                list.Add((s, m.AvgMs));
            }
            sessionModSets.Add(set);
        }

        var allModNames = modToSessions.Keys.ToArray();
        foreach (var kv in modToSessions)
        {
            string modA = kv.Key;
            if (kv.Value.Count < 4) continue;

            // Check if modA runs >= 2.0x slower when peer modB is present vs absent (min 2 sessions each).
            foreach (string modB in allModNames)
            {
                if (string.Equals(modA, modB, StringComparison.Ordinal)) continue;
                double withSum = 0, withoutSum = 0;
                int withCnt = 0, withoutCnt = 0;

                for (int i = 0; i < sessions.Count; i++)
                {
                    if (!sessionModSets[i].Contains(modA)) continue;
                    ModSessionDto? mRow = sessions[i].Mods.FirstOrDefault(x => x.Name == modA);
                    if (mRow is null) continue;
                    if (sessionModSets[i].Contains(modB)) { withSum += mRow.AvgMs; withCnt++; }
                    else { withoutSum += mRow.AvgMs; withoutCnt++; }
                }

                if (withCnt < 2 || withoutCnt < 2) continue;
                double withAvg = withSum / withCnt;
                double withoutAvg = Math.Max(0.15, withoutSum / withoutCnt);
                double mult = withAvg / withoutAvg;
                if (withAvg >= 0.8 && mult >= 2.0)
                {
                    results.Add(new InteractionDto(
                        ModA: modA,
                        ModB: modB,
                        Kind: "cross-session",
                        Strength: Math.Round(mult, 2),
                        Count: withCnt,
                        Detail: $"{modA} runs {mult:0.0}× heavier when {modB} is enabled (+{(withAvg - withoutAvg):0.0} ms/frame)",
                        EstimatedExtraMs: Math.Round(Math.Max(0, withAvg - withoutAvg), 2)));
                    break; // Report top peer per modA to avoid noise.
                }
            }
        }
    }
}
