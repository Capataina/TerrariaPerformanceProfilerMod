import type { StallItem } from '../api/types';
import { Badge, formatDuration } from '../components/Badge';

interface StallInlinePanelProps {
  stall: StallItem;
  altTabsIgnored: number;
  onJumpToMod: (modName: string) => void;
}

export function StallInlinePanel({ stall, altTabsIgnored, onJumpToMod }: StallInlinePanelProps) {
  return (
    <div
      className="border-t border-stone-200/80 bg-stone-50/85 px-3.5 py-3 dark:border-stone-800/80 dark:bg-stone-950/60"
      data-testid={`stall-inline-${stall.id}`}
    >
      <div className="grid grid-cols-3 gap-2">
        <div className="rounded-md border border-stone-200/90 bg-white px-2.5 py-2 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="text-[10px] text-stone-500 dark:text-stone-400">Wall Duration</div>
          <div className="num mt-0.5 text-sm font-semibold text-red-600 dark:text-red-400">
            {stall.durationMs.toFixed(0)} ms
          </div>
        </div>
        <div className="rounded-md border border-stone-200/90 bg-white px-2.5 py-2 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="text-[10px] text-stone-500 dark:text-stone-400">GC Portion</div>
          <div className="num mt-0.5 text-sm font-semibold text-stone-900 dark:text-stone-100">
            {stall.gcPauseMs.toFixed(0)} ms
          </div>
        </div>
        <div className="rounded-md border border-stone-200/90 bg-white px-2.5 py-2 dark:border-stone-800 dark:bg-stone-900/70">
          <div className="text-[10px] text-stone-500 dark:text-stone-400">Context</div>
          <div className="mt-0.5 truncate text-xs font-medium text-stone-800 dark:text-stone-200" title={stall.context}>
            {stall.context}
          </div>
        </div>
      </div>

      <div className="mt-3">
        <div className="mb-1.5 flex items-center justify-between text-[11px]">
          <span className="font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
            {stall.cause === 'GC' ? 'Top Allocators (60-Tick Lookback)' : 'Top CPU Mods on Frozen Tick'}
          </span>
          <span className="num text-stone-400">at {formatDuration(stall.secondOffset)}</span>
        </div>

        {stall.culprits.length === 0 ? (
          <p className="text-xs text-stone-500 dark:text-stone-400">No single mod crossed the attribution threshold.</p>
        ) : (
          <div className="divide-y divide-stone-100 rounded-md border border-stone-200/90 bg-white dark:divide-stone-800/80 dark:border-stone-800 dark:bg-stone-900/70">
            {stall.culprits.map((c) => (
              <div key={c.modName} className="flex items-center justify-between px-3 py-1.5 text-xs">
                <button
                  type="button"
                  onClick={() => onJumpToMod(c.modName)}
                  className="cursor-pointer font-medium text-blue-600 hover:underline dark:text-blue-400"
                >
                  {c.modName} →
                </button>
                <span className="num text-stone-600 dark:text-stone-300">
                  {c.ms > 0 ? `${c.ms.toFixed(1)} ms` : ''}
                  {c.ms > 0 && c.allocKb > 0 ? ' · ' : ''}
                  {c.allocKb > 0 ? `${c.allocKb.toLocaleString()} KB alloc` : ''}
                </span>
              </div>
            ))}
          </div>
        )}
      </div>

      <div className="mt-2.5 flex items-center justify-between text-[11px] text-stone-500 dark:text-stone-400">
        <span>Alt-tab &amp; OS sleeps filtered ({altTabsIgnored} ignored this run)</span>
        <Badge tone={stall.cause === 'GC' ? 'purple' : 'red'}>
          {stall.cause === 'GC' ? 'Garbage Collection' : stall.cause}
        </Badge>
      </div>
    </div>
  );
}
