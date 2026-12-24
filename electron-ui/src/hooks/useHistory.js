import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { clearHistory, getHistory } from '../api';
import useRetryWhenBack from './useRetryWhenBack';

/**
 * The finished sorts the backend remembers, newest first. Asked for when the page opens, and again
 * whenever `runFinishedUtc` changes, which is when there is a new one.
 *
 * `runs` is null until the backend has answered, to tell "not known yet" from "none". `error` is why
 * they could not be read or cleared, and `errorCode` its code; runs already on screen stay there. An
 * organizer that did not answer is asked again once it does. `clear` resolves to whether the history
 * was cleared.
 */
export default function useHistory(runFinishedUtc) {
  const [runs, setRuns] = useState(null);
  const [failure, setFailure] = useState(null);
  const [clearing, setClearing] = useState(false);
  const latest = useRef(0);

  const refresh = useCallback(async () => {
    // Only the newest request may answer: one sent before a clear must not bring the old runs back.
    const id = ++latest.current;
    try {
      const history = await getHistory();
      if (id !== latest.current) return;
      setRuns(history?.runs ?? []);
      setFailure(null);
    } catch (err) {
      if (id === latest.current) setFailure(err);
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh, runFinishedUtc]);
  useRetryWhenBack(failure, refresh);

  const clear = useCallback(async () => {
    setClearing(true);
    try {
      await clearHistory();
      latest.current++;
      setRuns([]);
      setFailure(null);
      return true;
    } catch (err) {
      setFailure(err);
      return false;
    } finally {
      setClearing(false);
    }
  }, []);

  return useMemo(
    () => ({ runs, error: failure?.message ?? null, errorCode: failure?.code ?? null, clearing, refresh, clear }),
    [runs, failure, clearing, refresh, clear]
  );
}
