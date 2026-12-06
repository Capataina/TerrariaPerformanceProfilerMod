export function Sparkline({ points }: { points: { label: string; value: number }[] }) {
  if (points.length < 2) {
    return <p className="text-xs text-stone-500 dark:text-stone-400">Need ≥2 saved sessions to plot a cross-session trend.</p>;
  }

  const w = 360;
  const h = 64;
  const max = Math.max(0.1, ...points.map((p) => p.value));
  const min = Math.min(...points.map((p) => p.value));
  const span = Math.max(0.05, max - min);

  const path = points
    .map((p, i) => {
      const x = 6 + (i / (points.length - 1)) * (w - 12);
      const y = h - 8 - ((p.value - min) / span) * (h - 16);
      return `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`;
    })
    .join(' ');

  return (
    <div>
      <svg viewBox={`0 0 ${w} ${h}`} className="h-16 w-full">
        <path d={path} fill="none" className="stroke-blue-500" strokeWidth="2" />
        {points.map((p, i) => {
          const x = 6 + (i / (points.length - 1)) * (w - 12);
          const y = h - 8 - ((p.value - min) / span) * (h - 16);
          return (
            <circle key={`${p.label}-${i}`} cx={x} cy={y} r="3" className="fill-blue-500">
              <title>{`${p.label}: ${p.value.toFixed(2)} ms/t`}</title>
            </circle>
          );
        })}
      </svg>
      <div className="flex justify-between text-[11px] text-stone-500 num dark:text-stone-400">
        <span>{points[0].label}: {points[0].value.toFixed(2)} ms</span>
        <span>{points[points.length - 1].label}: {points[points.length - 1].value.toFixed(2)} ms</span>
      </div>
    </div>
  );
}
