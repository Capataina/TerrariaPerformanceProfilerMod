import { useMemo, useState } from 'react';
import { ChevronRight, ChevronsUp, Link2, Search } from 'lucide-react';
import type { ModsResponse } from '../api/types';
import { Badge, playerStatusLabel, statusTagTone } from '../components/Badge';
import { Collapsible } from '../components/Collapsible';
import { SlidingTabs } from '../components/SlidingTabs';
import { ModInlinePanel } from '../panels/ModInlinePanel';

interface ModsViewProps {
  data: ModsResponse | null;
  sessionId: string | null;
  refreshKey: number;
  expandedMods: Set<string>;
  onToggleMod: (modName: string) => void;
  onCollapseAll: () => void;
}

type FilterKey = 'all' | 'unused' | 'heavy' | 'utility';
type SortKey = 'cpu' | 'allocs' | 'ram' | 'usage';

const DEFAULT_VISIBLE = 25;

export function ModsView({
  data,
  sessionId,
  refreshKey,
  expandedMods,
  onToggleMod,
  onCollapseAll,
}: ModsViewProps) {
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<FilterKey>('all');
  const [sortBy, setSortBy] = useState<SortKey>('cpu');
  const [showAllTail, setShowAllTail] = useState(false);

  const mods = data?.mods ?? [];
  const interactions = data?.interactions ?? [];

  const counts = useMemo(() => {
    let unused = 0;
    let heavy = 0;
    let utility = 0;
    for (const m of mods) {
      if (m.statusTag === 'Drop?') unused++;
      if (m.avgMs >= 1.0 || m.statusTag === 'Heavy') heavy++;
      if (m.archetype === 'Utility') utility++;
    }
    return { unused, heavy, utility };
  }, [mods]);

  const filterOptions = useMemo(
    () => [
      { key: 'all' as const, label: `All (${mods.length})` },
      { key: 'unused' as const, label: `Safe to Remove (${counts.unused})` },
      { key: 'heavy' as const, label: `High Lag (${counts.heavy})` },
      { key: 'utility' as const, label: `QoL Helpers (${counts.utility})` },
    ],
    [mods.length, counts.unused, counts.heavy, counts.utility],
  );

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    const list = mods.filter((m) => {
      if (q && !m.name.toLowerCase().includes(q) && !m.displayName.toLowerCase().includes(q)) return false;
      if (filter === 'unused') return m.statusTag === 'Drop?';
      if (filter === 'heavy') return m.avgMs >= 1.0 || m.statusTag === 'Heavy';
      if (filter === 'utility') return m.archetype === 'Utility';
      return true;
    });

    list.sort((a, b) => {
      if (sortBy === 'allocs') return b.allocKbPerSec - a.allocKbPerSec;
      if (sortBy === 'ram') return b.ramMb - a.ramMb;
      if (sortBy === 'usage') return b.lifetimeInteractions - a.lifetimeInteractions;
      return b.avgMs - a.avgMs;
    });
    return list;
  }, [mods, search, filter, sortBy]);

  const maxMs = Math.max(0.1, ...mods.map((m) => m.avgMs));
  const visibleRows = showAllTail || search.trim().length > 0 || filter !== 'all' ? filtered : filtered.slice(0, DEFAULT_VISIBLE);
  const hiddenTailCount = Math.max(0, filtered.length - visibleRows.length);
  const visibleSharePct = visibleRows.reduce((acc, m) => acc + m.sharePct, 0);

  return (
    <div className="space-y-5">
      {/* Toolbar */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-2.5">
          <div className="relative w-64">
            <Search className="pointer-events-none absolute top-1/2 left-3 h-3.5 w-3.5 -translate-y-1/2 text-stone-400" />
            <input
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search mods..."
              aria-label="Search mods"
              className="w-full rounded-lg border border-stone-200 bg-white py-1.5 pr-3 pl-8 text-xs text-stone-900 placeholder:text-stone-400 focus:border-blue-500 focus:outline-none dark:border-stone-800 dark:bg-stone-900 dark:text-stone-100"
            />
          </div>

          {expandedMods.size >= 2 && (
            <button
              type="button"
              onClick={onCollapseAll}
              data-testid="collapse-all-mods"
              className="btn-press inline-flex cursor-pointer items-center gap-1 rounded-lg border border-stone-200 bg-white px-2.5 py-1.5 text-xs font-medium text-stone-600 hover:bg-stone-100 hover:text-stone-900 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300 dark:hover:bg-stone-800"
            >
              <ChevronsUp className="h-3.5 w-3.5" />
              Collapse all ({expandedMods.size})
            </button>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-2.5">
          <SlidingTabs
            options={filterOptions}
            value={filter}
            onChange={setFilter}
            ariaLabel="Filter mods"
            size="sm"
          />

          <select
            value={sortBy}
            onChange={(e) => setSortBy(e.target.value as SortKey)}
            aria-label="Sort mods"
            className="rounded-lg border border-stone-200 bg-white px-2.5 py-1.5 text-xs text-stone-700 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300"
          >
            <option value="cpu">Sort: Lag impact</option>
            <option value="allocs">Sort: Memory churn</option>
            <option value="ram">Sort: RAM used</option>
            <option value="usage">Sort: Times used</option>
          </select>
        </div>
      </div>

      {/* Main Mod Matrix (Aligned Grid Rows + Inline Multi-Open Accordion Drawers) */}
      <section className="overflow-hidden rounded-xl border border-stone-200 bg-white dark:border-stone-800 dark:bg-stone-900/70">
        <div className="overflow-x-auto" data-testid="mods-table-scroll">
          {/* Sticky Column Header */}
          <div className="sticky top-0 z-10 grid min-w-[780px] grid-cols-[24px_minmax(190px,1.5fr)_minmax(130px,1fr)_88px_92px_84px_minmax(130px,0.9fr)_104px] items-center gap-3 border-b border-stone-200 bg-stone-50 px-4 py-2.5 text-[11px] font-medium uppercase tracking-wider text-stone-500 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-400">
            <span />
            <span>Mod</span>
            <span>Lag Impact</span>
            <span className="text-right">Time/Frame</span>
            <span className="text-right">RAM Churn</span>
            <span className="text-right">RAM Used</span>
            <span>Used In-Game</span>
            <span className="text-right">Status</span>
          </div>

          <div className="min-w-[780px] divide-y divide-stone-100 dark:divide-stone-800/70">
            {visibleRows.map((m) => {
              const open = expandedMods.has(m.name);
              const pct = Math.max(4, Math.min(100, (m.avgMs / maxMs) * 100));
              const impactBarColor =
                m.statusTag === 'Drop?' || m.avgMs >= 3.0
                  ? 'bg-red-500'
                  : m.avgMs >= 1.2 || m.statusTag === 'Heavy'
                    ? 'bg-amber-500'
                    : 'bg-emerald-500/80';
              return (
                <div key={m.name}>
                  <button
                    type="button"
                    onClick={() => onToggleMod(m.name)}
                    aria-expanded={open}
                    data-testid={`mod-row-${m.name}`}
                    className={`row-interactive grid w-full cursor-pointer grid-cols-[24px_minmax(190px,1.5fr)_minmax(130px,1fr)_88px_92px_84px_minmax(130px,0.9fr)_104px] items-center gap-3 px-4 py-2.5 text-left text-xs ${
                      open ? 'bg-stone-50/90 dark:bg-stone-800/40' : ''
                    }`}
                  >
                    <ChevronRight
                      className={`chevron-rot h-3.5 w-3.5 text-stone-400 ${
                        open ? 'rotate-90 text-stone-800 dark:text-stone-100' : ''
                      }`}
                    />
                    <div className="min-w-0">
                      <div className="truncate font-medium text-stone-900 dark:text-stone-100">{m.displayName}</div>
                      <div className="truncate text-[11px] text-stone-400">
                        {m.name} · v{m.version}
                      </div>
                    </div>
                    <div className="flex items-center gap-2">
                      <div className="h-2 flex-1 overflow-hidden rounded-full bg-stone-200 dark:bg-stone-800">
                        <div className={`bar-grow h-full rounded-full ${impactBarColor}`} style={{ width: `${pct.toFixed(0)}%` }} />
                      </div>
                      <span className="num w-8 text-right text-[11px] text-stone-400">{m.sharePct.toFixed(0)}%</span>
                    </div>
                    <div className="num text-right font-medium text-stone-900 dark:text-stone-100">
                      {m.avgMs.toFixed(1)} ms
                    </div>
                    <div className="num text-right text-stone-600 dark:text-stone-300">
                      {m.allocKbPerSec.toFixed(0)} KB/s
                    </div>
                    <div className="num text-right text-stone-600 dark:text-stone-300">
                      {m.ramMb.toFixed(0)} MB
                    </div>
                    <div className="truncate text-stone-600 dark:text-stone-300">
                      {m.archetype === 'Utility' ? (
                        <span className="text-stone-500 dark:text-stone-400">Always-on QoL</span>
                      ) : m.lifetimeInteractions === 0 ? (
                        <span className="font-medium text-red-600 dark:text-red-400">Never used ({m.lifetimeRuns}r)</span>
                      ) : (
                        <span className="num">
                          {m.lifetimeInteractions.toLocaleString()}× ({m.lifetimeRuns}r)
                        </span>
                      )}
                    </div>
                    <div className="text-right">
                      <Badge tone={statusTagTone(m.statusTag)}>{playerStatusLabel(m.statusTag)}</Badge>
                    </div>
                  </button>

                  <Collapsible open={open}>
                    <ModInlinePanel modName={m.name} sessionId={sessionId} refreshKey={refreshKey} />
                  </Collapsible>
                </div>
              );
            })}
          </div>
        </div>

        {/* Primary-Signal Tail Collapse */}
        {hiddenTailCount > 0 && (
          <div className="flex items-center justify-between border-t border-stone-200 bg-stone-50/70 px-4 py-2 text-xs text-stone-500 dark:border-stone-800 dark:bg-stone-900/50 dark:text-stone-400">
            <span>
              Showing {visibleRows.length} primary of {filtered.length} mods ({Math.min(100, visibleSharePct).toFixed(0)}% of mod CPU)
            </span>
            <button
              type="button"
              onClick={() => setShowAllTail(true)}
              className="cursor-pointer font-medium text-blue-600 hover:underline dark:text-blue-400"
            >
              Show remaining {hiddenTailCount} low-cost mods
            </button>
          </div>
        )}
      </section>

      {/* Mod x Mod Interactions Table */}
      <section className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
        <div className="mb-3 flex items-center gap-2">
          <Link2 className="h-4 w-4 text-stone-400" />
          <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
            Mod × Mod Interactions ({interactions.length})
          </h2>
        </div>

        {interactions.length === 0 ? (
          <p className="text-xs text-stone-500 dark:text-stone-400">
            No cross-mod co-spikes, heavy nested call chains, or cross-session amplification detected yet.
          </p>
        ) : (
          <div className="divide-y divide-stone-100 dark:divide-stone-800/70">
            {interactions.map((inter, idx) => (
              <div key={`${inter.modA}-${inter.modB}-${idx}`} className="flex flex-wrap items-center justify-between gap-3 py-2.5 text-xs first:pt-0 last:pb-0">
                <div className="flex flex-wrap items-center gap-2">
                  <Badge tone={inter.kind === 'co-spike' ? 'orange' : inter.kind === 'nested-call' ? 'purple' : 'amber'}>
                    {inter.kind}
                  </Badge>
                  <button type="button" onClick={() => onToggleMod(inter.modA)} className="cursor-pointer font-medium text-stone-900 hover:underline dark:text-stone-100">
                    {inter.modA}
                  </button>
                  <span className="text-stone-400">{inter.kind === 'nested-call' ? '→' : '+'}</span>
                  <button type="button" onClick={() => onToggleMod(inter.modB)} className="cursor-pointer font-medium text-stone-900 hover:underline dark:text-stone-100">
                    {inter.modB}
                  </button>
                </div>
                <span className="text-stone-600 dark:text-stone-300">{inter.detail}</span>
              </div>
            ))}
          </div>
        )}
      </section>
    </div>
  );
}
