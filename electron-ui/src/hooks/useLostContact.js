import { useEffect, useState } from 'react';
import { BACK_POLL_MS } from './useRetryWhenBack';

/** Long enough for everything that waits for the organizer to have looked and asked again. */
export const SETTLE_MS = 2 * BACK_POLL_MS;

/**
 * Whether the pages leave out that the organizer cannot be reached: while the app says so (`error`), and for
 * a moment after, until they have asked again. Their messages would otherwise come back just as it does.
 */
export default function useLostContact(error) {
  const [lost, setLost] = useState(Boolean(error));

  useEffect(() => {
    if (error) {
      setLost(true);
      return undefined;
    }
    const timer = setTimeout(() => setLost(false), SETTLE_MS);
    return () => clearTimeout(timer);
  }, [error]);

  return lost || Boolean(error);
}
