using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using PerformanceProfiler.Insights;
using PerformanceProfiler.Profiling;
using PerformanceProfiler.Storage;
using Terraria.ModLoader;

namespace PerformanceProfiler.Web;

/// <summary>
/// Serves the embedded single-file frontend plus 10 clean product API routes
/// and 1 lightweight dev-only observability route (GET /api/debug/loaders).
/// All live reads pull lock-free Volatile snapshots from ProfilerSystem.
/// </summary>
public sealed class ApiRouter
{
    private readonly byte[] _indexHtmlBytes;
    private readonly Func<SessionStore?> _storeProvider;
    private readonly Func<ProfilerSystem?> _systemProvider;

    public ApiRouter(
        byte[] indexHtmlBytes,
        Func<SessionStore?> storeProvider,
        Func<ProfilerSystem?> systemProvider)
    {
        _indexHtmlBytes = indexHtmlBytes;
        _storeProvider = storeProvider;
        _systemProvider = systemProvider;
    }

    public (int Status, string ContentType, byte[] Body) Dispatch(string methodAndPath, string queryString)
    {
        var query = ParseQuery(queryString);

        if (methodAndPath is "GET /" or "GET /index.html")
            return (200, "text/html; charset=utf-8", _indexHtmlBytes);

        if (methodAndPath == "GET /favicon.ico")
            return (204, "image/x-icon", Array.Empty<byte>());

        if (methodAndPath == "GET /api/overview")
            return HandleOverview(query);

        if (methodAndPath == "GET /api/mods")
            return HandleMods(query);

        if (methodAndPath.StartsWith("GET /api/mods/", StringComparison.Ordinal))
            return HandleModDetail(WebUtility.UrlDecode(methodAndPath.Substring("GET /api/mods/".Length)), query);

        if (methodAndPath.StartsWith("GET /api/stalls/", StringComparison.Ordinal))
            return HandleStallDetail(methodAndPath.Substring("GET /api/stalls/".Length), query);

        if (methodAndPath == "GET /api/insights")
            return HandleInsights(query);

        if (methodAndPath == "GET /api/health")
            return HandleHealth();

        if (methodAndPath == "GET /api/sessions")
            return HandleSessions();

        if (methodAndPath == "GET /api/diff")
            return HandleDiff(query);

        if (methodAndPath == "GET /api/export-html")
            return HandleExportHtml(query);

        if (methodAndPath == "GET /api/diagnostics")
            return HandleDiagnostics(query);

        // Single dev-only observability endpoint (~30 lines): loader match/skip diagnostics.
        if (methodAndPath == "GET /api/debug/loaders")
            return HandleDebugLoaders();

        return JsonError(404, $"Unknown route: {methodAndPath}");
    }

    private (int, string, byte[]) HandleOverview(Dictionary<string, string> query)
    {
        SessionDocument? doc = ResolveSession(query, out bool isLive);
        ProfilerSystem? sys = _systemProvider();
        SelfHealthSnapshot? health = sys?.Aggregator.PublishedHealth;

        if (doc is null)
        {
            return JsonOk(new
            {
                state = "waiting",
                isLive = false,
                paused = false,
                warming = false,
                degradedReason = health?.DegradedReason,
                session = (object?)null
            });
        }

        bool warming = isLive && doc.DurationSeconds < InsightsEngine.WarmingSeconds;
        bool paused = isLive && (sys?.IsPausedUnfocused == true);
        RecentSecondDto[] recentSeconds = isLive
            ? (sys?.Aggregator.PublishedRecentSeconds ?? Array.Empty<RecentSecondDto>())
            : Array.Empty<RecentSecondDto>();

        var topMods = doc.Mods
            .Where(m => !m.IsSelf)
            .Take(6)
            .Select(m => new
            {
                m.Name,
                m.DisplayName,
                m.Version,
                m.Archetype,
                m.AvgMs,
                m.UpdateMs,
                m.DrawMs,
                m.SharePct,
                m.AllocKbPerSec,
                m.RamMb,
                m.StatusTag,
                sessionInteractions = m.Usage.InteractionsForArchetype(m.Archetype),
                m.TopHooks,
                m.DependsOn,
                m.RequiredBy
            })
            .ToList();

        return JsonOk(new
        {
            state = isLive ? (paused ? "paused" : "live") : "historical",
            isLive,
            paused,
            warming,
            warmingRemainingSec = warming ? Math.Max(0, InsightsEngine.WarmingSeconds - doc.DurationSeconds) : 0,
            degradedReason = health?.DegradedReason,
            overheadStatus = health?.OverheadStatus ?? "ok",
            estimatedProbeOverheadMs = health?.EstimatedProbeOverheadMs ?? 0.0,
            probeCallsPerTick = health?.ProbeCallsPerTick ?? 0L,
            attributionWarning = health?.AttributionWarning,
            autoPausedCount = health?.AutoPausedHooks?.Length ?? 0,
            sessionId = doc.SessionId,
            worldName = doc.WorldName,
            durationSeconds = doc.DurationSeconds,
            cleanExit = doc.CleanExit,
            modCount = doc.ModCount,
            summary = doc.Summary,
            topMods,
            topFindings = doc.Insights.Take(3).ToList(),
            totalFindings = doc.Insights.Count,
            recentSeconds,
            timelineMinutes = doc.TimelineMinutes,
            recentStalls = doc.Stalls.Take(20).ToList()
        });
    }

    private (int, string, byte[]) HandleMods(Dictionary<string, string> query)
    {
        SessionDocument? doc = ResolveSession(query, out bool isLive);
        if (doc is null)
            return JsonOk(new { isLive = false, mods = Array.Empty<object>(), interactions = Array.Empty<object>() });

        // Attach lifetime run count & usage totals from stored history.
        IReadOnlyList<SessionDocument> history = _systemProvider()?.Aggregator.History
            ?? _storeProvider()?.LoadAllRecent()
            ?? (IReadOnlyList<SessionDocument>)Array.Empty<SessionDocument>();

        var lifetimeMap = new Dictionary<string, (int Runs, long Usage)>(StringComparer.Ordinal);
        foreach (SessionDocument past in history)
        {
            if (past.SessionId == doc.SessionId || past.DurationSeconds < 60) continue;
            foreach (ModSessionDto pm in past.Mods)
            {
                long pmInteractions = pm.Usage.InteractionsForArchetype(pm.Archetype);
                if (lifetimeMap.TryGetValue(pm.Name, out var cur))
                    lifetimeMap[pm.Name] = (cur.Runs + 1, cur.Usage + pmInteractions);
                else
                    lifetimeMap[pm.Name] = (1, pmInteractions);
            }
        }

        var enriched = doc.Mods.Where(m => !m.IsSelf).Select(m =>
        {
            lifetimeMap.TryGetValue(m.Name, out var lt);
            long sessionInteractions = m.Usage.InteractionsForArchetype(m.Archetype);
            return new
            {
                m.Name,
                m.DisplayName,
                m.Version,
                m.Archetype,
                m.AvgMs,
                m.UpdateMs,
                m.DrawMs,
                m.SharePct,
                m.AllocKbPerSec,
                m.RamMb,
                m.StallCount,
                m.SpikeCount,
                m.StatusTag,
                m.RosterTotal,
                m.DependsOn,
                m.RequiredBy,
                sessionInteractions,
                lifetimeRuns = lt.Runs + 1,
                lifetimeInteractions = lt.Usage + sessionInteractions
            };
        }).ToList();

        return JsonOk(new
        {
            isLive,
            sessionId = doc.SessionId,
            modCount = enriched.Count,
            mods = enriched,
            interactions = doc.Interactions
        });
    }

    private (int, string, byte[]) HandleModDetail(string modName, Dictionary<string, string> query)
    {
        SessionDocument? doc = ResolveSession(query, out _);
        if (doc is null) return JsonError(404, "No active session.");

        ModSessionDto? mod = doc.Mods.FirstOrDefault(m => string.Equals(m.Name, modName, StringComparison.OrdinalIgnoreCase));
        if (mod is null) return JsonError(404, $"Mod not found: {modName}");

        List<SessionDocument> history = _storeProvider()?.LoadAllRecent(20) ?? new List<SessionDocument>();
        var sparkline = history
            .OrderBy(h => h.StartedUtc)
            .Select(h => new { sessionId = h.SessionId, date = h.StartedUtc, row = h.Mods.FirstOrDefault(x => x.Name == mod.Name) })
            .Where(x => x.row is not null)
            .Select(x => new { x.sessionId, x.date, avgMs = x.row!.AvgMs, version = x.row.Version })
            .ToList();

        var relatedInsights = doc.Insights.Where(i => string.Equals(i.ModName, mod.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var relatedInteractions = doc.Interactions.Where(x => x.ModA == mod.Name || x.ModB == mod.Name).ToList();

        return JsonOk(new
        {
            mod,
            sparkline,
            insights = relatedInsights,
            interactions = relatedInteractions
        });
    }

    private (int, string, byte[]) HandleStallDetail(string idText, Dictionary<string, string> query)
    {
        SessionDocument? doc = ResolveSession(query, out _);
        if (doc is null) return JsonError(404, "No active session.");
        if (!int.TryParse(idText, out int id)) return JsonError(400, "Invalid stall id.");

        StallDto? stall = doc.Stalls.FirstOrDefault(s => s.Id == id);
        if (stall is null) return JsonError(404, $"Stall {id} not found.");

        return JsonOk(new
        {
            stall,
            altTabsIgnored = doc.Summary.AltTabsIgnored
        });
    }

    private (int, string, byte[]) HandleInsights(Dictionary<string, string> query)
    {
        SessionDocument? doc = ResolveSession(query, out bool isLive);
        if (doc is null)
            return JsonOk(new { isLive = false, warming = false, insights = Array.Empty<object>() });

        bool includeLow = query.TryGetValue("includeLow", out string? v) && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        var list = includeLow
            ? doc.Insights
            : doc.Insights.Where(i => i.Severity != "info" && i.Confidence != "low").ToList();

        return JsonOk(new
        {
            isLive,
            sessionId = doc.SessionId,
            warming = isLive && doc.DurationSeconds < InsightsEngine.WarmingSeconds,
            totalCount = doc.Insights.Count,
            hiddenCount = doc.Insights.Count - list.Count,
            insights = list
        });
    }

    private SessionDocument? GetActiveLiveSnapshot()
    {
        ProfilerSystem? sys = _systemProvider();
        return sys is not null && sys.IsWorldActive ? sys.Aggregator.PublishedSnapshot : null;
    }

    private (int, string, byte[]) HandleHealth()
    {
        ProfilerSystem? sys = _systemProvider();
        MemorySnapshot mem = sys?.Aggregator.PublishedMemory ?? sys?.Memory.Snapshot() ?? default;
        SelfHealthSnapshot? health = sys?.Aggregator.PublishedHealth ?? sys?.SelfHealth.Snapshot(mem.WorkingSetMb);
        SessionDocument? live = GetActiveLiveSnapshot();
        var (sessions, totalBytes) = _storeProvider()?.ListSummaries(live) ?? (new List<SessionListItemDto>(), 0L);

        return JsonOk(new
        {
            health,
            memory = mem,
            savedSessionCount = sessions.Count(s => !s.IsLive),
            storageBytes = totalBytes,
            storageDir = _storeProvider()?.RootDir
        });
    }

    private (int, string, byte[]) HandleSessions()
    {
        SessionDocument? live = GetActiveLiveSnapshot();
        var (items, totalBytes) = _storeProvider()?.ListSummaries(live) ?? (new List<SessionListItemDto>(), 0L);
        return JsonOk(new { sessions = items, totalBytes });
    }

    private (int, string, byte[]) HandleDiff(Dictionary<string, string> query)
    {
        if (!query.TryGetValue("a", out string? idA) || !query.TryGetValue("b", out string? idB))
            return JsonError(400, "Query parameters 'a' and 'b' are required.");

        SessionDocument? docA = ResolveByIdOrLive(idA);
        SessionDocument? docB = ResolveByIdOrLive(idB);
        if (docA is null || docB is null)
            return JsonError(404, "One or both sessions were not found.");

        // Always diff older -> newer chronologically.
        if (docA.StartedUtc > docB.StartedUtc)
            (docA, docB) = (docB, docA);

        return JsonOk(ModlistDiff.Compare(docA, docB));
    }

    private (int, string, byte[]) HandleExportHtml(Dictionary<string, string> query)
    {
        SessionDocument? doc = ResolveSession(query, out _);
        if (doc is null) return JsonError(404, "No session available to export.");

        string html = HtmlReportWriter.Render(doc);
        try { _storeProvider()?.SaveHtmlReport(doc, html); } catch { }
        return (200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
    }

    private (int, string, byte[]) HandleDiagnostics(Dictionary<string, string> query)
    {
        static bool Flag(Dictionary<string, string> q, string key) =>
            !q.TryGetValue(key, out string? v) || (!string.Equals(v, "0", StringComparison.Ordinal) && !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase));

        var options = new DiagnosticExportOptions(
            IncludeMods: Flag(query, "mods"),
            IncludeHealth: Flag(query, "health"),
            IncludeSession: Flag(query, "sessionData"),
            IncludeEnvironment: Flag(query, "env"));

        SessionDocument? doc = ResolveSession(query, out bool isLive);
        ProfilerSystem? sys = _systemProvider();
        MemorySnapshot mem = sys?.Aggregator.PublishedMemory ?? sys?.Memory.Snapshot() ?? default;
        // Fall back to direct SelfHealth snapshot so startup/PostSetupContent failures before entering a world are exportable.
        SelfHealthSnapshot? h = sys?.Aggregator.PublishedHealth ?? sys?.SelfHealth.Snapshot(mem.WorkingSetMb);

        DiagnosticHealthInput? healthInput = h is null
            ? null
            : new DiagnosticHealthInput(
                h.Healthy,
                h.DegradedReason,
                h.MatchedLoaderCount,
                h.SkippedLoaderCount,
                h.SkippedLoaders,
                h.OnDetourCount,
                h.OrigSitesExcludedCount,
                h.ModCallCount,
                h.ActiveLazyHookCount,
                h.InstallRamDeltaMb,
                h.InstallDurationMs,
                h.HarvestUsPerTick,
                h.ProbeCallsPerTick,
                h.MeasuredNsPerProbe,
                h.EstimatedProbeOverheadMs,
                h.TotalSelfMs,
                h.OverheadStatus,
                h.AttributionRatio,
                h.AttributionWarning,
                h.AutoPausedHooks.Select(a => new DiagnosticAutoPausedHookDto(
                    a.HookName, a.Kind, a.PeakCallsPerTick, a.EstimatedSavedMs, a.Reason)).ToList(),
                mem.WorkingSetMb,
                mem.ManagedHeapMb,
                mem.SlopeMbPerHour,
                mem.ReloadLeakSuspected,
                mem.LastReloadDeltaMb);

        string modVersion = "1.0.0";
        try { modVersion = PerformanceProfiler.Instance?.Version?.ToString() ?? "1.0.0"; } catch { }

        string tmlVersion = "unknown";
        try { tmlVersion = BuildInfo.tMLVersion?.ToString() ?? "unknown"; } catch { }

        string osPlatform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Windows"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "macOS"
            : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "Linux"
            : "Other";

        double? totalRamGb = null;
        try
        {
            long bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (bytes > 0) totalRamGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
        }
        catch { }

        var env = new DiagnosticEnvironmentDto(
            ModVersion: modVersion,
            TModLoaderVersion: tmlVersion,
            DotNetRuntime: RuntimeInformation.FrameworkDescription,
            OsPlatform: osPlatform,
            OsDescription: RuntimeInformation.OSDescription,
            OsArchitecture: RuntimeInformation.OSArchitecture.ToString(),
            CpuCores: Environment.ProcessorCount,
            TotalSystemRamGb: totalRamGb);

        DiagnosticExportResult result = DiagnosticBundleBuilder.Build(options, env, healthInput, doc, isLiveSession: isLive);
        return JsonOk(result);
    }

    private (int, string, byte[]) HandleDebugLoaders()
    {
        ProfilerSystem? sys = _systemProvider();
        MemorySnapshot mem = sys?.Memory.Snapshot() ?? default;
        SelfHealthSnapshot? h = sys?.SelfHealth.Snapshot(mem.WorkingSetMb);
        if (h is null)
            return JsonError(503, "ProfilerSystem not initialized.");

        return JsonOk(new
        {
            matchedCount = h.MatchedLoaderCount,
            skippedCount = h.SkippedLoaderCount,
            matchedLoaders = h.MatchedLoaders,
            skippedLoaders = h.SkippedLoaders,
            onDetourCount = h.OnDetourCount,
            origSitesExcludedCount = h.OrigSitesExcludedCount,
            modCallCount = h.ModCallCount,
            activeLazyHookCount = h.ActiveLazyHookCount,
            probeCallsPerTick = h.ProbeCallsPerTick,
            harvestUs = h.HarvestUsPerTick,
            measuredNsPerProbe = h.MeasuredNsPerProbe,
            estimatedProbeOverheadMs = h.EstimatedProbeOverheadMs,
            totalSelfMs = h.TotalSelfMs,
            overheadStatus = h.OverheadStatus,
            attributionRatio = h.AttributionRatio,
            attributionWarning = h.AttributionWarning,
            autoPausedHooks = h.AutoPausedHooks,
            rssMb = h.RssMb,
            installRamDeltaMb = h.InstallRamDeltaMb
        });
    }

    private SessionDocument? ResolveSession(Dictionary<string, string> query, out bool isLive)
    {
        SessionDocument? live = GetActiveLiveSnapshot();
        if (query.TryGetValue("session", out string? reqId) && !string.IsNullOrWhiteSpace(reqId))
        {
            if (live is not null && string.Equals(live.SessionId, reqId, StringComparison.Ordinal))
            {
                isLive = true;
                return live;
            }
            isLive = false;
            return _storeProvider()?.LoadById(reqId);
        }

        if (live is not null)
        {
            isLive = true;
            return live;
        }

        isLive = false;
        return _storeProvider()?.LoadAllRecent(1).FirstOrDefault();
    }

    private SessionDocument? ResolveByIdOrLive(string id)
    {
        SessionDocument? live = GetActiveLiveSnapshot();
        if (live is not null && string.Equals(live.SessionId, id, StringComparison.Ordinal))
            return live;
        return _storeProvider()?.LoadById(id);
    }

    private static (int, string, byte[]) JsonOk(object payload) =>
        (200, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(payload, SessionStore.JsonOptions));

    private static (int, string, byte[]) JsonError(int status, string message) =>
        (status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { error = message }, SessionStore.JsonOptions));

    private static Dictionary<string, string> ParseQuery(string qs)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(qs)) return dict;
        foreach (string pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq < 0) dict[WebUtility.UrlDecode(pair)] = string.Empty;
            else dict[WebUtility.UrlDecode(pair.Substring(0, eq))] = WebUtility.UrlDecode(pair.Substring(eq + 1));
        }
        return dict;
    }
}
