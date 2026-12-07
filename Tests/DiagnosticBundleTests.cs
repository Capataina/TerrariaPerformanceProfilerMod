using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using PerformanceProfiler.Storage;
using Xunit;

namespace PerformanceProfiler.Tests;

public sealed class DiagnosticBundleTests
{
    private static DiagnosticEnvironmentDto SampleEnv() => new(
        ModVersion: "1.0.0",
        TModLoaderVersion: "2026.2.3.1",
        DotNetRuntime: ".NET 8.0.11",
        OsPlatform: "macOS",
        OsDescription: "Darwin 25.0.0",
        OsArchitecture: "Arm64",
        CpuCores: 10,
        TotalSystemRamGb: 32.0);

    private static DiagnosticHealthInput SampleHealth(string? degraded = null, string[]? skipped = null) => new(
        Healthy: degraded is null,
        DegradedReason: degraded,
        MatchedLoaderCount: 116,
        SkippedLoaderCount: skipped?.Length ?? 1,
        SkippedLoaders: skipped ?? new[] { "TileLoader.RandomUpdate" },
        OnDetourCount: 19,
        OrigSitesExcludedCount: 18,
        ModCallCount: 4,
        ActiveLazyHookCount: 248,
        InstallRamDeltaMb: 17.4,
        InstallDurationMs: 290.5,
        HarvestUsPerTick: 48.0,
        ProbeCallsPerTick: 1820,
        MeasuredNsPerProbe: 112.0,
        EstimatedProbeOverheadMs: 0.20,
        TotalSelfMs: 0.25,
        OverheadStatus: "ok",
        AttributionRatio: 0.84,
        AttributionWarning: null,
        AutoPausedHooks: new[]
        {
            new DiagnosticAutoPausedHookDto("Lighting.AddLight", "OnDetour", 1420, 0.42, "Exceeded 1,200 calls/tick")
        },
        WorkingSetMb: 1450.0,
        ManagedHeapMb: 610.0,
        SlopeMbPerHour: 12.5,
        ReloadLeakSuspected: false,
        LastReloadDeltaMb: 2.1);

    private static SessionDocument SampleSession() => new()
    {
        SessionId = "20261207_110000_abcd",
        StartedUtc = new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc),
        UpdatedUtc = new DateTime(2026, 12, 7, 11, 20, 0, DateTimeKind.Utc),
        DurationSeconds = 1200,
        WorldName = "CanersPrivateSecretWorldName",
        CleanExit = true,
        ModlistHash = "abc123",
        ModlistVersionHash = "def456",
        ModCount = 3,
        Summary = new SessionSummaryDto
        {
            MedianFps = 59.4,
            P1Fps = 41.2,
            AvgFrameMs = 15.1,
            WorkingSetMb = 1450.0,
            StallCount = 2
        },
        Mods = new List<ModSessionDto>
        {
            new()
            {
                Name = "CalamityMod",
                DisplayName = "Calamity Mod",
                Version = "2.0.4.6",
                Archetype = "Content",
                AvgMs = 4.2,
                UpdateMs = 2.8,
                DrawMs = 1.4,
                SharePct = 28.0,
                StatusTag = "Active",
                DependsOn = new List<string> { "Luminance" },
                TopHooks = new List<HookCostDto> { new("CalamityModSystem.PostUpdateEverything", 2.1, 1000) }
            },
            new()
            {
                Name = "Luminance",
                DisplayName = "Luminance",
                Version = "1.0.9",
                Archetype = "Utility",
                AvgMs = 1.1,
                RequiredBy = new List<string> { "CalamityMod" }
            },
            new()
            {
                Name = "PerformanceProfiler",
                DisplayName = "Performance Profiler",
                Version = "1.0.0",
                Archetype = "Utility",
                IsSelf = true,
                AvgMs = 0.25
            }
        },
        Stalls = new List<StallDto>
        {
            new(1, 412, 185.0, 140.0, "GC", "Boss: Devourer of Gods", new List<CulpritDto> { new("CalamityMod", 120.0, 2048.0) })
        },
        Insights = new List<InsightDto>
        {
            new("gc-1", "LagAndMemory", "amber", "high", "CalamityMod", "GC spikes during CalamityMod boss fights", "s", "e", "a")
        }
    };

    [Fact]
    public void Build_DefaultOptions_IncludesAllSections_AndSanitizesOsPathsAndWorldName()
    {
        var pathBearingHealth = SampleHealth(
            degraded: "Could not load file '/Users/alice/Library/Application Support/Terraria/Foo.dll' or C:\\Users\\Bob\\Mods\\Bar.dll",
            skipped: new[] { "ItemLoader.UseItem (/home/charlie/steam/tModLoader.dll)" });

        DiagnosticExportResult res = DiagnosticBundleBuilder.Build(
            new DiagnosticExportOptions(),
            SampleEnv(),
            pathBearingHealth,
            SampleSession(),
            isLiveSession: true,
            generatedUtc: new DateTime(2026, 12, 7, 11, 25, 0, DateTimeKind.Utc));

        Assert.NotNull(res.Bundle.Environment);
        Assert.NotNull(res.Bundle.Health);
        Assert.NotNull(res.Bundle.Mods);
        Assert.NotNull(res.Bundle.Session);
        Assert.Equal("live-session", res.Bundle.HealthProvenance);
        Assert.Equal(3, res.Bundle.Mods!.Count);
        Assert.DoesNotContain(res.Bundle.Session!.TopMods, m => m.Name == "PerformanceProfiler");

        string json = JsonSerializer.Serialize(res.Bundle, SessionStore.JsonOptions);
        Assert.DoesNotContain("CanersPrivateSecretWorldName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/Users/alice", json, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\Users\\Bob", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/home/charlie", json, StringComparison.Ordinal);
        Assert.Contains("[redacted-path]", json, StringComparison.Ordinal);

        Assert.True(res.PlainTextSummary.Length < 950, $"Summary too long for Steam: {res.PlainTextSummary.Length} chars");
        Assert.DoesNotContain("alice", res.PlainTextSummary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bob", res.PlainTextSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_ModsOptedOut_RedactsModIdentitiesEvenWhenSessionMetricsIncluded()
    {
        DiagnosticExportResult res = DiagnosticBundleBuilder.Build(
            new DiagnosticExportOptions(
                IncludeMods: false,
                IncludeHealth: true,
                IncludeSession: true,
                IncludeEnvironment: true),
            SampleEnv(),
            SampleHealth(),
            SampleSession(),
            isLiveSession: true);

        Assert.Null(res.Bundle.Mods);
        Assert.NotNull(res.Bundle.Session);

        string json = JsonSerializer.Serialize(res.Bundle, SessionStore.JsonOptions);
        Assert.DoesNotContain("CalamityMod", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Luminance", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("2.0.4.6", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lighting.AddLight", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mod#1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("CalamityMod", res.PlainTextSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_HistoricalSession_OmitsUnrelatedLiveHealth()
    {
        DiagnosticExportResult res = DiagnosticBundleBuilder.Build(
            new DiagnosticExportOptions(),
            SampleEnv(),
            SampleHealth(),
            SampleSession(),
            isLiveSession: false);

        Assert.Equal("omitted-historical-session", res.Bundle.HealthProvenance);
        Assert.Null(res.Bundle.Health);
        Assert.NotNull(res.Bundle.Session);
        Assert.False(res.Bundle.Session!.IsLiveSession);
    }

    [Fact]
    public void Build_StartupBeforeWorld_IncludesStartupHealthEvenWithoutSession()
    {
        DiagnosticExportResult res = DiagnosticBundleBuilder.Build(
            new DiagnosticExportOptions(),
            SampleEnv(),
            SampleHealth(degraded: "Loader mismatch on /Users/dev/tML.dll"),
            session: null,
            isLiveSession: false);

        Assert.Equal("startup-before-world", res.Bundle.HealthProvenance);
        Assert.NotNull(res.Bundle.Health);
        Assert.DoesNotContain("/Users/dev", res.Bundle.Health!.DegradedReason!, StringComparison.Ordinal);
        Assert.Null(res.Bundle.Session);
    }

    [Fact]
    public void Build_AllOptedOut_StrictlyOmitsAllSections()
    {
        DiagnosticExportResult res = DiagnosticBundleBuilder.Build(
            new DiagnosticExportOptions(false, false, false, false),
            SampleEnv(),
            SampleHealth(),
            SampleSession(),
            isLiveSession: true);

        Assert.Null(res.Bundle.Environment);
        Assert.Null(res.Bundle.Health);
        Assert.Null(res.Bundle.Mods);
        Assert.Null(res.Bundle.Session);
        Assert.Contains("[omitted by user]", res.PlainTextSummary);
        Assert.DoesNotContain("CalamityMod", res.PlainTextSummary);
        Assert.DoesNotContain("Darwin", res.PlainTextSummary);
    }

    [Fact]
    public void LocalizationHjson_DoesNotDoublePrefixModsPerformanceProfiler()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string hjsonPath = Path.Combine(repoRoot, "Localization", "en-US_Mods.PerformanceProfiler.hjson");
        Assert.True(File.Exists(hjsonPath), $"Expected localization file at {hjsonPath}");

        string content = File.ReadAllText(hjsonPath);
        Assert.DoesNotContain("Mods: {", content, StringComparison.Ordinal);
        Assert.Contains("OpenDashboard:", content, StringComparison.Ordinal);
        Assert.Contains("ShowJoinMessage:", content, StringComparison.Ordinal);
        Assert.Contains("WorldJoinHint:", content, StringComparison.Ordinal);
    }
}
