import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';

interface CollapsibleProps {
  open: boolean;
  children: ReactNode;
  className?: string;
  id?: string;
}

/**
 * Bidirectional GPU-friendly accordion primitive:
 * - Opening: mounts immediately, flips data-open="true" on next frame so 0fr -> 1fr + opacity/translateY always animates.
 * - Closing: flips data-open="false" immediately and keeps children mounted for 230ms so close animates just as smoothly as open.
 * - Interruptible: re-opening mid-close cancels the unmount timer cleanly with zero flicker.
 */
export function Collapsible({ open, children, className = '', id }: CollapsibleProps) {
  const [mounted, setMounted] = useState(open);
  const [visible, setVisible] = useState(open);

  useEffect(() => {
    let rafId = 0;
    let rafId2 = 0;
    let timer = 0;

    if (open) {
      setMounted(true);
      rafId = window.requestAnimationFrame(() => {
        rafId2 = window.requestAnimationFrame(() => {
          setVisible(true);
        });
      });
    } else {
      setVisible(false);
      timer = window.setTimeout(() => {
        setMounted(false);
      }, 235);
    }

    return () => {
      if (rafId) window.cancelAnimationFrame(rafId);
      if (rafId2) window.cancelAnimationFrame(rafId2);
      if (timer) window.clearTimeout(timer);
    };
  }, [open]);

  if (!mounted) return null;

  return (
    <div id={id} className={`collapsible-grid ${className}`} data-open={visible ? 'true' : 'false'}>
      <div className="collapsible-clip">
        <div className="collapsible-inner">{children}</div>
      </div>
    </div>
  );
}
