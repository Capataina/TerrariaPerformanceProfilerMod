import { AlertTriangle, ArrowRight, Clock, Cpu, Gauge, MemoryStick } from 'lucide-react';
import type { OverviewResponse } from '../api/types';
import { Badge, formatDuration, severityTone } from '../components/Badge';
import { TimelineChart } from '../components/TimelineChart';

interface OverviewViewProps {
  data: OverviewResponse | null;
  onGoToInsights: () => void;
  onInspectMod: (modName: string) => void;
  onInspectStall: (stallId: number) => void;
  onOpenHealth: () => void;
}

export function OverviewView({
  data,
  onGoToInsights,
  onInspectMod,
  onInspectStall,
  onOpenHealth,
}: OverviewViewProps) {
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
  const fpsTone = s.medianFps >= 55 ? 'text-emerald-600 dark:text-emerald-400' : s.medianFps >= 45 ? 'text-amber-600 dark:text-amber-400' : 'text-red-600 dark:text-red-400';
  const ramStatus = s.ramSlopeMbPerHr >= 25 ? `+${s.ramSlopeMbPerHr.toFixed(0)} MB/hr` : 'Stable';

  return (
    <div className="space-y-5">
      {/* Abort-clean degraded banner (S29) */}
      {data.degradedReason && (
        <div className="flex items-center gap-2.5 rounded-lg border border-red-300 bg-red-50 px-4 py-2.5 text-xs text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300">
          <AlertTriangle className="h-4 w-4 shrink-0" />
          <span>{data.degradedReason}</span>
        </div>
      )}

      {/* Warming banner (S20) */}
      {data.warming && (
        <div className="flex items-center gap-2.5 rounded-lg border border-amber-300/80 bg-amber-50 px-4 py-2.5 text-xs text-amber-800 dark:border-amber-900/80 dark:bg-amber-950/40 dark:text-amber-300">
          <Clock className="h-4 w-4 shrink-0" />
          <span>
            Calibrating baseline ({data.warmingRemainingSec ?? 0}s left) — holding off verdicts until minute 1 completes so numbers stay honest.
          </span>
        </div>
      )}

      {/* 4 Cloudflare KPI Tiles */}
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
            <span>Stalls & Spikes</span>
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
          onClick={onOpenHealth}
          className="btn-press rounded-xl border border-stone-200 bg-white p-4 text-left hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900/70 dark:hover:border-stone-700"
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
            <span className="text-stone-400">Inspect →</span>
          </div>
        </button>
      </div>

      {/* Top Findings (max 3) */}
      <section className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
        <div className="mb-3 flex items-center justify-between">
          <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
            Top Findings
          </h2>
          {(data.totalFindings ?? 0) > 0 && (
            <button
              type="button"
              onClick={onGoToInsights}
              className="inline-flex items-center gap-1 text-xs font-medium text-blue-600 hover:underline dark:text-blue-400"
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
          <div className="divide-y divide-stone-200 dark:divide-stone-800">
            {findings.map((f) => (
              <div key={f.id} className="flex flex-wrap items-center justify-between gap-3 py-2.5 first:pt-0 last:pb-0">
                <div className="flex min-w-0 items-start gap-2.5">
                  <Badge tone={severityTone(f.severity)}>{f.severity === 'red' ? 'High' : f.severity === 'orange' ? 'Med' : 'Watch'}</Badge>
                  <div className="min-w-0">
                    <div className="text-sm font-medium text-stone-900 dark:text-stone-100">{f.headline}</div>
                    <div className="text-xs text-stone-500 dark:text-stone-400">{f.summary}</div>
                  </div>
                </div>
                {f.modName && (
                  <button
                    type="button"
                    onClick={() => onInspectMod(f.modName!)}
                    className="btn-press shrink-0 rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
                  >
                    Inspect mod
                  </button>
                )}
              </div>
            ))}
          </div>
        )}
      </section>

      {/* Session Timeline + Recent Stalls */}
      <div className="grid grid-cols-1 gap-5 xl:grid-cols-12">
        <section className="rounded-xl border border-stone-200 bg-white p-4 xl:col-span-7 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-2 flex items-center justify-between">
            <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Session Timeline · {data.worldName}
            </h2>
            <span className="num text-xs text-stone-500 dark:text-stone-400">
              {formatDuration(data.durationSeconds ?? 0)}
            </span>
          </div>
          <TimelineChart
            minutes={data.timelineMinutes ?? []}
            stalls={stalls}
            onSelectStall={onInspectStall}
          />
        </section>

        <section className="rounded-xl border border-stone-200 bg-white p-4 xl:col-span-5 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Recent Stalls & Freezes
            </h2>
            <span className="text-[11px] text-stone-400">Click row for forensics</span>
          </div>
          {stalls.length === 0 ? (
            <div className="flex h-44 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
              0 stalls recorded ({s.altTabsIgnored} alt-tabs ignored)
            </div>
          ) : (
            <div className="max-h-56 overflow-y-auto">
              <table className="w-full text-left text-xs">
                <thead>
                  <tr className="border-b border-stone-200 text-[11px] uppercase text-stone-400 dark:border-stone-800">
                    <th className="pb-2 font-medium">Time</th>
                    <th className="pb-2 font-medium">Cause</th>
                    <th className="pb-2 text-right font-medium">Duration</th>
                    <th className="pb-2 pl-3 font-medium">Culprit</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-stone-100 dark:divide-stone-800/70">
                  {stalls.map((st) => (
                    <tr
                      key={st.id}
                      onClick={() => onInspectStall(st.id)}
                      className="cursor-pointer hover:bg-stone-50 dark:hover:bg-stone-800/50"
                      data-testid={`stall-row-${st.id}`}
                    >
                      <td className="num py-2 text-stone-500 dark:text-stone-400">{formatDuration(st.secondOffset)}</td>
                      <td className="py-2">
                        <Badge tone={st.cause === 'GC' ? 'purple' : 'red'}>{st.cause}</Badge>
                      </td>
                      <td className="num py-2 text-right font-medium text-stone-900 dark:text-stone-100">
                        {st.durationMs.toFixed(0)} ms
                      </td>
                      <td className="max-w-[140px] truncate py-2 pl-3 text-stone-700 dark:text-stone-300">
                        {st.culprits[0]?.modName ?? '—'}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      </div>
    </div>
  );
}
