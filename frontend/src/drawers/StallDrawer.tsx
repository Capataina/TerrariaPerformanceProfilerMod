import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { StallDetailResponse } from '../api/types';
import { Badge, formatDuration } from '../components/Badge';
import { SlideDrawer } from '../components/SlideDrawer';

interface StallDrawerProps {
  stallId: number | null;
  sessionId: string | null;
  onClose: () => void;
  onInspectMod: (modName: string) => void;
}

export function StallDrawer({ stallId, sessionId, onClose, onInspectMod }: StallDrawerProps) {
  const [data, setData] = useState<StallDetailResponse | null>(null);

  useEffect(() => {
    if (stallId === null) {
      setData(null);
      return;
    }
    let alive = true;
    api.getStallDetail(stallId, sessionId).then((res) => {
      if (alive) setData(res);
    }).catch(() => {});
    return () => {
      alive = false;
    };
  }, [stallId, sessionId]);

  const stall = data?.stall;

  return (
    <SlideDrawer
      open={stallId !== null}
      title={stall ? `${stall.cause === 'GC' ? 'GC Pause' : stall.cause} · ${stall.durationMs.toFixed(0)} ms` : 'Stall Forensics'}
      subtitle={stall ? `Occurred at ${formatDuration(stall.secondOffset)} · ${stall.context}` : undefined}
      onClose={onClose}
    >
      {!stall ? (
        <p className="text-xs text-stone-500 dark:text-stone-400">Loading stall details...</p>
      ) : (
        <div className="space-y-5">
          <div className="grid grid-cols-3 gap-3">
            <div className="rounded-lg border border-stone-200 p-3 dark:border-stone-800">
              <div className="text-[11px] text-stone-500 dark:text-stone-400">Wall Duration</div>
              <div className="num mt-0.5 text-lg font-semibold text-red-600 dark:text-red-400">
                {stall.durationMs.toFixed(0)} ms
              </div>
            </div>
            <div className="rounded-lg border border-stone-200 p-3 dark:border-stone-800">
              <div className="text-[11px] text-stone-500 dark:text-stone-400">Cause</div>
              <div className="mt-1">
                <Badge tone={stall.cause === 'GC' ? 'purple' : 'red'}>
                  {stall.cause === 'GC' ? 'Garbage Collection' : stall.cause}
                </Badge>
              </div>
            </div>
            <div className="rounded-lg border border-stone-200 p-3 dark:border-stone-800">
              <div className="text-[11px] text-stone-500 dark:text-stone-400">GC Pause Portion</div>
              <div className="num mt-0.5 text-lg font-semibold text-stone-900 dark:text-stone-100">
                {stall.gcPauseMs.toFixed(0)} ms
              </div>
            </div>
          </div>

          <section>
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              {stall.cause === 'GC' ? 'Top Allocators Before Pause (60-Tick Window)' : 'Top CPU Mods on Frozen Tick'}
            </h3>
            {stall.culprits.length === 0 ? (
              <p className="text-xs text-stone-500 dark:text-stone-400">No single mod crossed the attribution threshold.</p>
            ) : (
              <div className="divide-y divide-stone-200 rounded-lg border border-stone-200 dark:divide-stone-800 dark:border-stone-800">
                {stall.culprits.map((c) => (
                  <div key={c.modName} className="flex items-center justify-between px-3.5 py-2.5 text-xs">
                    <button
                      type="button"
                      onClick={() => onInspectMod(c.modName)}
                      className="font-medium text-blue-600 hover:underline dark:text-blue-400"
                    >
                      {c.modName}
                    </button>
                    <div className="num text-stone-600 dark:text-stone-300">
                      {c.ms > 0 ? `${c.ms.toFixed(1)} ms` : ''}
                      {c.ms > 0 && c.allocKb > 0 ? ' · ' : ''}
                      {c.allocKb > 0 ? `${c.allocKb.toLocaleString()} KB alloc` : ''}
                    </div>
                  </div>
                ))}
              </div>
            )}
          </section>

          <p className="rounded-lg bg-stone-100 px-3.5 py-2.5 text-xs text-stone-600 dark:bg-stone-800/60 dark:text-stone-400">
            Alt-tab & OS sleep pauses are filtered automatically ({data.altTabsIgnored} ignored this session) so they never pollute your stall log.
          </p>
        </div>
      )}
    </SlideDrawer>
  );
}
