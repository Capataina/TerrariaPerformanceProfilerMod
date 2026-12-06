import { useState } from 'react';
import type { RecentSecond } from '../api/types';
import { formatDuration } from './Badge';

interface LiveFrameStreamProps {
  seconds: RecentSecond[];
}

export function LiveFrameStream({ seconds }: LiveFrameStreamProps) {
  const [hoverIdx, setHoverIdx] = useState<number | null>(null);

  if (seconds.length === 0) {
    return (
      <div className="flex h-48 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
        Streaming live 1-second frame bars...
      </div>
    );
  }

  const slots = 30;
  const maxMs = Math.max(24, ...seconds.map((s) => s.frameMs * 1.15));
  const budgetPct = Math.min(100, (16.67 / maxMs) * 100);
  const hovered = hoverIdx !== null && hoverIdx < seconds.length ? seconds[hoverIdx] : seconds[seconds.length - 1];

  return (
    <div className="flex h-full flex-col justify-between gap-3">
      {/* Live / Hovered Readout Strip */}
      <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
        <div className="flex flex-wrap items-center gap-3.5 text-stone-500 dark:text-stone-400">
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-xs bg-blue-500" />
            Mod Update
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-xs bg-purple-500" />
            Mod Draw
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-xs bg-stone-400/70 dark:bg-stone-600" />
            Vanilla
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="h-0.5 w-3 border-t border-dashed border-emerald-500" />
            16.7ms (60 FPS)
          </span>
        </div>

        <div className="num flex items-center gap-2 rounded-md bg-stone-100/80 px-2 py-0.5 text-[11px] text-stone-700 dark:bg-stone-800/80 dark:text-stone-200">
          <span className="text-stone-400">{hoverIdx !== null ? formatDuration(hovered.secondOffset) : 'Latest'}</span>
          <span className="font-semibold">{hovered.frameMs.toFixed(1)}ms</span>
          <span className="text-stone-400">·</span>
          <span>{hovered.fps.toFixed(0)} FPS</span>
          <span className="text-stone-400">·</span>
          <span className="text-blue-600 dark:text-blue-400">{hovered.updateMs.toFixed(1)}u</span>
          <span className="text-purple-600 dark:text-purple-400">{hovered.drawMs.toFixed(1)}d</span>
        </div>
      </div>

      {/* Stacked 30-second Bar Field */}
      <div
        className="relative flex h-44 items-end gap-1 rounded-lg border border-stone-200/80 bg-stone-50/70 px-2.5 pt-5 pb-2 dark:border-stone-800/90 dark:bg-stone-950/60"
        onMouseLeave={() => setHoverIdx(null)}
        data-testid="live-frame-stream"
      >
        {/* 16.7 ms 60 FPS Budget Rule */}
        <div
          className="pointer-events-none absolute right-2 left-2 z-10 border-t border-dashed border-emerald-500/75"
          style={{ bottom: `calc(${budgetPct}% * 0.84 + 8px)` }}
        >
          <span className="num absolute -top-3.5 right-0 rounded bg-stone-50/90 px-1 text-[10px] font-medium text-emerald-600 dark:bg-stone-950/90 dark:text-emerald-400">
            16.7ms
          </span>
        </div>

        {/* Left-pad empty ghost slots during first 30s */}
        {Array.from({ length: Math.max(0, slots - seconds.length) }).map((_, i) => (
          <div key={`pad-${i}`} className="flex h-full flex-1 items-end">
            <div className="h-1 w-full rounded-t-xs bg-stone-200/60 dark:bg-stone-800/40" />
          </div>
        ))}

        {seconds.map((s, idx) => {
          const totalH = Math.max(4, Math.min(100, (s.frameMs / maxMs) * 100));
          const sum = Math.max(0.01, s.updateMs + s.drawMs + s.vanillaMs);
          const upPct = (s.updateMs / sum) * 100;
          const drPct = (s.drawMs / sum) * 100;
          const vanPct = Math.max(0, 100 - upPct - drPct);
          const isHovered = hoverIdx === idx;
          const overBudget = s.frameMs > 16.7;

          return (
            <div
              key={`${s.secondOffset}-${idx}`}
              onMouseEnter={() => setHoverIdx(idx)}
              className="group relative flex h-full flex-1 cursor-crosshair flex-col justify-end"
            >
              {(s.hasStall || s.hasSpike) && (
                <span
                  className={`mx-auto mb-1 h-1.5 w-1.5 shrink-0 rounded-full ${
                    s.hasStall ? 'bg-red-500' : 'bg-amber-500'
                  }`}
                />
              )}
              <div
                className={`flex w-full flex-col-reverse overflow-hidden rounded-t-xs transition-all duration-150 ${
                  isHovered
                    ? 'ring-1 ring-stone-900/50 brightness-110 dark:ring-stone-100/60'
                    : overBudget
                      ? 'opacity-95'
                      : 'opacity-85 hover:opacity-100'
                }`}
                style={{ height: `${totalH}%` }}
              >
                <div className="w-full bg-blue-500" style={{ height: `${upPct}%` }} />
                <div className="w-full bg-purple-500" style={{ height: `${drPct}%` }} />
                <div className="w-full bg-stone-400/70 dark:bg-stone-600/80" style={{ height: `${vanPct}%` }} />
              </div>
            </div>
          );
        })}
      </div>

      {/* Axis Caption */}
      <div className="num flex items-center justify-between text-[10px] text-stone-400 dark:text-stone-500">
        <span>-{seconds.length}s</span>
        <span>
          Peak {Math.max(...seconds.map((s) => s.frameMs)).toFixed(1)}ms · Avg{' '}
          {(seconds.reduce((a, b) => a + b.frameMs, 0) / seconds.length).toFixed(1)}ms
        </span>
        <span>Now</span>
      </div>
    </div>
  );
}
