using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PerformanceProfiler.Data;
using PerformanceProfiler.Data.Primitives;
using PerformanceProfiler.Storage;
using Terraria;
using Terraria.GameInput;
using Terraria.Localization;
using Terraria.ModLoader;

namespace PerformanceProfiler.Profiling;

/// <summary>
/// Lean tModLoader ModSystem lifecycle glue connecting central *Loader instrumentation,
/// bounded in-RAM MetricCollector/SessionAggregator, and 60s atomic JSON checkpoints.
/// </summary>
public sealed class ProfilerSystem : ModSystem
{
    public static ProfilerSystem? Instance { get; private set; }
    public static UsageTracker? ActiveUsage { get; private set; }

    public MetricCollector Collector { get; } = new();
    public SessionAggregator Aggregator { get; } = new();
    public MemoryMonitor Memory { get; } = new();
    public ProfilerSelfHealth SelfHealth { get; } = new();
    public OverheadGovernor Governor { get; } = new();

    private readonly ContextTracker _context = new();
    private Dictionary<string, ModRamEstimate> _tmlRam = new(StringComparer.Ordinal);

    private bool _worldActive;
    private bool _deferredStartPending;
    private int _ticksSincePublish;
    private int _allocSampleTick;
    private long _lastCheckpointTs;
    private int _checkpointInFlight;
    private ContextSnapshot _lastContext;

    public bool IsWorldActive => _worldActive;
    public bool IsPausedUnfocused => Collector.IsPausedUnfocused;

    /// <summary>
    /// Called continuously from On_Main.DoDraw (which keeps firing even when Single Player
    /// pauses Update ticks during alt-tab or Esc pause), keeping live pause state accurate.
    /// </summary>
    public void ObserveWindowState(bool hasFocus, bool isPausedOrMenu)
    {
        if (!_worldActive || Main.dedServ) return;
        Collector.ObserveWindowState(hasFocus, isPausedOrMenu);
    }

    public override void PostSetupContent()
    {
        Instance = this;
        try
        {
            SelfHealth.MarkInstallStart();
            double nsPerProbe = SelfHealth.CalibrateProbeCost();
            Governor.Reset();
            ModRoster.Discover(Mod);
            HookTable.Reset(ModRoster.ResolveModId);
            PerModAttribution.Configure(ModRoster.Count);

            var (matched, skipped) = LoaderHookInstaller.InstallAll(Mod, Governor);
            VanillaDetourHooks.InstallExisting(Mod, Governor);

            SelfHealth.MarkInstallEnd(
                matched,
                skipped,
                VanillaDetourHooks.OnDetourCount,
                VanillaDetourHooks.ModCallCount,
                VanillaDetourHooks.OrigSitesExcludedCount,
                degradedReason: matched.Count == 0 ? "No central *Loader hooks matched this tModLoader build." : null);

            _context.Initialize();
            _tmlRam = MemoryMonitor.ReadTmlModRamEstimates();
            // Keep probes disarmed until an actual world session opens so menu time never contaminates tick 1.
            ProbeStack.BindCurrentThreadAsMain();
            ProbeStack.Enabled = false;

            SelfHealthSnapshot snap = SelfHealth.Snapshot(Memory.Snapshot().WorkingSetMb);
            Mod.Logger.Info(
                $"[PerformanceProfiler] Armed {snap.MatchedLoaderCount} *Loader hooks (+{snap.OnDetourCount} On.* [{snap.OrigSitesExcludedCount} orig() excluded], +{snap.ModCallCount} Mod.Call; {snap.SkippedLoaderCount} skipped) " +
                $"in {snap.InstallDurationMs:0.0} ms, +{snap.InstallRamDeltaMb:0.0} MB managed heap (~{nsPerProbe:0.0} ns/probe).");
        }
        catch (Exception ex)
        {
            // Abort-clean invariant (S29): never crash tModLoader on instrumentation failure.
            ProbeStack.Enabled = false;
            LoaderHookInstaller.Uninstall();
            VanillaDetourHooks.Uninstall();
            SelfHealth.MarkDegraded($"Instrumentation disabled cleanly after load error: {ex.Message}");
            Mod.Logger.Error($"[PerformanceProfiler] Instrumentation failed cleanly: {ex}");
        }
    }

    public override void OnWorldLoad()
    {
        if (Main.dedServ)
        {
            StartWorldSession();
            return;
        }
        // Defer session initialization to the first PostUpdateEverything tick to avoid blocking world load.
        _deferredStartPending = true;
        _worldActive = false;
    }

    private void StartWorldSession()
    {
        _deferredStartPending = false;
        _worldActive = true;

        string[] names = ModRoster.Mods.Select(m => m.Name).ToArray();
        Collector.Reset(names, ModRoster.SelfModId);
        // Sample managed allocations on 1 out of 4 ticks live (75% fewer Rosetta CLR calls, scaled cleanly in MetricCollector).
        Collector.SetAllocSampleStride(4);
        _allocSampleTick = 0;
        ProbeStack.SampleAllocThisTick = true;
        PerModAttribution.Clear();
        ProbeStack.ResetThreadState();
        if (!Main.dedServ)
            ProbeStack.BindCurrentThreadAsMain();
        ProbeStack.Enabled = true;
        ActiveUsage = Collector.Usage;
        Memory.ResetSession();
        _tmlRam = MemoryMonitor.ReadTmlModRamEstimates();

        SessionStore? store = PerformanceProfiler.Store;
        List<SessionDocument> history = store?.LoadAllRecent() ?? new List<SessionDocument>();

        string worldName = "Unknown";
        try { worldName = string.IsNullOrWhiteSpace(Main.worldName) ? "Unknown" : Main.worldName; } catch { }

        string sessionId = SessionStore.GenerateSessionId(DateTime.UtcNow);
        Aggregator.StartSession(
            sessionId,
            DateTime.UtcNow,
            worldName,
            ModRoster.Mods,
            ModRoster.ModlistHash,
            ModRoster.ModlistVersionHash,
            history);

        _ticksSincePublish = 0;
        _lastCheckpointTs = Stopwatch.GetTimestamp();
        PublishNow(cleanExit: false);
    }

    public override void PreUpdateEntities()
    {
        if (!_worldActive) return;
        ProbeStack.SampleAllocThisTick = (_allocSampleTick++ & 3) == 0;
        ReadWindowState(out bool hasFocus, out bool isPausedOrMenu);
        Collector.BeginTick(hasFocus, isPausedOrMenu);
    }

    public override void PostDrawInterface(SpriteBatch spriteBatch)
    {
        if (!_worldActive || Collector.IsPausedUnfocused) return;
        Collector.OnDrawFrame();
    }

    public override void PostUpdateEverything()
    {
        if (_deferredStartPending)
        {
            StartWorldSession();
            return;
        }
        if (!_worldActive || !Collector.TickOpen)
            return;

        long updateCount = 0;
        try { updateCount = (long)Main.GameUpdateCount; } catch { }

        TickFrame frame = Collector.EndTick(
            updateCount,
            string.IsNullOrEmpty(_lastContext.PrimaryBiome) ? "Forest" : _lastContext.Label,
            bossActive: !string.IsNullOrEmpty(_lastContext.ActiveBoss),
            out double harvestUs,
            out long probeCalls);

        // Only mutate usage/context counters on accepted gameplay frames (skip discarded alt-tab resume transitions).
        if (!frame.IsPausedOrSuspended)
            _lastContext = _context.SampleAndTrackUsage(Collector.Usage);

        // Never run the frequency governor on paused/alt-tab/hitch ticks (>100ms) where multiple draw frames
        // accumulated before Update resumed — prevents false auto-pausing of normal 1-per-frame hooks.
        int newlyPaused = 0;
        if (!frame.IsPausedOrSuspended && !Collector.IsPausedUnfocused && frame.RealFrameMs <= 100.0)
        {
            newlyPaused = Governor.EvaluateTick(
                Collector.LastTickHookCalls,
                Collector.LastTickLoaderSlotCalls,
                probeCalls,
                SelfHealth.MeasuredNsPerProbe,
                frameScale: Math.Max(1.0, frame.RealFrameMs / 16.667));
        }

        AutoPausedHookInfo[]? pausedSnap = newlyPaused > 0 ? Governor.SnapshotPaused() : null;
        if (newlyPaused > 0 && pausedSnap is not null)
        {
            AutoPausedHookInfo last = pausedSnap[^1];
            Mod.Logger.Info(
                $"[PerformanceProfiler] OverheadGovernor auto-paused {newlyPaused} high-frequency hook(s) (latest: {last.HookName}, {last.PeakCallsPerTick:N0} calls/tick, ~{last.EstimatedSavedMs:0.00} ms/t saved).");
        }

        SelfHealth.RecordTickHarvest(harvestUs, probeCalls, pausedSnap);

        int elapsedSec = (int)Math.Max(0, Collector.ActivePlaySeconds);
        bool rolledMinute = !frame.IsPausedOrSuspended && Aggregator.RecordTickForTimeline(
            frame,
            elapsedSec,
            _lastContext.PrimaryBiome,
            _lastContext.ActiveBoss,
            Memory.Snapshot().ManagedHeapMb,
            Collector.LastTickModMs,
            Collector.ModNames,
            Collector.SelfModId);

        if (rolledMinute)
            Memory.Sample(elapsedSec, _lastContext.ActiveEntityCount, recordMinute: true);

        // Publish immutable Volatile snapshot at 2 Hz (every 30 ticks) — lock-free HTTP reads.
        _ticksSincePublish++;
        if (_ticksSincePublish >= 30)
        {
            _ticksSincePublish = 0;
            Memory.Sample(elapsedSec, _lastContext.ActiveEntityCount, recordMinute: false);
            SessionDocument snap = PublishNow(cleanExit: false);

            // Atomic 60s JSON checkpoint on background thread (crash-safe, zero game-thread I/O).
            double sinceCheckpointSec = (Stopwatch.GetTimestamp() - _lastCheckpointTs) / (double)Stopwatch.Frequency;
            if (sinceCheckpointSec >= 60.0 && Interlocked.CompareExchange(ref _checkpointInFlight, 1, 0) == 0)
            {
                _lastCheckpointTs = Stopwatch.GetTimestamp();
                Task.Run(() =>
                {
                    try { PerformanceProfiler.Store?.SaveAtomic(snap); }
                    catch (Exception ex) { Mod.Logger.Warn($"[PerformanceProfiler] Checkpoint failed: {ex.Message}"); }
                    finally { Interlocked.Exchange(ref _checkpointInFlight, 0); }
                });
            }
        }
    }

    public override void PreSaveAndQuit()
    {
        // tML does not wrap PreSaveAndQuit in try/catch — guard strictly so world save can never fail.
        try { FinalizeSession(); } catch (Exception ex) { Mod.Logger.Warn($"[PerformanceProfiler] PreSaveAndQuit: {ex.Message}"); }
    }

    public override void OnWorldUnload()
    {
        try { FinalizeSession(); } catch (Exception ex) { Mod.Logger.Warn($"[PerformanceProfiler] OnWorldUnload: {ex.Message}"); }
    }

    public override void Unload()
    {
        Instance = null;
        ActiveUsage = null;
        _worldActive = false;
        _deferredStartPending = false;
    }

    private void FinalizeSession()
    {
        if (!_worldActive) return;
        _worldActive = false;
        ProbeStack.Enabled = false;
        PerModAttribution.Clear();
        ActiveUsage = null;

        SessionDocument finalDoc = PublishNow(cleanExit: true);
        SessionStore? store = PerformanceProfiler.Store;
        if (store is not null && finalDoc.DurationSeconds >= 5)
        {
            store.SaveAtomic(finalDoc);
            if (ModContent.GetInstance<ProfilerConfig>()?.AutoExportHtml == true)
            {
                string html = HtmlReportWriter.Render(finalDoc);
                store.SaveHtmlReport(finalDoc, html);
            }
        }
    }

    private SessionDocument PublishNow(bool cleanExit)
    {
        MemorySnapshot mem = Memory.Snapshot();
        double selfModMs = ModRoster.SelfModId >= 0 ? Collector.GetModAvgTotalMs(ModRoster.SelfModId) : 0.0;
        double nonSelfModMs = 0.0;
        for (int i = 0; i < ModRoster.Count; i++)
            if (i != ModRoster.SelfModId) nonSelfModMs += Collector.GetModAvgTotalMs(i);
        SelfHealth.UpdateAttributionIntegrity(nonSelfModMs, Collector.SessionAvgFrameMs, Collector.TotalTicks);

        SelfHealthSnapshot health = SelfHealth.Snapshot(mem.WorkingSetMb, selfModMs);
        return Aggregator.BuildAndPublishSnapshot(Collector, mem, health, _tmlRam, cleanExit);
    }

    private static void ReadWindowState(out bool hasFocus, out bool isPausedOrMenu)
    {
        try
        {
            if (Main.dedServ)
            {
                hasFocus = true;
                isPausedOrMenu = false;
                return;
            }
            hasFocus = Main.hasFocus;
            isPausedOrMenu = Main.gamePaused || Main.gameMenu;
        }
        catch
        {
            hasFocus = true;
            isPausedOrMenu = false;
        }
    }
}

/// <summary>Handles the F9 keybind and optional one-line world-join chat hint.</summary>
public sealed class ProfilerKeybindPlayer : ModPlayer
{
    public override void OnEnterWorld()
    {
        if (Main.dedServ || Player.whoAmI != Main.myPlayer)
            return;

        try
        {
            var cfg = ModContent.GetInstance<ProfilerConfig>();
            if (cfg is not null && !cfg.ShowJoinMessage)
                return;

            string msg = Language.GetTextValue("Mods.PerformanceProfiler.Chat.WorldJoinHint");
            if (string.IsNullOrWhiteSpace(msg) || msg == "Mods.PerformanceProfiler.Chat.WorldJoinHint")
                msg = "[Performance Profiler] Dashboard ready — press F9 or open Mod Configuration -> Performance Profiler -> Live Browser Dashboard.";

            Main.NewText(msg, new Color(167, 243, 208));
        }
        catch
        {
            // Never disrupt world entry over a chat hint.
        }
    }

    public override void ProcessTriggers(TriggersSet triggersSet)
    {
        if (PerformanceProfiler.OpenDashboardKeybind?.JustPressed == true)
            PerformanceProfiler.OpenDashboardInBrowser();
    }
}
