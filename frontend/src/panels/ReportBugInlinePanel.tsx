import { useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Bug, Check, ChevronDown, Copy, Download, ExternalLink, Lightbulb, ShieldCheck, X } from 'lucide-react';
import { api } from '../api/client';
import type { DiagnosticExportOptions, DiagnosticExportResponse } from '../api/types';
import { Badge, formatBytes } from '../components/Badge';
import { Collapsible } from '../components/Collapsible';

const GITHUB_REPO = 'https://github.com/Capataina/TerrariaPerformanceProfilerMod';

interface ReportBugInlinePanelProps {
  sessionId: string | null;
  onClose: () => void;
}

const DEFAULT_OPTS: DiagnosticExportOptions = {
  includeMods: true,
  includeHealth: true,
  includeSession: true,
  includeEnvironment: true,
};

function makeRequestKey(sessionId: string | null, opts: DiagnosticExportOptions): string {
  return `${sessionId ?? 'live'}:${opts.includeMods ? 1 : 0}:${opts.includeHealth ? 1 : 0}:${opts.includeSession ? 1 : 0}:${opts.includeEnvironment ? 1 : 0}`;
}

export function ReportBugInlinePanel({ sessionId, onClose }: ReportBugInlinePanelProps) {
  const [opts, setOpts] = useState<DiagnosticExportOptions>(DEFAULT_OPTS);
  const [loaded, setLoaded] = useState<{ key: string; data: DiagnosticExportResponse } | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [previewOpen, setPreviewOpen] = useState(false);
  const [copyState, setCopyState] = useState<'idle' | 'copied' | 'failed'>('idle');
  const [downloaded, setDownloaded] = useState(false);

  const currentKey = makeRequestKey(sessionId, opts);
  // Strict staleness guard: never allow exporting a bundle fetched under previous opt-out toggles.
  const activeData = loaded && loaded.key === currentKey ? loaded.data : null;
  const isRefreshing = !activeData && !loadError;

  useEffect(() => {
    let alive = true;
    const reqKey = currentKey;
    setLoadError(null);
    api
      .getDiagnostics(opts, sessionId)
      .then((res) => {
        if (alive) {
          setLoaded({ key: reqKey, data: res });
          setLoadError(null);
        }
      })
      .catch(() => {
        if (alive) {
          setLoaded((prev) => (prev?.key === reqKey ? prev : null));
          setLoadError('Could not build diagnostics — make sure tModLoader is still running.');
        }
      });
    return () => {
      alive = false;
    };
  }, [currentKey, opts, sessionId]);

  const jsonText = useMemo(() => (activeData ? JSON.stringify(activeData.bundle, null, 2) : ''), [activeData]);
  const jsonBytes = useMemo(() => (jsonText ? new TextEncoder().encode(jsonText).length : 0), [jsonText]);

  const toggle = (key: keyof DiagnosticExportOptions) => {
    setOpts((prev) => ({ ...prev, [key]: !prev[key] }));
  };

  const handleDownload = () => {
    if (!activeData || !jsonText) return;
    const blob = new Blob([jsonText], { type: 'application/json;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const stamp = new Date().toISOString().replace(/[:.]/g, '-').slice(0, 19);
    const a = document.createElement('a');
    a.href = url;
    a.download = `performance-profiler-diagnostics-${stamp}.json`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
    setDownloaded(true);
    window.setTimeout(() => setDownloaded(false), 2500);
  };

  const handleCopySummary = async () => {
    if (!activeData?.plainTextSummary) return;
    let ok = false;
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(activeData.plainTextSummary);
        ok = true;
      }
    } catch {
      ok = false;
    }

    if (!ok) {
      try {
        const ta = document.createElement('textarea');
        ta.value = activeData.plainTextSummary;
        ta.style.position = 'fixed';
        ta.style.opacity = '0';
        document.body.appendChild(ta);
        ta.select();
        ok = document.execCommand('copy');
        ta.remove();
      } catch {
        ok = false;
      }
    }

    setCopyState(ok ? 'copied' : 'failed');
    window.setTimeout(() => setCopyState('idle'), 3000);
  };

  const githubBugUrl = `${GITHUB_REPO}/issues/new?template=bug_report.yml`;
  const githubFeatureUrl = `${GITHUB_REPO}/issues/new?template=feature_request.yml`;

  return (
    <section
      className="border-b border-stone-200 bg-stone-100/85 dark:border-stone-800 dark:bg-stone-900/80"
      data-testid="report-bug-panel"
    >
      <div className="mx-auto max-w-[2360px] space-y-4 px-4 py-4 sm:px-6 xl:px-8">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <Bug className="h-4 w-4 text-amber-500" />
            <div>
              <h2 className="text-xs font-semibold uppercase tracking-wider text-stone-800 dark:text-stone-100">
                Report a Bug or Request a Feature
              </h2>
              <p className="text-[11px] text-stone-500 dark:text-stone-400">
                100% local &amp; opt-outable — nothing is ever sent automatically. Never includes your world name, PC username, hostname, OS paths, or Steam ID.
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <Badge tone="emerald">
              <span className="inline-flex items-center gap-1">
                <ShieldCheck className="h-3 w-3" />
                Zero PII · {isRefreshing ? 'Updating...' : jsonBytes > 0 ? formatBytes(jsonBytes) : 'Unavailable'}
              </span>
            </Badge>
            <button
              type="button"
              onClick={onClose}
              aria-label="Close bug report panel"
              className="btn-press cursor-pointer rounded-md border border-stone-200 bg-white p-1 text-stone-500 hover:text-stone-900 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-400 dark:hover:text-stone-100"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>

        {loadError && (
          <div className="flex items-center gap-2 rounded-lg border border-red-300 bg-red-50 px-3 py-2 text-xs text-red-700 dark:border-red-900 dark:bg-red-950/50 dark:text-red-300">
            <AlertTriangle className="h-4 w-4 shrink-0" />
            <span>{loadError}</span>
          </div>
        )}

        <div className="grid grid-cols-1 gap-4 xl:grid-cols-12">
          {/* Opt-out Toggles */}
          <div className="space-y-2 rounded-lg border border-stone-200/90 bg-white p-3.5 xl:col-span-6 dark:border-stone-800 dark:bg-stone-950/60">
            <div className="text-[11px] font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
              1. Choose What to Include (Uncheck Anything You Prefer to Omit)
            </div>
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
              <ToggleRow
                testId="diag-opt-mods"
                checked={opts.includeMods}
                onChange={() => toggle('includeMods')}
                title="Enabled mod list & versions"
                desc="Mod names, versions & hooks (unchecking also redacts mod names in session metrics)"
              />
              <ToggleRow
                testId="diag-opt-health"
                checked={opts.includeHealth}
                onChange={() => toggle('includeHealth')}
                title="Profiler health & hook stats"
                desc="Matched/skipped *Loader hooks, On.* count, auto-paused hooks, self-cost"
              />
              <ToggleRow
                testId="diag-opt-session"
                checked={opts.includeSession}
                onChange={() => toggle('includeSession')}
                title="Anonymised session metrics"
                desc="FPS, frame times, top 15 mod costs & top 10 stalls (world name stripped)"
              />
              <ToggleRow
                testId="diag-opt-env"
                checked={opts.includeEnvironment}
                onChange={() => toggle('includeEnvironment')}
                title="Basic OS & runtime info"
                desc="OS family (Windows/macOS/Linux), CPU cores, RAM GB, .NET & tML version"
              />
            </div>

            <div className="pt-1">
              <button
                type="button"
                onClick={() => setPreviewOpen((v) => !v)}
                data-testid="diag-preview-toggle"
                className="inline-flex cursor-pointer items-center gap-1 text-[11px] font-medium text-stone-600 hover:text-stone-900 dark:text-stone-400 dark:hover:text-stone-200"
              >
                <ChevronDown className={`chevron-rot h-3.5 w-3.5 ${previewOpen ? 'rotate-180' : 'rotate-0'}`} />
                {previewOpen ? 'Hide' : 'Inspect'} exact JSON bundle before downloading
              </button>
              <Collapsible open={previewOpen}>
                <pre
                  data-testid="diag-json-preview"
                  className="mt-2 max-h-48 overflow-auto rounded-md border border-stone-200 bg-stone-50 p-2.5 font-mono text-[11px] leading-relaxed text-stone-700 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300"
                >
                  {jsonText || (isRefreshing ? 'Updating bundle...' : 'Unavailable')}
                </pre>
              </Collapsible>
            </div>
          </div>

          {/* Export & Submit Actions */}
          <div className="flex flex-col justify-between gap-3 rounded-lg border border-stone-200/90 bg-white p-3.5 xl:col-span-6 dark:border-stone-800 dark:bg-stone-950/60">
            <div className="space-y-2.5">
              <div className="text-[11px] font-semibold uppercase tracking-wider text-stone-500 dark:text-stone-400">
                2. Export &amp; Send via GitHub or Steam Discussions
              </div>

              <div className="flex flex-wrap items-center gap-2">
                <button
                  type="button"
                  onClick={handleDownload}
                  disabled={!activeData}
                  data-testid="diag-download-btn"
                  className="btn-press inline-flex cursor-pointer items-center gap-1.5 rounded-md bg-stone-900 px-3 py-1.5 text-xs font-medium text-white hover:bg-stone-800 disabled:cursor-not-allowed disabled:opacity-50 dark:bg-stone-100 dark:text-stone-950 dark:hover:bg-white"
                >
                  {downloaded ? <Check className="h-3.5 w-3.5 text-emerald-500" /> : <Download className="h-3.5 w-3.5" />}
                  {downloaded ? 'Downloaded .json' : 'Download .json Bundle'}
                </button>

                <button
                  type="button"
                  onClick={handleCopySummary}
                  disabled={!activeData}
                  data-testid="diag-copy-summary-btn"
                  className="btn-press inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-stone-300 bg-white px-3 py-1.5 text-xs font-medium text-stone-700 hover:bg-stone-50 disabled:cursor-not-allowed disabled:opacity-50 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-200 dark:hover:bg-stone-800"
                >
                  {copyState === 'copied' ? (
                    <Check className="h-3.5 w-3.5 text-emerald-500" />
                  ) : (
                    <Copy className="h-3.5 w-3.5" />
                  )}
                  {copyState === 'copied'
                    ? 'Copied 10-line Summary'
                    : copyState === 'failed'
                      ? 'Clipboard blocked — copy text below'
                      : 'Copy Steam / Discord Summary'}
                </button>
              </div>

              <pre
                data-testid="diag-summary-box"
                className="max-h-28 select-all overflow-auto rounded-md border border-stone-200 bg-stone-50 px-2.5 py-2 font-mono text-[11px] leading-snug text-stone-700 dark:border-stone-800 dark:bg-stone-900 dark:text-stone-300"
              >
                {activeData?.plainTextSummary ?? (isRefreshing ? 'Updating summary...' : 'Unavailable')}
              </pre>
            </div>

            <div className="flex flex-wrap items-center justify-between gap-2 border-t border-stone-200/80 pt-2.5 dark:border-stone-800">
              <div className="flex flex-wrap gap-2">
                <a
                  href={githubBugUrl}
                  target="_blank"
                  rel="noreferrer"
                  className="btn-press inline-flex items-center gap-1.5 rounded-md border border-amber-300 bg-amber-50 px-2.5 py-1 text-xs font-medium text-amber-900 hover:bg-amber-100 dark:border-amber-900 dark:bg-amber-950/50 dark:text-amber-300 dark:hover:bg-amber-950/80"
                >
                  <Bug className="h-3.5 w-3.5" />
                  Open GitHub Bug Report (drag-drop .json)
                  <ExternalLink className="h-3 w-3 opacity-70" />
                </a>
                <a
                  href={githubFeatureUrl}
                  target="_blank"
                  rel="noreferrer"
                  className="btn-press inline-flex items-center gap-1.5 rounded-md border border-stone-200 bg-stone-50 px-2.5 py-1 text-xs font-medium text-stone-700 hover:bg-stone-100 dark:border-stone-700 dark:bg-stone-900 dark:text-stone-200 dark:hover:bg-stone-800"
                >
                  <Lightbulb className="h-3.5 w-3.5 text-blue-500" />
                  Request a Feature
                  <ExternalLink className="h-3 w-3 opacity-70" />
                </a>
              </div>
              <span className="text-[11px] text-stone-500 dark:text-stone-400">
                No GitHub? Paste the copied summary in the Steam Workshop <strong>Bug Reports</strong> discussion.
              </span>
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}

function ToggleRow({
  testId,
  checked,
  onChange,
  title,
  desc,
}: {
  testId: string;
  checked: boolean;
  onChange: () => void;
  title: string;
  desc: string;
}) {
  return (
    <label className="flex cursor-pointer items-start gap-2.5 rounded-md border border-stone-200/80 bg-stone-50/70 p-2.5 transition-colors hover:border-stone-300 dark:border-stone-800 dark:bg-stone-900/50 dark:hover:border-stone-700">
      <input
        type="checkbox"
        checked={checked}
        onChange={onChange}
        data-testid={testId}
        className="mt-0.5 h-3.5 w-3.5 cursor-pointer accent-emerald-600"
      />
      <div className="min-w-0">
        <div className="text-xs font-medium text-stone-800 dark:text-stone-100">{title}</div>
        <div className="mt-0.5 text-[11px] leading-snug text-stone-500 dark:text-stone-400">{desc}</div>
      </div>
    </label>
  );
}
