import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';

interface CollapsibleProps {
  open: boolean;
  children: ReactNode;
  className?: string;
  id?: string;
}

/**
 * Smooth, interruptible bidirectional accordion animation:
 * - Tracks exact pixel height via ResizeObserver (animating async-loaded drawers cleanly from 0px -> full height).
 * - Animates BOTH open and close cleanly without re-triggering effects on mounted state changes.
 * - Supports unlimited simultaneous multi-open instances cleanly.
 */
export function Collapsible({ open, children, className = '', id }: CollapsibleProps) {
  const [mounted, setMounted] = useState(open);
  const [heightPx, setHeightPx] = useState<number>(open ? -1 : 0);
  const [visible, setVisible] = useState(open);
  const innerRef = useRef<HTMLDivElement | null>(null);
  const mountedRef = useRef(mounted);
  mountedRef.current = mounted;

  useEffect(() => {
    let raf1 = 0;
    let raf2 = 0;
    let closeTimer = 0;

    if (open) {
      setMounted(true);
      raf1 = window.requestAnimationFrame(() => {
        const h = innerRef.current?.scrollHeight ?? 0;
        if (h > 0) setHeightPx(h);
        raf2 = window.requestAnimationFrame(() => {
          setVisible(true);
          const h2 = innerRef.current?.scrollHeight ?? 0;
          if (h2 > 0) setHeightPx(h2);
        });
      });
    } else if (mountedRef.current) {
      const currentH = innerRef.current?.scrollHeight ?? 0;
      setHeightPx(currentH);
      raf1 = window.requestAnimationFrame(() => {
        raf2 = window.requestAnimationFrame(() => {
          setVisible(false);
          setHeightPx(0);
        });
      });
      closeTimer = window.setTimeout(() => {
        setMounted(false);
      }, 270);
    }

    return () => {
      window.cancelAnimationFrame(raf1);
      window.cancelAnimationFrame(raf2);
      window.clearTimeout(closeTimer);
    };
  }, [open]);

  useLayoutEffect(() => {
    if (!mounted || !open) return;
    const el = innerRef.current;
    if (!el) return;

    const syncHeight = () => {
      const h = el.scrollHeight;
      if (h > 0) setHeightPx(h);
    };

    syncHeight();
    const ro = new ResizeObserver(syncHeight);
    ro.observe(el);
    return () => ro.disconnect();
  }, [mounted, open]);

  if (!mounted) return null;

  return (
    <div
      id={id}
      className={`collapsible-shell ${className}`}
      data-open={visible ? 'true' : 'false'}
      style={{ height: heightPx < 0 ? 'auto' : `${heightPx}px` }}
    >
      <div ref={innerRef} className="collapsible-inner">
        {children}
      </div>
    </div>
  );
}
