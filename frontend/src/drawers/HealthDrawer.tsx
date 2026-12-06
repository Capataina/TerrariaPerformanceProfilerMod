import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { HealthResponse } from '../api/types';
import { Badge, formatBytes } from '../components/Badge';
import { SlideDrawer } from '../components/SlideDrawer';

interface HealthDrawerProps {
  open: boolean;
  refreshKey: number;
  onClose: () => void;
}

export function HealthDrawer({ open, refreshKey, onClose }: HealthDrawerProps) {
  const [data, setData] = useState<HealthResponse | null>(null);

  useEffect(() => {
    if (!open) return;
    let alive = true;
    api.getHealth().then((res) => {
      if (alive) setData(res);
    }).catch(() => {});
    return () => {
      alive = false;
    };
  }, [open, refreshKey]);

  const h = data?.health;
  const m = data?.memory;

  return (
    <SlideDrawer
      open={open}
      title="Profiler Health & Memory Guard"
      subtitle="Self-cost transparency, central *Loader hook coverage, and local JSON storage"
      onClose={onClose}
    >
      {!data ? (
        <p className="text-xs text-stone-500 dark:text-stone-400">Loading diagnostics...</p>
      ) : (
        <div className="space-y-6">
          {/* Status */}
          <div className="flex items-center justify-between rounded-lg border border-stone-200 px-4 py-3 dark:border-stone-800">
            <div>
              <div className="text-xs font-medium text-stone-900 dark:text-stone-100">Instrumentation Status</div>
              <div className="mt-0.5 text-xs text-stone-500 dark:text-stone-400">
                {h ? `${h.matchedLoaderCount} *Loader doorways · ${h.onDetourCount} On.* · ${h.modCallCount} Mod.Call` : 'Offline'}
              </div>
            </div>
            <Badge tone={h?.healthy ? 'emerald' : 'red'}>{h?.healthy ? 'Healthy' : 'Degraded'}</Badge>
          </div>

          {h?.degradedReason && (
            <div className="rounded-lg border border-red-300 bg-red-50 px-3.5 py-2.5 text-xs text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300">
              {h.degradedReason}
            </div>
          )}

          {/* Profiler Overhead */}
          {h && (
            <section>
              <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Profiler Self-Cost
              </h3>
              <div className="grid grid-cols-2 gap-3 text-xs">
                <Metric label="Install RAM Delta" value={`${h.installRamDeltaMb.toFixed(1)} MB`} note={`Armed in ${h.installDurationMs.toFixed(0)} ms`} />
                <Metric label="Harvest Overhead" value={`${h.harvestUsPerTick.toFixed(1)} µs/t`} note={`${h.probeCallsPerTick.toLocaleString()} probes/tick`} />
                <Metric label="Active Lazy Hooks" value={h.activeLazyHookCount.toLocaleString()} note="Claimed only when executed" />
                <Metric label="Skipped Loaders" value={String(h.skippedLoaderCount)} note={h.skippedLoaderCount === 0 ? '100% matched' : 'Abort-clean skipped'} />
              </div>
            </section>
          )}

          {/* Memory Guard */}
          {m && (
            <section>
              <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Process Memory & Reload Guard
              </h3>
              <div className="grid grid-cols-2 gap-3 text-xs">
                <Metric label="Process Working Set" value={`${m.workingSetMb.toFixed(0)} MB`} note={`Managed heap ${m.managedHeapMb.toFixed(0)} MB`} />
                <Metric
                  label="Session Heap Slope"
                  value={`${m.slopeMbPerHour >= 0 ? '+' : ''}${m.slopeMbPerHour.toFixed(1)} MB/hr`}
                  note={`${m.startHeapMb.toFixed(0)} → ${m.peakHeapMb.toFixed(0)} MB peak`}
                />
                <Metric
                  label="Reload Delta Check"
                  value={`${m.lastReloadDeltaMb >= 0 ? '+' : ''}${m.lastReloadDeltaMb.toFixed(1)} MB`}
                  note={m.reloadLeakSuspected ? 'Reload heap climb detected' : 'No reload leak detected'}
                />
                <Metric label="Local Storage" value={formatBytes(data.storageBytes)} note={`${data.savedSessionCount} JSON sessions (50 cap)`} />
              </div>
            </section>
          )}
        </div>
      )}
    </SlideDrawer>
  );
}

function Metric({ label, value, note }: { label: string; value: string; note: string }) {
  return (
    <div className="rounded-lg border border-stone-200 p-3 dark:border-stone-800">
      <div className="text-[11px] text-stone-500 dark:text-stone-400">{label}</div>
      <div className="num mt-0.5 text-sm font-semibold text-stone-900 dark:text-stone-100">{value}</div>
      <div className="mt-0.5 text-[11px] text-stone-500 dark:text-stone-400">{note}</div>
    </div>
  );
}
