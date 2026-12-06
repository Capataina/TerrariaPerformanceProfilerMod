import { useMemo, useState } from 'react';
import { CheckCircle2, Flame } from 'lucide-react';
import type { InteractionItem, ModRow } from '../api/types';
import { Badge } from './Badge';

interface InteractionHeatmapProps {
  mods: ModRow[];
  interactions: InteractionItem[];
  onInspectMod: (modName: string) => void;
}

/**
 * Interactive Mod x Mod Friction Heatmap (X = Mods, Y = Mods):
 * - Muted neutral cell = zero measurable performance conflict.
 * - Amber -> Orange -> Red = frame-hurting intersection (co-spikes, cross-session slowdown, or heavy direct calls).
 * - Hover or click any cell to read the plain-English impact estimate.
 */
export function InteractionHeatmap({ mods, interactions, onInspectMod }: InteractionHeatmapProps) {
  const [selectedPair, setSelectedPair] = useState<{ a: string; b: string } | null>(null);

  const displayByName = useMemo(() => {
    const map = new Map<string, string>();
    for (const m of mods) map.set(m.name, m.displayName);
    return map;
  }, [mods]);

  // Build axis list: prioritize mods involved in conflicts, then top active mods (capped at 10x10 for instant readability).
  const axisMods = useMemo(() => {
    const involved = new Set<string>();
    for (const it of interactions) {
      involved.add(it.modA);
      involved.add(it.modB);
    }
    const prioritized = mods.filter((m) => involved.has(m.name));
    const rest = mods.filter((m) => !involved.has(m.name));
    return [...prioritized, ...rest].slice(0, 10);
  }, [mods, interactions]);

  // Lookup map for symmetric pair lookup (A, B) -> strongest interaction.
  const pairMap = useMemo(() => {
    const map = new Map<string, InteractionItem>();
    const score = (it: InteractionItem) => it.estimatedExtraMs ?? it.strength;
    for (const it of interactions) {
      for (const key of [`${it.modA}::${it.modB}`, `${it.modB}::${it.modA}`]) {
        const cur = map.get(key);
        if (!cur || score(it) > score(cur)) map.set(key, it);
      }
    }
    return map;
  }, [interactions]);

  const activeInteraction = useMemo(() => {
    if (selectedPair) {
      return pairMap.get(`${selectedPair.a}::${selectedPair.b}`) ?? null;
    }
    return interactions[0] ?? null;
  }, [selectedPair, pairMap, interactions]);

  const activeLabel = selectedPair
    ? `${displayByName.get(selectedPair.a) ?? selectedPair.a} × ${displayByName.get(selectedPair.b) ?? selectedPair.b}`
    : activeInteraction
      ? `${displayByName.get(activeInteraction.modA) ?? activeInteraction.modA} × ${displayByName.get(activeInteraction.modB) ?? activeInteraction.modB}`
      : null;

  const cellStyle = (it: InteractionItem | undefined) => {
    if (!it) {
      return 'bg-stone-100/90 hover:bg-stone-200/80 dark:bg-stone-800/50 dark:hover:bg-stone-800';
    }
    const ms = it.estimatedExtraMs ?? it.strength;
    if (ms >= 3.0 || (it.kind === 'co-spike' && it.count >= 8)) {
      return 'bg-red-500/85 text-white hover:bg-red-500 ring-1 ring-red-400/50';
    }
    if (ms >= 1.2 || it.kind === 'cross-session') {
      return 'bg-orange-500/80 text-white hover:bg-orange-500';
    }
    return 'bg-amber-400/75 text-stone-950 hover:bg-amber-400';
  };

  return (
    <section
      className="rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70"
      data-testid="interaction-heatmap"
    >
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="flex items-center gap-2 text-sm font-semibold text-stone-900 dark:text-stone-100">
            <Flame className="h-4 w-4 text-orange-500" />
            Mod × Mod Conflict Heatmap
          </h2>
          <p className="text-xs text-stone-500 dark:text-stone-400">
            Grey squares mean no measurable conflict. Amber → Red intersections hurt your FPS together.
          </p>
        </div>

        {interactions.length === 0 ? (
          <Badge tone="emerald">
            <CheckCircle2 className="h-3 w-3" /> 0 conflicts detected
          </Badge>
        ) : (
          <div className="flex items-center gap-2.5 text-[11px] text-stone-500 dark:text-stone-400">
            <span className="inline-flex items-center gap-1">
              <span className="h-2.5 w-2.5 rounded-xs bg-stone-200 dark:bg-stone-800" /> None
            </span>
            <span className="inline-flex items-center gap-1">
              <span className="h-2.5 w-2.5 rounded-xs bg-amber-400/80" /> Mild
            </span>
            <span className="inline-flex items-center gap-1">
              <span className="h-2.5 w-2.5 rounded-xs bg-orange-500/80" /> Heavy
            </span>
            <span className="inline-flex items-center gap-1">
              <span className="h-2.5 w-2.5 rounded-xs bg-red-500/85" /> Severe
            </span>
          </div>
        )}
      </div>

      {axisMods.length < 2 ? (
        <p className="text-xs text-stone-500 dark:text-stone-400">Need at least 2 active mods to plot intersections.</p>
      ) : (
        <div className="grid grid-cols-1 items-start gap-5 xl:grid-cols-12">
          {/* Matrix Grid */}
          <div className="overflow-x-auto xl:col-span-7">
            <div
              className="inline-grid gap-1"
              style={{
                gridTemplateColumns: `140px repeat(${axisMods.length}, minmax(34px, 40px))`,
              }}
            >
              {/* Top-left corner */}
              <div />
              {axisMods.map((col) => (
                <div
                  key={`col-${col.name}`}
                  className="flex h-20 items-end justify-center pb-1"
                  title={col.displayName}
                >
                  <span className="block max-w-[76px] -rotate-45 origin-bottom-left translate-x-3 truncate text-[10px] font-medium text-stone-500 dark:text-stone-400">
                    {col.displayName}
                  </span>
                </div>
              ))}

              {/* Rows */}
              {axisMods.map((row) => (
                <div key={`row-${row.name}`} className="contents">
                  <button
                    type="button"
                    onClick={() => onInspectMod(row.name)}
                    className="cursor-pointer truncate pr-2 text-right text-[11px] font-medium text-stone-700 hover:text-stone-950 dark:text-stone-300 dark:hover:text-white"
                    title={`Inspect ${row.displayName}`}
                  >
                    {row.displayName}
                  </button>

                  {axisMods.map((col) => {
                    if (row.name === col.name) {
                      return (
                        <div
                          key={`${row.name}-${col.name}`}
                          className="h-8 rounded-sm border border-dashed border-stone-200/80 bg-stone-50/40 dark:border-stone-800/80 dark:bg-stone-950/40"
                          title={row.displayName}
                        />
                      );
                    }

                    const it = pairMap.get(`${row.name}::${col.name}`);
                    const isSelected =
                      selectedPair !== null &&
                      ((selectedPair.a === row.name && selectedPair.b === col.name) ||
                        (selectedPair.a === col.name && selectedPair.b === row.name));
                    const ms = it?.estimatedExtraMs ?? it?.strength ?? 0;

                    return (
                      <button
                        key={`${row.name}-${col.name}`}
                        type="button"
                        onClick={() => setSelectedPair({ a: row.name, b: col.name })}
                        onMouseEnter={() => setSelectedPair({ a: row.name, b: col.name })}
                        className={`num flex h-8 cursor-pointer items-center justify-center rounded-sm text-[10px] font-semibold transition-all duration-150 ${cellStyle(it)} ${
                          isSelected ? 'ring-2 ring-stone-900 dark:ring-white' : ''
                        }`}
                        title={
                          it
                            ? `${row.displayName} × ${col.displayName}: ${it.detail}`
                            : `${row.displayName} × ${col.displayName}: no measurable conflict`
                        }
                      >
                        {it ? `+${ms.toFixed(1)}` : ''}
                      </button>
                    );
                  })}
                </div>
              ))}
            </div>
          </div>

          {/* Right Pair Inspector */}
          <div className="rounded-lg border border-stone-200/90 bg-stone-50/70 p-4 xl:col-span-5 dark:border-stone-800 dark:bg-stone-950/50">
            {activeInteraction ? (
              <div className="space-y-3">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span className="text-xs font-semibold text-stone-900 dark:text-stone-100">{activeLabel}</span>
                  <Badge
                    tone={
                      (activeInteraction.estimatedExtraMs ?? activeInteraction.strength) >= 3
                        ? 'red'
                        : activeInteraction.kind === 'co-spike'
                          ? 'orange'
                          : 'amber'
                    }
                  >
                    {activeInteraction.kind === 'co-spike'
                      ? 'Lag Co-Spike'
                      : activeInteraction.kind === 'cross-session'
                        ? 'Slows Together'
                        : 'Heavy Cross-Call'}
                  </Badge>
                </div>

                <p className="text-xs text-stone-600 dark:text-stone-300">{activeInteraction.detail}</p>

                {(activeInteraction.estimatedExtraMs ?? 0) > 0 && (
                  <div className="num rounded-md border border-stone-200/80 bg-white px-3 py-2 text-xs dark:border-stone-800 dark:bg-stone-900/70">
                    Estimated extra frame hit:{' '}
                    <strong className="text-orange-600 dark:text-orange-400">
                      +{(activeInteraction.estimatedExtraMs ?? 0).toFixed(1)} ms
                    </strong>
                  </div>
                )}

                <div className="flex flex-wrap gap-2 pt-1">
                  <button
                    type="button"
                    onClick={() => onInspectMod(activeInteraction.modA)}
                    className="btn-press cursor-pointer rounded-md border border-stone-200 bg-white px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-200 dark:hover:bg-stone-800"
                  >
                    Inspect {displayByName.get(activeInteraction.modA) ?? activeInteraction.modA} →
                  </button>
                  <button
                    type="button"
                    onClick={() => onInspectMod(activeInteraction.modB)}
                    className="btn-press cursor-pointer rounded-md border border-stone-200 bg-white px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-200 dark:hover:bg-stone-800"
                  >
                    Inspect {displayByName.get(activeInteraction.modB) ?? activeInteraction.modB} →
                  </button>
                </div>
              </div>
            ) : selectedPair ? (
              <div className="space-y-2 text-xs">
                <div className="font-semibold text-stone-900 dark:text-stone-100">{activeLabel}</div>
                <p className="text-stone-500 dark:text-stone-400">
                  No measurable lag conflict detected between these two mods. They are not co-spiking or slowing each other down.
                </p>
              </div>
            ) : (
              <div className="space-y-2 text-xs">
                <div className="font-semibold text-emerald-700 dark:text-emerald-400">No mod conflicts detected</div>
                <p className="text-stone-500 dark:text-stone-400">
                  None of your mods are clashing on lag spikes or amplifying each other’s frame time. Hover any square to check a specific pair.
                </p>
              </div>
            )}
          </div>
        </div>
      )}
    </section>
  );
}
