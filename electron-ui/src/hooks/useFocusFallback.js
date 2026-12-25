import { useEffect, useId, useMemo, useRef } from 'react';

const MARKER = 'data-focus-fallback';

/**
 * Keeps keyboard focus from falling to the top of the page when the control that has it is taken
 * away: Cancel once the run ends, "Choose export…" once the books it loaded replace the empty page.
 * Without this the next Tab starts again from the title bar, and a screen reader is left nowhere.
 *
 * Spread the returned props onto the control that may disappear. When `gone` turns true while it
 * had focus, focus moves to `targetRef`.
 */
export default function useFocusFallback(gone, targetRef) {
  const id = useId();
  const hadFocus = useRef(false);

  // Listened for on the document, not with onFocus: a dialog that closes gives focus back while React is
  // updating the page, when it calls no handlers. Only focus that arrives is followed, because a control
  // being removed may report a blur with nowhere to go, which is not focus moving on.
  useEffect(() => {
    const follow = ({ target }) => {
      hadFocus.current = target.closest?.(`[${MARKER}]`)?.getAttribute(MARKER) === id;
    };
    document.addEventListener('focusin', follow);
    return () => document.removeEventListener('focusin', follow);
  }, [id]);

  useEffect(() => {
    if (!gone || !hadFocus.current) return;
    hadFocus.current = false;
    // Only when focus really was dropped; someone who has clicked elsewhere keeps their place.
    const active = document.activeElement;
    if (!active || active === document.body) targetRef.current?.focus();
  }, [gone, targetRef]);

  return useMemo(() => ({ [MARKER]: id }), [id]);
}
