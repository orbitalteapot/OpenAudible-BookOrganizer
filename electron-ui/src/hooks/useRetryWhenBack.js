import { useEffect } from 'react';
import { healthCheck } from '../api';

/** How often to look whether an organizer that did not answer is back. */
export const BACK_POLL_MS = 3_000;

/**
 * Runs `retry` once the organizer answers again, when `error` (an ApiError, or null) says that a request
 * could not reach it. For what is asked for only now and then: its error would otherwise stay on the page
 * long after the organizer is back. A `retry` that resolves to false got no answer after all, and is run
 * again later.
 */
export default function useRetryWhenBack(error, retry) {
  useEffect(() => {
    if (error?.code !== 'unreachable') return undefined;

    let active = true;
    let timer = null;
    const look = async () => {
      const isBack = await healthCheck();
      if (!active) return;
      const isDone = isBack && (await retry()) !== false;
      if (active && !isDone) timer = setTimeout(look, BACK_POLL_MS);
    };
    timer = setTimeout(look, BACK_POLL_MS);

    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [error, retry]);
}
