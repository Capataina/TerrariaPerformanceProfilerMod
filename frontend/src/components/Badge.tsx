import type { ReactNode } from 'react';

export type Tone = 'neutral' | 'emerald' | 'blue' | 'purple' | 'amber' | 'orange' | 'red';

const TONE_MAP: Record<Tone, string> = {
  neutral:
    'bg-stone-200/80 text-stone-700 border-stone-300 dark:bg-stone-800 dark:text-stone-300 dark:border-stone-700',
  emerald:
    'bg-emerald-50 text-emerald-700 border-emerald-200 dark:bg-emerald-950/60 dark:text-emerald-300 dark:border-emerald-800/70',
  blue:
    'bg-blue-50 text-blue-700 border-blue-200 dark:bg-blue-950/60 dark:text-blue-300 dark:border-blue-800/70',
  purple:
    'bg-purple-50 text-purple-700 border-purple-200 dark:bg-purple-950/60 dark:text-purple-300 dark:border-purple-800/70',
  amber:
    'bg-amber-50 text-amber-800 border-amber-200 dark:bg-amber-950/60 dark:text-amber-300 dark:border-amber-800/70',
  orange:
    'bg-orange-50 text-orange-800 border-orange-200 dark:bg-orange-950/60 dark:text-orange-300 dark:border-orange-800/70',
  red:
    'bg-red-50 text-red-700 border-red-200 dark:bg-red-950/60 dark:text-red-300 dark:border-red-800/70',
};

export function Badge({ tone = 'neutral', children }: { tone?: Tone; children: ReactNode }) {
  return (
    <span
      className={`inline-flex items-center gap-1 rounded-md border px-2 py-0.5 text-[11px] font-medium leading-4 whitespace-nowrap ${TONE_MAP[tone]}`}
    >
      {children}
    </span>
  );
}

export function severityTone(sev: string): Tone {
  switch (sev) {
    case 'red':
      return 'red';
    case 'orange':
      return 'orange';
    case 'amber':
      return 'amber';
    default:
      return 'neutral';
  }
}

export function statusTagTone(tag: string): Tone {
  switch (tag) {
    case 'Drop?':
      return 'red';
    case 'Heavy':
      return 'orange';
    case 'GC':
      return 'purple';
    case 'Active':
      return 'emerald';
    case 'Utility':
      return 'blue';
    case 'Warming':
      return 'amber';
    default:
      return 'neutral';
  }
}

export function formatDuration(seconds: number): string {
  if (seconds < 60) return `${seconds}s`;
  if (seconds < 3600) return `${Math.floor(seconds / 60)}m ${String(seconds % 60).padStart(2, '0')}s`;
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  return `${h}h ${String(m).padStart(2, '0')}m`;
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}
