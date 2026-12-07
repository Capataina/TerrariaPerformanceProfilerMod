import { useLayoutEffect, useRef, useState } from 'react';
import type { RecentSecond, TimelineMinute } from '../api/types';
import { formatDuration } from './Badge';

interface MemoryTrendChartProps {
  minutes: TimelineMinute[];
  recentSeconds: RecentSecond[];
}

export function MemoryTrendChart({ minutes, recentSeconds }: MemoryTrendChartProps) {
  const wrapRef = useRef<HTMLDivElement | null>(null);
  const svgBoxRef = useRef<HTMLDivElement | null>(null);
  const [svgWidth, setSvgWidth] = useState(720);
  const [hoverIdx, setHoverIdx] = useState<number | null>(null);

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

  const useMinutes = minutes.length >= 2;
  const points = useMinutes
    ? minutes.map((m) => ({
        xVal: m.minute,
        label: `min ${m.minute}`,
        ramMb: m.ramMb,
        allocKb: null as number | null,
      }))
    : recentSeconds.map((s, idx) => ({
        xVal: idx,
        label: formatDuration(s.secondOffset),
        ramMb: s.ramMb,
        allocKb: s.allocKbPerSec,
      }));

  if (points.length === 0) {
    return (
      <div
        ref={wrapRef}
        className="flex h-60 items-center justify-center rounded-lg border border-dashed border-stone-200 text-xs text-stone-500 dark:border-stone-800 dark:text-stone-400"
      >
        Waiting for memory samples...
      </div>
    );
  }

  const w = svgWidth;
  const h = 300;
  const padL = 48;
  const padR = 14;
  const padT = 18;
  const padB = 26;
  const plotW = Math.max(100, w - padL - padR);
  const plotH = h - padT - padB;

  const minRam = Math.min(...points.map((p) => p.ramMb));
  const maxRam = Math.max(...points.map((p) => p.ramMb));
  const span = Math.max(40, (maxRam - minRam) * 1.25);
  const yMin = Math.max(0, minRam - span * 0.15);
  const yMax = yMin + span;

  const minX = points[0].xVal;
  const maxX = Math.max(minX + 1, points[points.length - 1].xVal);
  const spanX = Math.max(1, maxX - minX);
  const xOfVal = (v: number) => padL + (points.length === 1 ? plotW / 2 : ((v - minX) / spanX) * plotW);
  const xOf = (i: number) => xOfVal(points[i].xVal);
  const yOf = (mb: number) => padT + plotH - ((mb - yMin) / Math.max(1, yMax - yMin)) * plotH;

  const segments: Array<typeof points> = [];
  for (let i = 0; i < points.length; i++) {
    const p = points[i];
    const prev = i > 0 ? points[i - 1] : null;
    if (!prev || (useMinutes && p.xVal - prev.xVal > 1)) {
      segments.push([p]);
    } else {
      segments[segments.length - 1].push(p);
    }
  }
  const segmentPaths = segments.map((seg) => {
    const line = seg.map((p, i) => `${i === 0 ? 'M' : 'L'}${xOfVal(p.xVal).toFixed(1)},${yOf(p.ramMb).toFixed(1)}`).join(' ');
    const area =
      seg.length > 1
        ? `${line} L${xOfVal(seg[seg.length - 1].xVal).toFixed(1)},${(padT + plotH).toFixed(1)} L${xOfVal(seg[0].xVal).toFixed(1)},${(padT + plotH).toFixed(1)} Z`
        : '';
    return { seg, line, area };
  });

  const hovered = hoverIdx !== null && hoverIdx < points.length ? points[hoverIdx] : points[points.length - 1];

  return (
    <div ref={wrapRef} className="flex h-full flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-stone-500 dark:text-stone-400">
        <div className="flex items-center gap-3.5 text-[11px]">
          <span className="inline-flex items-center gap-1.5">
            <span className="h-2 w-2 rounded-full bg-blue-500" />
            Managed Heap (MB)
          </span>
          <span className="text-stone-400">{useMinutes ? 'Full session' : 'Live 1s'}</span>
        </div>
        <div className="num rounded-md bg-stone-100/90 px-2 py-0.5 text-[11px] text-stone-700 dark:bg-stone-800/80 dark:text-stone-200">
          {hovered.label} · <strong>{hovered.ramMb.toFixed(0)} MB</strong>
          {hovered.allocKb !== null ? ` · ${hovered.allocKb.toFixed(0)} KB/s churn` : ''}
        </div>
      </div>

      <div ref={svgBoxRef} className="h-[300px] w-full overflow-hidden">
        <svg width={w} height={h} viewBox={`0 0 ${w} ${h}`} className="block h-full w-full select-none overflow-hidden">
        {[0, 0.5, 1].map((t) => {
          const val = yMin + t * (yMax - yMin);
          const y = yOf(val);
          return (
            <g key={t}>
              <line
                x1={padL}
                x2={w - padR}
                y1={y}
                y2={y}
                className="stroke-stone-200 dark:stroke-stone-800"
                strokeDasharray={t === 0.5 ? '3 3' : undefined}
              />
              <text x={padL - 7} y={y + 3.5} textAnchor="end" className="num fill-stone-400 text-[10px] dark:fill-stone-500">
                {val.toFixed(0)}
              </text>
            </g>
          );
        })}

        {segmentPaths.map(({ seg, line, area }, idx) => (
          <g key={`mem-seg-${idx}`}>
            {area && <path d={area} className="fill-blue-500/10 dark:fill-blue-500/12" />}
            {seg.length > 1 ? (
              <path d={line} fill="none" className="stroke-blue-600 dark:stroke-blue-400" strokeWidth="2.2" strokeLinejoin="round" />
            ) : (
              <circle cx={xOfVal(seg[0].xVal)} cy={yOf(seg[0].ramMb)} r="3.2" className="fill-blue-500" />
            )}
          </g>
        ))}

        {points.map((p, i) => {
          const x = xOf(i);
          const colW = Math.max(10, plotW / Math.max(1, points.length));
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
              onMouseEnter={() => setHoverIdx(i)}
              onMouseLeave={() => setHoverIdx(null)}
            />
          );
        })}

        {hoverIdx !== null && hoverIdx < points.length && (
          <g className="pointer-events-none">
            <line
              x1={xOf(hoverIdx)}
              x2={xOf(hoverIdx)}
              y1={padT}
              y2={padT + plotH}
              className="stroke-stone-400 dark:stroke-stone-600"
              strokeDasharray="2 2"
            />
            <circle
              cx={xOf(hoverIdx)}
              cy={yOf(points[hoverIdx].ramMb)}
              r="4"
              className="fill-blue-500 stroke-white dark:stroke-stone-950"
              strokeWidth="1.5"
            />
          </g>
        )}

        {[0, Math.floor((points.length - 1) / 2), points.length - 1].map((idx, i) => {
          const pt = points[idx];
          if (!pt) return null;
          return (
            <text
              key={`${idx}-${i}`}
              x={xOf(idx)}
              y={h - 6}
              textAnchor={i === 0 ? 'start' : i === 2 ? 'end' : 'middle'}
              className="num fill-stone-400 text-[10px] dark:fill-stone-500"
            >
              {pt.label}
            </text>
          );
        })}
      </svg>
      </div>
    </div>
  );
}
