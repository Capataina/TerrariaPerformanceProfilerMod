import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { ModDetailResponse } from '../api/types';
import { Badge, playerStatusLabel, severityTone, statusTagTone } from '../components/Badge';
import { PhaseBar } from '../components/PhaseBar';
import { Sparkline } from '../components/Sparkline';

interface ModInlinePanelProps {
  modName: string;
  sessionId: string | null;
  refreshKey: number;
  compact?: boolean;
}

const detailCache = new Map<string, ModDetailResponse>();

export function ModInlinePanel({ modName, sessionId, refreshKey, compact = false }: ModInlinePanelProps) {
  const cacheKey = `${sessionId ?? 'live'}:${modName}`;
  const [data, setData] = useState<ModDetailResponse | null>(() => detailCache.get(cacheKey) ?? null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let alive = true;
    api
      .getModDetail(modName, sessionId)
      .then((res) => {
        detailCache.set(cacheKey, res);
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
  }, [modName, sessionId, refreshKey, cacheKey]);

  const mod = data?.mod;

  return (
    <div
      className="border-t border-stone-200/80 bg-stone-50/80 px-4 py-4 dark:border-stone-800/80 dark:bg-stone-950/55"
      data-testid={`mod-inline-${modName}`}
    >
      {error && <p className="text-xs text-red-500">{error}</p>}
      {!mod ? (
        <div className="flex items-center gap-2 py-2 text-xs text-stone-500 dark:text-stone-400">
          <span className="h-2 w-2 animate-pulse rounded-full bg-stone-400" />
          Loading {modName} profile...
        </div>
      ) : (
        <div className="space-y-4">
          {/* Top Metric Strip + Phase Split */}
          <div className={`grid grid-cols-1 gap-3 ${compact ? 'lg:grid-cols-2' : 'lg:grid-cols-12'}`}>
            <div className={`grid grid-cols-2 gap-2.5 sm:grid-cols-4 ${compact ? '' : 'lg:col-span-6'}`}>
              <Stat label="Time / Frame" value={`${mod.avgMs.toFixed(2)} ms`} />
              <Stat label="Share of Mod Lag" value={`${mod.sharePct.toFixed(0)}%`} />
              <Stat label="Memory Churn" value={`${mod.allocKbPerSec.toFixed(0)} KB/s`} />
              <Stat label="RAM Used" value={`${mod.ramMb.toFixed(0)} MB`} />
            </div>

            <div className={`rounded-lg border border-stone-200/90 bg-white px-3.5 py-2.5 dark:border-stone-800 dark:bg-stone-900/70 ${compact ? '' : 'lg:col-span-6'}`}>
              <div className="mb-1.5 flex items-center justify-between text-xs">
                <span className="font-medium text-stone-700 dark:text-stone-200">Gameplay vs. Graphics</span>
                <div className="flex items-center gap-2">
                  {mod.bossAvgMs > 0.01 && (
                    <span className="num text-[11px] text-stone-500 dark:text-stone-400">
                      {mod.idleAvgMs.toFixed(1)}ms calm → {mod.bossAvgMs.toFixed(1)}ms boss
                    </span>
                  )}
                  <Badge tone={statusTagTone(mod.statusTag)}>{playerStatusLabel(mod.statusTag)}</Badge>
                </div>
              </div>
              <PhaseBar updateMs={mod.updateMs} drawMs={mod.drawMs} maxMs={Math.max(0.1, mod.avgMs)} />
              <div className="num mt-1.5 flex justify-between text-[11px] text-stone-500 dark:text-stone-400">
                <span className="inline-flex items-center gap-1.5">
                  <span className="h-2 w-2 rounded-full bg-blue-500" />
                  Gameplay {mod.updateMs.toFixed(2)} ms
                </span>
                <span className="inline-flex items-center gap-1.5">
                  <span className="h-2 w-2 rounded-full bg-purple-500" />
                  Graphics {mod.drawMs.toFixed(2)} ms
                </span>
              </div>
            </div>
          </div>

          {/* Hooks + Engagement + Cross-Session Sparkline */}
          <div className={`grid grid-cols-1 gap-3 ${compact ? 'lg:grid-cols-2' : 'lg:grid-cols-12'}`}>
            <div className={`rounded-lg border border-stone-200/90 bg-white p-3 dark:border-stone-800 dark:bg-stone-900/70 ${compact ? '' : 'lg:col-span-5'}`}>
              <h4 className="mb-2 text-[11px] font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Top Heaviest Hooks
              </h4>
              {mod.topHooks.length === 0 ? (
                <p className="text-xs text-stone-500 dark:text-stone-400">No active hook samples recorded yet.</p>
              ) : (
                <div className="divide-y divide-stone-100 dark:divide-stone-800/80">
                  {mod.topHooks.map((h) => (
                    <div key={h.name} className="flex items-center justify-between gap-3 py-1.5 text-xs first:pt-0 last:pb-0">
                      <span className="truncate font-mono text-[11px] text-stone-800 dark:text-stone-200" title={h.name}>
                        {h.name}
                      </span>
                      <span className="num shrink-0 text-[11px] text-stone-600 dark:text-stone-300">
                        {h.avgMs.toFixed(3)} ms · {h.calls.toLocaleString()}×
                      </span>
                    </div>
                  ))}
                </div>
              )}
            </div>

            <div className={`rounded-lg border border-stone-200/90 bg-white p-3 dark:border-stone-800 dark:bg-stone-900/70 ${compact ? '' : 'lg:col-span-4'}`}>
              <h4 className="mb-2 text-[11px] font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Engagement Proof ({mod.rosterTotal.toLocaleString()} Entries)
              </h4>
              <div className="grid grid-cols-3 gap-1.5 text-xs">
                <MiniCount label="Held" value={`${Math.round(mod.usage.itemsHeldTicks / 60)}s`} />
                <MiniCount label="Equipped" value={`${Math.round(mod.usage.equippedTicks / 60)}s`} />
                <MiniCount label="Biomes" value={`${Math.round(mod.usage.biomeTicks / 60)}s`} />
                <MiniCount label="Items" value={mod.usage.itemsCreated.toLocaleString()} />
                <MiniCount label="NPC Kills" value={mod.usage.npcsKilled.toLocaleString()} />
                <MiniCount label="Boss/Buff" value={`${mod.usage.bossesFought}/${mod.usage.buffsApplied}`} />
              </div>
              {mod.archetype === 'Utility' ? (
                <p className="mt-2 text-[11px] text-blue-600 dark:text-blue-400">
                  Utility mod ({mod.usage.uiTicks.toLocaleString()} UI ticks) — protected from false “Unused” alerts.
                </p>
              ) : (
                mod.usage.uiTicks > 0 && (
                  <p className="mt-2 text-[11px] text-stone-400 dark:text-stone-500">
                    Passive HUD ticks ({mod.usage.uiTicks.toLocaleString()}) excluded from Content engagement.
                  </p>
                )
              )}
            </div>

            <div className={`rounded-lg border border-stone-200/90 bg-white p-3 dark:border-stone-800 dark:bg-stone-900/70 ${compact ? 'lg:col-span-2' : 'lg:col-span-3'}`}>
              <h4 className="mb-2 text-[11px] font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Cross-Session Cost
              </h4>
              <Sparkline
                points={data.sparkline.map((s) => ({
                  label: s.date.slice(0, 10),
                  value: s.avgMs,
                }))}
              />
            </div>
          </div>

          {/* Dependencies & Required By (answers "what uses this framework?") */}
          {((mod.dependsOn && mod.dependsOn.length > 0) || (mod.requiredBy && mod.requiredBy.length > 0)) && (
            <div className="flex flex-wrap items-center gap-4 rounded-lg border border-stone-200/90 bg-white px-3.5 py-2 text-xs dark:border-stone-800 dark:bg-stone-900/70">
              {mod.requiredBy && mod.requiredBy.length > 0 && (
                <div className="flex flex-wrap items-center gap-1.5">
                  <span className="font-medium text-stone-500 dark:text-stone-400">Required by:</span>
                  {mod.requiredBy.map((r) => (
                    <Badge key={r} tone="blue">{r}</Badge>
                  ))}
                </div>
              )}
              {mod.dependsOn && mod.dependsOn.length > 0 && (
                <div className="flex flex-wrap items-center gap-1.5">
                  <span className="font-medium text-stone-500 dark:text-stone-400">Depends on:</span>
                  {mod.dependsOn.map((d) => (
                    <Badge key={d} tone="neutral">{d}</Badge>
                  ))}
                </div>
              )}
            </div>
          )}

          {/* Active Findings if any */}
          {data.insights.length > 0 && (
            <div className="grid grid-cols-1 gap-2 md:grid-cols-2">
              {data.insights.map((ins) => (
                <div key={ins.id} className="rounded-lg border border-stone-200/90 bg-white px-3 py-2 text-xs dark:border-stone-800 dark:bg-stone-900/70">
                  <div className="flex items-center gap-2">
                    <Badge tone={severityTone(ins.severity)}>{ins.confidence}</Badge>
                    <span className="font-medium text-stone-900 dark:text-stone-100">{ins.headline}</span>
                  </div>
                  <p className="mt-1 text-stone-500 dark:text-stone-400">{ins.summary}</p>
                </div>
              ))}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-lg border border-stone-200/90 bg-white px-3 py-2 dark:border-stone-800 dark:bg-stone-900/70">
      <div className="text-[11px] text-stone-500 dark:text-stone-400">{label}</div>
      <div className="num mt-0.5 text-sm font-semibold text-stone-900 dark:text-stone-100">{value}</div>
    </div>
  );
}

function MiniCount({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-md bg-stone-100/90 px-2 py-1.5 dark:bg-stone-800/70">
      <div className="text-[10px] text-stone-500 dark:text-stone-400">{label}</div>
      <div className="num mt-0.5 text-xs font-medium text-stone-900 dark:text-stone-100">{value}</div>
    </div>
  );
}
