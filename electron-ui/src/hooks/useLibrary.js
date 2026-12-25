import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { coverUrl, parseLibrary } from '../api';
import useRetryWhenBack from './useRetryWhenBack';

const EMPTY = { books: [], skippedRows: 0, warnings: [], coverToken: null };

/**
 * The books with what only their place in the export says: `index`, which is what the backend knows a
 * book by (real exports repeat ASINs, so no field of the book will do), and `coverUrl`, null when the
 * backend serves no pictures. Added here, before any page filters or sorts the list and loses the place.
 */
function placed(books, coverToken) {
  return books.map((book, index) => ({
    ...book,
    index,
    coverUrl: coverToken ? coverUrl(index, coverToken) : null,
  }));
}

/**
 * The books in the library export named in the settings. Read again whenever `csvPath` changes —
 * on launch once the settings arrive, and after a different export is chosen on either page — so
 * the Library and the Sort page always work from the same file.
 *
 * `coverToken` changes each time the export is read, so it also says which reading `books` is from.
 *
 * `loaded` is set once the current export has been read, to tell "nothing read yet" from "read,
 * but empty".
 *
 * `error` is why it could not be read, and `errorCode` its code. An organizer that did not answer is asked
 * again once it does.
 *
 * `csvFound` is whether the backend last saw the export on disk. A read that failed is tried again
 * when it turns true, so an export on a drive plugged in, or a volume mounted, after the app started
 * loads without the user having to find Reload.
 *
 * `refreshStatus` asks the backend for the path statuses again. It is called when a read succeeds
 * while `csvFound` still says the export is missing, so the Library does not show "File not found"
 * above the books it just read until the next timed refresh.
 */
export default function useLibrary(csvPath, csvFound, refreshStatus) {
  const [library, setLibrary] = useState(EMPTY);
  const [loaded, setLoaded] = useState(false);
  const [loading, setLoading] = useState(false);
  const [failure, setFailure] = useState(null);
  const latest = useRef(0);
  // Read in the effect below, which must run only when the export turns up, not after every failure.
  const lastReadFailed = useRef(false);
  // Read by `reload`, which stays the same function so the effects below do not re-run on every render.
  const statusRef = useRef({ csvFound, refreshStatus });
  statusRef.current = { csvFound, refreshStatus };

  const reload = useCallback(async () => {
    // Choosing a second export while the first is still being read must not end on the first.
    const id = ++latest.current;
    lastReadFailed.current = false;
    setLoading(true);
    setFailure(null);

    try {
      const result = await parseLibrary();
      if (id !== latest.current) return;
      const coverToken = result.coverToken ?? null;
      setLibrary({
        books: placed(result.books ?? [], coverToken),
        skippedRows: result.skippedRows ?? 0,
        warnings: result.warnings ?? [],
        coverToken,
      });
      setLoaded(true);
      const status = statusRef.current;
      if (!status.csvFound) status.refreshStatus?.();
    } catch (err) {
      if (id === latest.current) {
        lastReadFailed.current = true;
        setFailure(err);
      }
    } finally {
      if (id === latest.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    // Another export's books must never be shown under this path, even if reading it fails.
    // Reload of the same path keeps the current list, so a failed re-read leaves it on screen.
    setLibrary(EMPTY);
    setLoaded(false);
    if (csvPath) reload();
  }, [csvPath, reload]);

  useEffect(() => {
    if (csvFound && lastReadFailed.current) reload();
  }, [csvFound, reload]);

  useRetryWhenBack(failure, reload);

  return useMemo(
    () => ({ ...library, loaded, loading, error: failure?.message ?? null, errorCode: failure?.code ?? null, reload }),
    [library, loaded, loading, failure, reload]
  );
}
