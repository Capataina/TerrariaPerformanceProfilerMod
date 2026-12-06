import { useEffect, useState } from 'react';
import { Download, GitCompare, History } from 'lucide-react';
import { api } from '../api/client';
import type { ModlistDiffResponse, SessionsResponse } from '../api/types';
import { Badge, formatBytes, formatDuration } from '../components/Badge';
import { Collapsible } from '../components/Collapsible';

interface SessionsViewProps {
  data: SessionsResponse | null;
  selectedSessionId: string | null;
  onViewSession: (sessionId: string | null) => void;
}

export function SessionsView({ data, selectedSessionId, onViewSession }: SessionsViewProps) {
  const [compareIds, setCompareIds] = useState<string[]>([]);
  const [diff, setDiff] = useState<ModlistDiffResponse | null>(null);
  const [renderedDiff, setRenderedDiff] = useState<ModlistDiffResponse | null>(null);
  const [diffError, setDiffError] = useState<string | null>(null);

  const sessions = data?.sessions ?? [];

  const toggleCompare = (id: string) => {
    setCompareIds((prev) => {
      if (prev.includes(id)) return prev.filter((x) => x !== id);
      if (prev.length >= 2) return [prev[1], id];
      return [...prev, id];
    });
  };

  useEffect(() => {
    if (compareIds.length !== 2) {
      setDiff(null);
      setDiffError(null);
      return;
    }
    let alive = true;
    api
      .getDiff(compareIds[0], compareIds[1])
      .then((res) => {
        if (alive) {
          setDiff(res);
          setRenderedDiff(res);
          setDiffError(null);
        }
      })
      .catch((e) => {
        if (alive) setDiffError(String(e));
      });
    return () => {
      alive = false;
    };
  }, [compareIds]);

  return (
    <div className="space-y-5">
      {/* Header summary */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2 text-xs text-stone-500 dark:text-stone-400">
          <History className="h-4 w-4" />
          <span>
            {sessions.length} sessions · {formatBytes(data?.totalBytes ?? 0)} on disk (capped at 50 JSON files)
          </span>
        </div>
        <div className="flex items-center gap-2 text-xs text-stone-500 dark:text-stone-400">
          <GitCompare className="h-3.5 w-3.5" />
          <span>Select any 2 runs to compare modlists A/B ({compareIds.length}/2 selected)</span>
        </div>
      </div>

      {/* Sessions Table */}
      <section className="overflow-hidden rounded-xl border border-stone-200 bg-white dark:border-stone-800 dark:bg-stone-900/70">
        {sessions.length === 0 ? (
          <div className="p-8 text-center text-xs text-stone-500 dark:text-stone-400">
            No saved sessions yet. Play for 60 seconds and your first atomic JSON snapshot will appear here.
          </div>
        ) : (
          <table className="w-full text-left text-xs">
            <thead className="border-b border-stone-200 bg-stone-50 text-[11px] uppercase tracking-wider text-stone-500 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-400">
              <tr>
                <th className="w-10 px-4 py-2.5 text-center font-medium">A/B</th>
                <th className="px-4 py-2.5 font-medium">Started</th>
                <th className="px-4 py-2.5 font-medium">World</th>
                <th className="px-4 py-2.5 text-right font-medium">Duration</th>
                <th className="px-4 py-2.5 text-right font-medium">Mods</th>
                <th className="px-4 py-2.5 text-right font-medium">Median FPS</th>
                <th className="px-4 py-2.5 font-medium">Exit</th>
                <th className="px-4 py-2.5 text-right font-medium">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-stone-100 dark:divide-stone-800/70">
              {sessions.map((s) => {
                const isSelected = selectedSessionId === s.sessionId || (!selectedSessionId && s.isLive);
                const checked = compareIds.includes(s.sessionId);
                return (
                  <tr
                    key={s.sessionId}
                    className={isSelected ? 'bg-blue-50/40 dark:bg-blue-950/20' : 'hover:bg-stone-50 dark:hover:bg-stone-800/50'}
                  >
                    <td className="px-4 py-2.5 text-center">
                      <input
                        type="checkbox"
                        checked={checked}
                        onChange={() => toggleCompare(s.sessionId)}
                        aria-label={`Compare session ${s.sessionId}`}
                        className="rounded border-stone-300 accent-blue-600 dark:border-stone-700"
                      />
                    </td>
                    <td className="num px-4 py-2.5 text-stone-700 dark:text-stone-300">
                      {s.startedUtc.replace('T', ' ').slice(0, 16)}
                    </td>
                    <td className="px-4 py-2.5 font-medium text-stone-900 dark:text-stone-100">{s.worldName}</td>
                    <td className="num px-4 py-2.5 text-right text-stone-600 dark:text-stone-300">
                      {formatDuration(s.durationSeconds)}
                    </td>
                    <td className="num px-4 py-2.5 text-right text-stone-600 dark:text-stone-300">{s.modCount}</td>
                    <td className="num px-4 py-2.5 text-right font-medium text-stone-900 dark:text-stone-100">
                      {s.medianFps.toFixed(1)}
                    </td>
                    <td className="px-4 py-2.5">
                      {s.isLive ? (
                        <Badge tone="emerald">Live</Badge>
                      ) : s.cleanExit ? (
                        <Badge tone="neutral">Clean</Badge>
                      ) : (
                        <Badge tone="red">Crash</Badge>
                      )}
                    </td>
                    <td className="px-4 py-2.5 text-right">
                      <div className="inline-flex items-center gap-2">
                        <button
                          type="button"
                          onClick={() => onViewSession(s.isLive ? null : s.sessionId)}
                          className="btn-press rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
                        >
                          {isSelected ? 'Viewing' : 'Inspect'}
                        </button>
                        <a
                          href={api.exportHtmlUrl(s.sessionId)}
                          download={`report-${s.sessionId}.html`}
                          className="btn-press inline-flex items-center gap-1 rounded-md border border-stone-200 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:text-stone-300 dark:hover:bg-stone-800"
                        >
                          <Download className="h-3 w-3" /> HTML
                        </a>
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </section>

      {/* Modlist A/B Diff Panel (Animated Inline Expand/Collapse) */}
      {diffError && <p className="text-xs text-red-500">{diffError}</p>}
      <Collapsible open={diff !== null}>
        {renderedDiff && (
          <section className="rounded-xl border border-stone-200 bg-white p-4 dark:border-stone-800 dark:bg-stone-900/70" data-testid="modlist-diff">
            <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
              <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                Modlist A/B Diff ({renderedDiff.sessionAId.slice(0, 15)} → {renderedDiff.sessionBId.slice(0, 15)})
              </h2>
              <div className="num flex flex-wrap items-center gap-4 text-xs">
                <span>
                  FPS: {renderedDiff.fpsA.toFixed(1)} → {renderedDiff.fpsB.toFixed(1)}{' '}
                  <strong className={renderedDiff.fpsDeltaPct < -5 ? 'text-red-500' : renderedDiff.fpsDeltaPct > 5 ? 'text-emerald-500' : 'text-stone-400'}>
                    ({renderedDiff.fpsDeltaPct >= 0 ? '+' : ''}{renderedDiff.fpsDeltaPct.toFixed(1)}%)
                  </strong>
                </span>
                <span>
                  Frame: {renderedDiff.frameMsA.toFixed(1)} → {renderedDiff.frameMsB.toFixed(1)} ms ({renderedDiff.frameMsDeltaPct >= 0 ? '+' : ''}{renderedDiff.frameMsDeltaPct.toFixed(1)}%)
                </span>
                <span>
                  RAM: {(renderedDiff.ramA / 1024).toFixed(2)} → {(renderedDiff.ramB / 1024).toFixed(2)} GB
                </span>
              </div>
            </div>

            {renderedDiff.changes.length === 0 ? (
              <p className="text-xs text-stone-500 dark:text-stone-400">Identical modlist with negligible per-mod CPU shifts.</p>
            ) : (
              <div className="divide-y divide-stone-100 dark:divide-stone-800">
                {renderedDiff.changes.map((c) => (
                  <div key={`${c.name}-${c.change}`} className="flex flex-wrap items-center justify-between gap-2 py-2 text-xs">
                    <div className="flex items-center gap-2">
                      <Badge tone={c.change === 'added' ? 'orange' : c.change === 'removed' ? 'emerald' : c.change === 'updated' ? 'blue' : 'amber'}>
                        {c.change}
                      </Badge>
                      <span className="font-medium text-stone-900 dark:text-stone-100">{c.name}</span>
                      {c.oldVersion && c.newVersion && c.oldVersion !== c.newVersion && (
                        <span className="num text-stone-400">
                          {c.oldVersion} → {c.newVersion}
                        </span>
                      )}
                    </div>
                    <span className={`num font-medium ${c.deltaMs > 0.2 ? 'text-red-500' : c.deltaMs < -0.2 ? 'text-emerald-500' : 'text-stone-500'}`}>
                      {c.deltaMs >= 0 ? '+' : ''}{c.deltaMs.toFixed(2)} ms/t
                    </span>
                  </div>
                ))}
              </div>
            )}
          </section>
        )}
      </Collapsible>
    </div>
  );
}
