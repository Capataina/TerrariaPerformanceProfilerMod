import { useLayoutEffect, useRef, useState } from 'react';

export interface TabOption<T extends string> {
  key: T;
  label: string;
  testId?: string;
}

interface SlidingTabsProps<T extends string> {
  options: TabOption<T>[];
  value: T;
  onChange: (value: T) => void;
  ariaLabel: string;
  size?: 'sm' | 'md';
  variant?: 'solid' | 'subtle';
}

/**
 * Segmented control / nav bar with a shared-layout sliding pill indicator.
 * Animates A -> B transitions cleanly via transform + width (220ms ease-morph)
 * with zero layout jitter and full keyboard/resize stability.
 */
export function SlidingTabs<T extends string>({
  options,
  value,
  onChange,
  ariaLabel,
  size = 'md',
  variant = 'solid',
}: SlidingTabsProps<T>) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const btnRefs = useRef<Record<string, HTMLButtonElement | null>>({});
  const [pill, setPill] = useState<{ x: number; w: number; ready: boolean }>({ x: 0, w: 0, ready: false });

  useLayoutEffect(() => {
    const update = () => {
      const btn = btnRefs.current[value];
      const container = containerRef.current;
      if (!btn || !container) return;
      const cRect = container.getBoundingClientRect();
      const bRect = btn.getBoundingClientRect();
      setPill({
        x: bRect.left - cRect.left,
        w: bRect.width,
        ready: bRect.width > 0,
      });
    };

    update();
    const ro = new ResizeObserver(update);
    if (containerRef.current) ro.observe(containerRef.current);
    return () => ro.disconnect();
  }, [value, options]);

  const pad = size === 'sm' ? 'px-2.5 py-1 text-[11px]' : 'px-3 py-1.5 text-xs';
  const wrapClass =
    variant === 'solid'
      ? 'bg-stone-100/90 border border-stone-200/80 dark:bg-stone-900 dark:border-stone-800'
      : 'bg-stone-100/70 border border-stone-200/70 dark:bg-stone-900/80 dark:border-stone-800';
  const pillClass =
    variant === 'solid'
      ? 'bg-stone-900 dark:bg-stone-100 shadow-xs'
      : 'bg-white dark:bg-stone-800 shadow-xs border border-stone-200/70 dark:border-stone-700/80';

  return (
    <div
      ref={containerRef}
      role="tablist"
      aria-label={ariaLabel}
      className={`relative inline-flex items-center rounded-lg p-0.5 ${wrapClass}`}
    >
      {pill.ready && (
        <span
          aria-hidden="true"
          className={`sliding-pill pointer-events-none absolute top-0.5 bottom-0.5 left-0 rounded-md ${pillClass}`}
          style={{
            width: `${pill.w}px`,
            transform: `translateX(${pill.x}px)`,
          }}
        />
      )}

      {options.map((opt) => {
        const active = opt.key === value;
        const activeText =
          variant === 'solid'
            ? 'text-stone-50 dark:text-stone-950'
            : 'text-stone-900 dark:text-stone-100';
        const idleText =
          'text-stone-600 hover:text-stone-900 dark:text-stone-400 dark:hover:text-stone-100';

        return (
          <button
            key={opt.key}
            ref={(el) => {
              btnRefs.current[opt.key] = el;
            }}
            type="button"
            role="tab"
            aria-selected={active}
            data-testid={opt.testId}
            onClick={() => onChange(opt.key)}
            className={`relative z-10 cursor-pointer whitespace-nowrap rounded-md font-medium transition-colors duration-150 ${pad} ${
              active ? activeText : idleText
            }`}
          >
            {opt.label}
          </button>
        );
      })}
    </div>
  );
}
