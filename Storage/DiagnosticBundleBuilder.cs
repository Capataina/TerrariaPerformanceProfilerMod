using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PerformanceProfiler.Storage;

/// <summary>
/// Opt-out flags for user-initiated diagnostic exports.
/// Every section defaults to included and can be toggled off before download;
/// zero PII (username, hostname, file paths, IP, Steam ID, or world name) is ever included.
/// </summary>
public sealed record DiagnosticExportOptions(
    bool IncludeMods = true,
    bool IncludeHealth = true,
    bool IncludeSession = true,
    bool IncludeEnvironment = true);

public sealed record DiagnosticEnvironmentDto(
    string ModVersion,
    string TModLoaderVersion,
    string DotNetRuntime,
    string OsPlatform,
    string OsDescription,
    string OsArchitecture,
    int CpuCores,
    double? TotalSystemRamGb);

public sealed record DiagnosticHealthInput(
    bool Healthy,
    string? DegradedReason,
    int MatchedLoaderCount,
    int SkippedLoaderCount,
    string[] SkippedLoaders,
    int OnDetourCount,
    int OrigSitesExcludedCount,
    int ModCallCount,
    int ActiveLazyHookCount,
    double InstallRamDeltaMb,
    double InstallDurationMs,
    double HarvestUsPerTick,
    long ProbeCallsPerTick,
    double MeasuredNsPerProbe,
    double EstimatedProbeOverheadMs,
    double TotalSelfMs,
    string OverheadStatus,
    double AttributionRatio,
    string? AttributionWarning,
    IReadOnlyList<DiagnosticAutoPausedHookDto> AutoPausedHooks,
    double WorkingSetMb,
    double ManagedHeapMb,
    double SlopeMbPerHour,
    bool ReloadLeakSuspected,
    double LastReloadDeltaMb);

public sealed record DiagnosticAutoPausedHookDto(
    string HookName,
    string Kind,
    long PeakCallsPerTick,
    double EstimatedSavedMs,
    string Reason);

public sealed record DiagnosticModEntryDto(
    string Name,
    string DisplayName,
    string Version,
    string Archetype,
    bool IsSelf,
    List<string> DependsOn,
    List<string> RequiredBy);

public sealed record DiagnosticSessionSummaryDto(
    string SessionId,
    bool IsLiveSession,
    int DurationSeconds,
    bool CleanExit,
    int ModCount,
    string ModlistHash,
    SessionSummaryDto Summary,
    List<DiagnosticTopModDto> TopMods,
    List<DiagnosticStallSummaryDto> TopStalls,
    List<DiagnosticInsightSummaryDto> TopInsights);

public sealed record DiagnosticTopModDto(
    string Name,
    string Version,
    string Archetype,
    double AvgMs,
    double UpdateMs,
    double DrawMs,
    double SharePct,
    double AllocKbPerSec,
    double RamMb,
    int StallCount,
    string StatusTag,
    List<HookCostDto> TopHooks);

public sealed record DiagnosticStallSummaryDto(
    int SecondOffset,
    double DurationMs,
    double GcPauseMs,
    string Cause,
    string Context,
    List<CulpritDto> Culprits);

public sealed record DiagnosticInsightSummaryDto(
    string Category,
    string Severity,
    string Confidence,
    string? ModName,
    string Headline);

public sealed record DiagnosticBundleDto(
    int SchemaVersion,
    DateTime GeneratedUtc,
    DiagnosticExportOptions IncludedSections,
    string HealthProvenance,
    DiagnosticEnvironmentDto? Environment,
    DiagnosticHealthInput? Health,
    List<DiagnosticModEntryDto>? Mods,
    DiagnosticSessionSummaryDto? Session);

public sealed record DiagnosticExportResult(
    DiagnosticBundleDto Bundle,
    string PlainTextSummary);

/// <summary>
/// Pure builder for privacy-safe, opt-outable bug-report bundles (~20-50 KB JSON)
/// plus a compact &lt;=900-char summary suitable for pasting into Steam Discussions or Discord.
/// Sanitizes OS file paths/usernames out of any exception strings and redacts mod names from
/// session summaries whenever IncludeMods is disabled.
/// </summary>
public static class DiagnosticBundleBuilder
{
    public const int BundleSchemaVersion = 1;

    private static readonly Regex UnixPathRegex = new(
        @"(?:/Users|/home|/var|/tmp|/opt|/private|/Volumes|/Library)/[^\s'""`,;)\]]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex WindowsPathRegex = new(
        @"[A-Za-z]:\\[^\s'""`,;)\]]+|\\\\[^\s\\]+\\[^\s'""`,;)\]]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Strips absolute macOS, Linux, and Windows paths (which frequently contain OS usernames)
    /// from runtime error or skipped-loader strings before public export.
    /// </summary>
    public static string? SanitizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return input;
        string cleaned = UnixPathRegex.Replace(input, "[redacted-path]");
        cleaned = WindowsPathRegex.Replace(cleaned, "[redacted-path]");
        return cleaned;
    }

    public static DiagnosticExportResult Build(
        DiagnosticExportOptions options,
        DiagnosticEnvironmentDto env,
        DiagnosticHealthInput? health,
        SessionDocument? session,
        bool isLiveSession = true,
        DateTime? generatedUtc = null)
    {
        DateTime stamp = generatedUtc ?? DateTime.UtcNow;

        DiagnosticEnvironmentDto? envSection = options.IncludeEnvironment ? env : null;

        // Only attach live runtime health when viewing the active session or pre-world startup;
        // never silently mix a different modpack's historical session with current-process health.
        bool healthMatchesSession = session is null || isLiveSession;
        string healthProvenance = !options.IncludeHealth
            ? "omitted-by-user"
            : !healthMatchesSession
                ? "omitted-historical-session"
                : health is null
                    ? "unavailable"
                    : session is null
                        ? "startup-before-world"
                        : "live-session";

        DiagnosticHealthInput? healthSection = null;
        if (options.IncludeHealth && healthMatchesSession && health is not null)
        {
            healthSection = health with
            {
                DegradedReason = SanitizeText(health.DegradedReason),
                AttributionWarning = SanitizeText(health.AttributionWarning),
                SkippedLoaders = health.SkippedLoaders
                    .Select(s => SanitizeText(s) ?? string.Empty)
                    .ToArray(),
                AutoPausedHooks = health.AutoPausedHooks
                    .Select(a => a with
                    {
                        HookName = options.IncludeMods ? (SanitizeText(a.HookName) ?? a.HookName) : "[redacted-hook]",
                        Reason = SanitizeText(a.Reason) ?? a.Reason
                    })
                    .ToList()
            };
        }

        List<DiagnosticModEntryDto>? modsSection = null;
        if (options.IncludeMods && session is not null)
        {
            modsSection = session.Mods
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .Select(m => new DiagnosticModEntryDto(
                    m.Name,
                    m.DisplayName,
                    m.Version,
                    m.Archetype,
                    m.IsSelf,
                    m.DependsOn ?? new List<string>(),
                    m.RequiredBy ?? new List<string>()))
                .ToList();
        }

        DiagnosticSessionSummaryDto? sessionSection = null;
        if (options.IncludeSession && session is not null)
        {
            // WorldName is always omitted. When IncludeMods is false, redact mod identities
            // (names, versions, hook names, culprits, headlines) so the mod-list opt-out is airtight.
            var aliasMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string Alias(string modName)
            {
                if (options.IncludeMods) return modName;
                if (!aliasMap.TryGetValue(modName, out string? id))
                {
                    id = $"Mod#{aliasMap.Count + 1}";
                    aliasMap[modName] = id;
                }
                return id;
            }

            var topMods = session.Mods
                .Where(m => !m.IsSelf)
                .OrderByDescending(m => m.AvgMs)
                .Take(15)
                .Select(m => new DiagnosticTopModDto(
                    Alias(m.Name),
                    options.IncludeMods ? m.Version : "[redacted]",
                    m.Archetype,
                    m.AvgMs,
                    m.UpdateMs,
                    m.DrawMs,
                    m.SharePct,
                    m.AllocKbPerSec,
                    m.RamMb,
                    m.StallCount,
                    m.StatusTag,
                    options.IncludeMods
                        ? (m.TopHooks?.Take(5).ToList() ?? new List<HookCostDto>())
                        : new List<HookCostDto>()))
                .ToList();

            var topStalls = session.Stalls
                .OrderByDescending(s => s.DurationMs)
                .Take(10)
                .Select(s => new DiagnosticStallSummaryDto(
                    s.SecondOffset,
                    s.DurationMs,
                    s.GcPauseMs,
                    s.Cause,
                    options.IncludeMods ? s.Context : "[redacted]",
                    s.Culprits?.Take(3).Select(c => new CulpritDto(Alias(c.ModName), c.Ms, c.AllocKb)).ToList()
                        ?? new List<CulpritDto>()))
                .ToList();

            var topInsights = session.Insights
                .Take(10)
                .Select(i => new DiagnosticInsightSummaryDto(
                    i.Category,
                    i.Severity,
                    i.Confidence,
                    i.ModName is null ? null : Alias(i.ModName),
                    options.IncludeMods ? i.Headline : $"{i.Category} ({i.Severity})"))
                .ToList();

            sessionSection = new DiagnosticSessionSummaryDto(
                session.SessionId,
                isLiveSession,
                session.DurationSeconds,
                session.CleanExit,
                session.ModCount,
                options.IncludeMods ? session.ModlistHash : "[redacted]",
                session.Summary,
                topMods,
                topStalls,
                topInsights);
        }

        var bundle = new DiagnosticBundleDto(
            BundleSchemaVersion,
            stamp,
            options,
            healthProvenance,
            envSection,
            healthSection,
            modsSection,
            sessionSection);

        string summary = FormatPlainTextSummary(bundle);
        return new DiagnosticExportResult(bundle, summary);
    }

    public static string FormatPlainTextSummary(DiagnosticBundleDto b)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("Performance Profiler Bug Report Summary");

        if (b.Environment is not null)
        {
            string ram = b.Environment.TotalSystemRamGb is double gb ? $"{gb:0.0} GB RAM" : "RAM n/a";
            sb.AppendLine($"Version: v{b.Environment.ModVersion} | tML: {b.Environment.TModLoaderVersion} | {b.Environment.DotNetRuntime}");
            sb.AppendLine($"System: {b.Environment.OsPlatform} ({b.Environment.OsArchitecture}), {b.Environment.CpuCores} cores, {ram}");
        }
        else
        {
            sb.AppendLine("System: [omitted by user]");
        }

        if (b.Health is not null)
        {
            string status = b.Health.Healthy ? b.Health.OverheadStatus : "degraded";
            sb.AppendLine(
                $"Health ({b.HealthProvenance}): {status} | Loaders: {b.Health.MatchedLoaderCount} ok / {b.Health.SkippedLoaderCount} skip | " +
                $"On.*: {b.Health.OnDetourCount} | Self: {b.Health.TotalSelfMs:0.00} ms/t (~{b.Health.MeasuredNsPerProbe:0} ns/probe) | " +
                $"Auto-paused: {b.Health.AutoPausedHooks.Count}");
            if (!string.IsNullOrWhiteSpace(b.Health.DegradedReason))
                sb.AppendLine($"Degraded: {b.Health.DegradedReason}");
            if (!string.IsNullOrWhiteSpace(b.Health.AttributionWarning))
                sb.AppendLine($"Attribution: {b.Health.AttributionWarning}");
        }
        else
        {
            sb.AppendLine($"Health: [{b.HealthProvenance}]");
        }

        if (b.Mods is not null)
        {
            int nonSelf = b.Mods.Count(m => !m.IsSelf);
            sb.AppendLine($"Mods ({nonSelf}): {string.Join(", ", b.Mods.Where(m => !m.IsSelf).Take(8).Select(m => $"{m.Name} {m.Version}"))}{(nonSelf > 8 ? $" (+{nonSelf - 8} more)" : string.Empty)}");
        }
        else
        {
            sb.AppendLine("Mods: [omitted or no session]");
        }

        if (b.Session is not null)
        {
            SessionSummaryDto s = b.Session.Summary;
            string mode = b.Session.IsLiveSession ? "live" : "historical";
            sb.AppendLine(
                $"Session ({mode}): {b.Session.DurationSeconds}s | FPS {s.MedianFps:0.0} (1% {s.P1Fps:0.0}) | " +
                $"Frame {s.AvgFrameMs:0.0} ms | Stalls {s.StallCount} | WorkingSet {s.WorkingSetMb:0} MB");
            if (b.Session.TopMods.Count > 0)
            {
                string top = string.Join(", ", b.Session.TopMods.Take(3).Select(m => $"{m.Name} {m.AvgMs:0.0}ms"));
                sb.AppendLine($"Top mods: {top}");
            }
        }
        else
        {
            sb.AppendLine("Session: [omitted or waiting]");
        }

        return sb.ToString().TrimEnd();
    }
}
