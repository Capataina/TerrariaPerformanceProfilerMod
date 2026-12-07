import type {
  HealthResponse,
  InsightsResponse,
  ModDetailResponse,
  ModlistDiffResponse,
  ModRow,
  ModsResponse,
  OverviewResponse,
  RecentSecond,
  SessionsResponse,
  StallDetailResponse,
  TimelineMinute,
} from './types';

function buildMockMods(): ModRow[] {
  const core: ModRow[] = [
    { name: 'CalamityMod', displayName: 'Calamity Mod', version: '2.0.5', archetype: 'Content', avgMs: 4.82, updateMs: 3.41, drawMs: 1.41, sharePct: 33.9, allocKbPerSec: 1240, ramMb: 612, stallCount: 1, spikeCount: 5, statusTag: 'Heavy', rosterTotal: 5831, dependsOn: ['Luminance'], requiredBy: ['CalamityVanities', 'InfernumMode'], sessionInteractions: 18420, lifetimeRuns: 6, lifetimeInteractions: 112400 },
    { name: 'CalamityVanities', displayName: "Calamity's Vanities", version: '11.0.13', archetype: 'Content', avgMs: 2.14, updateMs: 1.72, drawMs: 0.42, sharePct: 15.1, allocKbPerSec: 420, ramMb: 78, stallCount: 0, spikeCount: 2, statusTag: 'Drop?', rosterTotal: 1120, dependsOn: ['CalamityMod'], requiredBy: [], sessionInteractions: 0, lifetimeRuns: 6, lifetimeInteractions: 0 },
    { name: 'MagicStorage', displayName: 'Magic Storage', version: '0.6.0.4', archetype: 'Content', avgMs: 1.44, updateMs: 1.12, drawMs: 0.32, sharePct: 10.1, allocKbPerSec: 890, ramMb: 34, stallCount: 2, spikeCount: 4, statusTag: 'GC', rosterTotal: 94, dependsOn: ['SerousCommonLib'], requiredBy: [], sessionInteractions: 4120, lifetimeRuns: 6, lifetimeInteractions: 29400 },
    { name: 'FargosSouls', displayName: "Fargo's Souls Mod", version: '1.6.11', archetype: 'Content', avgMs: 1.28, updateMs: 0.89, drawMs: 0.39, sharePct: 9.0, allocKbPerSec: 180, ramMb: 142, stallCount: 0, spikeCount: 1, statusTag: 'Active', rosterTotal: 910, dependsOn: [], requiredBy: [], sessionInteractions: 840, lifetimeRuns: 6, lifetimeInteractions: 5200 },
    { name: 'ThoriumMod', displayName: 'Thorium Mod', version: '1.7.1.6', archetype: 'Content', avgMs: 0.94, updateMs: 0.78, drawMs: 0.16, sharePct: 6.6, allocKbPerSec: 95, ramMb: 285, stallCount: 0, spikeCount: 1, statusTag: 'Drop?', rosterTotal: 2940, dependsOn: [], requiredBy: [], sessionInteractions: 0, lifetimeRuns: 6, lifetimeInteractions: 0 },
    { name: 'RecipeBrowser', displayName: 'Recipe Browser', version: '0.10.6', archetype: 'Utility', avgMs: 0.48, updateMs: 0.14, drawMs: 0.34, sharePct: 3.4, allocKbPerSec: 110, ramMb: 22, stallCount: 0, spikeCount: 2, statusTag: 'Utility', rosterTotal: 0, dependsOn: [], requiredBy: [], sessionInteractions: 320, lifetimeRuns: 6, lifetimeInteractions: 1940 },
    { name: 'InfernumMode', displayName: 'Calamity Infernum', version: '2.0.1', archetype: 'Content', avgMs: 0.62, updateMs: 0.21, drawMs: 0.41, sharePct: 4.4, allocKbPerSec: 140, ramMb: 190, stallCount: 0, spikeCount: 0, statusTag: 'Active', rosterTotal: 214, dependsOn: ['CalamityMod', 'Luminance'], requiredBy: [], sessionInteractions: 620, lifetimeRuns: 4, lifetimeInteractions: 2100 },
    { name: 'Luminance', displayName: 'Luminance', version: '1.0.14', archetype: 'Utility', avgMs: 0.44, updateMs: 0.04, drawMs: 0.40, sharePct: 3.1, allocKbPerSec: 28, ramMb: 8, stallCount: 0, spikeCount: 0, statusTag: 'Utility', rosterTotal: 0, dependsOn: [], requiredBy: ['CalamityMod', 'InfernumMode'], sessionInteractions: 380, lifetimeRuns: 6, lifetimeInteractions: 2400 },
    { name: 'SerousCommonLib', displayName: 'SerousCommonLib', version: '1.0.7', archetype: 'Utility', avgMs: 0.19, updateMs: 0.06, drawMs: 0.13, sharePct: 1.3, allocKbPerSec: 18, ramMb: 6, stallCount: 0, spikeCount: 0, statusTag: 'Utility', rosterTotal: 0, dependsOn: [], requiredBy: ['MagicStorage'], sessionInteractions: 180, lifetimeRuns: 6, lifetimeInteractions: 920 },
    { name: 'StarsAbove', displayName: 'The Stars Above', version: '2.1.4', archetype: 'Content', avgMs: 0.54, updateMs: 0.42, drawMs: 0.12, sharePct: 3.8, allocKbPerSec: 65, ramMb: 164, stallCount: 0, spikeCount: 0, statusTag: 'Drop?', rosterTotal: 420, dependsOn: [], requiredBy: [], sessionInteractions: 0, lifetimeRuns: 5, lifetimeInteractions: 0 },
  ];

  // Add realistic tail up to 94 mods to test tail-collapse & scroll stability.
  for (let i = core.length; i < 94; i++) {
    const ms = Number((0.02 + ((94 - i) / 94) * 0.09).toFixed(3));
    core.push({
      name: `ModPackHelper${i}`,
      displayName: `ModPack Helper ${i}`,
      version: `1.${i % 9}.0`,
      archetype: i % 3 === 0 ? 'Utility' : 'Content',
      avgMs: ms,
      updateMs: Number((ms * 0.7).toFixed(3)),
      drawMs: Number((ms * 0.3).toFixed(3)),
      sharePct: Number(((ms / 14.2) * 100).toFixed(1)),
      allocKbPerSec: Number((ms * 18).toFixed(1)),
      ramMb: Number((2 + (i % 15)).toFixed(1)),
      stallCount: 0,
      spikeCount: 0,
      statusTag: i % 3 === 0 ? 'Utility' : i % 2 === 0 ? 'Active' : 'Light',
      rosterTotal: i % 3 === 0 ? 0 : 24 + i,
      sessionInteractions: i % 2 === 0 ? 120 + i : 4,
      lifetimeRuns: 6,
      lifetimeInteractions: i % 2 === 0 ? 800 + i * 3 : 20,
    });
  }
  return core;
}

const MOCK_MODS = buildMockMods();

const MOCK_TIMELINE: TimelineMinute[] = Array.from({ length: 42 }, (_, i) => {
  const isBoss = i >= 18 && i <= 23;
  const hasGc = i === 12 || i === 31;
  const hasFreeze = i === 21;
  const fps = hasFreeze ? 32.4 : hasGc ? 44.1 : isBoss ? 51.2 + (i % 3) : 58.6 + ((i % 4) * 0.3);
  return {
    minute: i,
    fps: Number(fps.toFixed(1)),
    frameMs: Number((1000 / Math.max(20, fps)).toFixed(2)),
    updateMs: Number((isBoss ? 12.1 : 9.4).toFixed(2)),
    drawMs: Number((isBoss ? 5.6 : 4.2).toFixed(2)),
    ramMb: Number((2910 + i * 5.2).toFixed(1)),
    biome: isBoss ? 'Brimstone Crag' : i > 28 ? 'Hallow' : 'Forest',
    boss: isBoss ? 'Supreme Calamitas' : null,
    stalls: hasGc || hasFreeze ? 1 : 0,
    spikes: isBoss ? 3 : hasGc ? 2 : 0,
    topMod: hasGc ? 'MagicStorage' : 'CalamityMod',
  };
});

const MOCK_RECENT_SECONDS: RecentSecond[] = Array.from({ length: 30 }, (_, i) => {
  const spike = i === 11 || i === 24;
  const updateMs = spike ? 14.8 : Number((6.2 + Math.sin(i * 0.45) * 1.4).toFixed(2));
  const drawMs = spike ? 6.4 : Number((3.1 + Math.cos(i * 0.35) * 0.7).toFixed(2));
  const vanillaMs = Number((2.2 + (i % 3) * 0.3).toFixed(2));
  const frameMs = Number((updateMs + drawMs + vanillaMs).toFixed(2));
  return {
    secondOffset: 4290 + i,
    fps: Number(Math.min(60, 1000 / Math.max(1, frameMs)).toFixed(1)),
    frameMs,
    updateMs,
    drawMs,
    vanillaMs,
    ramMb: Number((3112 + i * 0.55).toFixed(1)),
    allocKbPerSec: Number((spike ? 2480 : 620 + (i % 5) * 110).toFixed(1)),
    hasSpike: spike,
    hasStall: i === 24,
  };
});

export const MOCK_OVERVIEW: OverviewResponse = {
  state: 'live',
  isLive: true,
  paused: false,
  warming: false,
  degradedReason: null,
  overheadStatus: 'ok',
  estimatedProbeOverheadMs: 0.14,
  probeCallsPerTick: 1120,
  attributionWarning: null,
  autoPausedCount: 1,
  sessionId: '20261206-141000-live0001',
  worldName: 'CalamityDeath',
  durationSeconds: 4320,
  cleanExit: false,
  modCount: 94,
  summary: {
    medianFps: 58.2,
    p1Fps: 31.4,
    renderFps: 58.0,
    avgFrameMs: 14.2,
    p95FrameMs: 18.9,
    updateMs: 9.8,
    drawMs: 4.4,
    vanillaResidualMs: 2.1,
    stallCount: 3,
    gcStallCount: 2,
    freezeStallCount: 1,
    altTabsIgnored: 2,
    spikeCount: 14,
    ramStartMb: 2910,
    ramEndMb: 3128,
    workingSetMb: 3240,
    ramSlopeMbPerHr: 18.4,
    profilerSelfMs: 0.21,
    profilerRamMb: 9.4,
  },
  topMods: MOCK_MODS.slice(0, 6).map((m) => ({
    name: m.name,
    displayName: m.displayName,
    version: m.version,
    archetype: m.archetype,
    avgMs: m.avgMs,
    updateMs: m.updateMs,
    drawMs: m.drawMs,
    sharePct: m.sharePct,
    allocKbPerSec: m.allocKbPerSec,
    ramMb: m.ramMb,
    statusTag: m.statusTag,
    sessionInteractions: m.sessionInteractions,
    dependsOn: m.dependsOn,
    requiredBy: m.requiredBy,
    topHooks: [
      { name: `${m.name}System.PostUpdateEverything`, avgMs: Number((m.avgMs * 0.48).toFixed(3)), calls: 2400 },
      { name: `On.Main.DrawInterface (${m.name})`, avgMs: Number((m.drawMs * 0.65).toFixed(3)), calls: 2400 },
    ],
  })),
  topFindings: [
    {
      id: 'unused-CalamityVanities',
      category: 'UnusedOverhead',
      severity: 'red',
      confidence: 'high',
      modName: 'CalamityVanities',
      headline: "Disable Calamity's Vanities to save 2.1 ms/frame (+7.2 FPS)",
      summary: "You haven't used any of its items, bosses, or biomes across 6 runs (8.2h), yet it still runs in the background.",
      evidence: 'Archetype=Content (1,120 registered entries); 0 items/NPCs/biomes/bosses touched across 6 runs (29,520s); avg=2.14 ms/t.',
      action: "Turn off Calamity's Vanities in tModLoader → Workshop → Manage Mods if you aren't using its content.",
    },
    {
      id: 'interact-co-spike-MagicStorage-RecipeBrowser',
      category: 'Interactions',
      severity: 'orange',
      confidence: 'high',
      modName: 'MagicStorage',
      headline: 'Magic Storage + Recipe Browser lag together during 11 spikes',
      summary: 'Both mods surged at the exact same moment during crafting and storage searches.',
      evidence: 'Kind=co-spike; pair=(MagicStorage, RecipeBrowser); strength=3.40; samples=11.',
      action: 'Check Magic Storage and Recipe Browser configs for overlapping item search features, or test disabling one.',
    },
    {
      id: 'regression-prev',
      category: 'Interactions',
      severity: 'amber',
      confidence: 'high',
      modName: 'CalamityMod',
      headline: 'Recent mod changes dropped FPS 60 → 51 (-15%)',
      summary: 'Changes since previous session: +StarsAbove, ↑CalamityMod 2.0.4→2.0.5. Frame time rose 12.1 → 14.2 ms.',
      evidence: 'Prev=20261205-210000-prev0002 (93 mods); Cur=20261206-141000-live0001 (94 mods); Δframe=+17.4%.',
      action: 'Open the Sessions tab and compare your last two runs to pinpoint which added or updated mod caused the drop.',
    },
  ],
  totalFindings: 6,
  recentSeconds: MOCK_RECENT_SECONDS,
  timelineMinutes: MOCK_TIMELINE,
  recentStalls: [
    { id: 3, secondOffset: 1860, durationMs: 410, gcPauseMs: 392, cause: 'GC', context: 'Hallow · Day', culprits: [{ modName: 'MagicStorage', ms: 0, allocKb: 8420 }, { modName: 'CalamityMod', ms: 0, allocKb: 2110 }] },
    { id: 2, secondOffset: 1265, durationMs: 290, gcPauseMs: 0, cause: 'Freeze', context: 'Boss (Supreme Calamitas)', culprits: [{ modName: 'CalamityMod', ms: 241.5, allocKb: 420 }, { modName: 'InfernumMode', ms: 34.2, allocKb: 90 }] },
    { id: 1, secondOffset: 724, durationMs: 345, gcPauseMs: 320, cause: 'GC', context: 'Forest · Day', culprits: [{ modName: 'MagicStorage', ms: 0, allocKb: 6910 }, { modName: 'CalamityVanities', ms: 0, allocKb: 1420 }] },
  ],
};

export const MOCK_MODS_RESPONSE: ModsResponse = {
  isLive: true,
  sessionId: MOCK_OVERVIEW.sessionId,
  modCount: MOCK_MODS.length,
  mods: MOCK_MODS,
  interactions: [
    { modA: 'MagicStorage', modB: 'RecipeBrowser', kind: 'co-spike', strength: 3.4, count: 11, detail: 'Both surged 3.4× above normal on 11 lag spikes during crafting/storage searches', estimatedExtraMs: 4.1 },
    { modA: 'InfernumMode', modB: 'CalamityMod', kind: 'nested-call', strength: 0.42, count: 14280, detail: 'Calamity Infernum directly triggers Calamity Mod (0.4 ms/frame across 14,280 calls)', estimatedExtraMs: 0.42 },
    { modA: 'CalamityMod', modB: 'FargosSouls', kind: 'cross-session', strength: 2.3, count: 4, detail: 'Calamity Mod runs 2.3× heavier when Fargo’s Souls Mod is enabled (+2.7 ms/frame)', estimatedExtraMs: 2.72 },
  ],
};

export const MOCK_INSIGHTS_RESPONSE: InsightsResponse = {
  isLive: true,
  sessionId: MOCK_OVERVIEW.sessionId,
  warming: false,
  totalCount: 6,
  hiddenCount: 1,
  insights: [
    ...MOCK_OVERVIEW.topFindings!,
    {
      id: 'unused-ThoriumMod',
      category: 'UnusedOverhead',
      severity: 'red',
      confidence: 'high',
      modName: 'ThoriumMod',
      headline: 'Disable Thorium Mod to save 0.9 ms/frame',
      summary: "You haven't used any of its items, bosses, or biomes across 6 runs (8.2h), yet it still runs in the background.",
      evidence: 'Archetype=Content (2,940 registered entries); 0 items/NPCs/biomes/bosses touched across 6 runs.',
      action: "Turn off Thorium Mod in tModLoader → Workshop → Manage Mods if you aren't using its content.",
    },
    {
      id: 'gc-MagicStorage',
      category: 'LagAndMemory',
      severity: 'orange',
      confidence: 'high',
      modName: 'MagicStorage',
      headline: 'Magic Storage caused 2 memory stutters (worst 0.41s)',
      summary: 'Rapid memory churn from Magic Storage forced the game to pause briefly to clean up RAM.',
      evidence: 'GCStalls=2; top60TickAllocator=MagicStorage; worstPause=410.0 ms.',
      action: 'Check for a Magic Storage update, or lower its active search and crafting filter load.',
    },
    {
      id: 'draw-InfernumMode',
      category: 'LagAndMemory',
      severity: 'info',
      confidence: 'high',
      modName: 'InfernumMode',
      headline: 'Calamity Infernum is heavy on graphics (66% visual effects · 0.4 ms)',
      summary: 'Most of this mod’s cost comes from screen drawing and visual effects rather than world simulation.',
      evidence: 'Draw=0.41 ms/t vs Update=0.21 ms/t (66.1% draw).',
      action: 'Open Calamity Infernum Mod Config and turn down shaders, particles, or visual effects.',
    },
  ],
};

export const MOCK_HEALTH_RESPONSE: HealthResponse = {
  health: {
    healthy: true,
    degradedReason: null,
    matchedLoaderCount: 214,
    skippedLoaderCount: 0,
    matchedLoaders: ['SystemLoader.PreUpdateEntities', 'NPCLoader.AI', 'ItemLoader.UpdateInventory', 'TileLoader.PreDraw'],
    skippedLoaders: [],
    onDetourCount: 38,
    modCallCount: 12,
    activeLazyHookCount: 418,
    installRamDeltaMb: 9.4,
    installDurationMs: 142.3,
    harvestUsPerTick: 48.2,
    probeCallsPerTick: 1120,
    measuredNsPerProbe: 125.0,
    estimatedProbeOverheadMs: 0.14,
    totalSelfMs: 0.21,
    overheadStatus: 'ok',
    attributionRatio: 0.86,
    attributionWarning: null,
    autoPausedHooks: [
      {
        hookName: 'On.TileDrawing.DrawSingleTile (BetterBlending)',
        kind: 'On.*',
        peakCallsPerTick: 4412,
        estimatedSavedMs: 11.4,
        reason: 'Burst 4,412 calls/tick (limit 1,500)',
      },
    ],
    rssMb: 3240,
  },
  memory: {
    workingSetMb: 3240,
    managedHeapMb: 3128,
    slopeMbPerHour: 18.4,
    startHeapMb: 2910,
    minHeapMb: 2890,
    peakHeapMb: 3145,
    sampleCount: 42,
    reloadLeakSuspected: false,
    lastReloadDeltaMb: 4.1,
  },
  savedSessionCount: 14,
  storageBytes: 712_400,
  storageDir: '~/Library/Application Support/Terraria/tModLoader/PerformanceProfiler',
};

export const MOCK_SESSIONS_RESPONSE: SessionsResponse = {
  totalBytes: 712_400,
  sessions: [
    { sessionId: '20261206-141000-live0001', startedUtc: '2026-12-06T14:10:00Z', durationSeconds: 4320, worldName: 'CalamityDeath', modCount: 94, medianFps: 58.2, avgFrameMs: 14.2, stallCount: 3, cleanExit: false, isLive: true, fileBytes: 0 },
    { sessionId: '20261205-210000-prev0002', startedUtc: '2026-12-05T21:00:00Z', durationSeconds: 7500, worldName: 'CalamityDeath', modCount: 93, medianFps: 59.8, avgFrameMs: 12.1, stallCount: 1, cleanExit: true, isLive: false, fileBytes: 54200 },
    { sessionId: '20261204-193000-crsh0003', startedUtc: '2026-12-04T19:30:00Z', durationSeconds: 2640, worldName: 'CalamityDeath', modCount: 93, medianFps: 54.1, avgFrameMs: 15.8, stallCount: 6, cleanExit: false, isLive: false, fileBytes: 41800 },
  ],
};

export const MOCK_DIFF_RESPONSE: ModlistDiffResponse = {
  sessionAId: '20261205-210000-prev0002',
  sessionBId: '20261206-141000-live0001',
  fpsA: 59.8,
  fpsB: 58.2,
  fpsDeltaPct: -2.7,
  frameMsA: 12.1,
  frameMsB: 14.2,
  frameMsDeltaPct: 17.4,
  ramA: 2980,
  ramB: 3240,
  changes: [
    { name: 'CalamityMod', change: 'updated', oldVersion: '2.0.4', newVersion: '2.0.5', oldAvgMs: 4.02, newAvgMs: 4.82, deltaMs: 0.80 },
    { name: 'StarsAbove', change: 'added', oldVersion: null, newVersion: '2.1.4', oldAvgMs: 0, newAvgMs: 0.54, deltaMs: 0.54 },
    { name: 'OldLightMod', change: 'removed', oldVersion: '1.1.0', newVersion: null, oldAvgMs: 0.41, newAvgMs: 0, deltaMs: -0.41 },
  ],
};

export function getMockModDetail(modName: string): ModDetailResponse {
  const m = MOCK_MODS.find((x) => x.name === modName) ?? MOCK_MODS[0];
  return {
    mod: {
      ...m,
      idleAvgMs: Number((m.avgMs * 0.65).toFixed(2)),
      bossAvgMs: Number((m.avgMs * 2.15).toFixed(2)),
      usage: {
        itemsHeldTicks: m.sessionInteractions > 0 ? Math.floor(m.sessionInteractions * 0.5) : 0,
        equippedTicks: m.sessionInteractions > 0 ? Math.floor(m.sessionInteractions * 0.3) : 0,
        biomeTicks: m.sessionInteractions > 0 ? Math.floor(m.sessionInteractions * 0.15) : 0,
        itemsCreated: m.sessionInteractions > 0 ? 48 : 0,
        npcsSpawned: m.sessionInteractions > 0 ? 112 : 0,
        npcsKilled: m.sessionInteractions > 0 ? 34 : 0,
        bossesFought: m.name === 'CalamityMod' ? 2 : 0,
        buffsApplied: m.sessionInteractions > 0 ? 19 : 0,
        uiTicks: m.archetype === 'Utility' ? m.sessionInteractions : 0,
      },
      topHooks: [
        { name: `${m.name}System.PostUpdateEverything`, avgMs: Number((m.avgMs * 0.48).toFixed(2)), calls: 43200 },
        { name: `${m.name}GlobalNPC.AI`, avgMs: Number((m.avgMs * 0.28).toFixed(2)), calls: 312400 },
        { name: `${m.name}GlobalItem.UpdateInventory`, avgMs: Number((m.avgMs * 0.14).toFixed(2)), calls: 98100 },
        { name: `On.Main.DoDraw (${m.name})`, avgMs: Number((m.avgMs * 0.10).toFixed(2)), calls: 41800 },
      ],
    },
    sparkline: [
      { sessionId: 's1', date: '2026-12-01', avgMs: Number((m.avgMs * 0.82).toFixed(2)), version: m.version },
      { sessionId: 's2', date: '2026-12-02', avgMs: Number((m.avgMs * 0.88).toFixed(2)), version: m.version },
      { sessionId: 's3', date: '2026-12-04', avgMs: Number((m.avgMs * 0.94).toFixed(2)), version: m.version },
      { sessionId: 's4', date: '2026-12-05', avgMs: Number((m.avgMs * 0.91).toFixed(2)), version: m.version },
      { sessionId: 's5', date: '2026-12-06', avgMs: m.avgMs, version: m.version },
    ],
    insights: MOCK_INSIGHTS_RESPONSE.insights.filter((i) => i.modName === m.name),
    interactions: MOCK_MODS_RESPONSE.interactions.filter((x) => x.modA === m.name || x.modB === m.name),
  };
}

export function getMockStallDetail(id: number): StallDetailResponse {
  const s = MOCK_OVERVIEW.recentStalls?.find((x) => x.id === id) ?? MOCK_OVERVIEW.recentStalls![0];
  return { stall: s, altTabsIgnored: 2 };
}

export function getMockDiagnostics(opts: {
  includeMods: boolean;
  includeHealth: boolean;
  includeSession: boolean;
  includeEnvironment: boolean;
}) {
  const env = opts.includeEnvironment
    ? {
        modVersion: '1.0.0',
        tModLoaderVersion: '2026.2.3.1',
        dotNetRuntime: '.NET 8.0.11',
        osPlatform: 'macOS',
        osDescription: 'Darwin 25.0.0',
        osArchitecture: 'Arm64',
        cpuCores: 10,
        totalSystemRamGb: 32.0,
      }
    : null;

  const health = opts.includeHealth
    ? {
        ...MOCK_HEALTH_RESPONSE.health,
        workingSetMb: MOCK_HEALTH_RESPONSE.memory.workingSetMb,
        managedHeapMb: MOCK_HEALTH_RESPONSE.memory.managedHeapMb,
        slopeMbPerHour: MOCK_HEALTH_RESPONSE.memory.slopeMbPerHour,
      }
    : null;

  const mods = opts.includeMods
    ? MOCK_MODS.map((m) => ({
        name: m.name,
        displayName: m.displayName,
        version: m.version,
        archetype: m.archetype,
        isSelf: false,
        dependsOn: m.dependsOn ?? [],
        requiredBy: m.requiredBy ?? [],
      }))
    : null;

  const aliasMap = new Map<string, string>();
  const alias = (name: string) => {
    if (opts.includeMods) return name;
    let id = aliasMap.get(name);
    if (!id) {
      id = `Mod#${aliasMap.size + 1}`;
      aliasMap.set(name, id);
    }
    return id;
  };

  const session = opts.includeSession
    ? {
        sessionId: MOCK_OVERVIEW.sessionId,
        isLiveSession: true,
        durationSeconds: MOCK_OVERVIEW.durationSeconds,
        cleanExit: true,
        modCount: MOCK_MODS.length,
        summary: MOCK_OVERVIEW.summary,
        topMods: MOCK_MODS.slice(0, 15).map((m) => ({
          name: alias(m.name),
          version: opts.includeMods ? m.version : '[redacted]',
          archetype: m.archetype,
          avgMs: m.avgMs,
          updateMs: m.updateMs,
          drawMs: m.drawMs,
          sharePct: m.sharePct,
          allocKbPerSec: m.allocKbPerSec,
          ramMb: m.ramMb,
          stallCount: m.stallCount,
          statusTag: m.statusTag,
        })),
        topStalls: (MOCK_OVERVIEW.recentStalls ?? []).slice(0, 10).map((s) => ({
          ...s,
          context: opts.includeMods ? s.context : '[redacted]',
          culprits: s.culprits.map((c) => ({ ...c, modName: alias(c.modName) })),
        })),
        topInsights: MOCK_INSIGHTS_RESPONSE.insights.slice(0, 10).map((i) => ({
          category: i.category,
          severity: i.severity,
          confidence: i.confidence,
          modName: i.modName ? alias(i.modName) : null,
          headline: opts.includeMods ? i.headline : `${i.category} (${i.severity})`,
        })),
      }
    : null;

  const lines = ['Performance Profiler Bug Report Summary'];
  if (env) {
    lines.push(`Version: v${env.modVersion} | tML: ${env.tModLoaderVersion} | ${env.dotNetRuntime}`);
    lines.push(`System: ${env.osPlatform} (${env.osArchitecture}), ${env.cpuCores} cores, ${env.totalSystemRamGb} GB RAM`);
  } else {
    lines.push('System: [omitted by user]');
  }
  if (health && MOCK_HEALTH_RESPONSE.health) {
    const h = MOCK_HEALTH_RESPONSE.health;
    lines.push(
      `Health (live-session): ${h.overheadStatus ?? 'ok'} | Loaders: ${h.matchedLoaderCount} ok / ${h.skippedLoaderCount} skip | On.*: ${h.onDetourCount} | Self: ${(h.totalSelfMs ?? 0).toFixed(2)} ms/t | Auto-paused: ${(h.autoPausedHooks ?? []).length}`,
    );
  } else {
    lines.push('Health: [omitted-by-user]');
  }
  if (mods) {
    const preview = mods
      .slice(0, 8)
      .map((m) => `${m.name} ${m.version}`)
      .join(', ');
    lines.push(`Mods (${mods.length}): ${preview}${mods.length > 8 ? ` (+${mods.length - 8} more)` : ''}`);
  } else {
    lines.push('Mods: [omitted or no session]');
  }
  if (session && MOCK_OVERVIEW.summary) {
    const s = MOCK_OVERVIEW.summary;
    lines.push(
      `Session (live): ${MOCK_OVERVIEW.durationSeconds}s | FPS ${s.medianFps.toFixed(1)} (1% ${s.p1Fps.toFixed(1)}) | Frame ${s.avgFrameMs.toFixed(1)} ms | Stalls ${s.stallCount} | WorkingSet ${s.workingSetMb.toFixed(0)} MB`,
    );
    lines.push(
      `Top mods: ${session.topMods
        .slice(0, 3)
        .map((m) => `${m.name} ${m.avgMs.toFixed(1)}ms`)
        .join(', ')}`,
    );
  } else {
    lines.push('Session: [omitted or waiting]');
  }

  return {
    bundle: {
      schemaVersion: 1,
      generatedUtc: '2026-12-07T11:15:00.000Z',
      includedSections: opts,
      healthProvenance: opts.includeHealth ? 'live-session' : 'omitted-by-user',
      environment: env,
      health,
      mods,
      session,
    },
    plainTextSummary: lines.join('\n'),
  };
}
