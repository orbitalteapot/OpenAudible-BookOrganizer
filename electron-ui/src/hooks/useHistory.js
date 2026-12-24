import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { clearHistory, getHistory } from '../api';

/**
 * The finished sorts the backend remembers, newest first. Asked for when the page opens, and again
 * whenever `runFinishedUtc` changes, which is when there is a new one.
 *
 * `runs` is null until the backend has answered, to tell "not known yet" from "none". `error` is why
 * they could not be read or cleared; runs already on screen stay there. `clear` resolves to whether
 * the history was cleared.
 */
export default function useHistory(runFinishedUtc) {
  const [runs, setRuns] = useState(null);
  const [error, setError] = useState(null);
  const [clearing, setClearing] = useState(false);
  const latest = useRef(0);

  const refresh = useCallback(async () => {
    // Only the newest request may answer: one sent before a clear must not bring the old runs back.
    const id = ++latest.current;
    try {
      const history = await getHistory();
      if (id !== latest.current) return;
      setRuns(history?.runs ?? []);
      setError(null);
    } catch (err) {
      if (id === latest.current) setError(err.message);
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh, runFinishedUtc]);

  const clear = useCallback(async () => {
    setClearing(true);
    try {
      await clearHistory();
      latest.current++;
      setRuns([]);
      setError(null);
      return true;
    } catch (err) {
      setError(err.message);
      return false;
    } finally {
      setClearing(false);
    }
  }, []);

  return useMemo(() => ({ runs, error, clearing, refresh, clear }), [runs, error, clearing, refresh, clear]);
}
