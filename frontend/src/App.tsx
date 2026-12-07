import { useCallback, useEffect, useState } from 'react';
import { Activity, Bug, ChevronDown, Moon, Sun, Undo2 } from 'lucide-react';
import { api } from './api/client';
import type { InsightsResponse, ModsResponse, OverviewResponse, SessionsResponse } from './api/types';
import { Badge } from './components/Badge';
import { Collapsible } from './components/Collapsible';
import { SlidingTabs } from './components/SlidingTabs';
import { HealthInlinePanel } from './panels/HealthInlinePanel';
import { ReportBugInlinePanel } from './panels/ReportBugInlinePanel';
import { InsightsView } from './views/InsightsView';
import { ModsView } from './views/ModsView';
import { OverviewView } from './views/OverviewView';
import { SessionsView } from './views/SessionsView';

type TabKey = 'overview' | 'mods' | 'insights' | 'sessions';

const NAV_OPTIONS = [
  { key: 'overview' as const, label: 'Overview', testId: 'nav-overview' },
  { key: 'mods' as const, label: 'Mods', testId: 'nav-mods' },
  { key: 'insights' as const, label: 'Insights', testId: 'nav-insights' },
  { key: 'sessions' as const, label: 'Sessions', testId: 'nav-sessions' },
];

export function App() {
  const [tab, setTab] = useState<TabKey>('overview');
  const [dark, setDark] = useState(true);
  const [selectedSessionId, setSelectedSessionId] = useState<string | null>(null);
  const [includeLowInsights, setIncludeLowInsights] = useState(false);

  const [overview, setOverview] = useState<OverviewResponse | null>(null);
  const [mods, setMods] = useState<ModsResponse | null>(null);
  const [insights, setInsights] = useState<InsightsResponse | null>(null);
  const [sessions, setSessions] = useState<SessionsResponse | null>(null);
  const [disconnected, setDisconnected] = useState(false);
  const [refreshTick, setRefreshTick] = useState(0);

  // Inline collapsible Health & Report Bug panels + multi-open expanded mods on ModsView.
  const [healthOpen, setHealthOpen] = useState(false);
  const [reportBugOpen, setReportBugOpen] = useState(false);
  const [expandedMods, setExpandedMods] = useState<Set<string>>(() => new Set());

  useEffect(() => {
    document.documentElement.classList.toggle('dark', dark);
    document.body.className = dark
      ? 'bg-stone-950 text-stone-100 antialiased selection:bg-blue-500/30'
      : 'bg-stone-50 text-stone-900 antialiased selection:bg-blue-500/20';
  }, [dark]);

  const poll = useCallback(async () => {
    try {
      const [ov, md, ins, ss] = await Promise.all([
        api.getOverview(selectedSessionId),
        api.getMods(selectedSessionId),
        api.getInsights(includeLowInsights, selectedSessionId),
        api.getSessions(),
      ]);
      setOverview(ov);
      setMods(md);
      setInsights(ins);
      setSessions(ss);
      setDisconnected(false);
      setRefreshTick((t) => t + 1);
    } catch {
      setDisconnected(true);
    }
  }, [selectedSessionId, includeLowInsights]);

  useEffect(() => {
    void poll();
    const timer = window.setInterval(() => {
      void poll();
    }, 1000);
    return () => window.clearInterval(timer);
  }, [poll]);

  // Number shortcuts 1-4 and Escape to close inline health drawer.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const tag = (e.target as HTMLElement | null)?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
      if (e.key === '1') setTab('overview');
      else if (e.key === '2') setTab('mods');
      else if (e.key === '3') setTab('insights');
      else if (e.key === '4') setTab('sessions');
      else if (e.key === 'Escape') {
        if (healthOpen) setHealthOpen(false);
        if (reportBugOpen) setReportBugOpen(false);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [healthOpen, reportBugOpen]);

  const toggleExpandedMod = useCallback((modName: string) => {
    setExpandedMods((prev) => {
      const next = new Set(prev);
      if (next.has(modName)) next.delete(modName);
      else next.add(modName);
      return next;
    });
  }, []);

  const collapseAllMods = useCallback(() => {
    setExpandedMods(new Set());
  }, []);

  const jumpToMod = useCallback((modName: string) => {
    setExpandedMods((prev) => {
      const next = new Set(prev);
      next.add(modName);
      return next;
    });
    setTab('mods');
  }, []);

  const modDisplayNames: Record<string, string> = {};
  if (mods?.mods) {
    for (const m of mods.mods) modDisplayNames[m.name] = m.displayName;
  }

  const selfMs = overview?.summary?.profilerSelfMs ?? 0;
  const selfMb = overview?.summary?.profilerRamMb ?? 0;
  const overheadStatus = overview?.overheadStatus ?? 'ok';
  const selfDotColor =
    overheadStatus === 'high' || overview?.attributionWarning
      ? 'bg-red-500'
      : overheadStatus === 'elevated'
        ? 'bg-amber-500'
        : 'bg-emerald-500';
  const selfPillBorder =
    overheadStatus === 'high' || overview?.attributionWarning
      ? 'border-red-300 bg-red-50/90 text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300'
      : overheadStatus === 'elevated'
        ? 'border-amber-300 bg-amber-50/90 text-amber-800 dark:border-amber-900 dark:bg-amber-950/50 dark:text-amber-300'
        : 'border-stone-200 bg-stone-100 text-stone-700 hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300 dark:hover:border-stone-700';

  return (
    <div className="min-h-screen bg-stone-50 text-stone-900 dark:bg-stone-950 dark:text-stone-100">
      {/* Top Navigation Shell */}
      <header className="sticky top-0 z-30 border-b border-stone-200 bg-white/90 backdrop-blur dark:border-stone-800 dark:bg-stone-950/90">
        <div className="mx-auto flex max-w-[2360px] flex-wrap items-center justify-between gap-3 px-4 py-2.5 sm:px-6 xl:px-8">
          <div className="flex items-center gap-5">
            <div className="flex items-center gap-2">
              <Activity className="h-4 w-4 text-emerald-500" />
              <span className="text-sm font-semibold tracking-tight">Performance Profiler</span>
              <span className="num rounded bg-stone-100 px-1.5 py-0.5 text-[10px] text-stone-500 dark:bg-stone-900 dark:text-stone-400">
                v1.0
              </span>
            </div>

            <SlidingTabs
              options={NAV_OPTIONS}
              value={tab}
              onChange={setTab}
              ariaLabel="Primary navigation"
            />
          </div>

          <div className="flex items-center gap-2.5">
            {disconnected ? (
              <Badge tone="red">Disconnected</Badge>
            ) : overview?.paused ? (
              <Badge tone="amber">Paused (unfocused)</Badge>
            ) : selectedSessionId ? (
              <Badge tone="blue">Viewing History</Badge>
            ) : overview?.state === 'live' ? (
              <Badge tone="emerald">Live</Badge>
            ) : (
              <Badge tone="neutral">Waiting</Badge>
            )}

            {/* Self-Cost Pill -> Toggles Inline Health Panel */}
            <button
              type="button"
              onClick={() => {
                setReportBugOpen(false);
                setHealthOpen((o) => !o);
              }}
              aria-expanded={healthOpen}
              data-testid="health-pill"
              className={`btn-press num inline-flex cursor-pointer items-center gap-1.5 rounded-full border px-2.5 py-1 text-[11px] font-medium ${selfPillBorder}`}
              title="Toggle Profiler Health, Self-Cost & Overhead Governor"
            >
              <span className={`h-1.5 w-1.5 rounded-full ${selfDotColor}`} />
              {selfMs.toFixed(2)}ms · {selfMb.toFixed(0)}MB self
              <ChevronDown className={`chevron-rot h-3 w-3 opacity-70 ${healthOpen ? 'rotate-180' : 'rotate-0'}`} />
            </button>

            {/* Report Bug / Export Diagnostics Button */}
            <button
              type="button"
              onClick={() => {
                setHealthOpen(false);
                setReportBugOpen((o) => !o);
              }}
              aria-expanded={reportBugOpen}
              data-testid="report-bug-pill"
              className={`btn-press inline-flex cursor-pointer items-center gap-1.5 rounded-full border px-2.5 py-1 text-[11px] font-medium ${
                reportBugOpen
                  ? 'border-amber-300 bg-amber-50 text-amber-800 dark:border-amber-800 dark:bg-amber-950/60 dark:text-amber-300'
                  : 'border-stone-200 bg-stone-100 text-stone-700 hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300 dark:hover:border-stone-700'
              }`}
              title="Export opt-outable diagnostics, report a bug, or request a feature"
            >
              <Bug className="h-3 w-3 opacity-80" />
              <span className="hidden sm:inline">Report Bug</span>
            </button>

            {/* Dark / Light Toggle */}
            <button
              type="button"
              onClick={() => setDark((d) => !d)}
              aria-label="Toggle color theme"
              data-testid="theme-toggle"
              className="btn-press cursor-pointer rounded-md border border-stone-200 p-1.5 text-stone-600 hover:bg-stone-100 dark:border-stone-800 dark:text-stone-400 dark:hover:bg-stone-900"
            >
              {dark ? <Sun className="h-3.5 w-3.5" /> : <Moon className="h-3.5 w-3.5" />}
            </button>
          </div>
        </div>

        {/* Inline Animated Health & Overhead Governor Drawer (anchored to sticky header so it always opens right under the pill) */}
        <Collapsible open={healthOpen}>
          <HealthInlinePanel refreshKey={refreshTick} onClose={() => setHealthOpen(false)} />
        </Collapsible>

        {/* Inline Animated Bug Report & Diagnostic Bundle Exporter */}
        <Collapsible open={reportBugOpen}>
          <ReportBugInlinePanel sessionId={selectedSessionId} onClose={() => setReportBugOpen(false)} />
        </Collapsible>
      </header>

      {/* Historical Read-Only Banner */}
      <Collapsible open={selectedSessionId !== null}>
        {selectedSessionId && (
          <div className="border-b border-blue-200 bg-blue-50/80 dark:border-blue-900/60 dark:bg-blue-950/30">
            <div className="mx-auto flex max-w-[2360px] items-center justify-between px-4 py-2 text-xs sm:px-6 xl:px-8">
              <span className="text-blue-800 dark:text-blue-300">
                Viewing historical session <strong className="num">{selectedSessionId}</strong> ({overview?.worldName ?? 'Unknown'}
                {overview && !overview.cleanExit ? ' · Crashed' : ''})
              </span>
              <button
                type="button"
                onClick={() => setSelectedSessionId(null)}
                className="btn-press inline-flex cursor-pointer items-center gap-1 rounded-md border border-blue-300 bg-white px-2.5 py-1 font-medium text-blue-700 hover:bg-blue-50 dark:border-blue-800 dark:bg-stone-900 dark:text-blue-300"
              >
                <Undo2 className="h-3 w-3" /> Return to Live
              </button>
            </div>
          </div>
        )}
      </Collapsible>

      {/* Main Content Stage */}
      <main className="mx-auto max-w-[2360px] px-4 py-5 sm:px-6 xl:px-8">
        <div key={tab} className="view-stage">
          {tab === 'overview' && (
            <OverviewView
              data={overview}
              sessionId={selectedSessionId}
              refreshKey={refreshTick}
              modDisplayNames={modDisplayNames}
              onGoToInsights={() => setTab('insights')}
              onGoToMods={() => setTab('mods')}
              onJumpToMod={jumpToMod}
              onToggleHealth={() => setHealthOpen((o) => !o)}
            />
          )}
          {tab === 'mods' && (
            <ModsView
              data={mods}
              sessionId={selectedSessionId}
              refreshKey={refreshTick}
              expandedMods={expandedMods}
              onToggleMod={toggleExpandedMod}
              onCollapseAll={collapseAllMods}
            />
          )}
          {tab === 'insights' && (
            <InsightsView
              data={insights}
              sessionId={selectedSessionId}
              refreshKey={refreshTick}
              includeLow={includeLowInsights}
              onToggleIncludeLow={setIncludeLowInsights}
              onGoToSessions={() => setTab('sessions')}
            />
          )}
          {tab === 'sessions' && (
            <SessionsView
              data={sessions}
              selectedSessionId={selectedSessionId}
              onViewSession={(id) => {
                setSelectedSessionId(id);
                setTab('overview');
              }}
            />
          )}
        </div>
      </main>
    </div>
  );
}
