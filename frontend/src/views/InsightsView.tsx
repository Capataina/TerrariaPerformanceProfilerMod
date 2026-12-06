import { useState } from 'react';
import { ChevronDown, ChevronRight, Sparkles } from 'lucide-react';
import type { InsightItem, InsightsResponse } from '../api/types';
import { Badge, severityTone } from '../components/Badge';

interface InsightsViewProps {
  data: InsightsResponse | null;
  includeLow: boolean;
  onToggleIncludeLow: (v: boolean) => void;
  onInspectMod: (modName: string) => void;
  onGoToSessions: () => void;
}

const GROUPS = [
  { key: 'UnusedOverhead', label: 'Unused Overhead & Removal Candidates' },
  { key: 'Interactions', label: 'Mod Interactions & Regressions' },
  { key: 'LagAndMemory', label: 'Lag Spikes, GC & Memory' },
] as const;

export function InsightsView({
  data,
  includeLow,
  onToggleIncludeLow,
  onInspectMod,
  onGoToSessions,
}: InsightsViewProps) {
  const [catFilter, setCatFilter] = useState<string>('all');
  const [expandedEvidence, setExpandedEvidence] = useState<Record<string, boolean>>({});

  const insights = data?.insights ?? [];
  const filtered = catFilter === 'all' ? insights : insights.filter((i) => i.category === catFilter);

  const toggleEvidence = (id: string) =>
    setExpandedEvidence((prev) => ({ ...prev, [id]: !prev[id] }));

  return (
    <div className="space-y-5">
      {/* Filter Bar */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-2">
          {[
            { key: 'all', label: `All (${insights.length})` },
            { key: 'UnusedOverhead', label: `Unused Mods (${insights.filter((i) => i.category === 'UnusedOverhead').length})` },
            { key: 'Interactions', label: `Interactions (${insights.filter((i) => i.category === 'Interactions').length})` },
            { key: 'LagAndMemory', label: `Lag & GC (${insights.filter((i) => i.category === 'LagAndMemory').length})` },
          ].map((tab) => (
            <button
              key={tab.key}
              type="button"
              onClick={() => setCatFilter(tab.key)}
              className={`btn-press rounded-lg border px-2.5 py-1.5 text-xs font-medium ${
                catFilter === tab.key
                  ? 'border-stone-900 bg-stone-900 text-stone-50 dark:border-stone-100 dark:bg-stone-100 dark:text-stone-900'
                  : 'border-stone-200 bg-white text-stone-600 hover:bg-stone-100 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300 dark:hover:bg-stone-800'
              }`}
            >
              {tab.label}
            </button>
          ))}
        </div>

        <label className="inline-flex cursor-pointer items-center gap-2 text-xs text-stone-600 dark:text-stone-400">
          <input
            type="checkbox"
            checked={includeLow}
            onChange={(e) => onToggleIncludeLow(e.target.checked)}
            className="rounded border-stone-300 accent-stone-900 dark:border-stone-700 dark:accent-stone-100"
          />
          Show info / low confidence {data && data.hiddenCount > 0 ? `(+${data.hiddenCount})` : ''}
        </label>
      </div>

      {/* Grouped Feed */}
      {filtered.length === 0 ? (
        <div className="flex min-h-[260px] flex-col items-center justify-center rounded-xl border border-stone-200 bg-white p-8 text-center dark:border-stone-800 dark:bg-stone-900/60">
          <Sparkles className="h-7 w-7 text-emerald-500" />
          <h3 className="mt-2.5 text-sm font-semibold text-stone-900 dark:text-stone-100">
            {data?.warming ? 'Warming up baseline...' : 'Everything looks clean'}
          </h3>
          <p className="mt-1 max-w-sm text-xs text-stone-500 dark:text-stone-400">
            {data?.warming
              ? 'Insights unlock after 60 seconds of active play to prevent false minute-1 noise.'
              : 'No actionable bottlenecks or unused heavy mods match the current filter.'}
          </p>
        </div>
      ) : (
        <div className="space-y-6">
          {GROUPS.filter((g) => catFilter === 'all' || catFilter === g.key).map((group) => {
            const items = filtered.filter((i) => i.category === group.key);
            if (items.length === 0) return null;

            return (
              <section key={group.key} className="space-y-2.5">
                <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                  {group.label}
                </h2>
                <div className="space-y-2.5">
                  {items.map((item) => (
                    <InsightCard
                      key={item.id}
                      item={item}
                      expanded={!!expandedEvidence[item.id]}
                      onToggleEvidence={() => toggleEvidence(item.id)}
                      onInspectMod={onInspectMod}
                      onGoToSessions={onGoToSessions}
                    />
                  ))}
                </div>
              </section>
            );
          })}
        </div>
      )}
    </div>
  );
}

function InsightCard({
  item,
  expanded,
  onToggleEvidence,
  onInspectMod,
  onGoToSessions,
}: {
  item: InsightItem;
  expanded: boolean;
  onToggleEvidence: () => void;
  onInspectMod: (mod: string) => void;
  onGoToSessions: () => void;
}) {
  const accent =
    item.severity === 'red'
      ? 'border-l-red-500'
      : item.severity === 'orange'
        ? 'border-l-orange-500'
        : item.severity === 'amber'
          ? 'border-l-amber-500'
          : 'border-l-stone-400';

  return (
    <article
      className={`rounded-xl border border-stone-200 border-l-[3px] bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70 ${accent}`}
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 space-y-1">
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={severityTone(item.severity)}>{item.confidence} confidence</Badge>
            <h3 className="text-sm font-semibold text-stone-900 dark:text-stone-100">{item.headline}</h3>
          </div>
          <p className="text-xs text-stone-600 dark:text-stone-400">{item.summary}</p>
        </div>

        <div className="flex shrink-0 items-center gap-2">
          {item.id.startsWith('regression-') && (
            <button
              type="button"
              onClick={onGoToSessions}
              className="btn-press rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
            >
              Open diff →
            </button>
          )}
          {item.modName && (
            <button
              type="button"
              onClick={() => onInspectMod(item.modName!)}
              className="btn-press rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
            >
              Inspect mod
            </button>
          )}
          <button
            type="button"
            onClick={onToggleEvidence}
            className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs text-stone-500 hover:bg-stone-100 hover:text-stone-800 dark:text-stone-400 dark:hover:bg-stone-800 dark:hover:text-stone-200"
          >
            {expanded ? <ChevronDown className="h-3.5 w-3.5" /> : <ChevronRight className="h-3.5 w-3.5" />}
            Evidence
          </button>
        </div>
      </div>

      {expanded && (
        <div className="num mt-3 rounded-lg bg-stone-100 px-3 py-2 text-[11px] text-stone-700 dark:bg-stone-950 dark:text-stone-300">
          {item.evidence}
        </div>
      )}
    </article>
  );
}
