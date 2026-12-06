import { useMemo, useState } from 'react';
import { Link2, Search } from 'lucide-react';
import type { ModsResponse } from '../api/types';
import { Badge, statusTagTone } from '../components/Badge';
import { PhaseBar } from '../components/PhaseBar';

interface ModsViewProps {
  data: ModsResponse | null;
  onInspectMod: (modName: string) => void;
}

type FilterKey = 'all' | 'unused' | 'heavy' | 'utility';
type SortKey = 'cpu' | 'allocs' | 'ram' | 'usage';

const DEFAULT_VISIBLE = 25;

export function ModsView({ data, onInspectMod }: ModsViewProps) {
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
        <div className="relative w-full max-w-xs">
          <Search className="pointer-events-none absolute left-3 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-stone-400" />
          <input
            type="text"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Search mods..."
            aria-label="Search mods"
            className="w-full rounded-lg border border-stone-200 bg-white py-1.5 pl-8 pr-3 text-xs text-stone-900 placeholder:text-stone-400 focus:border-blue-500 focus:outline-none dark:border-stone-800 dark:bg-stone-900 dark:text-stone-100"
          />
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <FilterPill active={filter === 'all'} onClick={() => setFilter('all')}>
            All ({mods.length})
          </FilterPill>
          <FilterPill active={filter === 'unused'} onClick={() => setFilter('unused')}>
            Unused Overhead ({counts.unused})
          </FilterPill>
          <FilterPill active={filter === 'heavy'} onClick={() => setFilter('heavy')}>
            Heavy ({counts.heavy})
          </FilterPill>
          <FilterPill active={filter === 'utility'} onClick={() => setFilter('utility')}>
            Utility ({counts.utility})
          </FilterPill>

          <select
            value={sortBy}
            onChange={(e) => setSortBy(e.target.value as SortKey)}
            aria-label="Sort mods"
            className="rounded-lg border border-stone-200 bg-white px-2.5 py-1.5 text-xs text-stone-700 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300"
          >
            <option value="cpu">Sort: CPU ms</option>
            <option value="allocs">Sort: Allocs/s</option>
            <option value="ram">Sort: RAM MB</option>
            <option value="usage">Sort: Usage</option>
          </select>
        </div>
      </div>

      {/* Main Mod Matrix */}
      <section className="overflow-hidden rounded-xl border border-stone-200 bg-white dark:border-stone-800 dark:bg-stone-900/70">
        <div className="max-h-[540px] overflow-auto" data-testid="mods-table-scroll">
          <table className="w-full text-left text-xs">
            <thead className="sticky top-0 z-10 border-b border-stone-200 bg-stone-50 text-[11px] uppercase tracking-wider text-stone-500 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-400">
              <tr>
                <th className="px-4 py-2.5 font-medium">Mod</th>
                <th className="px-4 py-2.5 font-medium">
                  CPU (<span className="text-blue-500">Update</span> / <span className="text-purple-500">Draw</span>)
                </th>
                <th className="px-4 py-2.5 text-right font-medium">Avg ms</th>
                <th className="px-4 py-2.5 text-right font-medium">Allocs/s</th>
                <th className="px-4 py-2.5 text-right font-medium">tML RAM</th>
                <th className="px-4 py-2.5 font-medium">Usage (Runs)</th>
                <th className="px-4 py-2.5 text-right font-medium">Tag</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-stone-100 dark:divide-stone-800/70">
              {visibleRows.map((m) => (
                <tr
                  key={m.name}
                  onClick={() => onInspectMod(m.name)}
                  className="cursor-pointer hover:bg-stone-50 dark:hover:bg-stone-800/50"
                  data-testid={`mod-row-${m.name}`}
                >
                  <td className="px-4 py-2.5">
                    <div className="font-medium text-stone-900 dark:text-stone-100">{m.displayName}</div>
                    <div className="text-[11px] text-stone-400">
                      {m.name} · v{m.version}
                    </div>
                  </td>
                  <td className="w-44 px-4 py-2.5">
                    <PhaseBar updateMs={m.updateMs} drawMs={m.drawMs} maxMs={maxMs} />
                  </td>
                  <td className="num px-4 py-2.5 text-right font-medium text-stone-900 dark:text-stone-100">
                    {m.avgMs.toFixed(2)} ms
                  </td>
                  <td className="num px-4 py-2.5 text-right text-stone-600 dark:text-stone-300">
                    {m.allocKbPerSec.toFixed(0)} KB/s
                  </td>
                  <td className="num px-4 py-2.5 text-right text-stone-600 dark:text-stone-300">
                    {m.ramMb.toFixed(0)} MB
                  </td>
                  <td className="px-4 py-2.5 text-stone-600 dark:text-stone-300">
                    {m.archetype === 'Utility' ? (
                      <span className="text-blue-600 dark:text-blue-400">QoL / Utility</span>
                    ) : m.lifetimeInteractions === 0 ? (
                      <span className="text-red-600 dark:text-red-400">Unused (0 · {m.lifetimeRuns}r)</span>
                    ) : (
                      <span className="num">
                        {m.lifetimeInteractions.toLocaleString()} ({m.lifetimeRuns}r)
                      </span>
                    )}
                  </td>
                  <td className="px-4 py-2.5 text-right">
                    <Badge tone={statusTagTone(m.statusTag)}>{m.statusTag}</Badge>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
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
              className="font-medium text-blue-600 hover:underline dark:text-blue-400"
            >
              Show remaining {hiddenTailCount} low-cost mods
            </button>
          </div>
        )}
      </section>

      {/* Mod Interactions & Co-Spikes */}
      <section className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70">
        <div className="mb-3 flex items-center gap-2">
          <Link2 className="h-3.5 w-3.5 text-stone-400" />
          <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
            Mod × Mod Interactions & Co-Spikes
          </h2>
        </div>
        {interactions.length === 0 ? (
          <p className="text-xs text-stone-500 dark:text-stone-400">
            No recurring co-spikes, heavy cross-mod calls, or cross-session mod clashes detected.
          </p>
        ) : (
          <div className="divide-y divide-stone-200 dark:divide-stone-800">
            {interactions.map((x, idx) => (
              <div key={`${x.modA}-${x.modB}-${x.kind}-${idx}`} className="flex flex-wrap items-center justify-between gap-2 py-2.5 first:pt-0 last:pb-0 text-xs">
                <div className="flex items-center gap-2">
                  <Badge tone={x.kind === 'co-spike' ? 'orange' : x.kind === 'nested-call' ? 'blue' : 'amber'}>
                    {x.kind}
                  </Badge>
                  <button type="button" onClick={() => onInspectMod(x.modA)} className="font-medium text-stone-900 hover:underline dark:text-stone-100">
                    {x.modA}
                  </button>
                  <span className="text-stone-400">×</span>
                  <button type="button" onClick={() => onInspectMod(x.modB)} className="font-medium text-stone-900 hover:underline dark:text-stone-100">
                    {x.modB}
                  </button>
                </div>
                <span className="text-stone-500 dark:text-stone-400">{x.detail}</span>
              </div>
            ))}
          </div>
        )}
      </section>
    </div>
  );
}

function FilterPill({
  active,
  onClick,
  children,
}: {
  active: boolean;
  onClick: () => void;
  children: React.ReactNode;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={`btn-press rounded-lg border px-2.5 py-1.5 text-xs font-medium ${
        active
          ? 'border-stone-900 bg-stone-900 text-stone-50 dark:border-stone-100 dark:bg-stone-100 dark:text-stone-900'
          : 'border-stone-200 bg-white text-stone-600 hover:bg-stone-100 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300 dark:hover:bg-stone-800'
      }`}
    >
      {children}
    </button>
  );
}
