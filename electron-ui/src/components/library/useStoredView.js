import { useCallback, useState } from 'react';
import { VIEWS } from './LibraryToolbar';

const STORAGE_KEY = 'oabo.libraryView';

// As for the theme: storage may refuse access, and how the library is shown is not worth failing over.
function readStoredView() {
  try {
    const stored = window.localStorage.getItem(STORAGE_KEY);
    if (VIEWS.some(({ value }) => value === stored)) return stored;
  } catch {
    // The first view, then.
  }
  return VIEWS[0].value;
}

/** How this viewer last chose to look at the library, kept in their browser as the theme is. */
export default function useStoredView() {
  const [view, setView] = useState(readStoredView);

  const chooseView = useCallback((next) => {
    setView(next);
    try {
      window.localStorage.setItem(STORAGE_KEY, next);
    } catch {
      // Not remembered for next time, but still shown now.
    }
  }, []);

  return [view, chooseView];
}
