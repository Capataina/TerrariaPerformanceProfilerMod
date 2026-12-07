/**
 * Semantic two-tone CPU bar: blue = Update simulation, purple = Draw rendering.
 */
export function PhaseBar({
  updateMs,
  drawMs,
  maxMs,
}: {
  updateMs: number;
  drawMs: number;
  maxMs: number;
}) {
  const cap = Math.max(0.05, maxMs);
  const upPct = Math.min(100, (updateMs / cap) * 100);
  const drPct = Math.min(100 - upPct, (drawMs / cap) * 100);

  return (
    <div
      className="flex h-2 w-full min-w-[84px] overflow-hidden rounded-full bg-stone-200 dark:bg-stone-800"
      title={`Update: ${updateMs.toFixed(2)} ms · Draw: ${drawMs.toFixed(2)} ms`}
    >
      <div className="bar-grow h-full bg-blue-500 dark:bg-blue-500" style={{ width: `${upPct.toFixed(1)}%` }} />
      <div className="bar-grow h-full bg-purple-500 dark:bg-purple-500" style={{ width: `${drPct.toFixed(1)}%` }} />
    </div>
  );
}
