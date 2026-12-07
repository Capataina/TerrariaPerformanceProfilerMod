using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PerformanceProfiler.Storage;

public sealed record SessionDocument
{
    public int SchemaVersion { get; init; } = 1;
    public string SessionId { get; init; } = string.Empty;
    public DateTime StartedUtc { get; init; }
    public DateTime UpdatedUtc { get; init; }
    public int DurationSeconds { get; init; }
    public string WorldName { get; init; } = "Unknown";
    public bool CleanExit { get; init; }
    public string ModlistHash { get; init; } = string.Empty;
    public string ModlistVersionHash { get; init; } = string.Empty;
    public int ModCount { get; init; }
    public SessionSummaryDto Summary { get; init; } = new();
    public List<ModSessionDto> Mods { get; init; } = new();
    public List<InteractionDto> Interactions { get; init; } = new();
    public List<TimelineMinuteDto> TimelineMinutes { get; init; } = new();
    public List<StallDto> Stalls { get; init; } = new();
    public List<InsightDto> Insights { get; init; } = new();
}

public sealed record SessionSummaryDto
{
    public double MedianFps { get; init; }
    public double P1Fps { get; init; }
    public double RenderFps { get; init; }
    public double AvgFrameMs { get; init; }
    public double P95FrameMs { get; init; }
    public double UpdateMs { get; init; }
    public double DrawMs { get; init; }
    public double VanillaResidualMs { get; init; }
    public int StallCount { get; init; }
    public int GcStallCount { get; init; }
    public int FreezeStallCount { get; init; }
    public int AltTabsIgnored { get; init; }
    public int SpikeCount { get; init; }
    public double RamStartMb { get; init; }
    public double RamEndMb { get; init; }
    public double WorkingSetMb { get; init; }
    public double RamSlopeMbPerHr { get; init; }
    public double ProfilerSelfMs { get; init; }
    public double ProfilerRamMb { get; init; }
}

public sealed record ModSessionDto
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Archetype { get; init; } = "Content";
    public bool IsSelf { get; init; }
    public double AvgMs { get; init; }
    public double UpdateMs { get; init; }
    public double DrawMs { get; init; }
    public double SharePct { get; init; }
    public double AllocKbPerSec { get; init; }
    public double RamMb { get; init; }
    public int StallCount { get; init; }
    public int SpikeCount { get; init; }
    public double IdleAvgMs { get; init; }
    public double BossAvgMs { get; init; }
    public int RosterTotal { get; init; }
    public string StatusTag { get; init; } = "Active";
    public ModUsageDto Usage { get; init; } = new();
    public List<HookCostDto> TopHooks { get; init; } = new();
    public List<string> DependsOn { get; init; } = new();
    public List<string> RequiredBy { get; init; } = new();
}

public sealed record HookCostDto(string Name, double AvgMs, long Calls);

public sealed record ModUsageDto
{
    public long ItemsHeldTicks { get; init; }
    public long EquippedTicks { get; init; }
    public long BiomeTicks { get; init; }
    public long ItemsCreated { get; init; }
    public long NpcsSpawned { get; init; }
    public long NpcsKilled { get; init; }
    public long BossesFought { get; init; }
    public long BuffsApplied { get; init; }
    public long UiTicks { get; init; }

    [JsonIgnore]
    public long ContentInteractions =>
        ItemsHeldTicks + EquippedTicks + BiomeTicks + ItemsCreated + NpcsKilled + BossesFought + BuffsApplied;

    [JsonIgnore]
    public long TotalInteractions => ContentInteractions + UiTicks;

    /// <summary>
    /// Returns engagement count appropriate for the mod's archetype: Utility mods count UI ticks,
    /// while Content mods require real gameplay touches so passive HUD hooks never mask unused mods.
    /// </summary>
    public long InteractionsForArchetype(string archetype) =>
        string.Equals(archetype, "Utility", StringComparison.OrdinalIgnoreCase)
            ? TotalInteractions
            : ContentInteractions;
}

public sealed record InteractionDto(
    string ModA,
    string ModB,
    string Kind,       // "co-spike" | "nested-call" | "cross-session"
    double Strength,   // surge ratio, ms, or cost multiplier
    long Count,
    string Detail,
    double EstimatedExtraMs = 0.0);

public sealed record TimelineMinuteDto(
    int Minute,
    double Fps,
    double FrameMs,
    double UpdateMs,
    double DrawMs,
    double RamMb,
    string Biome,
    string? Boss,
    int Stalls,
    int Spikes,
    string? TopMod);

public sealed record RecentSecondDto(
    int SecondOffset,
    double Fps,
    double FrameMs,
    double UpdateMs,
    double DrawMs,
    double VanillaMs,
    double RamMb,
    double AllocKbPerSec,
    bool HasSpike,
    bool HasStall);

public sealed record StallDto(
    int Id,
    int SecondOffset,
    double DurationMs,
    double GcPauseMs,
    string Cause,      // "GC" | "Freeze" | "LongFrame"
    string Context,
    List<CulpritDto> Culprits);

public sealed record CulpritDto(string ModName, double Ms, double AllocKb);

public sealed record InsightDto(
    string Id,
    string Category,   // "UnusedOverhead" | "Interactions" | "LagAndMemory"
    string Severity,   // "red" | "orange" | "amber" | "info"
    string Confidence, // "high" | "medium" | "low"
    string? ModName,
    string Headline,
    string Summary,
    string Evidence,
    string Action = "");

public sealed record SessionListItemDto(
    string SessionId,
    DateTime StartedUtc,
    int DurationSeconds,
    string WorldName,
    int ModCount,
    double MedianFps,
    double AvgFrameMs,
    int StallCount,
    bool CleanExit,
    bool IsLive,
    long FileBytes);

public sealed record ModDiffEntryDto(
    string Name,
    string Change,     // "added" | "removed" | "updated" | "shifted"
    string? OldVersion,
    string? NewVersion,
    double OldAvgMs,
    double NewAvgMs,
    double DeltaMs);

public sealed record ModlistDiffDto(
    string SessionAId,
    string SessionBId,
    double FpsA,
    double FpsB,
    double FpsDeltaPct,
    double FrameMsA,
    double FrameMsB,
    double FrameMsDeltaPct,
    double RamA,
    double RamB,
    List<ModDiffEntryDto> Changes);
