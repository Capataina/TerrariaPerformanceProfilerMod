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
 * - Animates exact pixel height via ResizeObserver (so even async-loaded drawers like ModInlinePanel
 *   glide smoothly from 0px -> full height instead of snapping when data arrives).
 * - Animates BOTH opening (0px -> measured height + fade/slide in) AND closing (locked height -> 0px
 *   + fade/slide out) over 260ms/220ms with Emil Kowalski ease-out-quint physics.
 * - Supports unlimited simultaneous multi-open instances cleanly.
 */
export function Collapsible({ open, children, className = '', id }: CollapsibleProps) {
  const [mounted, setMounted] = useState(open);
  const [heightPx, setHeightPx] = useState<number>(open ? -1 : 0); // -1 = auto after settled
  const [visible, setVisible] = useState(open);
  const innerRef = useRef<HTMLDivElement | null>(null);
  const closeTimerRef = useRef<number>(0);

  // Manage mount / open / close choreography
  useEffect(() => {
    window.clearTimeout(closeTimerRef.current);

    if (open) {
      setMounted(true);
      let raf1 = 0;
      let raf2 = 0;
      raf1 = window.requestAnimationFrame(() => {
        const measured = innerRef.current?.scrollHeight ?? 0;
        setHeightPx(measured);
        raf2 = window.requestAnimationFrame(() => {
          setVisible(true);
        });
      });
      return () => {
        window.cancelAnimationFrame(raf1);
        window.cancelAnimationFrame(raf2);
      };
    }

    // Closing: lock current rendered height first, then transition smoothly down to 0px
    if (mounted) {
      const currentH = innerRef.current?.scrollHeight ?? 0;
      setHeightPx(currentH);
      let raf1 = 0;
      let raf2 = 0;
      raf1 = window.requestAnimationFrame(() => {
        raf2 = window.requestAnimationFrame(() => {
          setVisible(false);
          setHeightPx(0);
        });
      });
      closeTimerRef.current = window.setTimeout(() => {
        setMounted(false);
      }, 260);
      return () => {
        window.cancelAnimationFrame(raf1);
        window.cancelAnimationFrame(raf2);
      };
    }
    return undefined;
  }, [open, mounted]);

  // Keep height gliding smoothly whenever inner async content loads or resizes while open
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
      style={{
        height: heightPx < 0 ? 'auto' : `${heightPx}px`,
      }}
    >
      <div ref={innerRef} className="collapsible-inner">
        {children}
      </div>
    </div>
  );
}
