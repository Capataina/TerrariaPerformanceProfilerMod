export interface SessionSummary {
  medianFps: number;
  p1Fps: number;
  renderFps: number;
  avgFrameMs: number;
  p95FrameMs: number;
  updateMs: number;
  drawMs: number;
  vanillaResidualMs: number;
  stallCount: number;
  gcStallCount: number;
  freezeStallCount: number;
  altTabsIgnored: number;
  spikeCount: number;
  ramStartMb: number;
  ramEndMb: number;
  workingSetMb: number;
  ramSlopeMbPerHr: number;
  profilerSelfMs: number;
  profilerRamMb: number;
}

export interface Culprit {
  modName: string;
  ms: number;
  allocKb: number;
}

export interface StallItem {
  id: number;
  secondOffset: number;
  durationMs: number;
  gcPauseMs: number;
  cause: 'GC' | 'Freeze' | 'LongFrame' | string;
  context: string;
  culprits: Culprit[];
}

export interface TimelineMinute {
  minute: number;
  fps: number;
  frameMs: number;
  updateMs: number;
  drawMs: number;
  ramMb: number;
  biome: string;
  boss: string | null;
  stalls: number;
  spikes: number;
  topMod: string | null;
}

export interface RecentSecond {
  secondOffset: number;
  fps: number;
  frameMs: number;
  updateMs: number;
  drawMs: number;
  vanillaMs: number;
  ramMb: number;
  allocKbPerSec: number;
  hasSpike: boolean;
  hasStall: boolean;
}

export interface TopModSummary {
  name: string;
  displayName: string;
  version: string;
  archetype: string;
  avgMs: number;
  updateMs: number;
  drawMs: number;
  sharePct: number;
  allocKbPerSec: number;
  ramMb: number;
  statusTag: string;
  sessionInteractions: number;
  topHooks: HookCost[];
  dependsOn?: string[];
  requiredBy?: string[];
}

export interface AutoPausedHook {
  hookName: string;
  kind: string;
  peakCallsPerTick: number;
  estimatedSavedMs: number;
  reason: string;
}

export interface InsightItem {
  id: string;
  category: 'UnusedOverhead' | 'Interactions' | 'LagAndMemory' | string;
  severity: 'red' | 'orange' | 'amber' | 'info' | string;
  confidence: 'high' | 'medium' | 'low' | string;
  modName: string | null;
  headline: string;
  summary: string;
  evidence: string;
  action?: string;
}

export interface OverviewResponse {
  state: 'live' | 'paused' | 'historical' | 'waiting';
  isLive: boolean;
  paused: boolean;
  warming: boolean;
  warmingRemainingSec?: number;
  degradedReason?: string | null;
  overheadStatus?: 'ok' | 'elevated' | 'high' | string;
  estimatedProbeOverheadMs?: number;
  probeCallsPerTick?: number;
  attributionWarning?: string | null;
  autoPausedCount?: number;
  sessionId?: string;
  worldName?: string;
  durationSeconds?: number;
  cleanExit?: boolean;
  modCount?: number;
  summary?: SessionSummary;
  topMods?: TopModSummary[];
  topFindings?: InsightItem[];
  totalFindings?: number;
  recentSeconds?: RecentSecond[];
  timelineMinutes?: TimelineMinute[];
  recentStalls?: StallItem[];
}

export interface ModRow {
  name: string;
  displayName: string;
  version: string;
  archetype: 'Content' | 'Utility' | string;
  avgMs: number;
  updateMs: number;
  drawMs: number;
  sharePct: number;
  allocKbPerSec: number;
  ramMb: number;
  stallCount: number;
  spikeCount: number;
  statusTag: 'Drop?' | 'Heavy' | 'GC' | 'Active' | 'Utility' | 'Light' | 'Warming' | string;
  rosterTotal: number;
  dependsOn?: string[];
  requiredBy?: string[];
  sessionInteractions: number;
  lifetimeRuns: number;
  lifetimeInteractions: number;
}

export interface InteractionItem {
  modA: string;
  modB: string;
  kind: 'co-spike' | 'nested-call' | 'cross-session' | string;
  strength: number;
  count: number;
  detail: string;
  estimatedExtraMs?: number;
}

export interface ModsResponse {
  isLive: boolean;
  sessionId?: string;
  modCount: number;
  mods: ModRow[];
  interactions: InteractionItem[];
}

export interface ModUsage {
  itemsHeldTicks: number;
  equippedTicks: number;
  biomeTicks: number;
  itemsCreated: number;
  npcsSpawned: number;
  npcsKilled: number;
  bossesFought: number;
  buffsApplied: number;
  uiTicks: number;
}

export interface HookCost {
  name: string;
  avgMs: number;
  calls: number;
}

export interface ModDetailResponse {
  mod: {
    name: string;
    displayName: string;
    version: string;
    archetype: string;
    avgMs: number;
    updateMs: number;
    drawMs: number;
    sharePct: number;
    allocKbPerSec: number;
    ramMb: number;
    stallCount: number;
    spikeCount: number;
    idleAvgMs: number;
    bossAvgMs: number;
    rosterTotal: number;
    statusTag: string;
    usage: ModUsage;
    topHooks: HookCost[];
    dependsOn?: string[];
    requiredBy?: string[];
  };
  sparkline: { sessionId: string; date: string; avgMs: number; version: string }[];
  insights: InsightItem[];
  interactions: InteractionItem[];
}

export interface StallDetailResponse {
  stall: StallItem;
  altTabsIgnored: number;
}

export interface InsightsResponse {
  isLive: boolean;
  sessionId?: string;
  warming: boolean;
  totalCount: number;
  hiddenCount: number;
  insights: InsightItem[];
}

export interface HealthResponse {
  health: {
    healthy: boolean;
    degradedReason: string | null;
    matchedLoaderCount: number;
    skippedLoaderCount: number;
    matchedLoaders: string[];
    skippedLoaders: string[];
    onDetourCount: number;
    modCallCount: number;
    activeLazyHookCount: number;
    installRamDeltaMb: number;
    installDurationMs: number;
    harvestUsPerTick: number;
    probeCallsPerTick: number;
    measuredNsPerProbe?: number;
    estimatedProbeOverheadMs?: number;
    totalSelfMs?: number;
    overheadStatus?: 'ok' | 'elevated' | 'high' | string;
    attributionRatio?: number;
    attributionWarning?: string | null;
    autoPausedHooks?: AutoPausedHook[];
    rssMb: number;
  } | null;
  memory: {
    workingSetMb: number;
    managedHeapMb: number;
    slopeMbPerHour: number;
    startHeapMb: number;
    minHeapMb: number;
    peakHeapMb: number;
    sampleCount: number;
    reloadLeakSuspected: boolean;
    lastReloadDeltaMb: number;
  };
  savedSessionCount: number;
  storageBytes: number;
  storageDir?: string;
}

export interface SessionListItem {
  sessionId: string;
  startedUtc: string;
  durationSeconds: number;
  worldName: string;
  modCount: number;
  medianFps: number;
  avgFrameMs: number;
  stallCount: number;
  cleanExit: boolean;
  isLive: boolean;
  fileBytes: number;
}

export interface SessionsResponse {
  sessions: SessionListItem[];
  totalBytes: number;
}

export interface ModDiffEntry {
  name: string;
  change: 'added' | 'removed' | 'updated' | 'shifted' | string;
  oldVersion: string | null;
  newVersion: string | null;
  oldAvgMs: number;
  newAvgMs: number;
  deltaMs: number;
}

export interface ModlistDiffResponse {
  sessionAId: string;
  sessionBId: string;
  fpsA: number;
  fpsB: number;
  fpsDeltaPct: number;
  frameMsA: number;
  frameMsB: number;
  frameMsDeltaPct: number;
  ramA: number;
  ramB: number;
  changes: ModDiffEntry[];
}

export interface DiagnosticExportOptions {
  includeMods: boolean;
  includeHealth: boolean;
  includeSession: boolean;
  includeEnvironment: boolean;
}

export interface DiagnosticExportResponse {
  bundle: {
    schemaVersion: number;
    generatedUtc: string;
    includedSections: DiagnosticExportOptions;
    environment: {
      modVersion: string;
      tModLoaderVersion: string;
      dotNetRuntime: string;
      osPlatform: string;
      osDescription: string;
      osArchitecture: string;
      cpuCores: number;
      totalSystemRamGb: number | null;
    } | null;
    health: Record<string, unknown> | null;
    mods: Array<{
      name: string;
      displayName: string;
      version: string;
      archetype: string;
      isSelf: boolean;
      dependsOn: string[];
      requiredBy: string[];
    }> | null;
    session: Record<string, unknown> | null;
  };
  plainTextSummary: string;
}
