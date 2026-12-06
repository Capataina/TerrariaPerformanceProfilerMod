import { useMemo } from 'react';
import { ArrowLeft, GitBranch } from 'lucide-react';
import type { ModRow } from '../api/types';
import { Badge, playerStatusLabel, statusTagTone } from './Badge';

interface DependencyGraphPanelProps {
  mods: ModRow[];
  onInspectMod: (modName: string) => void;
}

/**
 * Shows every Library / Dependency mod alongside the exact mods that require it,
 * answering "What even is SilkyUIFramework / Luminance / Daybreak and who needs it?"
 */
export function DependencyGraphPanel({ mods, onInspectMod }: DependencyGraphPanelProps) {
  const byName = useMemo(() => {
    const map = new Map<string, ModRow>();
    for (const m of mods) map.set(m.name, m);
    return map;
  }, [mods]);

  const libraries = useMemo(() => {
    return mods
      .filter((m) => (m.requiredBy?.length ?? 0) > 0)
      .sort((a, b) => b.avgMs - a.avgMs);
  }, [mods]);

  return (
    <section
      className="rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70"
      data-testid="dependency-graph"
    >
      <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
        <div>
          <h2 className="flex items-center gap-2 text-sm font-semibold text-stone-900 dark:text-stone-100">
            <GitBranch className="h-4 w-4 text-blue-500" />
            Mod Dependency Map (Who Uses Which Library)
          </h2>
          <p className="text-xs text-stone-500 dark:text-stone-400">
            See which mods require frameworks like SilkyUI, Luminance, or SerousCommonLib — and the combined lag of each stack.
          </p>
        </div>
        <span className="num text-xs text-stone-400">{libraries.length} shared libraries</span>
      </div>

      {libraries.length === 0 ? (
        <p className="text-xs text-stone-500 dark:text-stone-400">
          No mod-to-mod library dependencies detected in this modlist.
        </p>
      ) : (
        <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
          {libraries.map((lib) => {
            const parents = (lib.requiredBy ?? [])
              .map((name) => byName.get(name) ?? null)
              .filter((x): x is ModRow => x !== null);
            const missingNames = (lib.requiredBy ?? []).filter((name) => !byName.has(name));
            const stackMs = lib.avgMs + parents.reduce((s, p) => s + p.avgMs, 0);
            const stackRam = lib.ramMb + parents.reduce((s, p) => s + p.ramMb, 0);

            return (
              <div
                key={lib.name}
                className="flex flex-col justify-between gap-3 rounded-lg border border-stone-200/90 bg-stone-50/60 p-3.5 dark:border-stone-800 dark:bg-stone-950/45"
              >
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <button
                    type="button"
                    onClick={() => onInspectMod(lib.name)}
                    className="flex cursor-pointer items-center gap-2 text-left hover:underline"
                  >
                    <span className="text-[13px] font-semibold text-stone-900 dark:text-stone-100">{lib.displayName}</span>
                    <Badge tone={statusTagTone(lib.statusTag)}>{playerStatusLabel(lib.statusTag)}</Badge>
                  </button>
                  <span className="num text-xs font-semibold text-stone-800 dark:text-stone-200">
                    {lib.avgMs.toFixed(1)} ms · {lib.ramMb.toFixed(0)} MB
                  </span>
                </div>

                {/* Visual Dependency Link Row */}
                <div className="flex flex-wrap items-center gap-2 text-xs">
                  <span className="inline-flex items-center gap-1 text-[11px] font-medium text-stone-500 dark:text-stone-400">
                    <ArrowLeft className="h-3 w-3 text-blue-500" />
                    Required by:
                  </span>
                  {parents.map((p) => (
                    <button
                      key={p.name}
                      type="button"
                      onClick={() => onInspectMod(p.name)}
                      className="btn-press inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-stone-200 bg-white px-2 py-0.5 text-xs font-medium text-stone-800 hover:border-stone-300 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-200 dark:hover:border-stone-600"
                    >
                      <span>{p.displayName}</span>
                      <span className="num text-[10px] text-stone-400">{p.avgMs.toFixed(1)}ms</span>
                    </button>
                  ))}
                  {missingNames.map((n) => (
                    <Badge key={n} tone="neutral">
                      {n}
                    </Badge>
                  ))}
                </div>

                <div className="num flex items-center justify-between border-t border-stone-200/70 pt-2 text-[11px] text-stone-500 dark:border-stone-800/80 dark:text-stone-400">
                  <span>Combined stack cost</span>
                  <span className="font-medium text-stone-800 dark:text-stone-200">
                    {stackMs.toFixed(1)} ms/frame · {stackRam.toFixed(0)} MB RAM
                  </span>
                </div>
              </div>
            );
          })}
        </div>
      )}
    </section>
  );
}
