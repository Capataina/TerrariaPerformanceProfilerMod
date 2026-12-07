import { useState } from 'react';
import {
  AlertTriangle,
  ArrowRight,
  CheckCircle2,
  ChevronRight,
  Clock,
  Cpu,
  Gauge,
  MemoryStick,
  ShieldAlert,
  Wrench,
  Zap,
} from 'lucide-react';
import type { OverviewResponse } from '../api/types';
import {
  Badge,
  formatDuration,
  formatFreezeMs,
  playerCauseLabel,
  playerStatusLabel,
  severityTone,
  statusTagTone,
} from '../components/Badge';
import { Collapsible } from '../components/Collapsible';
import { MemoryTrendChart } from '../components/MemoryTrendChart';
import { SlidingTabs } from '../components/SlidingTabs';
import { TimelineChart } from '../components/TimelineChart';
import { ModInlinePanel } from '../panels/ModInlinePanel';
import { StallInlinePanel } from '../panels/StallInlinePanel';

interface OverviewViewProps {
  data: OverviewResponse | null;
  sessionId: string | null;
  refreshKey: number;
  modDisplayNames?: Record<string, string>;
  onGoToInsights: () => void;
  onGoToMods: () => void;
  onJumpToMod: (modName: string) => void;
  onToggleHealth: () => void;
}

type ChartMode = 'fps' | 'memory';

const CHART_MODES = [
  { key: 'fps' as const, label: 'FPS Over Time', testId: 'chart-mode-fps' },
  { key: 'memory' as const, label: 'Memory Over Time', testId: 'chart-mode-memory' },
];

export function OverviewView({
  data,
  sessionId,
  refreshKey,
  modDisplayNames = {},
  onGoToInsights,
  onGoToMods,
  onJumpToMod,
  onToggleHealth,
}: OverviewViewProps) {
  const [expandedTopMods, setExpandedTopMods] = useState<Set<string>>(() => new Set());
  const [expandedFindings, setExpandedFindings] = useState<Set<string>>(() => new Set());
  const [expandedStalls, setExpandedStalls] = useState<Set<number>>(() => new Set());
  const [pulsedStallId, setPulsedStallId] = useState<number | null>(null);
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
    setPulsedStallId(id);
    window.setTimeout(() => setPulsedStallId((cur) => (cur === id ? null : cur)), 1400);
    window.requestAnimationFrame(() => {
      const row = document.querySelector(`[data-testid="stall-row-${id}"]`);
      row?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    });
  };

  if (!data || data.state === 'waiting' || !data.summary) {
    return (
      <div className="flex min-h-[340px] flex-col items-center justify-center rounded-xl border border-stone-200 bg-white p-8 text-center dark:border-stone-800 dark:bg-stone-900/60">
        <Gauge className="h-8 w-8 text-stone-400" />
        <h2 className="mt-3 text-base font-semibold text-stone-900 dark:text-stone-100">
          Waiting for a Terraria world to load
        </h2>
        <p className="mt-1 max-w-md text-xs text-stone-500 dark:text-stone-400">
          Enter any world in tModLoader and live performance advice will appear here automatically. Past runs are saved in the Sessions tab.
        </p>
      </div>
    );
  }

  const s = data.summary;
  const findings = data.topFindings ?? [];
  const stalls = data.recentStalls ?? [];
  const topMods = data.topMods ?? [];
  const recentSeconds = data.recentSeconds ?? [];

  const fpsVerdict = s.medianFps >= 55 ? 'Smooth' : s.medianFps >= 40 ? 'Choppy' : 'Slow-Mo';
  const fpsTone = s.medianFps >= 55 ? 'emerald' : s.medianFps >= 40 ? 'amber' : 'red';
  const fpsTextTone =
    s.medianFps >= 55
      ? 'text-emerald-600 dark:text-emerald-400'
      : s.medianFps >= 40
        ? 'text-amber-600 dark:text-amber-400'
        : 'text-red-600 dark:text-red-400';
  const fpsBarColor = s.medianFps >= 55 ? 'bg-emerald-500' : s.medianFps >= 40 ? 'bg-amber-500' : 'bg-red-500';
  const fpsFillPct = Math.min(100, (s.medianFps / 60) * 100);

  const budgetPct = Math.round((s.avgFrameMs / 16.67) * 100);
  const budgetFillPct = Math.min(100, budgetPct);
  const budgetBarColor = budgetPct <= 95 ? 'bg-emerald-500' : budgetPct <= 130 ? 'bg-amber-500' : 'bg-red-500';
  const budgetBadgeTone = budgetPct <= 95 ? 'emerald' : budgetPct <= 130 ? 'amber' : 'red';
  const budgetLabel = budgetPct <= 95 ? 'Within target' : budgetPct <= 130 ? 'Heavy' : 'Overloaded';

  const worstStallMs = stalls.length > 0 ? Math.max(...stalls.map((st) => st.durationMs)) : 0;
  const ramClimbing = s.ramSlopeMbPerHr >= 25;
  const maxModMs = Math.max(0.5, ...topMods.map((m) => m.avgMs));

  return (
    <div className="space-y-5">
      {/* System Integrity / Self-Overhead / Warming Alerts */}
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
              <strong>Profiler overhead is {data.overheadStatus}:</strong> estimated {s.profilerSelfMs.toFixed(2)} ms/frame self-cost.
            </span>
          </span>
          <span className="shrink-0 font-medium underline">Open Health →</span>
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
          <span className="shrink-0 font-medium underline">Inspect →</span>
        </button>
      )}

      {data.paused && (
        <div
          data-testid="paused-banner"
          className="flex items-center gap-2.5 rounded-lg border border-stone-300/90 bg-stone-100/90 px-4 py-2.5 text-xs text-stone-700 dark:border-stone-700 dark:bg-stone-900/90 dark:text-stone-300"
        >
          <Clock className="h-4 w-4 shrink-0 text-amber-500" />
          <span>
            <strong>Terraria is paused or unfocused</strong> — live numbers are held at your last active frame. Alt-tab time is automatically excluded from FPS, Frame Budget, and freezes.
          </span>
        </div>
      )}

      {data.warming && (
        <div className="flex items-center gap-2.5 rounded-lg border border-amber-300/80 bg-amber-50 px-4 py-2.5 text-xs text-amber-800 dark:border-amber-900/80 dark:bg-amber-950/40 dark:text-amber-300">
          <Clock className="h-4 w-4 shrink-0" />
          <span>
            Learning your world ({data.warmingRemainingSec ?? 0}s left) — live FPS and lag sources are updating now; recommendations appear after minute 1.
          </span>
        </div>
      )}

      {/* HERO: What You Should Do (Actionable Player Recommendations Right At The Top) */}
      <section
        className="rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70"
        data-testid="recommendations-hero"
      >
        <div className="mb-3.5 flex items-center justify-between gap-2">
          <div>
            <h2 className="text-sm font-semibold text-stone-900 dark:text-stone-100">What You Should Do</h2>
            <p className="text-xs text-stone-500 dark:text-stone-400">
              {findings.length > 0
                ? 'Top changes that will actually improve your framerate and reduce freezes'
                : data.warming
                  ? 'Gathering 60 seconds of play before suggesting changes'
                  : 'Your modpack looks healthy right now'}
            </p>
          </div>
          {(data.totalFindings ?? 0) > 0 && (
            <button
              type="button"
              onClick={onGoToInsights}
              className="inline-flex cursor-pointer items-center gap-1 rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
            >
              All {data.totalFindings} recommendations <ArrowRight className="h-3 w-3" />
            </button>
          )}
        </div>

        {findings.length === 0 ? (
          <div className="flex items-center gap-3 rounded-lg border border-emerald-200/80 bg-emerald-50/60 px-4 py-3 text-xs text-emerald-800 dark:border-emerald-900/70 dark:bg-emerald-950/30 dark:text-emerald-300">
            <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-500" />
            <span>
              {data.warming
                ? 'Measuring baseline for the first minute so we never give false advice...'
                : `Everything looks smooth (${s.medianFps.toFixed(0)} FPS) — no mods need to be removed or tweaked right now.`}
            </span>
          </div>
        ) : (
          <div className="space-y-3">
            {findings.map((f) => {
              const open = expandedFindings.has(f.id);
              const borderAccent =
                f.severity === 'red'
                  ? 'border-l-red-500'
                  : f.severity === 'orange'
                    ? 'border-l-orange-500'
                    : 'border-l-amber-500';
              const priorityLabel =
                f.severity === 'red' ? 'High Impact' : f.severity === 'orange' ? 'Recommended' : 'Worth Checking';

              return (
                <div
                  key={f.id}
                  className={`overflow-hidden rounded-lg border border-stone-200/90 border-l-[3px] bg-stone-50/50 dark:border-stone-800 dark:bg-stone-950/40 ${borderAccent}`}
                >
                  <button
                    type="button"
                    onClick={() => toggleFinding(f.id)}
                    aria-expanded={open}
                    className="row-interactive flex w-full cursor-pointer flex-col gap-2.5 px-4 py-3.5 text-left"
                  >
                    <div className="flex w-full items-start justify-between gap-3">
                      <div className="flex min-w-0 items-start gap-2.5">
                        <ChevronRight
                          className={`chevron-rot mt-0.5 h-4 w-4 shrink-0 text-stone-400 ${
                            open ? 'rotate-90 text-stone-800 dark:text-stone-100' : ''
                          }`}
                        />
                        <div className="min-w-0 space-y-0.5">
                          <div className="flex flex-wrap items-center gap-2">
                            <Badge tone={severityTone(f.severity)}>{priorityLabel}</Badge>
                            <span className="text-sm font-semibold text-stone-900 dark:text-stone-100">{f.headline}</span>
                          </div>
                          <p className="text-xs text-stone-600 dark:text-stone-400">{f.summary}</p>
                        </div>
                      </div>
                      <span className="shrink-0 text-xs font-medium text-stone-400">{open ? 'Hide' : 'Details'}</span>
                    </div>

                    {f.action && (
                      <div className="ml-6 flex items-center gap-2 rounded-md border border-stone-200/80 bg-white px-3 py-1.5 text-xs text-stone-800 dark:border-stone-800 dark:bg-stone-900/80 dark:text-stone-200">
                        <Wrench className="h-3.5 w-3.5 shrink-0 text-emerald-600 dark:text-emerald-400" />
                        <span>
                          <strong className="font-semibold text-stone-900 dark:text-stone-100">Do this:</strong> {f.action}
                        </span>
                      </div>
                    )}
                  </button>

                  <Collapsible open={open}>
                    <div className="space-y-2 border-t border-stone-200/80 bg-white/70 p-3.5 dark:border-stone-800/80 dark:bg-stone-950/60">
                      <p className="num text-[11px] text-stone-500 dark:text-stone-400">Technical proof: {f.evidence}</p>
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

      {/* Row 1: 4 Big, Filled Player Health Cards (zero empty void) */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {/* Card 1: Game Speed */}
        <div className="flex flex-col justify-between gap-3 rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="flex items-center justify-between">
            <span className="flex items-center gap-1.5 text-xs font-medium text-stone-500 dark:text-stone-400">
              <Gauge className="h-3.5 w-3.5" /> Game Speed
            </span>
            <Badge tone={fpsTone}>{fpsVerdict}</Badge>
          </div>
          <div className="flex items-baseline gap-2">
            <span className={`num text-3xl font-bold tracking-tight ${fpsTextTone}`}>{s.medianFps.toFixed(0)}</span>
            <span className="text-sm font-medium text-stone-400">FPS</span>
          </div>
          <div className="space-y-1.5">
            <div className="h-2 w-full overflow-hidden rounded-full bg-stone-200/90 dark:bg-stone-800">
              <div className={`bar-grow h-full rounded-full ${fpsBarColor}`} style={{ width: `${fpsFillPct.toFixed(0)}%` }} />
            </div>
            <div className="num flex justify-between text-xs text-stone-500 dark:text-stone-400">
              <span>Lowest dips: {s.p1Fps.toFixed(0)} FPS</span>
              <span>{data.modCount ?? 0} mods</span>
            </div>
          </div>
        </div>

        {/* Card 2: Frame Load */}
        <div className="flex flex-col justify-between gap-3 rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="flex items-center justify-between">
            <span className="flex items-center gap-1.5 text-xs font-medium text-stone-500 dark:text-stone-400">
              <Cpu className="h-3.5 w-3.5" /> Frame Budget Used
            </span>
            <Badge tone={budgetBadgeTone}>{budgetLabel}</Badge>
          </div>
          <div className="flex items-baseline gap-2">
            <span className="num text-3xl font-bold tracking-tight text-stone-900 dark:text-stone-100">{budgetPct}%</span>
            <span className="num text-xs text-stone-400">{s.avgFrameMs.toFixed(1)} / 16.7 ms</span>
          </div>
          <div className="space-y-1.5">
            <div className="h-2 w-full overflow-hidden rounded-full bg-stone-200/90 dark:bg-stone-800">
              <div className={`bar-grow h-full rounded-full ${budgetBarColor}`} style={{ width: `${budgetFillPct}%` }} />
            </div>
            <div className="num flex justify-between text-xs text-stone-500 dark:text-stone-400">
              <span>Gameplay {s.updateMs.toFixed(1)} ms</span>
              <span>Graphics {s.drawMs.toFixed(1)} ms</span>
            </div>
          </div>
        </div>

        {/* Card 3: Freezes & Stutters */}
        <div className="flex flex-col justify-between gap-3 rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="flex items-center justify-between">
            <span className="flex items-center gap-1.5 text-xs font-medium text-stone-500 dark:text-stone-400">
              <AlertTriangle className="h-3.5 w-3.5" /> Freezes &amp; Stutters
            </span>
            <Badge tone={s.stallCount === 0 ? 'emerald' : s.stallCount <= 2 ? 'amber' : 'red'}>
              {s.stallCount === 0 ? 'None' : worstStallMs > 0 ? `Worst ${formatFreezeMs(worstStallMs)}` : 'Detected'}
            </Badge>
          </div>
          <div className="flex items-baseline gap-2" data-testid="kpi-stalls">
            <span className="num text-3xl font-bold tracking-tight text-stone-900 dark:text-stone-100">{s.stallCount}</span>
            <span className="text-sm font-medium text-stone-400">{s.stallCount === 1 ? 'freeze' : 'freezes'}</span>
          </div>
          <div className="space-y-1.5">
            <div className="flex h-2 w-full gap-1 overflow-hidden rounded-full bg-stone-200/90 dark:bg-stone-800">
              {s.stallCount > 0 ? (
                <>
                  <div
                    className="bar-grow h-full bg-amber-500"
                    style={{ width: `${(s.gcStallCount / Math.max(1, s.stallCount)) * 100}%` }}
                  />
                  <div
                    className="bar-grow h-full bg-red-500"
                    style={{ width: `${(s.freezeStallCount / Math.max(1, s.stallCount)) * 100}%` }}
                  />
                </>
              ) : (
                <div className="h-full w-full bg-emerald-500/40" />
              )}
            </div>
            <div className="num flex justify-between text-xs text-stone-500 dark:text-stone-400">
              <span>{s.gcStallCount} memory · {s.freezeStallCount} lag</span>
              <span>{s.spikeCount} {s.spikeCount === 1 ? 'spike' : 'spikes'}</span>
            </div>
          </div>
        </div>

        {/* Card 4: Memory Used */}
        <button
          type="button"
          onClick={onToggleHealth}
          className="btn-press flex cursor-pointer flex-col justify-between gap-3 rounded-xl border border-stone-200 bg-white p-5 text-left hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900/70 dark:hover:border-stone-700"
        >
          <div className="flex items-center justify-between">
            <span className="flex items-center gap-1.5 text-xs font-medium text-stone-500 dark:text-stone-400">
              <MemoryStick className="h-3.5 w-3.5" /> Memory Used
            </span>
            <Badge tone={ramClimbing ? 'amber' : 'emerald'}>{ramClimbing ? 'Climbing' : 'Stable'}</Badge>
          </div>
          <div className="flex items-baseline gap-2">
            <span className="num text-3xl font-bold tracking-tight text-stone-900 dark:text-stone-100">
              {(s.workingSetMb / 1024).toFixed(2)}
            </span>
            <span className="text-sm font-medium text-stone-400">GB</span>
          </div>
          <div className="space-y-1.5">
            <div className="h-2 w-full overflow-hidden rounded-full bg-stone-200/90 dark:bg-stone-800">
              <div
                className={`bar-grow h-full rounded-full ${ramClimbing ? 'bg-amber-500' : 'bg-emerald-500'}`}
                style={{ width: `${Math.min(100, (s.workingSetMb / 8192) * 100).toFixed(0)}%` }}
              />
            </div>
            <div className="flex items-center justify-between text-xs text-stone-500 dark:text-stone-400">
              <span>{ramClimbing ? `+${s.ramSlopeMbPerHr.toFixed(0)} MB/hr` : 'No memory leak'}</span>
              <span className="font-medium text-stone-400">Health →</span>
            </div>
          </div>
        </button>
      </div>

      {/* Row 2: Full-Session History (FPS / Memory) + Biggest Lag Sources side-by-side (items-start prevents height ratchet!) */}
      <div className="grid grid-cols-1 items-start gap-5 xl:grid-cols-12">
        <section className="flex flex-col rounded-xl border border-stone-200 bg-white p-5 xl:col-span-7 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <div>
              <h2 className="text-sm font-semibold text-stone-900 dark:text-stone-100">
                Session History · {data.worldName}
              </h2>
              <p className="num text-xs text-stone-500 dark:text-stone-400">
                {formatDuration(data.durationSeconds ?? 0)} played · click any freeze pin to inspect below
              </p>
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

          <div key={chartMode} className="view-stage flex-1">
            {chartMode === 'fps' ? (
              <TimelineChart
                minutes={data.timelineMinutes ?? []}
                recentSeconds={recentSeconds}
                stalls={stalls}
                highlightedStallIds={expandedStalls}
                onSelectStall={selectStallFromChart}
              />
            ) : (
              <MemoryTrendChart minutes={data.timelineMinutes ?? []} recentSeconds={recentSeconds} />
            )}
          </div>
        </section>

        <section className="flex flex-col rounded-xl border border-stone-200 bg-white p-5 xl:col-span-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex items-center justify-between gap-2">
            <div>
              <h2 className="text-sm font-semibold text-stone-900 dark:text-stone-100">Biggest Lag Sources</h2>
              <p className="text-xs text-stone-500 dark:text-stone-400">Click any mod to inspect details &amp; hooks</p>
            </div>
            <button
              type="button"
              onClick={onGoToMods}
              className="inline-flex cursor-pointer items-center gap-1 text-xs font-medium text-blue-600 hover:underline dark:text-blue-400"
            >
              See all {data.modCount ?? 0} <ArrowRight className="h-3 w-3" />
            </button>
          </div>

          {topMods.length === 0 ? (
            <div className="flex flex-1 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
              Measuring active mods...
            </div>
          ) : (
            <div className="divide-y divide-stone-100 overflow-hidden rounded-lg border border-stone-200/80 dark:divide-stone-800/80 dark:border-stone-800">
              {topMods.map((m) => {
                const open = expandedTopMods.has(m.name);
                const pct = Math.max(4, Math.min(100, (m.avgMs / maxModMs) * 100));
                const barColor =
                  m.statusTag === 'Drop?' || m.avgMs >= 3.0
                    ? 'bg-red-500'
                    : m.avgMs >= 1.2 || m.statusTag === 'Heavy'
                      ? 'bg-amber-500'
                      : 'bg-emerald-500/80';

                return (
                  <div key={m.name}>
                    <button
                      type="button"
                      onClick={() => toggleTopMod(m.name)}
                      aria-expanded={open}
                      data-testid={`overview-mod-${m.name}`}
                      className="row-interactive flex w-full cursor-pointer flex-col gap-1.5 px-3.5 py-2.5 text-left text-xs"
                    >
                      <div className="flex w-full items-center justify-between gap-2">
                        <div className="flex min-w-0 flex-wrap items-center gap-1.5">
                          <ChevronRight
                            className={`chevron-rot h-3.5 w-3.5 shrink-0 text-stone-400 ${
                              open ? 'rotate-90 text-stone-800 dark:text-stone-100' : ''
                            }`}
                          />
                          <span className="truncate text-[13px] font-medium text-stone-900 dark:text-stone-100">
                            {m.displayName}
                          </span>
                          <Badge tone={statusTagTone(m.statusTag)}>{playerStatusLabel(m.statusTag)}</Badge>
                          {m.requiredBy && m.requiredBy.length > 0 && (
                            <span className="truncate text-[11px] text-stone-400 dark:text-stone-500">
                              used by {m.requiredBy.slice(0, 2).map((r) => modDisplayNames[r] ?? r).join(', ')}
                              {m.requiredBy.length > 2 ? ` +${m.requiredBy.length - 2}` : ''}
                            </span>
                          )}
                        </div>
                        <span className="num shrink-0 font-semibold text-stone-900 dark:text-stone-100">
                          {m.avgMs.toFixed(1)} ms
                        </span>
                      </div>

                      <div className="flex items-center gap-2.5 pl-5">
                        <div className="h-1.5 flex-1 overflow-hidden rounded-full bg-stone-200/80 dark:bg-stone-800">
                          <div className={`bar-grow h-full rounded-full ${barColor}`} style={{ width: `${pct.toFixed(0)}%` }} />
                        </div>
                        <span className="num w-20 shrink-0 text-right text-[11px] text-stone-400">
                          {m.sharePct.toFixed(0)}% of mods
                        </span>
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

      {/* Row 3 (Full Width — Spacious, Never Cramped!): Freezes & Stutters Log */}
      <section className="rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70">
        <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
          <div>
            <h2 className="text-sm font-semibold text-stone-900 dark:text-stone-100">Freezes &amp; Stutters Log</h2>
            <p className="text-xs text-stone-500 dark:text-stone-400">
              Click any freeze to see which mod caused it and what to do ({s.altTabsIgnored} {s.altTabsIgnored === 1 ? 'alt-tab' : 'alt-tabs'} filtered out automatically)
            </p>
          </div>
          {expandedStalls.size > 0 && (
            <span className="num text-xs text-stone-400">{expandedStalls.size} expanded</span>
          )}
        </div>

        {stalls.length === 0 ? (
          <div className="flex items-center gap-2.5 rounded-lg border border-dashed border-stone-200 px-4 py-5 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
            <CheckCircle2 className="h-4 w-4 text-emerald-500" />
            <span>Zero freezes or stutters recorded this session.</span>
          </div>
        ) : (
          <div className="divide-y divide-stone-100 overflow-hidden rounded-lg border border-stone-200/80 dark:divide-stone-800/80 dark:border-stone-800">
            {stalls.map((st) => {
              const open = expandedStalls.has(st.id);
              const pulsed = pulsedStallId === st.id;
              return (
                <div
                  key={st.id}
                  className={pulsed ? 'ring-2 ring-inset ring-amber-400/80 transition-shadow duration-300' : ''}
                >
                  <button
                    type="button"
                    onClick={() => toggleStall(st.id)}
                    aria-expanded={open}
                    data-testid={`stall-row-${st.id}`}
                    className={`row-interactive flex w-full cursor-pointer flex-wrap items-center justify-between gap-3 px-4 py-3 text-left text-xs ${
                      open ? 'bg-stone-50/90 dark:bg-stone-800/40' : ''
                    }`}
                  >
                    <div className="flex flex-wrap items-center gap-3">
                      <ChevronRight
                        className={`chevron-rot h-4 w-4 text-stone-400 ${
                          open ? 'rotate-90 text-stone-800 dark:text-stone-100' : ''
                        }`}
                      />
                      <span className="num w-16 text-stone-500 dark:text-stone-400">{formatDuration(st.secondOffset)}</span>
                      <Badge tone={st.cause === 'GC' ? 'amber' : 'red'}>{playerCauseLabel(st.cause)}</Badge>
                      <span className="num text-sm font-semibold text-stone-900 dark:text-stone-100">
                        {formatFreezeMs(st.durationMs)} freeze
                      </span>
                      <span className="text-stone-500 dark:text-stone-400">during {st.context}</span>
                    </div>

                    <div className="flex items-center gap-3">
                      <span className="text-stone-600 dark:text-stone-300">
                        Likely cause:{' '}
                        <strong className="font-semibold text-stone-900 dark:text-stone-100">
                          {st.culprits[0]?.modName ?? 'Vanilla / Unknown'}
                        </strong>
                      </span>
                      <span className="text-[11px] text-stone-400">{open ? 'Hide' : 'Inspect'}</span>
                    </div>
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
        )}
      </section>
    </div>
  );
}
