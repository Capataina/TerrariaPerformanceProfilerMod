import { useMemo, useState } from 'react';
import { ChevronRight, GitBranch } from 'lucide-react';
import type { ModRow } from '../api/types';
import { Badge, playerStatusLabel, statusTagTone } from './Badge';

interface DependencyGraphPanelProps {
  mods: ModRow[];
  onInspectMod: (modName: string) => void;
}

interface TreeNode {
  name: string;
  mod: ModRow | null;
  children: TreeNode[];
  isCycle?: boolean;
  isRepeatedBranch?: boolean;
  /** Unique transitive stack cost (self + all unique descendants in this subtree). */
  stackMs: number;
  stackRamMb: number;
  maxDepth: number;
}

const STANDALONE_COLLAPSE_THRESHOLD = 28;
const MAX_TREE_DEPTH = 10;
const MAX_NODES_PER_ROOT = 120;

/**
 * Mod-first transitive dependency tree:
 * Player-facing mods sit on the left and branch downward into every library/mod they require
 * (e.g. NotQuiteNitrate -> Daybreak -> Luminance), showing unique stack cost and shared-library reuse.
 * Memoizes dependency closures and deduplicates repeated non-leaf diamond branches so large DAGs stay O(V+E).
 */
export function DependencyGraphPanel({ mods, onInspectMod }: DependencyGraphPanelProps) {
  const [collapsed, setCollapsed] = useState<Set<string>>(() => new Set());
  const [hoveredMod, setHoveredMod] = useState<string | null>(null);
  const [showStandalone, setShowStandalone] = useState(false);

  const { byName, trees, standalone, sharedCount, maxChainDepth } = useMemo(() => {
    const map = new Map<string, ModRow>();
    for (const m of mods) map.set(m.name, m);

    // Memoized unique transitive closure per mod (avoids O(2^n) recomputation on diamond DAGs).
    const closureCache = new Map<string, Set<string>>();
    const getClosure = (start: string): Set<string> => {
      const cached = closureCache.get(start);
      if (cached) return cached;
      const visited = new Set<string>();
      const stack = [start];
      while (stack.length > 0) {
        const cur = stack.pop()!;
        if (visited.has(cur)) continue;
        visited.add(cur);
        const deps = map.get(cur)?.dependsOn ?? [];
        for (const d of deps) {
          if (!visited.has(d)) stack.push(d);
        }
      }
      closureCache.set(start, visited);
      return visited;
    };

    const buildTreeForRoot = (rootName: string): TreeNode => {
      // Track non-leaf subtrees already expanded inside this root so diamond sub-DAGs don't multiply exponentially.
      const expandedSubtrees = new Set<string>();
      let nodeBudget = MAX_NODES_PER_ROOT;

      const buildNode = (name: string, ancestors: Set<string>, depth: number): TreeNode => {
        const mod = map.get(name) ?? null;
        if (ancestors.has(name)) {
          return { name, mod, children: [], isCycle: true, stackMs: 0, stackRamMb: 0, maxDepth: 0 };
        }

        const depNames = mod?.dependsOn ?? [];
        const hasSubtree = depNames.length > 0;
        if (depth > 0 && hasSubtree && (expandedSubtrees.has(name) || depth >= MAX_TREE_DEPTH || nodeBudget <= 0)) {
          return {
            name,
            mod,
            children: [],
            isRepeatedBranch: expandedSubtrees.has(name),
            stackMs: mod?.avgMs ?? 0,
            stackRamMb: mod?.ramMb ?? 0,
            maxDepth: 0,
          };
        }

        if (depth > 0 && hasSubtree) expandedSubtrees.add(name);
        nodeBudget--;

        const nextAnc = new Set(ancestors);
        nextAnc.add(name);

        const children = depNames
          .map((dep) => buildNode(dep, nextAnc, depth + 1))
          .sort((a, b) => (b.mod?.avgMs ?? 0) - (a.mod?.avgMs ?? 0));

        let stackMs = 0;
        let stackRamMb = 0;
        if (depth === 0) {
          for (const u of getClosure(name)) {
            const um = map.get(u);
            if (um) {
              stackMs += um.avgMs;
              stackRamMb += um.ramMb;
            }
          }
        } else if (mod) {
          stackMs = mod.avgMs;
          stackRamMb = mod.ramMb;
        }

        const maxDepth = children.length === 0 ? 0 : 1 + Math.max(...children.map((c) => c.maxDepth));
        return { name, mod, children, stackMs, stackRamMb, maxDepth };
      };

      return buildNode(rootName, new Set(), 0);
    };

    // Roots: top-level mods that have dependencies and are not required by any other loaded mod.
    // (If a cyclic component has no zero-in-degree root, pick its heaviest member so nothing disappears.)
    const withDeps = mods.filter((m) => (m.dependsOn?.length ?? 0) > 0);
    const rootCandidates = withDeps.filter((m) => (m.requiredBy ?? []).every((parent) => !map.has(parent)));

    const covered = new Set<string>();
    const builtTrees: TreeNode[] = [];
    for (const r of rootCandidates) {
      const node = buildTreeForRoot(r.name);
      for (const u of getClosure(r.name)) covered.add(u);
      builtTrees.push(node);
    }

    // Fallback for any pure-cycle mods not reached from a zero-in-degree root.
    for (const m of withDeps.sort((a, b) => b.avgMs - a.avgMs)) {
      if (!covered.has(m.name)) {
        const node = buildTreeForRoot(m.name);
        for (const u of getClosure(m.name)) covered.add(u);
        builtTrees.push(node);
      }
    }

    // Sort dependency trees: deeper chains & heavier combined stacks first.
    builtTrees.sort((a, b) => {
      if (b.stackMs !== a.stackMs) return b.stackMs - a.stackMs;
      return b.maxDepth - a.maxDepth;
    });

    // Standalone mods: no dependencies and not already rendered inside any tree above.
    const standaloneMods = mods
      .filter((m) => !covered.has(m.name))
      .sort((a, b) => b.avgMs - a.avgMs);

    const shared = mods.filter((m) => (m.requiredBy?.length ?? 0) >= 2).length;
    const deepest = builtTrees.reduce((acc, t) => Math.max(acc, t.maxDepth), 0);

    return {
      byName: map,
      trees: builtTrees,
      standalone: standaloneMods,
      sharedCount: shared,
      maxChainDepth: deepest,
    };
  }, [mods]);

  const toggleBranch = (pathKey: string) => {
    setCollapsed((prev) => {
      const next = new Set(prev);
      if (next.has(pathKey)) next.delete(pathKey);
      else next.add(pathKey);
      return next;
    });
  };

  const renderNode = (node: TreeNode, pathKey: string, depth: number, isLast: boolean, ancestorHasMore: boolean[]) => {
    const m = node.mod;
    const hasChildren = node.children.length > 0;
    const isCollapsed = collapsed.has(pathKey);
    const reqCount = m?.requiredBy?.length ?? 0;
    const isShared = depth > 0 && reqCount >= 2;
    const isHighlighted = hoveredMod !== null && hoveredMod === node.name;

    return (
      <div key={pathKey} data-testid={`dep-node-${node.name}`} data-depth={depth}>
        <div
          onMouseEnter={() => setHoveredMod(node.name)}
          onMouseLeave={() => setHoveredMod((cur) => (cur === node.name ? null : cur))}
          className={`flex flex-wrap items-center justify-between gap-2 rounded-md px-2 py-1.5 text-xs transition-colors ${
            isHighlighted
              ? 'bg-blue-50/90 dark:bg-blue-950/40'
              : 'hover:bg-stone-50 dark:hover:bg-stone-800/50'
          }`}
        >
          {/* Left: Tree-sitter style branch lines + mod identity */}
          <div className="flex min-w-0 items-center">
            {depth > 0 && (
              <div className="flex shrink-0 items-stretch self-stretch select-none" aria-hidden="true">
                {ancestorHasMore.map((hasMore, idx) => (
                  <span key={idx} className="relative inline-block w-5 shrink-0">
                    {hasMore && (
                      <span className="absolute top-0 bottom-0 left-2 w-px bg-stone-300 dark:bg-stone-700" />
                    )}
                  </span>
                ))}
                <span className="relative inline-block w-5 shrink-0">
                  <span
                    className={`absolute top-0 left-2 w-px bg-stone-300 dark:bg-stone-700 ${
                      isLast ? 'h-1/2' : 'bottom-0'
                    }`}
                  />
                  <span className="absolute top-1/2 left-2 h-px w-3 bg-stone-300 dark:bg-stone-700" />
                </span>
              </div>
            )}

            {hasChildren ? (
              <button
                type="button"
                onClick={() => toggleBranch(pathKey)}
                aria-label={`${isCollapsed ? 'Expand' : 'Collapse'} dependencies of ${m?.displayName ?? node.name}`}
                aria-expanded={!isCollapsed}
                className="mr-1.5 flex h-4 w-4 shrink-0 cursor-pointer items-center justify-center rounded text-stone-400 hover:bg-stone-200/70 hover:text-stone-800 dark:hover:bg-stone-800 dark:hover:text-stone-100"
              >
                <ChevronRight className={`chevron-rot h-3 w-3 ${isCollapsed ? 'rotate-0' : 'rotate-90'}`} />
              </button>
            ) : (
              <span className="mr-1.5 inline-block h-1.5 w-1.5 shrink-0 rounded-full bg-stone-300 dark:bg-stone-700" />
            )}

            <button
              type="button"
              onClick={() => m && onInspectMod(m.name)}
              className={`truncate text-left ${
                m ? 'cursor-pointer hover:underline' : 'cursor-default text-stone-400'
              } ${
                depth === 0
                  ? 'font-semibold text-stone-900 dark:text-stone-100'
                  : 'font-medium text-stone-700 dark:text-stone-300'
              }`}
              title={m ? `Inspect ${m.displayName} (${m.name} v${m.version})` : node.name}
            >
              {m?.displayName ?? node.name}
            </button>

            {m && (
              <span className="ml-1.5 hidden text-[11px] text-stone-400 sm:inline">
                v{m.version}
              </span>
            )}

            {depth > 0 && (
              <span className="ml-2 rounded bg-stone-100 px-1.5 py-0.5 text-[10px] font-medium text-stone-500 dark:bg-stone-800 dark:text-stone-400">
                requires
              </span>
            )}

            {isShared && (
              <span
                className="ml-1.5 rounded bg-blue-50 px-1.5 py-0.5 text-[10px] font-medium text-blue-700 dark:bg-blue-950/60 dark:text-blue-300"
                title={`Used by ${m!.requiredBy!.join(', ')}`}
              >
                shared ×{reqCount}
              </span>
            )}

            {node.isRepeatedBranch && (
              <span className="ml-1.5 rounded bg-stone-100 px-1.5 py-0.5 text-[10px] font-medium text-stone-500 dark:bg-stone-800 dark:text-stone-400">
                expanded above
              </span>
            )}

            {node.isCycle && (
              <span className="ml-1.5 rounded bg-amber-100 px-1.5 py-0.5 text-[10px] font-medium text-amber-800 dark:bg-amber-950/60 dark:text-amber-300">
                cycle
              </span>
            )}

            {m && m.statusTag === 'Drop?' && (
              <span className="ml-2">
                <Badge tone={statusTagTone(m.statusTag)}>{playerStatusLabel(m.statusTag)}</Badge>
              </span>
            )}
          </div>

          {/* Right: Own cost + combined unique stack cost on roots */}
          <div className="num flex shrink-0 items-center gap-3 text-[11px]">
            {m ? (
              <span className="text-stone-600 dark:text-stone-300">
                {m.avgMs.toFixed(2)} ms · {m.ramMb.toFixed(0)} MB
              </span>
            ) : (
              <span className="text-stone-400">external</span>
            )}
            {depth === 0 && hasChildren && (
              <span
                className="rounded-md border border-stone-200 bg-stone-50 px-1.5 py-0.5 font-medium text-stone-800 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-200"
                title="Combined unique cost of this mod plus all transitive dependencies below"
              >
                stack {node.stackMs.toFixed(2)} ms
              </span>
            )}
          </div>
        </div>

        {hasChildren && !isCollapsed && (
          <div>
            {node.children.map((child, idx) =>
              renderNode(
                child,
                `${pathKey}/${child.name}`,
                depth + 1,
                idx === node.children.length - 1,
                depth === 0 ? [] : [...ancestorHasMore, !isLast],
              ),
            )}
          </div>
        )}
      </div>
    );
  };

  const showAllStandaloneByDefault = mods.length <= STANDALONE_COLLAPSE_THRESHOLD;
  const visibleStandalone = showAllStandaloneByDefault || showStandalone ? standalone : [];

  return (
    <section
      className="rounded-xl border border-stone-200 bg-white p-5 dark:border-stone-800 dark:bg-stone-900/70"
      data-testid="dependency-graph"
    >
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <div>
          <h2 className="flex items-center gap-2 text-sm font-semibold text-stone-900 dark:text-stone-100">
            <GitBranch className="h-4 w-4 text-blue-500" />
            Mod Dependency Tree
          </h2>
          <p className="text-xs text-stone-500 dark:text-stone-400">
            Your mods on the left, branching into the libraries and dependencies they require (hover a shared library to highlight everywhere it is used).
          </p>
        </div>
        <div className="num flex flex-wrap items-center gap-2 text-xs text-stone-500 dark:text-stone-400">
          <span>{trees.length} mod trees</span>
          <span>·</span>
          <span>{sharedCount} shared {sharedCount === 1 ? 'library' : 'libraries'}</span>
          {maxChainDepth >= 2 && (
            <>
              <span>·</span>
              <span>up to {maxChainDepth + 1}-level chain</span>
            </>
          )}
          <span>·</span>
          <span>{byName.size} total mods</span>
        </div>
      </div>

      {trees.length === 0 && standalone.length === 0 ? (
        <p className="text-xs text-stone-500 dark:text-stone-400">No mods loaded in this session.</p>
      ) : (
        <div className="space-y-3">
          {/* Connected Mod Dependency Trees */}
          {trees.length > 0 ? (
            <div className="divide-y divide-stone-100 rounded-lg border border-stone-200/90 bg-stone-50/40 px-2 py-1 dark:divide-stone-800/80 dark:border-stone-800 dark:bg-stone-950/35">
              {trees.map((root) => (
                <div key={root.name} className="py-1.5 first:pt-1 last:pb-1">
                  {renderNode(root, root.name, 0, true, [])}
                </div>
              ))}
            </div>
          ) : (
            <p className="text-xs text-stone-500 dark:text-stone-400">
              No mod-to-mod dependencies detected — all {standalone.length} mods are standalone.
            </p>
          )}

          {/* Standalone Mods (0 dependencies, 0 dependents) */}
          {standalone.length > 0 && (
            <div className="rounded-lg border border-stone-200/80 bg-stone-50/30 dark:border-stone-800/80 dark:bg-stone-950/25">
              <div className="flex items-center justify-between px-3 py-2 text-xs">
                <span className="font-medium text-stone-600 dark:text-stone-400">
                  Standalone mods (no dependencies) · <span className="num">{standalone.length}</span>
                </span>
                {!showAllStandaloneByDefault && (
                  <button
                    type="button"
                    onClick={() => setShowStandalone((v) => !v)}
                    data-testid="toggle-standalone-mods"
                    className="cursor-pointer font-medium text-blue-600 hover:underline dark:text-blue-400"
                  >
                    {showStandalone ? 'Hide standalone mods' : `Show all ${standalone.length} standalone mods`}
                  </button>
                )}
              </div>

              {visibleStandalone.length > 0 && (
                <div className="grid grid-cols-1 divide-y divide-stone-100 border-t border-stone-200/70 px-2 py-1 sm:grid-cols-2 sm:gap-x-4 sm:divide-y-0 dark:divide-stone-800/70 dark:border-stone-800/70">
                  {visibleStandalone.map((m) => (
                    <button
                      key={m.name}
                      type="button"
                      onClick={() => onInspectMod(m.name)}
                      className="flex cursor-pointer items-center justify-between gap-2 rounded-md px-2 py-1 text-left text-xs hover:bg-stone-100/80 dark:hover:bg-stone-800/50"
                    >
                      <span className="flex min-w-0 items-center gap-1.5">
                        <span className="inline-block h-1.5 w-1.5 shrink-0 rounded-full bg-stone-300 dark:bg-stone-700" />
                        <span className="truncate font-medium text-stone-800 dark:text-stone-200">{m.displayName}</span>
                        <span className="hidden text-[11px] text-stone-400 md:inline">v{m.version}</span>
                      </span>
                      <span className="num shrink-0 text-[11px] text-stone-500 dark:text-stone-400">
                        {m.avgMs.toFixed(2)} ms · {m.ramMb.toFixed(0)} MB
                      </span>
                    </button>
                  ))}
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </section>
  );
}
