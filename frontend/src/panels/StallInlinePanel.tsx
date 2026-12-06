import { Wrench } from 'lucide-react';
import type { StallItem } from '../api/types';
import { Badge, formatDuration, formatFreezeMs, playerCauseLabel } from '../components/Badge';

interface StallInlinePanelProps {
  stall: StallItem;
  altTabsIgnored: number;
  onJumpToMod: (modName: string) => void;
}

export function StallInlinePanel({ stall, altTabsIgnored, onJumpToMod }: StallInlinePanelProps) {
  const topMod = stall.culprits[0]?.modName;
  const advice =
    stall.cause === 'GC'
      ? topMod
        ? `This stutter happened while cleaning up RAM churn led by ${topMod}. Check for a ${topMod} update or lower its active search/visual settings.`
        : 'This stutter happened during a memory cleanup pause. Restarting tModLoader between long sessions helps prevent these.'
      : topMod
        ? `${topMod} froze the game thread for ${formatFreezeMs(stall.durationMs)} during ${stall.context}. Check its Mod Config or test disabling it if this keeps repeating.`
        : `The game froze briefly during ${stall.context} with no single mod clearly to blame (often world saving, autosave, or chunk loading).`;

  return (
    <div
      className="border-t border-stone-200/80 bg-stone-50/85 px-5 py-4 dark:border-stone-800/80 dark:bg-stone-950/60"
      data-testid={`stall-inline-${stall.id}`}
    >
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
        {/* Left: Plain-English Summary & What to Do */}
        <div className="space-y-3 lg:col-span-6">
          <div className="grid grid-cols-3 gap-2.5">
            <div className="rounded-lg border border-stone-200/90 bg-white px-3 py-2 dark:border-stone-800 dark:bg-stone-900/70">
              <div className="text-[11px] text-stone-500 dark:text-stone-400">Freeze Length</div>
              <div className="num mt-0.5 text-base font-semibold text-red-600 dark:text-red-400">
                {formatFreezeMs(stall.durationMs)}
              </div>
            </div>
            <div className="rounded-lg border border-stone-200/90 bg-white px-3 py-2 dark:border-stone-800 dark:bg-stone-900/70">
              <div className="text-[11px] text-stone-500 dark:text-stone-400">Memory Cleanup</div>
              <div className="num mt-0.5 text-base font-semibold text-stone-900 dark:text-stone-100">
                {stall.gcPauseMs > 0 ? formatFreezeMs(stall.gcPauseMs) : '0 ms'}
              </div>
            </div>
            <div className="rounded-lg border border-stone-200/90 bg-white px-3 py-2 dark:border-stone-800 dark:bg-stone-900/70">
              <div className="text-[11px] text-stone-500 dark:text-stone-400">Happened At</div>
              <div className="num mt-0.5 text-sm font-semibold text-stone-800 dark:text-stone-200">
                {formatDuration(stall.secondOffset)}
              </div>
            </div>
          </div>

          <div className="flex items-start gap-2 rounded-lg border border-stone-200/90 bg-white px-3.5 py-2.5 text-xs text-stone-700 dark:border-stone-800 dark:bg-stone-900/70 dark:text-stone-300">
            <Wrench className="mt-0.5 h-3.5 w-3.5 shrink-0 text-emerald-600 dark:text-emerald-400" />
            <span>
              <strong className="font-semibold text-stone-900 dark:text-stone-100">What to do:</strong> {advice}
            </span>
          </div>
        </div>

        {/* Right: Culprit Mods */}
        <div className="flex flex-col justify-between gap-2.5 lg:col-span-6">
          <div>
            <div className="mb-1.5 flex items-center justify-between text-xs">
              <span className="font-semibold text-stone-700 dark:text-stone-200">
                {stall.cause === 'GC' ? 'Mods creating the most RAM churn right before freeze' : 'Mods taking the most time on frozen frame'}
              </span>
              <Badge tone={stall.cause === 'GC' ? 'amber' : 'red'}>{playerCauseLabel(stall.cause)}</Badge>
            </div>

            {stall.culprits.length === 0 ? (
              <p className="rounded-lg border border-stone-200/90 bg-white px-3.5 py-2.5 text-xs text-stone-500 dark:border-stone-800 dark:bg-stone-900/70 dark:text-stone-400">
                No single mod crossed the blame threshold on this freeze.
              </p>
            ) : (
              <div className="divide-y divide-stone-100 rounded-lg border border-stone-200/90 bg-white dark:divide-stone-800/80 dark:border-stone-800 dark:bg-stone-900/70">
                {stall.culprits.map((c) => (
                  <div key={c.modName} className="flex items-center justify-between px-3.5 py-2 text-xs">
                    <button
                      type="button"
                      onClick={() => onJumpToMod(c.modName)}
                      className="cursor-pointer font-semibold text-blue-600 hover:underline dark:text-blue-400"
                    >
                      Inspect {c.modName} →
                    </button>
                    <span className="num text-stone-600 dark:text-stone-300">
                      {c.ms > 0 ? `${c.ms.toFixed(1)} ms` : ''}
                      {c.ms > 0 && c.allocKb > 0 ? ' · ' : ''}
                      {c.allocKb > 0 ? `${(c.allocKb / 1024).toFixed(1)} MB churn` : ''}
                    </span>
                  </div>
                ))}
              </div>
            )}
          </div>

          <p className="text-[11px] text-stone-400 dark:text-stone-500">
            Happened during {stall.context} · Alt-tabs and sleep pauses are ignored automatically ({altTabsIgnored} filtered).
          </p>
        </div>
      </div>
    </div>
  );
}
