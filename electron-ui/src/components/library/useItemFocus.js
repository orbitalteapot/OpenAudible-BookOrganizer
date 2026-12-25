import { useCallback, useImperativeHandle, useLayoutEffect, useReducer, useRef, useState } from 'react';

const KEYS = new Set(['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End']);

/**
 * Keyboard use of a long list of which only the part on screen is drawn. The whole list is one Tab stop,
 * so ten thousand books are not ten thousand presses of Tab, and the arrow keys, Home and End move
 * through it, scrolling as they go.
 *
 * Every item carries `data-item={position}` and `tabIndex={position === tabStop ? 0 : -1}`, and
 * `listProps` go on the element that scrolls. `move(position, key)` says where an arrow key leads, or
 * null when it means nothing here; `reveal(position)` scrolls an item into view; `first` and `last` are
 * the positions on screen. A page gets `focusItem(position)` through `handleRef`, for giving focus back
 * to an item that is no longer drawn.
 */
export default function useItemFocus({ count, first, last, move, reveal, handleRef }) {
  const listRef = useRef(null);
  const [current, setCurrent] = useState(0);
  const [, drawAgain] = useReducer((times) => times + 1, 0);
  // The item to focus as soon as it is drawn, and whether focus is on an item now.
  const wanted = useRef(null);
  const holdsFocus = useRef(false);

  // The item last visited keeps the Tab stop, unless it was scrolled away: Tab must land on what is seen.
  const tabStop = Math.min(current >= first && current <= last ? current : first, count - 1);

  const focusItem = useCallback(
    (position) => {
      wanted.current = position;
      setCurrent(position);
      reveal(position);
      drawAgain();
    },
    [reveal]
  );

  useImperativeHandle(handleRef, () => ({ focusItem }), [focusItem]);

  useLayoutEffect(() => {
    const list = listRef.current;
    if (wanted.current !== null) {
      const item = list.querySelector(`[data-item="${wanted.current}"]`);
      wanted.current = null;
      item?.focus({ preventScroll: true });
      // The list has scrolled to it; the page around the list may have to as well.
      item?.scrollIntoView?.({ block: 'nearest' });
    } else if (holdsFocus.current && document.activeElement === document.body) {
      // Scrolled off and gone, with focus on it. The list takes it, so the arrow keys go on from here.
      list.focus({ preventScroll: true });
    }
  });

  const listProps = {
    tabIndex: -1,
    onFocus: (event) => {
      const item = event.target.closest('[data-item]');
      holdsFocus.current = item !== null || event.target === event.currentTarget;
      if (item) setCurrent(Number(item.dataset.item));
    },
    onBlur: (event) => {
      // Not when the item was taken away, which some browsers report as a blur too.
      if (event.relatedTarget || event.target.isConnected) holdsFocus.current = false;
    },
    onKeyDown: (event) => {
      if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey || !KEYS.has(event.key)) return;
      const item = event.target.closest('[data-item]');
      if (!item && event.target !== event.currentTarget) return;

      const from = item ? Number(item.dataset.item) : tabStop;
      const to =
        event.key === 'Home' ? 0 : event.key === 'End' ? count - 1 : item ? move(from, event.key) : from;
      if (to === null) return;
      event.preventDefault();
      focusItem(Math.min(Math.max(0, to), count - 1));
    },
  };

  return { listRef, listProps, tabStop, focusItem };
}

/** One ref callback for an element that two hooks want to hold. */
export function useBothRefs(first, second) {
  return useCallback(
    (element) => {
      first.current = element;
      second.current = element;
    },
    [first, second]
  );
}
