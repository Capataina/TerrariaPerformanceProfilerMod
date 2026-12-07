import { useLayoutEffect, useRef, useState } from 'react';
import type { RecentSecond, StallItem, TimelineMinute } from '../api/types';
import { formatDuration } from './Badge';

interface TimelineChartProps {
  minutes: TimelineMinute[];
  recentSeconds?: RecentSecond[];
  stalls: StallItem[];
  highlightedStallIds?: Set<number>;
  onSelectStall: (stallId: number) => void;
}

export function TimelineChart({
  minutes,
  recentSeconds = [],
  stalls,
  highlightedStallIds,
  onSelectStall,
}: TimelineChartProps) {
  const wrapRef = useRef<HTMLDivElement | null>(null);
  const svgBoxRef = useRef<HTMLDivElement | null>(null);
  const [svgWidth, setSvgWidth] = useState(720);
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);

  useLayoutEffect(() => {
    const el = svgBoxRef.current ?? wrapRef.current;
    if (!el) return;
    const measure = () => {
      const rect = el.getBoundingClientRect();
      setSvgWidth(Math.max(320, Math.floor(rect.width)));
    };
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  // Use full-session minute buckets once >=2 minutes exist; fall back to live 1s stream during minute 1.
  const useMinutes = minutes.length >= 2;
  const points = useMinutes
    ? minutes.map((m) => ({
        xVal: m.minute,
        label: `min ${m.minute}`,
        fps: m.fps,
        frameMs: m.frameMs,
        ramMb: m.ramMb,
        context: m.boss ? `Boss: ${m.boss}` : m.biome,
      }))
    : recentSeconds.map((s, idx) => ({
        xVal: idx,
        label: formatDuration(s.secondOffset),
        fps: s.fps,
        frameMs: s.frameMs,
        ramMb: s.ramMb,
        context: 'Live',
      }));

  if (points.length === 0) {
    return (
      <div
        ref={wrapRef}
        className="flex h-60 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400"
      >
        Collecting live session FPS samples...
      </div>
    );
  }

  const w = svgWidth;
  const h = 300;
  const padL = 34;
  const padR = 14;
  const padT = 18;
  const padB = 26;
  const plotW = Math.max(100, w - padL - padR);
  const plotH = h - padT - padB;

  const maxX = Math.max(1, points[points.length - 1].xVal);
  const minX = points[0].xVal;
  const spanX = Math.max(1, maxX - minX);
  const xOf = (val: number) => padL + (points.length === 1 ? plotW / 2 : ((val - minX) / spanX) * plotW);
  const yOfFps = (fps: number) => padT + plotH - (Math.max(0, Math.min(64, fps)) / 64) * plotH;

  // Split into contiguous segments whenever minute buckets jump across a pause gap (>1 min)
  // so the chart never draws a fake diagonal drop across missing minutes.
  type ChartPoint = (typeof points)[number];
  const segments: ChartPoint[][] = [];
  const pauseGaps: { fromX: number; toX: number; minutes: number }[] = [];
  for (let i = 0; i < points.length; i++) {
    const p = points[i];
    const prev = i > 0 ? points[i - 1] : null;
    if (!prev || (useMinutes && p.xVal - prev.xVal > 1)) {
      if (prev && useMinutes && p.xVal - prev.xVal > 1) {
        pauseGaps.push({ fromX: prev.xVal, toX: p.xVal, minutes: p.xVal - prev.xVal - 1 });
      }
      segments.push([p]);
    } else {
      segments[segments.length - 1].push(p);
    }
  }

  const segmentPaths = segments.map((seg) => {
    const line = seg
      .map((p, i) => `${i === 0 ? 'M' : 'L'}${xOf(p.xVal).toFixed(1)},${yOfFps(p.fps).toFixed(1)}`)
      .join(' ');
    const area =
      seg.length > 1
        ? `${line} L${xOf(seg[seg.length - 1].xVal).toFixed(1)},${(padT + plotH).toFixed(1)} L${xOf(seg[0].xVal).toFixed(1)},${(padT + plotH).toFixed(1)} Z`
        : '';
    return { seg, line, area };
  });

  // Identify contiguous boss fight bands on full-session timeline.
  const bossBands: { start: number; end: number; boss: string }[] = [];
  if (useMinutes) {
    for (const m of minutes) {
      if (!m.boss) continue;
      const prev = bossBands[bossBands.length - 1];
      if (prev && prev.boss === m.boss && m.minute <= prev.end + 1) {
        prev.end = m.minute;
      } else {
        bossBands.push({ start: m.minute, end: m.minute + 1, boss: m.boss });
      }
    }
  }

  const hovered = hoveredIdx !== null && hoveredIdx < points.length ? points[hoveredIdx] : null;
  const latest = points[points.length - 1];
  const readout = hovered ?? latest;

  return (
    <div ref={wrapRef} className="flex h-full flex-col gap-3" data-testid="session-timeline-chart">
      <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-stone-500 dark:text-stone-400">
        <div className="flex flex-wrap items-center gap-3.5 text-[11px]">
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-full bg-emerald-500" />
            FPS
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-full bg-red-500" />
            Freeze pin (click to jump below)
          </span>
          {bossBands.length > 0 && (
            <span className="inline-flex items-center gap-1.5">
              <span className="h-2 w-3 rounded-sm border border-amber-500/50 bg-amber-500/25" />
              Boss fight
            </span>
          )}
        </div>
        <div className="num rounded-md bg-stone-100/90 px-2 py-0.5 text-[11px] text-stone-700 dark:bg-stone-800/80 dark:text-stone-200">
          {readout.label} · <strong>{readout.fps.toFixed(0)} FPS</strong> ({readout.frameMs.toFixed(1)} ms) · {readout.context}
        </div>
      </div>

      <div ref={svgBoxRef} className="h-[300px] w-full overflow-hidden">
        <svg width={w} height={h} viewBox={`0 0 ${w} ${h}`} className="block h-full w-full select-none overflow-hidden">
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
                className={fps === 60 ? 'stroke-emerald-500/35' : 'stroke-stone-200 dark:stroke-stone-800'}
                strokeDasharray={fps === 60 ? '4 4' : undefined}
                strokeWidth="1"
              />
              <text x={padL - 7} y={y + 3.5} textAnchor="end" className="num fill-stone-400 text-[10px] dark:fill-stone-500">
                {fps}
              </text>
            </g>
          );
        })}

        {/* Boss encounter bands */}
        {bossBands.map((b, idx) => {
          const x1 = xOf(b.start);
          const x2 = Math.max(x1 + 18, xOf(b.end));
          return (
            <g key={`${b.boss}-${idx}`}>
              <rect
                x={x1}
                y={padT}
                width={x2 - x1}
                height={plotH}
                className="fill-amber-500/12 stroke-amber-500/30"
                strokeWidth="1"
                rx="4"
              />
              <text x={x1 + 6} y={padT + 13} className="fill-amber-600 text-[10px] font-medium dark:fill-amber-400">
                {b.boss}
              </text>
            </g>
          );
        })}

        {/* Pause gap spans (when historical sessions contain multi-minute unfocused breaks) */}
        {pauseGaps.map((g, idx) => {
          const gx1 = xOf(g.fromX);
          const gx2 = xOf(g.toX);
          const gw = Math.max(0, gx2 - gx1);
          return (
            <g key={`gap-${idx}`}>
              <rect
                x={gx1}
                y={padT}
                width={gw}
                height={plotH}
                className="fill-stone-200/40 dark:fill-stone-800/35"
              />
              {gw >= 64 && (
                <text
                  x={gx1 + gw / 2}
                  y={padT + plotH / 2}
                  textAnchor="middle"
                  className="fill-stone-400 text-[10px] dark:fill-stone-500"
                >
                  Paused ({g.minutes}m)
                </text>
              )}
            </g>
          );
        })}

        {/* Contiguous Area + Line segments */}
        {segmentPaths.map(({ seg, line, area }, idx) => (
          <g key={`seg-${idx}`}>
            {area && <path d={area} className="fill-emerald-500/10 dark:fill-emerald-500/12" />}
            {seg.length > 1 ? (
              <path d={line} fill="none" className="stroke-emerald-600 dark:stroke-emerald-400" strokeWidth="2.2" strokeLinejoin="round" />
            ) : (
              <circle
                cx={xOf(seg[0].xVal)}
                cy={yOfFps(seg[0].fps)}
                r="3.2"
                className="fill-emerald-500"
              />
            )}
          </g>
        ))}

        {/* Hover scrub columns (clamped strictly inside plot bounds so 1-2 point graphs never steal neighbour clicks) */}
        {points.map((p, i) => {
          const x = xOf(p.xVal);
          const colW = Math.max(8, plotW / Math.max(1, points.length));
          const rx = Math.max(padL, x - colW / 2);
          const rx2 = Math.min(padL + plotW, x + colW / 2);
          return (
            <rect
              key={`${p.label}-${i}`}
              x={rx}
              y={padT}
              width={Math.max(2, rx2 - rx)}
              height={plotH}
              fill="transparent"
              onMouseEnter={() => setHoveredIdx(i)}
              onMouseLeave={() => setHoveredIdx(null)}
            />
          );
        })}

        {hovered && (
          <g className="pointer-events-none">
            <line
              x1={xOf(hovered.xVal)}
              x2={xOf(hovered.xVal)}
              y1={padT}
              y2={padT + plotH}
              className="stroke-stone-400 dark:stroke-stone-600"
              strokeDasharray="2 2"
            />
            <circle
              cx={xOf(hovered.xVal)}
              cy={yOfFps(hovered.fps)}
              r="4"
              className="fill-emerald-500 stroke-white dark:stroke-stone-950"
              strokeWidth="1.5"
            />
          </g>
        )}

        {/* Clickable Freeze Pins */}
        {useMinutes &&
          stalls.slice(0, 12).map((s) => {
            const m = s.secondOffset / 60;
            const x = Math.min(w - padR, Math.max(padL, xOf(m)));
            const nearest = minutes.reduce(
              (best, cur) => (Math.abs(cur.minute - m) < Math.abs(best.minute - m) ? cur : best),
              minutes[0],
            );
            const y = yOfFps(nearest.fps);
            const selected = highlightedStallIds?.has(s.id) ?? false;
            const color = s.cause === 'GC' ? 'fill-amber-500 stroke-stone-950' : 'fill-red-500 stroke-stone-950';
            return (
              <g
                key={s.id}
                className="cursor-pointer"
                onClick={() => onSelectStall(s.id)}
                data-testid={`stall-pin-${s.id}`}
              >
                <circle cx={x} cy={y} r="15" fill="transparent" />
                {selected && <circle cx={x} cy={y} r="10.5" className="fill-red-500/20 stroke-red-500/75" strokeWidth="1.5" />}
                <circle cx={x} cy={y} r={selected ? '6.5' : '5.5'} className={color} strokeWidth="2" />
                <title>{`${s.cause === 'GC' ? 'Memory Stutter' : 'Lag Freeze'} (${(s.durationMs / 1000).toFixed(2)}s) · ${s.context} — click to inspect below`}</title>
              </g>
            );
          })}

        {/* X axis labels */}
        {[0, Math.floor((points.length - 1) / 2), points.length - 1].map((idx, i) => {
          const pt = points[idx];
          if (!pt) return null;
          return (
            <text
              key={`${idx}-${i}`}
              x={xOf(pt.xVal)}
              y={h - 6}
              textAnchor={i === 0 ? 'start' : i === 2 ? 'end' : 'middle'}
              className="num fill-stone-400 text-[10px] dark:fill-stone-500"
            >
              {useMinutes ? `${pt.xVal}m` : pt.label}
            </text>
          );
        })}
      </svg>
      </div>
    </div>
  );
}
