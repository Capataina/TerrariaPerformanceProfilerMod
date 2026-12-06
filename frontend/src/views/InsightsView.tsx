import { useMemo, useState } from 'react';
import { ChevronRight, Sparkles, Wrench } from 'lucide-react';
import type { InsightItem, InsightsResponse } from '../api/types';
import { Badge, severityTone } from '../components/Badge';
import { Collapsible } from '../components/Collapsible';
import { SlidingTabs } from '../components/SlidingTabs';
import { ModInlinePanel } from '../panels/ModInlinePanel';

interface InsightsViewProps {
  data: InsightsResponse | null;
  sessionId: string | null;
  refreshKey: number;
  includeLow: boolean;
  onToggleIncludeLow: (v: boolean) => void;
  onGoToSessions: () => void;
}

type CategoryKey = 'all' | 'UnusedOverhead' | 'Interactions' | 'LagAndMemory';

const GROUPS = [
  { key: 'UnusedOverhead', label: 'Unused Mods You Can Remove' },
  { key: 'Interactions', label: 'Mods Clashing Together & Recent Drops' },
  { key: 'LagAndMemory', label: 'Lag Spikes, Freezes & Memory' },
] as const;

export function InsightsView({
  data,
  sessionId,
  refreshKey,
  includeLow,
  onToggleIncludeLow,
  onGoToSessions,
}: InsightsViewProps) {
  const [catFilter, setCatFilter] = useState<CategoryKey>('all');
  const [expandedEvidence, setExpandedEvidence] = useState<Set<string>>(() => new Set());
  const [expandedModCards, setExpandedModCards] = useState<Set<string>>(() => new Set());

  const insights = data?.insights ?? [];
  const filtered = catFilter === 'all' ? insights : insights.filter((i) => i.category === catFilter);

  const tabOptions = useMemo(
    () => [
      { key: 'all' as const, label: `All (${insights.length})` },
      { key: 'UnusedOverhead' as const, label: `Unused Mods (${insights.filter((i) => i.category === 'UnusedOverhead').length})` },
      { key: 'Interactions' as const, label: `Interactions (${insights.filter((i) => i.category === 'Interactions').length})` },
      { key: 'LagAndMemory' as const, label: `Lag & GC (${insights.filter((i) => i.category === 'LagAndMemory').length})` },
    ],
    [insights],
  );

  const toggleEvidence = (id: string) =>
    setExpandedEvidence((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });

  const toggleModCard = (id: string) =>
    setExpandedModCards((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });

  return (
    <div className="space-y-5">
      {/* Filter Bar */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <SlidingTabs
          options={tabOptions}
          value={catFilter}
          onChange={setCatFilter}
          ariaLabel="Filter insight categories"
          size="sm"
        />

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
                      sessionId={sessionId}
                      refreshKey={refreshKey}
                      evidenceOpen={expandedEvidence.has(item.id)}
                      modOpen={expandedModCards.has(item.id)}
                      onToggleEvidence={() => toggleEvidence(item.id)}
                      onToggleMod={() => toggleModCard(item.id)}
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
  sessionId,
  refreshKey,
  evidenceOpen,
  modOpen,
  onToggleEvidence,
  onToggleMod,
  onGoToSessions,
}: {
  item: InsightItem;
  sessionId: string | null;
  refreshKey: number;
  evidenceOpen: boolean;
  modOpen: boolean;
  onToggleEvidence: () => void;
  onToggleMod: () => void;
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
      className={`overflow-hidden rounded-xl border border-stone-200 border-l-[3px] bg-white dark:border-stone-800 dark:bg-stone-900/70 ${accent}`}
    >
      <div className="space-y-3 p-4">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0 space-y-1">
            <div className="flex flex-wrap items-center gap-2">
              <Badge tone={severityTone(item.severity)}>
                {item.severity === 'red' ? 'High Impact' : item.severity === 'orange' ? 'Recommended' : 'Worth Checking'}
              </Badge>
              <h3 className="text-sm font-semibold text-stone-900 dark:text-stone-100">{item.headline}</h3>
            </div>
            <p className="text-xs text-stone-600 dark:text-stone-400">{item.summary}</p>
          </div>

          <div className="flex shrink-0 items-center gap-2">
            {item.id.startsWith('regression-') && (
              <button
                type="button"
                onClick={onGoToSessions}
                className="btn-press cursor-pointer rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
              >
                Compare runs →
              </button>
            )}
            {item.modName && (
              <button
                type="button"
                onClick={onToggleMod}
                aria-expanded={modOpen}
                className={`btn-press inline-flex cursor-pointer items-center gap-1 rounded-md border px-2.5 py-1 text-xs font-medium ${
                  modOpen
                    ? 'border-stone-900 bg-stone-900 text-stone-50 dark:border-stone-100 dark:bg-stone-100 dark:text-stone-950'
                    : 'border-stone-200 text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800'
                }`}
              >
                <ChevronRight className={`chevron-rot h-3 w-3 ${modOpen ? 'rotate-90' : ''}`} />
                {modOpen ? 'Hide mod' : 'Inspect mod'}
              </button>
            )}
            <button
              type="button"
              onClick={onToggleEvidence}
              aria-expanded={evidenceOpen}
              className="btn-press inline-flex cursor-pointer items-center gap-1 rounded-md px-2 py-1 text-xs text-stone-500 hover:bg-stone-100 hover:text-stone-800 dark:text-stone-400 dark:hover:bg-stone-800 dark:hover:text-stone-200"
            >
              <ChevronRight className={`chevron-rot h-3.5 w-3.5 ${evidenceOpen ? 'rotate-90' : ''}`} />
              Proof
            </button>
          </div>
        </div>

        {item.action && (
          <div className="flex items-center gap-2 rounded-lg border border-stone-200/80 bg-stone-50/80 px-3 py-2 text-xs text-stone-800 dark:border-stone-800 dark:bg-stone-950/50 dark:text-stone-200">
            <Wrench className="h-3.5 w-3.5 shrink-0 text-emerald-600 dark:text-emerald-400" />
            <span>
              <strong className="font-semibold text-stone-900 dark:text-stone-100">Do this:</strong> {item.action}
            </span>
          </div>
        )}
      </div>

      <Collapsible open={evidenceOpen}>
        <div className="border-t border-stone-100 bg-stone-50/70 px-4 py-2.5 text-[11px] text-stone-600 num dark:border-stone-800/80 dark:bg-stone-950/40 dark:text-stone-300">
          {item.evidence}
        </div>
      </Collapsible>

      {item.modName && (
        <Collapsible open={modOpen}>
          <ModInlinePanel modName={item.modName} sessionId={sessionId} refreshKey={refreshKey} />
        </Collapsible>
      )}
    </article>
  );
}
