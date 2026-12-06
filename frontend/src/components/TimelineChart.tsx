import { useState } from 'react';
import type { StallItem, TimelineMinute } from '../api/types';

interface TimelineChartProps {
  minutes: TimelineMinute[];
  stalls: StallItem[];
  onSelectStall: (stallId: number) => void;
}

export function TimelineChart({ minutes, stalls, onSelectStall }: TimelineChartProps) {
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);

  if (minutes.length === 0) {
    return (
      <div className="flex h-44 items-center justify-center rounded-lg border border-dashed border-stone-300 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400">
        Collecting timeline samples (first minute bucket lands at 60s)...
      </div>
    );
  }

  const w = 1000;
  const h = 190;
  const padL = 34;
  const padR = 14;
  const padT = 16;
  const padB = 26;
  const plotW = w - padL - padR;
  const plotH = h - padT - padB;

  const maxMin = Math.max(1, minutes[minutes.length - 1].minute);
  const xOfMin = (m: number) => padL + (minutes.length === 1 ? plotW / 2 : (m / maxMin) * plotW);
  const yOfFps = (fps: number) => padT + plotH - (Math.max(0, Math.min(65, fps)) / 65) * plotH;

  const linePath = minutes
    .map((m, i) => `${i === 0 ? 'M' : 'L'}${xOfMin(m.minute).toFixed(1)},${yOfFps(m.fps).toFixed(1)}`)
    .join(' ');

  const areaPath =
    minutes.length > 1
      ? `${linePath} L${xOfMin(minutes[minutes.length - 1].minute).toFixed(1)},${(padT + plotH).toFixed(1)} L${xOfMin(minutes[0].minute).toFixed(1)},${(padT + plotH).toFixed(1)} Z`
      : '';

  // Identify contiguous boss fight bands.
  const bossBands: { start: number; end: number; boss: string }[] = [];
  for (const m of minutes) {
    if (!m.boss) continue;
    const prev = bossBands[bossBands.length - 1];
    if (prev && prev.boss === m.boss && m.minute <= prev.end + 1) {
      prev.end = m.minute;
    } else {
      bossBands.push({ start: m.minute, end: m.minute + 1, boss: m.boss });
    }
  }

  const hovered = hoveredIdx !== null ? minutes[hoveredIdx] : null;

  return (
    <div className="relative">
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2 text-xs text-stone-500 dark:text-stone-400">
        <div className="flex items-center gap-4">
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-full bg-emerald-500" />
            FPS
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-full bg-red-500" />
            Stall pin (click to inspect)
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-3 rounded-sm bg-amber-500/25 border border-amber-500/50" />
            Boss encounter
          </span>
        </div>
        {hovered ? (
          <div className="num text-stone-700 dark:text-stone-200">
            min {hovered.minute} · {hovered.fps.toFixed(1)} FPS ({hovered.frameMs.toFixed(1)} ms) · {hovered.boss ? `Boss: ${hovered.boss}` : hovered.biome} · {hovered.ramMb.toFixed(0)} MB
          </div>
        ) : (
          <div className="num">0m → {maxMin}m</div>
        )}
      </div>

      <svg viewBox={`0 0 ${w} ${h}`} className="h-48 w-full select-none overflow-visible">
        {/* Horizontal FPS grid rules */}
        {[60, 45, 30, 15].map((fps) => {
          const y = yOfFps(fps);
          return (
            <g key={fps}>
              <line
                x1={padL}
                x2={w - padR}
                y1={y}
                y2={y}
                className="stroke-stone-200 dark:stroke-stone-800"
                strokeDasharray={fps === 60 ? '4 4' : undefined}
                strokeWidth="1"
              />
              <text x={padL - 6} y={y + 3} textAnchor="end" className="fill-stone-400 text-[10px] num dark:fill-stone-500">
                {fps}
              </text>
            </g>
          );
        })}

        {/* Boss encounter bands */}
        {bossBands.map((b, idx) => {
          const x1 = xOfMin(b.start);
          const x2 = Math.max(x1 + 14, xOfMin(b.end));
          return (
            <g key={`${b.boss}-${idx}`}>
              <rect
                x={x1}
                y={padT}
                width={x2 - x1}
                height={plotH}
                className="fill-amber-500/12 stroke-amber-500/30"
                strokeWidth="1"
                rx="3"
              />
              <text x={x1 + 5} y={padT + 12} className="fill-amber-600 text-[10px] font-medium dark:fill-amber-400">
                {b.boss}
              </text>
            </g>
          );
        })}

        {/* Area + Line */}
        {areaPath && <path d={areaPath} className="fill-emerald-500/8 dark:fill-emerald-500/10" />}
        <path d={linePath} fill="none" className="stroke-emerald-600 dark:stroke-emerald-400" strokeWidth="2" />

        {/* Hover scrub columns */}
        {minutes.map((m, i) => {
          const x = xOfMin(m.minute);
          const colW = Math.max(8, plotW / Math.max(1, minutes.length));
          return (
            <rect
              key={m.minute}
              x={x - colW / 2}
              y={padT}
              width={colW}
              height={plotH}
              fill="transparent"
              onMouseEnter={() => setHoveredIdx(i)}
              onMouseLeave={() => setHoveredIdx(null)}
            />
          );
        })}

        {hovered && (
          <line
            x1={xOfMin(hovered.minute)}
            x2={xOfMin(hovered.minute)}
            y1={padT}
            y2={padT + plotH}
            className="stroke-stone-400 dark:stroke-stone-600"
            strokeDasharray="2 2"
          />
        )}

        {/* Clickable Stall Pins */}
        {stalls.slice(0, 12).map((s) => {
          const m = s.secondOffset / 60;
          const x = Math.min(w - padR, Math.max(padL, xOfMin(m)));
          const nearest = minutes.reduce(
            (best, cur) => (Math.abs(cur.minute - m) < Math.abs(best.minute - m) ? cur : best),
            minutes[0],
          );
          const y = yOfFps(nearest.fps);
          const color = s.cause === 'GC' ? 'fill-purple-500 stroke-stone-950' : 'fill-red-500 stroke-stone-950';
          return (
            <g
              key={s.id}
              className="cursor-pointer"
              onClick={() => onSelectStall(s.id)}
              data-testid={`stall-pin-${s.id}`}
            >
              <circle cx={x} cy={y} r="6" className={color} strokeWidth="2" />
              <title>{`${s.cause} (${s.durationMs.toFixed(0)} ms) · ${s.context}`}</title>
            </g>
          );
        })}

        {/* X axis ticks */}
        {[0, Math.floor(maxMin / 2), maxMin].map((m, i) => (
          <text
            key={`${m}-${i}`}
            x={xOfMin(m)}
            y={h - 6}
            textAnchor={i === 0 ? 'start' : i === 2 ? 'end' : 'middle'}
            className="fill-stone-400 text-[10px] num dark:fill-stone-500"
          >
            {m}m
          </text>
        ))}
      </svg>
    </div>
  );
}
