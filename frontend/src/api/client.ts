import {
  getMockDiagnostics,
  getMockModDetail,
  getMockStallDetail,
  MOCK_DIFF_RESPONSE,
  MOCK_HEALTH_RESPONSE,
  MOCK_INSIGHTS_RESPONSE,
  MOCK_MODS_RESPONSE,
  MOCK_OVERVIEW,
  MOCK_SESSIONS_RESPONSE,
} from './mockData';
import type {
  DiagnosticExportOptions,
  DiagnosticExportResponse,
  HealthResponse,
  InsightsResponse,
  ModDetailResponse,
  ModlistDiffResponse,
  ModsResponse,
  OverviewResponse,
  SessionsResponse,
  StallDetailResponse,
} from './types';

export function isMockMode(): boolean {
  if (typeof window === 'undefined') return false;
  return new URLSearchParams(window.location.search).get('mock') === '1';
}

async function fetchJson<T>(url: string, fallback: () => T): Promise<T> {
  if (isMockMode()) return fallback();
  const res = await fetch(url, { cache: 'no-store' });
  if (!res.ok) throw new Error(`HTTP ${res.status} for ${url}`);
  return (await res.json()) as T;
}

function withSession(path: string, sessionId?: string | null, extra?: string): string {
  const params = new URLSearchParams();
  if (sessionId) params.set('session', sessionId);
  if (extra) {
    for (const [k, v] of new URLSearchParams(extra)) params.set(k, v);
  }
  const qs = params.toString();
  return qs ? `${path}?${qs}` : path;
}

export const api = {
  getOverview: (sessionId?: string | null) =>
    fetchJson<OverviewResponse>(withSession('/api/overview', sessionId), () => MOCK_OVERVIEW),

  getMods: (sessionId?: string | null) =>
    fetchJson<ModsResponse>(withSession('/api/mods', sessionId), () => MOCK_MODS_RESPONSE),

  getModDetail: (modName: string, sessionId?: string | null) =>
    fetchJson<ModDetailResponse>(
      withSession(`/api/mods/${encodeURIComponent(modName)}`, sessionId),
      () => getMockModDetail(modName),
    ),

  getStallDetail: (id: number, sessionId?: string | null) =>
    fetchJson<StallDetailResponse>(
      withSession(`/api/stalls/${id}`, sessionId),
      () => getMockStallDetail(id),
    ),

  getInsights: (includeLow: boolean, sessionId?: string | null) =>
    fetchJson<InsightsResponse>(
      withSession('/api/insights', sessionId, `includeLow=${includeLow}`),
      () => ({
        ...MOCK_INSIGHTS_RESPONSE,
        insights: includeLow
          ? MOCK_INSIGHTS_RESPONSE.insights
          : MOCK_INSIGHTS_RESPONSE.insights.filter((i) => i.severity !== 'info' && i.confidence !== 'low'),
      }),
    ),

  getHealth: () => fetchJson<HealthResponse>('/api/health', () => MOCK_HEALTH_RESPONSE),

  getSessions: () => fetchJson<SessionsResponse>('/api/sessions', () => MOCK_SESSIONS_RESPONSE),

  getDiff: (a: string, b: string) =>
    fetchJson<ModlistDiffResponse>(
      `/api/diff?a=${encodeURIComponent(a)}&b=${encodeURIComponent(b)}`,
      () => MOCK_DIFF_RESPONSE,
    ),

  exportHtmlUrl: (sessionId?: string | null) => withSession('/api/export-html', sessionId),

  getDiagnostics: (opts: DiagnosticExportOptions, sessionId?: string | null) =>
    fetchJson<DiagnosticExportResponse>(
      withSession(
        '/api/diagnostics',
        sessionId,
        `mods=${opts.includeMods ? '1' : '0'}&health=${opts.includeHealth ? '1' : '0'}&sessionData=${opts.includeSession ? '1' : '0'}&env=${opts.includeEnvironment ? '1' : '0'}`,
      ),
      () => getMockDiagnostics(opts),
    ),
};
