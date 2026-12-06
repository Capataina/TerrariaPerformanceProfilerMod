import { useEffect, useState } from 'react';
import { AlertTriangle, ShieldCheck, X, Zap } from 'lucide-react';
import { api } from '../api/client';
import type { HealthResponse } from '../api/types';
import { Badge, formatBytes } from '../components/Badge';

interface HealthInlinePanelProps {
  refreshKey: number;
  onClose: () => void;
}

export function HealthInlinePanel({ refreshKey, onClose }: HealthInlinePanelProps) {
  const [data, setData] = useState<HealthResponse | null>(null);

  useEffect(() => {
    let alive = true;
    api
      .getHealth()
      .then((res) => {
        if (alive) setData(res);
      })
      .catch(() => {});
    return () => {
      alive = false;
    };
  }, [refreshKey]);

  const h = data?.health;
  const m = data?.memory;
  const pausedHooks = h?.autoPausedHooks ?? [];
  const overheadTone =
    h?.overheadStatus === 'high' ? 'red' : h?.overheadStatus === 'elevated' ? 'amber' : 'emerald';

  return (
    <section
      className="border-b border-stone-200 bg-stone-100/80 dark:border-stone-800 dark:bg-stone-900/75"
      data-testid="health-inline-panel"
    >
      <div className="mx-auto max-w-[2360px] space-y-4 px-4 py-4 sm:px-6 xl:px-8">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <ShieldCheck className="h-4 w-4 text-emerald-500" />
            <div>
              <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-800 dark:text-stone-100">
                Profiler Health, Self-Cost &amp; Overhead Governor
              </h2>
              <p className="text-[11px] text-stone-500 dark:text-stone-400">
                {h
                  ? `${h.matchedLoaderCount} *Loader doorways · ${h.onDetourCount} On.* · ${h.modCallCount} Mod.Call · ${h.activeLazyHookCount} lazy hooks claimed`
                  : 'Loading diagnostics...'}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            {h && (
              <Badge tone={h.healthy ? overheadTone : 'red'}>
                {h.healthy ? (h.overheadStatus === 'ok' ? 'Healthy' : `Self Overhead ${h.overheadStatus}`) : 'Attention Needed'}
              </Badge>
            )}
            <button
              type="button"
              onClick={onClose}
              aria-label="Close profiler health panel"
              className="btn-press cursor-pointer rounded-md border border-stone-200 bg-white p-1 text-stone-500 hover:text-stone-900 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-400 dark:hover:text-stone-100"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>

        {/* Integrity / Degraded Alerts */}
        {h?.degradedReason && (
          <div className="flex items-center gap-2 rounded-lg border border-red-300 bg-red-50 px-3.5 py-2 text-xs text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300">
            <AlertTriangle className="h-4 w-4 shrink-0" />
            <span>{h.degradedReason}</span>
          </div>
        )}
        {h?.attributionWarning && (
          <div className="flex items-center gap-2 rounded-lg border border-amber-300 bg-amber-50 px-3.5 py-2 text-xs text-amber-800 dark:border-amber-900 dark:bg-amber-950/50 dark:text-amber-300">
            <AlertTriangle className="h-4 w-4 shrink-0" />
            <span>{h.attributionWarning}</span>
          </div>
        )}

        {data && h && m && (
          <div className="grid grid-cols-1 gap-4 xl:grid-cols-12">
            {/* Self-Cost & Parity Metrics */}
            <div className="grid grid-cols-2 gap-2.5 sm:grid-cols-4 xl:col-span-7">
              <Metric
                label="Honest Total Self-Cost"
                value={`${(h.totalSelfMs ?? 0).toFixed(2)} ms/t`}
                note={`Harvest ${h.harvestUsPerTick.toFixed(0)}µs + Est. probes ${(h.estimatedProbeOverheadMs ?? 0).toFixed(2)}ms`}
              />
              <Metric
                label="Probe Traffic"
                value={`${h.probeCallsPerTick.toLocaleString()}/t`}
                note={`Calibrated ~${(h.measuredNsPerProbe ?? 0).toFixed(0)} ns/probe`}
              />
              <Metric
                label="Install Footprints"
                value={`${h.installRamDeltaMb.toFixed(1)} MB`}
                note={`Armed in ${h.installDurationMs.toFixed(0)} ms · ${h.skippedLoaderCount} skipped`}
              />
              <Metric
                label="Attribution Parity"
                value={h.attributionRatio ? `${h.attributionRatio.toFixed(2)}×` : 'OK'}
                note={h.attributionWarning ? 'Over-count flagged' : 'Σ ModMs ≤ Real FrameMs'}
              />
              <Metric
                label="Working Set"
                value={`${m.workingSetMb.toFixed(0)} MB`}
                note={`Managed heap ${m.managedHeapMb.toFixed(0)} MB`}
              />
              <Metric
                label="Heap Slope"
                value={`${m.slopeMbPerHour >= 0 ? '+' : ''}${m.slopeMbPerHour.toFixed(1)} MB/hr`}
                note={`${m.startHeapMb.toFixed(0)} → ${m.peakHeapMb.toFixed(0)} MB peak`}
              />
              <Metric
                label="Reload Delta"
                value={`${m.lastReloadDeltaMb >= 0 ? '+' : ''}${m.lastReloadDeltaMb.toFixed(1)} MB`}
                note={m.reloadLeakSuspected ? 'Reload climb suspected' : 'Clean reload'}
              />
              <Metric
                label="Local Storage"
                value={formatBytes(data.storageBytes)}
                note={`${data.savedSessionCount} JSON runs (50 cap)`}
              />
            </div>

            {/* Generic Overhead Governor Log */}
            <div className="rounded-lg border border-stone-200/90 bg-white p-3 xl:col-span-5 dark:border-stone-800 dark:bg-stone-950/60">
              <div className="mb-2 flex items-center justify-between">
                <span className="inline-flex items-center gap-1.5 text-[11px] font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                  <Zap className="h-3.5 w-3.5 text-amber-500" />
                  Overhead Governor (Auto-Paused Hooks)
                </span>
                <span className="num text-[11px] text-stone-400">{pausedHooks.length} shed</span>
              </div>

              {pausedHooks.length === 0 ? (
                <p className="text-xs text-stone-500 dark:text-stone-400">
                  No runaway high-frequency hooks tripped the circuit breaker. Any hook exceeding 350–1,200 calls/tick or pushing total profiler overhead past 0.50 ms/t is automatically unhooked to 0 ns cost and listed here.
                </p>
              ) : (
                <div className="max-h-36 divide-y divide-stone-100 overflow-y-auto dark:divide-stone-800/80">
                  {pausedHooks.map((p) => (
                    <div key={p.hookName} className="flex items-start justify-between gap-2 py-1.5 text-xs first:pt-0 last:pb-0">
                      <div className="min-w-0">
                        <div className="truncate font-mono text-[11px] text-stone-800 dark:text-stone-200" title={p.hookName}>
                          {p.hookName}
                        </div>
                        <div className="text-[11px] text-stone-500 dark:text-stone-400">{p.reason}</div>
                      </div>
                      <Badge tone="amber">~{p.estimatedSavedMs.toFixed(1)}ms saved</Badge>
                    </div>
                  ))}
                </div>
              )}
            </div>
          </div>
        )}
      </div>
    </section>
  );
}

function Metric({ label, value, note }: { label: string; value: string; note: string }) {
  return (
    <div className="rounded-lg border border-stone-200/90 bg-white px-3 py-2.5 dark:border-stone-800 dark:bg-stone-950/60">
      <div className="text-[10px] uppercase tracking-wide text-stone-500 dark:text-stone-400">{label}</div>
      <div className="num mt-0.5 text-sm font-semibold text-stone-900 dark:text-stone-100">{value}</div>
      <div className="mt-0.5 truncate text-[11px] text-stone-500 dark:text-stone-400" title={note}>
        {note}
      </div>
    </div>
  );
}
