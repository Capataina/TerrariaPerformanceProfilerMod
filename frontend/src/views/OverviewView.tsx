import { useState } from 'react';
import {
  AlertTriangle,
  ArrowRight,
  ChevronRight,
  Clock,
  Cpu,
  Gauge,
  MemoryStick,
  ShieldAlert,
  Zap,
} from 'lucide-react';
import type { OverviewResponse } from '../api/types';
import { Badge, formatDuration, severityTone, statusTagTone } from '../components/Badge';
import { Collapsible } from '../components/Collapsible';
import { LiveFrameStream } from '../components/LiveFrameStream';
import { MemoryTrendChart } from '../components/MemoryTrendChart';
import { SlidingTabs } from '../components/SlidingTabs';
import { TimelineChart } from '../components/TimelineChart';
import { ModInlinePanel } from '../panels/ModInlinePanel';
import { StallInlinePanel } from '../panels/StallInlinePanel';

interface OverviewViewProps {
  data: OverviewResponse | null;
  sessionId: string | null;
  refreshKey: number;
  onGoToInsights: () => void;
  onGoToMods: () => void;
  onJumpToMod: (modName: string) => void;
  onToggleHealth: () => void;
}

type ChartMode = 'fps' | 'memory';

const CHART_MODES = [
  { key: 'fps' as const, label: 'FPS Timeline', testId: 'chart-mode-fps' },
  { key: 'memory' as const, label: 'Memory & Churn', testId: 'chart-mode-memory' },
];

export function OverviewView({
  data,
  sessionId,
  refreshKey,
  onGoToInsights,
  onGoToMods,
  onJumpToMod,
  onToggleHealth,
}: OverviewViewProps) {
  const [expandedTopMods, setExpandedTopMods] = useState<Set<string>>(() => new Set());
  const [expandedFindings, setExpandedFindings] = useState<Set<string>>(() => new Set());
  const [expandedStalls, setExpandedStalls] = useState<Set<number>>(() => new Set());
  const [chartMode, setChartMode] = useState<ChartMode>('fps');

  const toggleTopMod = (name: string) =>
    setExpandedTopMods((prev) => {
      const next = new Set(prev);
      if (next.has(name)) next.delete(name);
      else next.add(name);
      return next;
    });

  const toggleFinding = (id: string) =>
    setExpandedFindings((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });

  const toggleStall = (id: number) =>
    setExpandedStalls((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });

  const selectStallFromChart = (id: number) => {
    setExpandedStalls((prev) => {
      const next = new Set(prev);
      next.add(id);
      return next;
    });
    const row = document.querySelector(`[data-testid="stall-row-${id}"]`);
    row?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  };

  if (!data || data.state === 'waiting' || !data.summary) {
    return (
      <div className="flex min-h-[340px] flex-col items-center justify-center rounded-xl border border-stone-200 bg-white p-8 text-center dark:border-stone-800 dark:bg-stone-900/60">
        <Gauge className="h-8 w-8 text-stone-400" />
        <h2 className="mt-3 text-base font-semibold text-stone-900 dark:text-stone-100">
          Waiting for a Terraria world to load
        </h2>
        <p className="mt-1 max-w-md text-xs text-stone-500 dark:text-stone-400">
          Enter any world in tModLoader and live telemetry will stream here automatically. Past runs are available in the Sessions tab.
        </p>
      </div>
    );
  }

  const s = data.summary;
  const findings = data.topFindings ?? [];
  const stalls = data.recentStalls ?? [];
  const topMods = data.topMods ?? [];
  const recentSeconds = data.recentSeconds ?? [];
  const fpsTone =
    s.medianFps >= 55
      ? 'text-emerald-600 dark:text-emerald-400'
      : s.medianFps >= 45
        ? 'text-amber-600 dark:text-amber-400'
        : 'text-red-600 dark:text-red-400';
  const ramStatus = s.ramSlopeMbPerHr >= 25 ? `+${s.ramSlopeMbPerHr.toFixed(0)} MB/hr` : 'Stable';

  // Stacked Frame Budget Bar proportions (Update + Draw + Vanilla + Self)
  const budgetTotal = Math.max(16.67, s.updateMs + s.drawMs + s.vanillaResidualMs + s.profilerSelfMs, s.avgFrameMs);
  const upPct = Math.min(100, (s.updateMs / budgetTotal) * 100);
  const drPct = Math.min(100 - upPct, (s.drawMs / budgetTotal) * 100);
  const vanPct = Math.min(100 - upPct - drPct, (s.vanillaResidualMs / budgetTotal) * 100);
  const selfPct = Math.min(100 - upPct - drPct - vanPct, (s.profilerSelfMs / budgetTotal) * 100);

  return (
    <div className="space-y-5">
      {/* Degraded / Self-Overhead / Attribution Parity / Warming Banners */}
      {data.degradedReason && (
        <div className="flex items-center gap-2.5 rounded-lg border border-red-300 bg-red-50 px-4 py-2.5 text-xs text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300">
          <AlertTriangle className="h-4 w-4 shrink-0" />
          <span>{data.degradedReason}</span>
        </div>
      )}

      {(data.overheadStatus === 'high' || data.overheadStatus === 'elevated') && (
        <button
          type="button"
          onClick={onToggleHealth}
          className={`btn-press flex w-full cursor-pointer items-center justify-between gap-2.5 rounded-lg border px-4 py-2.5 text-left text-xs ${
            data.overheadStatus === 'high'
              ? 'border-red-300 bg-red-50 text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300'
              : 'border-amber-300 bg-amber-50 text-amber-800 dark:border-amber-900 dark:bg-amber-950/50 dark:text-amber-300'
          }`}
        >
          <span className="flex items-center gap-2">
            <Zap className="h-4 w-4 shrink-0" />
            <span>
              <strong>Profiler overhead {data.overheadStatus}:</strong> estimated {s.profilerSelfMs.toFixed(2)} ms/t self-cost across{' '}
              {(data.probeCallsPerTick ?? 0).toLocaleString()} probes/tick.
            </span>
          </span>
          <span className="shrink-0 font-medium underline">Inspect Health →</span>
        </button>
      )}

      {data.attributionWarning && (
        <button
          type="button"
          onClick={onToggleHealth}
          className="btn-press flex w-full cursor-pointer items-center justify-between gap-2.5 rounded-lg border border-amber-300 bg-amber-50 px-4 py-2.5 text-left text-xs text-amber-800 dark:border-amber-900 dark:bg-amber-950/50 dark:text-amber-300"
        >
          <span className="flex items-center gap-2">
            <ShieldAlert className="h-4 w-4 shrink-0" />
            <span>{data.attributionWarning}</span>
          </span>
          <span className="shrink-0 font-medium underline">Diagnostics →</span>
        </button>
      )}

      {data.warming && (
        <div className="flex items-center gap-2.5 rounded-lg border border-amber-300/80 bg-amber-50 px-4 py-2.5 text-xs text-amber-800 dark:border-amber-900/80 dark:bg-amber-950/40 dark:text-amber-300">
          <Clock className="h-4 w-4 shrink-0" />
          <span>
            Calibrating baseline ({data.warmingRemainingSec ?? 0}s left) — live frame bars and mod costs are streaming now while verdicts wait for minute 1.
          </span>
        </div>
      )}

      {/* Row 1: 4 KPI Tiles */}
      <div className="grid grid-cols-1 gap-3.5 sm:grid-cols-2 lg:grid-cols-4">
        <div className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="flex items-center justify-between text-xs text-stone-500 dark:text-stone-400">
            <span>Update / Render FPS</span>
            <Gauge className="h-3.5 w-3.5" />
          </div>
          <div className={`num mt-1.5 text-2xl font-semibold tracking-tight ${fpsTone}`}>
            {s.medianFps.toFixed(0)} <span className="text-base font-normal text-stone-400">/ {s.renderFps.toFixed(0)}</span>
          </div>
          <div className="num mt-1 text-xs text-stone-500 dark:text-stone-400">
            1% low {s.p1Fps.toFixed(0)} FPS · {data.modCount ?? 0} mods
          </div>
        </div>

        <div className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="flex items-center justify-between text-xs text-stone-500 dark:text-stone-400">
            <span>Avg Frame Time</span>
            <Cpu className="h-3.5 w-3.5" />
          </div>
          <div className="num mt-1.5 text-2xl font-semibold tracking-tight text-stone-900 dark:text-stone-100">
            {s.avgFrameMs.toFixed(1)} <span className="text-sm font-normal text-stone-400">ms</span>
          </div>
          <div className="num mt-1 flex items-center gap-2 text-xs text-stone-500 dark:text-stone-400">
            <span className="text-blue-600 dark:text-blue-400">{s.updateMs.toFixed(1)}u</span>
            <span>·</span>
            <span className="text-purple-600 dark:text-purple-400">{s.drawMs.toFixed(1)}d</span>
            <span>·</span>
            <span>p95 {s.p95FrameMs.toFixed(1)}ms</span>
          </div>
        </div>

        <div className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="flex items-center justify-between text-xs text-stone-500 dark:text-stone-400">
            <span>Stalls &amp; Spikes</span>
            <AlertTriangle className="h-3.5 w-3.5" />
          </div>
          <div className="num mt-1.5 text-2xl font-semibold tracking-tight text-stone-900 dark:text-stone-100" data-testid="kpi-stalls">
            {s.stallCount} <span className="text-sm font-normal text-stone-400">stalls</span>
          </div>
          <div className="num mt-1 text-xs text-stone-500 dark:text-stone-400">
            {s.gcStallCount} GC · {s.freezeStallCount} freeze · {s.spikeCount} spikes
          </div>
        </div>

        <button
          type="button"
          onClick={onToggleHealth}
          className="btn-press cursor-pointer rounded-xl border border-stone-200 bg-white p-4 text-left hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900/70 dark:hover:border-stone-700"
        >
          <div className="flex items-center justify-between text-xs text-stone-500 dark:text-stone-400">
            <span>Process Memory</span>
            <MemoryStick className="h-3.5 w-3.5" />
          </div>
          <div className="num mt-1.5 text-2xl font-semibold tracking-tight text-stone-900 dark:text-stone-100">
            {(s.workingSetMb / 1024).toFixed(2)} <span className="text-sm font-normal text-stone-400">GB</span>
          </div>
          <div className="mt-1 flex items-center justify-between text-xs">
            <span className={s.ramSlopeMbPerHr >= 25 ? 'text-amber-600 dark:text-amber-400' : 'text-emerald-600 dark:text-emerald-400'}>
              {ramStatus}
            </span>
            <span className="text-stone-400">Health →</span>
          </div>
        </button>
      </div>

      {/* Row 2: Live 30s Frame Stream + Frame Budget Breakdown & Top 6 Mods */}
      <div className="grid grid-cols-1 gap-5 xl:grid-cols-12">
        <section className="flex flex-col rounded-xl border border-stone-200 bg-white p-4 xl:col-span-7 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Live 30s Frame Time Stream
            </h2>
            <span className="num text-[11px] text-stone-400">
              {data.isLive ? '1 Hz live' : 'Historical run'}
            </span>
          </div>
          <div className="flex-1">
            <LiveFrameStream seconds={recentSeconds} />
          </div>
        </section>

        <section className="flex flex-col rounded-xl border border-stone-200 bg-white p-4 xl:col-span-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Frame Budget &amp; Heaviest Mods
            </h2>
            <button
              type="button"
              onClick={onGoToMods}
              className="inline-flex cursor-pointer items-center gap-1 text-xs font-medium text-blue-600 hover:underline dark:text-blue-400"
            >
              All {data.modCount ?? 0} mods <ArrowRight className="h-3 w-3" />
            </button>
          </div>

          {/* Stacked Horizontal Frame Budget Bar */}
          <div className="mb-3 rounded-lg border border-stone-200/80 bg-stone-50/70 p-2.5 dark:border-stone-800/80 dark:bg-stone-950/50">
            <div className="flex h-2.5 w-full overflow-hidden rounded-full bg-stone-200 dark:bg-stone-800">
              <div className="bar-grow h-full bg-blue-500" style={{ width: `${upPct.toFixed(1)}%` }} title={`Mod Update ${s.updateMs.toFixed(2)}ms`} />
              <div className="bar-grow h-full bg-purple-500" style={{ width: `${drPct.toFixed(1)}%` }} title={`Mod Draw ${s.drawMs.toFixed(2)}ms`} />
              <div className="bar-grow h-full bg-stone-400 dark:bg-stone-600" style={{ width: `${vanPct.toFixed(1)}%` }} title={`Vanilla ${s.vanillaResidualMs.toFixed(2)}ms`} />
              <div className="bar-grow h-full bg-emerald-500" style={{ width: `${selfPct.toFixed(1)}%` }} title={`Self ${s.profilerSelfMs.toFixed(2)}ms`} />
            </div>
            <div className="num mt-2 flex flex-wrap items-center justify-between gap-2 text-[11px] text-stone-500 dark:text-stone-400">
              <span className="inline-flex items-center gap-1">
                <span className="h-1.5 w-1.5 rounded-full bg-blue-500" />
                Update {s.updateMs.toFixed(1)}ms
              </span>
              <span className="inline-flex items-center gap-1">
                <span className="h-1.5 w-1.5 rounded-full bg-purple-500" />
                Draw {s.drawMs.toFixed(1)}ms
              </span>
              <span className="inline-flex items-center gap-1">
                <span className="h-1.5 w-1.5 rounded-full bg-stone-400 dark:bg-stone-600" />
                Vanilla {s.vanillaResidualMs.toFixed(1)}ms
              </span>
              <span className="inline-flex items-center gap-1">
                <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" />
                Self {s.profilerSelfMs.toFixed(2)}ms
              </span>
            </div>
          </div>

          {/* Top 6 Mods with Multi-Open Inline Drawers */}
          {topMods.length === 0 ? (
            <div className="flex flex-1 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
              Measuring active mods...
            </div>
          ) : (
            <div className="divide-y divide-stone-100 overflow-hidden rounded-lg border border-stone-200/80 dark:divide-stone-800/80 dark:border-stone-800">
              {topMods.map((m) => {
                const open = expandedTopMods.has(m.name);
                return (
                  <div key={m.name}>
                    <button
                      type="button"
                      onClick={() => toggleTopMod(m.name)}
                      aria-expanded={open}
                      data-testid={`overview-mod-${m.name}`}
                      className="row-interactive flex w-full cursor-pointer items-center justify-between gap-2.5 px-3 py-2 text-left text-xs"
                    >
                      <div className="flex min-w-0 items-center gap-2">
                        <ChevronRight className={`chevron-rot h-3.5 w-3.5 shrink-0 text-stone-400 ${open ? 'rotate-90 text-stone-700 dark:text-stone-200' : ''}`} />
                        <span className="truncate font-medium text-stone-900 dark:text-stone-100">{m.displayName}</span>
                        <Badge tone={statusTagTone(m.statusTag)}>{m.statusTag}</Badge>
                      </div>
                      <div className="num flex shrink-0 items-center gap-2.5">
                        <span className="text-[11px] text-stone-400">{m.sharePct.toFixed(0)}%</span>
                        <span className="font-medium text-stone-900 dark:text-stone-100">{m.avgMs.toFixed(2)} ms</span>
                      </div>
                    </button>
                    <Collapsible open={open}>
                      <ModInlinePanel modName={m.name} sessionId={sessionId} refreshKey={refreshKey} compact />
                    </Collapsible>
                  </div>
                );
              })}
            </div>
          )}
        </section>
      </div>

      {/* Row 3: Top Findings with Inline Multi-Open Expanders */}
      <section className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
        <div className="mb-3 flex items-center justify-between">
          <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
            Top Findings
          </h2>
          {(data.totalFindings ?? 0) > 0 && (
            <button
              type="button"
              onClick={onGoToInsights}
              className="inline-flex cursor-pointer items-center gap-1 text-xs font-medium text-blue-600 hover:underline dark:text-blue-400"
            >
              View all {data.totalFindings} <ArrowRight className="h-3 w-3" />
            </button>
          )}
        </div>
        {findings.length === 0 ? (
          <p className="text-xs text-stone-500 dark:text-stone-400">
            {data.warming ? 'Calibrating first minute...' : 'No performance issues detected so far — your modlist is running clean.'}
          </p>
        ) : (
          <div className="divide-y divide-stone-200/80 dark:divide-stone-800/80">
            {findings.map((f) => {
              const open = expandedFindings.has(f.id);
              return (
                <div key={f.id} className="first:pt-0">
                  <button
                    type="button"
                    onClick={() => toggleFinding(f.id)}
                    aria-expanded={open}
                    className="row-interactive flex w-full cursor-pointer flex-wrap items-center justify-between gap-3 rounded-lg px-2 py-2.5 text-left"
                  >
                    <div className="flex min-w-0 items-start gap-2.5">
                      <ChevronRight className={`chevron-rot mt-0.5 h-3.5 w-3.5 shrink-0 text-stone-400 ${open ? 'rotate-90 text-stone-700 dark:text-stone-200' : ''}`} />
                      <Badge tone={severityTone(f.severity)}>{f.severity === 'red' ? 'High' : f.severity === 'orange' ? 'Med' : 'Watch'}</Badge>
                      <div className="min-w-0">
                        <div className="text-sm font-medium text-stone-900 dark:text-stone-100">{f.headline}</div>
                        <div className="text-xs text-stone-500 dark:text-stone-400">{f.summary}</div>
                      </div>
                    </div>
                    <span className="shrink-0 text-[11px] font-medium text-stone-400">
                      {open ? 'Hide details' : 'Details'}
                    </span>
                  </button>
                  <Collapsible open={open}>
                    <div className="mb-2 space-y-2 rounded-lg border border-stone-200/80 bg-stone-50/70 p-3 dark:border-stone-800/80 dark:bg-stone-950/40">
                      <p className="num text-[11px] text-stone-600 dark:text-stone-300">{f.evidence}</p>
                      {f.modName && (
                        <ModInlinePanel modName={f.modName} sessionId={sessionId} refreshKey={refreshKey} compact />
                      )}
                    </div>
                  </Collapsible>
                </div>
              );
            })}
          </div>
        )}
      </section>

      {/* Row 4: Session Timeline / Memory Toggle + Recent Stalls (Inline Multi-Open Forensics) */}
      <div className="grid grid-cols-1 gap-5 xl:grid-cols-12">
        <section className="rounded-xl border border-stone-200 bg-white p-4 xl:col-span-7 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <div>
              <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Session Trend · {data.worldName}
              </h2>
              <span className="num text-[11px] text-stone-400">{formatDuration(data.durationSeconds ?? 0)} elapsed</span>
            </div>

            <SlidingTabs
              options={CHART_MODES}
              value={chartMode}
              onChange={setChartMode}
              ariaLabel="Session chart mode"
              size="sm"
              variant="subtle"
            />
          </div>

          <div key={chartMode} className="view-stage">
            {chartMode === 'fps' ? (
              <TimelineChart
                minutes={data.timelineMinutes ?? []}
                stalls={stalls}
                onSelectStall={selectStallFromChart}
              />
            ) : (
              <MemoryTrendChart minutes={data.timelineMinutes ?? []} recentSeconds={recentSeconds} />
            )}
          </div>
        </section>

        <section className="rounded-xl border border-stone-200 bg-white p-4 xl:col-span-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Recent Stalls &amp; Freezes
            </h2>
            <span className="text-[11px] text-stone-400">
              {expandedStalls.size > 0 ? `${expandedStalls.size} expanded` : 'Click rows to inspect inline'}
            </span>
          </div>
          {stalls.length === 0 ? (
            <div className="flex h-44 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
              0 stalls recorded ({s.altTabsIgnored} alt-tabs ignored)
            </div>
          ) : (
            <div className="max-h-72 overflow-y-auto rounded-lg border border-stone-200/80 dark:border-stone-800">
              <div className="divide-y divide-stone-100 dark:divide-stone-800/80">
                {stalls.map((st) => {
                  const open = expandedStalls.has(st.id);
                  return (
                    <div key={st.id}>
                      <button
                        type="button"
                        onClick={() => toggleStall(st.id)}
                        aria-expanded={open}
                        data-testid={`stall-row-${st.id}`}
                        className="row-interactive grid w-full cursor-pointer grid-cols-[16px_54px_56px_64px_1fr] items-center gap-2 px-3 py-2 text-left text-xs"
                      >
                        <ChevronRight className={`chevron-rot h-3.5 w-3.5 text-stone-400 ${open ? 'rotate-90 text-stone-700 dark:text-stone-200' : ''}`} />
                        <span className="num text-stone-500 dark:text-stone-400">{formatDuration(st.secondOffset)}</span>
                        <span>
                          <Badge tone={st.cause === 'GC' ? 'purple' : 'red'}>{st.cause}</Badge>
                        </span>
                        <span className="num text-right font-medium text-stone-900 dark:text-stone-100">
                          {st.durationMs.toFixed(0)} ms
                        </span>
                        <span className="truncate pl-1 text-stone-700 dark:text-stone-300">
                          {st.culprits[0]?.modName ?? '—'}
                        </span>
                      </button>

                      <Collapsible open={open}>
                        <StallInlinePanel
                          stall={st}
                          altTabsIgnored={s.altTabsIgnored}
                          onJumpToMod={onJumpToMod}
                        />
                      </Collapsible>
                    </div>
                  );
                })}
              </div>
            </div>
          )}
        </section>
      </div>
    </div>
  );
}
