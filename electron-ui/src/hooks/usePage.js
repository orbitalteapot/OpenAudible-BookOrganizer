import { useCallback, useEffect, useState } from 'react';

const pageInAddress = (pages) => {
  const named = window.location.hash.slice(1);
  return pages.includes(named) ? named : pages[0];
};

/**
 * Which page is shown, kept in the address (#sort): reloading stays on it, the browser's Back button
 * (the way back on a phone) goes to the one before, and a page can be bookmarked. The first of `pages`
 * is the one the app opens on.
 */
export default function usePage(pages) {
  const [page, setPage] = useState(() => pageInAddress(pages));

  useEffect(() => {
    const follow = () => setPage(pageInAddress(pages));
    window.addEventListener('popstate', follow);
    return () => window.removeEventListener('popstate', follow);
  }, [pages]);

  const goTo = useCallback(
    (next) => {
      // Choosing the page already shown must not add a step for Back to undo.
      if (next !== pageInAddress(pages)) window.history.pushState(null, '', `#${next}`);
      setPage(next);
    },
    [pages]
  );

  return [page, goTo];
}
