import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { cancelPreview, getPreview, startPreview } from '../api';
import { unreachableMessage } from '../mode';
import { IDLE_POLL_MS, isRunning, LOST_CONTACT_MS, RUNNING_POLL_MS } from './useRunStatus';

/** The settings a preview is worked out from. A change to one makes the preview on screen out of date. */
const BASIS = [
  'csvPath',
  'sourcePath',
  'destinationPath',
  'folderLayout',
  'comparisonMode',
  'copyCovers',
  'writeDetails',
];

/**
 * What a sort would do, as the backend last worked it out.
 *
 * Followed closely while a preview runs. Otherwise nothing is polled, because a finished preview does
 * not change by itself and can be a large answer: it is asked for again only when something it was
 * worked out from does (a setting, the export, a sort having run), which is when the backend may start
 * calling it stale (`preview.isStale`).
 *
 * `preview` is null until the backend has answered, then as `getPreview` describes it. `start` and
 * `cancel` reject with the ApiError the backend refused with. `error` says that a running preview can
 * no longer be followed.
 */
export default function usePreview({ settings, coverToken, runFinishedUtc }) {
  const [preview, setPreview] = useState(null);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState(null);
  const askNow = useRef(() => {});

  useEffect(() => {
    let active = true;
    let timer = null;
    let running = false;
    let failingSince = null;
    // As in useRunStatus: only the newest request applies its answer and schedules the next.
    let latest = 0;

    const ask = async () => {
      clearTimeout(timer);
      const id = ++latest;
      const sentAt = Date.now();
      try {
        const next = await getPreview();
        if (!active || id !== latest) return;
        failingSince = null;
        running = isRunning(next);
        setPreview(next);
        setError(null);
        if (running) timer = setTimeout(ask, RUNNING_POLL_MS);
      } catch {
        if (!active || id !== latest) return;
        failingSince ??= sentAt;
        if (running && Date.now() - failingSince >= LOST_CONTACT_MS.running) setError(unreachableMessage());
        timer = setTimeout(ask, IDLE_POLL_MS);
      }
    };

    askNow.current = ask;
    return () => {
      active = false;
      clearTimeout(timer);
      askNow.current = () => {};
    };
  }, []);

  const loaded = Boolean(settings);
  const basis = JSON.stringify([...BASIS.map((field) => settings?.[field] ?? null), coverToken, runFinishedUtc]);
  useEffect(() => {
    if (loaded) askNow.current();
  }, [loaded, basis]);

  const start = useCallback(async () => {
    setStarting(true);
    try {
      setPreview(await startPreview());
      setError(null);
    } finally {
      setStarting(false);
      askNow.current();
    }
  }, []);

  const cancel = useCallback(async () => {
    try {
      await cancelPreview();
    } catch (err) {
      // As with a sort: a 400 means it finished before it could be canceled.
      if (err.status !== 400) throw err;
    } finally {
      askNow.current();
    }
  }, []);

  return useMemo(
    () => ({ preview, start, cancel, starting, error }),
    [preview, start, cancel, starting, error]
  );
}
