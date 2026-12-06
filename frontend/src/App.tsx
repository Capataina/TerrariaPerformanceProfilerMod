import { useCallback, useEffect, useState } from 'react';
import { Activity, Moon, Sun, Undo2 } from 'lucide-react';
import { api } from './api/client';
import type { InsightsResponse, ModsResponse, OverviewResponse, SessionsResponse } from './api/types';
import { Badge } from './components/Badge';
import { HealthDrawer } from './drawers/HealthDrawer';
import { ModDrawer } from './drawers/ModDrawer';
import { StallDrawer } from './drawers/StallDrawer';
import { InsightsView } from './views/InsightsView';
import { ModsView } from './views/ModsView';
import { OverviewView } from './views/OverviewView';
import { SessionsView } from './views/SessionsView';

type TabKey = 'overview' | 'mods' | 'insights' | 'sessions';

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

  // Slide-over drawers
  const [inspectMod, setInspectMod] = useState<string | null>(null);
  const [inspectStall, setInspectStall] = useState<number | null>(null);
  const [healthOpen, setHealthOpen] = useState(false);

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

  // Number shortcuts 1-4 when not typing inside an input
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const tag = (e.target as HTMLElement | null)?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
      if (e.key === '1') setTab('overview');
      else if (e.key === '2') setTab('mods');
      else if (e.key === '3') setTab('insights');
      else if (e.key === '4') setTab('sessions');
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  const selfMs = overview?.summary?.profilerSelfMs ?? 0;
  const selfMb = overview?.summary?.profilerRamMb ?? 0;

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

            <nav className="flex items-center gap-1" aria-label="Primary navigation">
              {(
                [
                  ['overview', 'Overview'],
                  ['mods', 'Mods'],
                  ['insights', 'Insights'],
                  ['sessions', 'Sessions'],
                ] as [TabKey, string][]
              ).map(([key, label]) => (
                <button
                  key={key}
                  type="button"
                  onClick={() => setTab(key)}
                  data-testid={`nav-${key}`}
                  className={`rounded-md px-3 py-1.5 text-xs font-medium ${
                    tab === key
                      ? 'bg-stone-900 text-stone-50 dark:bg-stone-100 dark:text-stone-950'
                      : 'text-stone-600 hover:bg-stone-100 hover:text-stone-900 dark:text-stone-400 dark:hover:bg-stone-900 dark:hover:text-stone-100'
                  }`}
                >
                  {label}
                </button>
              ))}
            </nav>
          </div>

          <div className="flex items-center gap-2.5">
            {/* Live / Paused / Disconnected State */}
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

            {/* Self-Cost Pill -> Opens Health Drawer */}
            <button
              type="button"
              onClick={() => setHealthOpen(true)}
              data-testid="health-pill"
              className="btn-press num inline-flex items-center gap-1.5 rounded-full border border-stone-200 bg-stone-100 px-2.5 py-1 text-[11px] font-medium text-stone-700 hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300 dark:hover:border-stone-700"
              title="Open Profiler Health & Memory Guard"
            >
              <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" />
              {selfMs.toFixed(2)}ms · {selfMb.toFixed(0)}MB self
            </button>

            {/* Dark / Light Toggle */}
            <button
              type="button"
              onClick={() => setDark((d) => !d)}
              aria-label="Toggle color theme"
              data-testid="theme-toggle"
              className="btn-press rounded-md border border-stone-200 p-1.5 text-stone-600 hover:bg-stone-100 dark:border-stone-800 dark:text-stone-400 dark:hover:bg-stone-900"
            >
              {dark ? <Sun className="h-3.5 w-3.5" /> : <Moon className="h-3.5 w-3.5" />}
            </button>
          </div>
        </div>
      </header>

      {/* Historical Read-Only Banner */}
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
              className="btn-press inline-flex items-center gap-1 rounded-md border border-blue-300 bg-white px-2.5 py-1 font-medium text-blue-700 hover:bg-blue-50 dark:border-blue-800 dark:bg-stone-900 dark:text-blue-300"
            >
              <Undo2 className="h-3 w-3" /> Return to Live
            </button>
          </div>
        </div>
      )}

      {/* Main Content */}
      <main className="mx-auto max-w-[2360px] px-4 py-5 sm:px-6 xl:px-8">
        {tab === 'overview' && (
          <OverviewView
            data={overview}
            onGoToInsights={() => setTab('insights')}
            onInspectMod={setInspectMod}
            onInspectStall={setInspectStall}
            onOpenHealth={() => setHealthOpen(true)}
          />
        )}
        {tab === 'mods' && <ModsView data={mods} onInspectMod={setInspectMod} />}
        {tab === 'insights' && (
          <InsightsView
            data={insights}
            includeLow={includeLowInsights}
            onToggleIncludeLow={setIncludeLowInsights}
            onInspectMod={setInspectMod}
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
      </main>

      {/* Slide-Over Drawers */}
      <ModDrawer
        modName={inspectMod}
        sessionId={selectedSessionId}
        refreshKey={refreshTick}
        onClose={() => setInspectMod(null)}
      />
      <StallDrawer
        stallId={inspectStall}
        sessionId={selectedSessionId}
        onClose={() => setInspectStall(null)}
        onInspectMod={(mod) => {
          setInspectStall(null);
          setInspectMod(mod);
        }}
      />
      <HealthDrawer
        open={healthOpen}
        refreshKey={refreshTick}
        onClose={() => setHealthOpen(false)}
      />
    </div>
  );
}
