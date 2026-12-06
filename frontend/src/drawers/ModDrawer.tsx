import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { ModDetailResponse } from '../api/types';
import { Badge, severityTone, statusTagTone } from '../components/Badge';
import { PhaseBar } from '../components/PhaseBar';
import { SlideDrawer } from '../components/SlideDrawer';
import { Sparkline } from '../components/Sparkline';

interface ModDrawerProps {
  modName: string | null;
  sessionId: string | null;
  refreshKey: number;
  onClose: () => void;
}

export function ModDrawer({ modName, sessionId, refreshKey, onClose }: ModDrawerProps) {
  const [data, setData] = useState<ModDetailResponse | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!modName) {
      setData(null);
      return;
    }
    let alive = true;
    api
      .getModDetail(modName, sessionId)
      .then((res) => {
        if (alive) {
          setData(res);
          setError(null);
        }
      })
      .catch((e) => {
        if (alive) setError(String(e));
      });
    return () => {
      alive = false;
    };
  }, [modName, sessionId, refreshKey]);

  const mod = data?.mod;

  return (
    <SlideDrawer
      open={modName !== null}
      title={mod ? mod.displayName : modName ?? ''}
      subtitle={mod ? `${mod.name} · v${mod.version} · ${mod.archetype}` : 'Loading mod profile...'}
      onClose={onClose}
    >
      {error && <p className="text-xs text-red-500">{error}</p>}
      {!mod ? (
        <p className="text-xs text-stone-500 dark:text-stone-400">Loading...</p>
      ) : (
        <div className="space-y-6">
          {/* Headline KPI grid */}
          <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            <Stat label="Avg CPU" value={`${mod.avgMs.toFixed(2)} ms`} />
            <Stat label="Budget Share" value={`${mod.sharePct.toFixed(1)}%`} />
            <Stat label="Allocs / sec" value={`${mod.allocKbPerSec.toFixed(0)} KB`} />
            <Stat label="tML RAM Est." value={`${mod.ramMb.toFixed(1)} MB`} />
          </div>

          {/* Phase split */}
          <section className="rounded-lg border border-stone-200 p-3.5 dark:border-stone-800">
            <div className="mb-2 flex items-center justify-between text-xs">
              <span className="font-medium text-stone-700 dark:text-stone-200">Update vs. Draw Split</span>
              <Badge tone={statusTagTone(mod.statusTag)}>{mod.statusTag}</Badge>
            </div>
            <PhaseBar updateMs={mod.updateMs} drawMs={mod.drawMs} maxMs={Math.max(0.1, mod.avgMs)} />
            <div className="mt-2 flex justify-between text-xs text-stone-500 num dark:text-stone-400">
              <span className="inline-flex items-center gap-1.5">
                <span className="h-2 w-2 rounded-full bg-blue-500" />
                Update {mod.updateMs.toFixed(2)} ms
              </span>
              <span className="inline-flex items-center gap-1.5">
                <span className="h-2 w-2 rounded-full bg-purple-500" />
                Draw {mod.drawMs.toFixed(2)} ms
              </span>
            </div>
            {mod.bossAvgMs > 0.01 && (
              <p className="mt-2.5 border-t border-stone-200 pt-2 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
                Context sensitivity: <span className="num text-stone-800 dark:text-stone-200">{mod.idleAvgMs.toFixed(2)} ms</span> idle →{' '}
                <span className="num text-stone-800 dark:text-stone-200">{mod.bossAvgMs.toFixed(2)} ms</span> during boss fights.
              </p>
            )}
          </section>

          {/* Top 5 heaviest hooks */}
          <section>
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Top Heaviest Hooks
            </h3>
            {mod.topHooks.length === 0 ? (
              <p className="text-xs text-stone-500 dark:text-stone-400">No active hook samples recorded yet.</p>
            ) : (
              <div className="divide-y divide-stone-200 rounded-lg border border-stone-200 dark:divide-stone-800 dark:border-stone-800">
                {mod.topHooks.map((h) => (
                  <div key={h.name} className="flex items-center justify-between gap-3 px-3 py-2 text-xs">
                    <span className="truncate font-mono text-stone-800 dark:text-stone-200" title={h.name}>
                      {h.name}
                    </span>
                    <span className="num shrink-0 text-stone-600 dark:text-stone-300">
                      {h.avgMs.toFixed(3)} ms/t · {h.calls.toLocaleString()} calls
                    </span>
                  </div>
                ))}
              </div>
            )}
          </section>

          {/* Engagement Proof */}
          <section>
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Engagement Proof (This Session · {mod.rosterTotal.toLocaleString()} Registered Entries)
            </h3>
            <div className="grid grid-cols-3 gap-2 text-xs">
              <MiniCount label="Items held" value={`${Math.round(mod.usage.itemsHeldTicks / 60)}s`} />
              <MiniCount label="Equipped" value={`${Math.round(mod.usage.equippedTicks / 60)}s`} />
              <MiniCount label="Biomes" value={`${Math.round(mod.usage.biomeTicks / 60)}s`} />
              <MiniCount label="Items crafted/picked" value={mod.usage.itemsCreated.toLocaleString()} />
              <MiniCount label="NPCs killed" value={mod.usage.npcsKilled.toLocaleString()} />
              <MiniCount label="Bosses / Buffs" value={`${mod.usage.bossesFought} / ${mod.usage.buffsApplied}`} />
            </div>
            {mod.archetype === 'Utility' && (
              <p className="mt-2 text-[11px] text-blue-600 dark:text-blue-400">
                Utility / QoL mod ({mod.usage.uiTicks.toLocaleString()} UI ticks) — protected from false “Unused” alerts.
              </p>
            )}
          </section>

          {/* Cross-Session Sparkline */}
          <section>
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              Cross-Session Cost Trend
            </h3>
            <div className="rounded-lg border border-stone-200 p-3 dark:border-stone-800">
              <Sparkline
                points={data.sparkline.map((s) => ({
                  label: s.date.slice(0, 10),
                  value: s.avgMs,
                }))}
              />
            </div>
          </section>

          {/* Related Findings */}
          {data.insights.length > 0 && (
            <section>
              <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Active Findings ({data.insights.length})
              </h3>
              <div className="space-y-2">
                {data.insights.map((ins) => (
                  <div key={ins.id} className="rounded-lg border border-stone-200 p-3 text-xs dark:border-stone-800">
                    <div className="flex items-center gap-2">
                      <Badge tone={severityTone(ins.severity)}>{ins.confidence}</Badge>
                      <span className="font-medium text-stone-900 dark:text-stone-100">{ins.headline}</span>
                    </div>
                    <p className="mt-1 text-stone-500 dark:text-stone-400">{ins.summary}</p>
                  </div>
                ))}
              </div>
            </section>
          )}
        </div>
      )}
    </SlideDrawer>
  );
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-lg border border-stone-200 px-3 py-2 dark:border-stone-800">
      <div className="text-[11px] text-stone-500 dark:text-stone-400">{label}</div>
      <div className="num mt-0.5 text-sm font-semibold text-stone-900 dark:text-stone-100">{value}</div>
    </div>
  );
}

function MiniCount({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-md bg-stone-100 px-2.5 py-2 dark:bg-stone-800/60">
      <div className="text-[11px] text-stone-500 dark:text-stone-400">{label}</div>
      <div className="num mt-0.5 font-medium text-stone-900 dark:text-stone-100">{value}</div>
    </div>
  );
}
