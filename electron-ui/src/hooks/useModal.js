import { useEffect, useLayoutEffect, useRef } from 'react';

const FOCUSABLE = [
  'a[href]',
  'button:not([disabled])',
  'input:not([disabled])',
  'select:not([disabled])',
  'textarea:not([disabled])',
  '[tabindex]',
].join(',');

/** The open panels, the topmost last: a dialog opened from a drawer closes first, and alone. */
const open = [];

/** What Tab can land on inside `panel`, in order. */
function tabStops(panel) {
  return [...panel.querySelectorAll(FOCUSABLE)].filter(
    (element) => element.tabIndex >= 0 && !element.closest('[hidden], [inert]')
  );
}

/** Everything but the topmost panel is out of reach, of the pointer and of assistive technology too. */
function syncInert() {
  const top = open.at(-1);
  // The desktop title bar stays outside the marked element: the window can always be closed.
  document.querySelectorAll('[data-app-content]').forEach((element) => {
    element.inert = top !== undefined;
  });
  open.forEach((entry) => {
    entry.panel.inert = entry !== top;
  });
}

/**
 * Makes a panel modal for as long as it is mounted: focus moves into it and Tab stays there, Escape
 * calls `onClose`, and afterwards focus goes back to where it was.
 *
 * Put the returned ref on the panel, which needs tabIndex={-1}. Focus goes to `initialFocusRef` when
 * given, otherwise to the panel itself, so a screen reader starts with its name instead of with the
 * Close button. `returnFocusRef` is where focus goes when the control that opened the panel is no
 * longer there: a row scrolled out of a virtual list, a button the answer replaced.
 */
export default function useModal({ onClose, initialFocusRef, returnFocusRef }) {
  const panelRef = useRef(null);
  const latestOnClose = useRef(onClose);
  useEffect(() => {
    latestOnClose.current = onClose;
  });

  useLayoutEffect(() => {
    const panel = panelRef.current;
    const opener = document.activeElement;
    const entry = { panel };
    open.push(entry);
    syncInert();
    (initialFocusRef?.current ?? panel).focus();

    const handleKeyDown = (event) => {
      if (open.at(-1) !== entry) return;

      if (event.key === 'Escape' && !event.defaultPrevented) {
        event.preventDefault();
        latestOnClose.current();
        return;
      }
      if (event.key !== 'Tab') return;

      const stops = tabStops(panel);
      const first = stops[0] ?? panel;
      const last = stops.at(-1) ?? panel;
      const active = document.activeElement;
      const outside = !panel.contains(active);

      if (event.shiftKey && (outside || active === first || active === panel)) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && (outside || active === last)) {
        event.preventDefault();
        first.focus();
      }
    };

    // On the document, so Escape works even when focus fell off a control that was taken away.
    document.addEventListener('keydown', handleKeyDown);
    return () => {
      document.removeEventListener('keydown', handleKeyDown);
      open.splice(open.indexOf(entry), 1);
      syncInert();
      const target = opener?.isConnected && opener !== document.body ? opener : returnFocusRef?.current;
      target?.focus();
    };
    // Once per opening; the refs are read as they are then.
  }, []);

  return panelRef;
}
