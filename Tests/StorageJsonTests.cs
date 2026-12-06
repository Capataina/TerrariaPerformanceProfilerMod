using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformanceProfiler.Insights;
using PerformanceProfiler.Storage;
using Xunit;

namespace PerformanceProfiler.Tests;

public sealed class StorageJsonTests : IDisposable
{
    private readonly string _tempDir;

    public StorageJsonTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pp-storage-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void AtomicCheckpoint_SurvivesUncleanCrashAndLoadsIntact()
    {
        var store = new SessionStore(_tempDir, maxSessions: 10);
        var doc = new SessionDocument
        {
            SessionId = "20261206-140000-crash001",
            StartedUtc = new DateTime(2026, 12, 6, 14, 0, 0, DateTimeKind.Utc),
            UpdatedUtc = new DateTime(2026, 12, 6, 14, 1, 15, DateTimeKind.Utc),
            DurationSeconds = 75,
            WorldName = "CalamityDeath",
            CleanExit = false, // Simulates kill -9 before OnWorldUnload
            ModCount = 2,
            Summary = new SessionSummaryDto { MedianFps = 54.2, AvgFrameMs = 15.1, StallCount = 1 },
            TimelineMinutes = new List<TimelineMinuteDto>
            {
                new(0, 56.0, 14.5, 10.0, 4.5, 2900, "Forest", null, 0, 0, "CalamityMod")
            }
        };

        string path = store.SaveAtomic(doc);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp")); // Atomic move left zero temp debris.

        SessionDocument? loaded = store.LoadById(doc.SessionId);
        Assert.NotNull(loaded);
        Assert.False(loaded!.CleanExit);
        Assert.Equal("CalamityDeath", loaded.WorldName);
        Assert.Single(loaded.TimelineMinutes);
    }

    [Fact]
    public void SessionCap_AutoPrunesOldestSessionsBeyondLimit()
    {
        var store = new SessionStore(_tempDir, maxSessions: 5);
        for (int i = 1; i <= 8; i++)
        {
            store.SaveAtomic(new SessionDocument
            {
                SessionId = $"20261206-14000{i}-aaaaaaaa",
                StartedUtc = new DateTime(2026, 12, 6, 14, 0, i, DateTimeKind.Utc),
                DurationSeconds = 120,
                CleanExit = true
            });
        }

        List<SessionDocument> all = store.LoadAllRecent(20);
        Assert.Equal(5, all.Count);
        Assert.Equal("20261206-140008-aaaaaaaa", all[0].SessionId);
        Assert.Equal("20261206-140004-aaaaaaaa", all[^1].SessionId);
    }

    [Fact]
    public void ModlistDiff_ComputesAddedRemovedUpdatedAndFpsDelta()
    {
        var older = new SessionDocument
        {
            SessionId = "s-old",
            StartedUtc = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc),
            DurationSeconds = 1200,
            Summary = new SessionSummaryDto { MedianFps = 60.0, AvgFrameMs = 12.0, WorkingSetMb = 2900 },
            Mods = new List<ModSessionDto>
            {
                new() { Name = "CalamityMod", Version = "2.0.4", AvgMs = 4.0 },
                new() { Name = "RemovedMod", Version = "1.0.0", AvgMs = 0.5 }
            }
        };

        var newer = new SessionDocument
        {
            SessionId = "s-new",
            StartedUtc = new DateTime(2026, 12, 6, 14, 0, 0, DateTimeKind.Utc),
            DurationSeconds = 1200,
            Summary = new SessionSummaryDto { MedianFps = 48.0, AvgFrameMs = 16.8, WorkingSetMb = 3400 },
            Mods = new List<ModSessionDto>
            {
                new() { Name = "CalamityMod", Version = "2.0.5", AvgMs = 4.8 },
                new() { Name = "AddedModY", Version = "1.2.0", AvgMs = 2.6 }
            }
        };

        ModlistDiffDto diff = ModlistDiff.Compare(older, newer);
        Assert.Equal(-20.0, diff.FpsDeltaPct);
        Assert.Equal(40.0, diff.FrameMsDeltaPct);
        Assert.Contains(diff.Changes, c => c.Name == "AddedModY" && c.Change == "added" && c.DeltaMs == 2.6);
        Assert.Contains(diff.Changes, c => c.Name == "RemovedMod" && c.Change == "removed" && c.DeltaMs == -0.5);
        Assert.Contains(diff.Changes, c => c.Name == "CalamityMod" && c.Change == "updated" && c.OldVersion == "2.0.4" && c.NewVersion == "2.0.5");
    }

    [Fact]
    public void HtmlReportWriter_ProducesSelfContainedOfflineHtmlWithFooter()
    {
        var doc = new SessionDocument
        {
            SessionId = "20261206-143000-html0001",
            StartedUtc = DateTime.UtcNow,
            DurationSeconds = 600,
            WorldName = "Test <World>",
            CleanExit = true,
            ModCount = 1,
            Summary = new SessionSummaryDto { MedianFps = 59.0, RenderFps = 59.0, AvgFrameMs = 13.2 },
            Mods = new List<ModSessionDto> { new() { Name = "CalamityMod", Version = "2.0.5", AvgMs = 3.2, UpdateMs = 2.4, DrawMs = 0.8, StatusTag = "Heavy" } },
            TimelineMinutes = new List<TimelineMinuteDto>
            {
                new(0, 60, 12, 8, 4, 2900, "Forest", null, 0, 0, "CalamityMod"),
                new(1, 58, 14, 9, 5, 2910, "Forest", null, 1, 1, "CalamityMod")
            }
        };

        string html = HtmlReportWriter.Render(doc);
        Assert.Contains("<!doctype html>", html);
        Assert.Contains("Test &lt;World&gt;", html); // XSS-safe encoding
        Assert.Contains("CalamityMod", html);
        Assert.Contains("<svg", html);
        Assert.Contains("Measured with Performance Profiler for tModLoader", html);
        Assert.DoesNotContain("http://cdn", html);
    }

    [Fact]
    public void StaleAsyncCheckpoint_CannotOverwriteFinalizedCleanExitSession()
    {
        var store = new SessionStore(_tempDir, maxSessions: 10);
        DateTime t0 = new(2026, 12, 6, 14, 1, 0, DateTimeKind.Utc);
        var finalized = new SessionDocument
        {
            SessionId = "20261206-140000-race0001",
            StartedUtc = t0,
            UpdatedUtc = t0.AddSeconds(30),
            DurationSeconds = 90,
            WorldName = "FinalWorld",
            CleanExit = true
        };
        var staleCheckpoint = finalized with
        {
            UpdatedUtc = t0.AddSeconds(10),
            DurationSeconds = 70,
            CleanExit = false
        };

        store.SaveAtomic(finalized);
        store.SaveAtomic(staleCheckpoint);

        SessionDocument? loaded = store.LoadById(finalized.SessionId);
        Assert.NotNull(loaded);
        Assert.True(loaded!.CleanExit);
        Assert.Equal(90, loaded.DurationSeconds);
    }
}
