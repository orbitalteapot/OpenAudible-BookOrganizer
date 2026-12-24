import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { checkForUpdate, getUpdate } from '../api';

// The organizer looks for a release a minute after it starts and once a day after that. Asking it what
// it found reads only its memory.
const REFRESH_MS = 5 * 60_000;
const SKIPPED_KEY = 'oabo.skippedVersion';
const RELEASES_URL = 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases';
const RELEASE_PAGE = /^https:\/\/github\.com\/orbitalteapot\/OpenAudible-BookOrganizer\/releases\/tag\/\d[\w.-]*$/i;

const NOTHING_INSTALLING = { method: null, phase: 'idle' };

function readSkipped() {
  try {
    return window.localStorage.getItem(SKIPPED_KEY);
  } catch {
    return null;
  }
}

function storeSkipped(version) {
  try {
    if (version) window.localStorage.setItem(SKIPPED_KEY, version);
    else window.localStorage.removeItem(SKIPPED_KEY);
  } catch {
    // Not remembered for next time, but still skipped now.
  }
}

/** Following the desktop app's own updater (electron/updater.js); in a browser there is none. */
function useInstaller() {
  const updates = window.electronAPI?.updates;
  const [installing, setInstalling] = useState(NOTHING_INSTALLING);

  useEffect(() => {
    if (!updates) return undefined;

    let active = true;
    let changed = false;
    const unsubscribe = updates.onStateChanged((state) => {
      changed = true;
      setInstalling(state);
    });
    // The download goes on while the page is loaded again. An answer older than a change is not used.
    updates.getState().then((state) => {
      if (active && !changed) setInstalling(state);
    });
    return () => {
      active = false;
      unsubscribe();
    };
  }, [updates]);

  return installing;
}

/**
 * The newest release, and what the user has decided about it.
 *
 * `release` is the organizer's answer (see getUpdate), null until there is one: an organizer that cannot
 * say is no cause for a message. `isOffered` is whether to mention it: there is a newer version and this
 * one was not skipped, on this computer. `installing` is where the desktop app's updater stands; its
 * `method` is null where the app cannot update itself. `check` looks now, and `refresh` only asks what
 * the organizer knows.
 */
export default function useUpdate() {
  const [release, setRelease] = useState(null);
  const [checking, setChecking] = useState(false);
  const [checkError, setCheckError] = useState(null);
  const [skipped, setSkipped] = useState(readSkipped);
  const installing = useInstaller();
  const latest = useRef(0);

  const refresh = useCallback(async () => {
    const id = ++latest.current;
    try {
      const answer = await getUpdate();
      if (id === latest.current) setRelease(answer);
    } catch {
      // What it said before still holds, and it is asked again soon.
    }
  }, []);

  useEffect(() => {
    refresh();
    const timer = setInterval(refresh, REFRESH_MS);
    return () => clearInterval(timer);
  }, [refresh]);

  const check = useCallback(async () => {
    setChecking(true);
    setCheckError(null);
    try {
      const answer = await checkForUpdate();
      // A refresh sent before this one would bring back what was known until now.
      latest.current++;
      setRelease(answer);
      setCheckError(answer.error ?? null);
    } catch (err) {
      setCheckError(err.message);
    } finally {
      setChecking(false);
    }
  }, []);

  const latestVersion = release?.updateAvailable ? release.latestVersion : null;
  const isSkipped = latestVersion !== null && latestVersion === skipped;
  const setIsSkipped = useCallback(
    (skip) => {
      const version = skip ? latestVersion : null;
      storeSkipped(version);
      setSkipped(version);
    },
    [latestVersion]
  );

  // The address came from the internet by way of the organizer, so anything but a page about this
  // project's releases is replaced by the list of them.
  const releaseUrl = RELEASE_PAGE.test(release?.releaseUrl) ? release.releaseUrl : RELEASES_URL;

  return useMemo(
    () => ({
      release,
      releaseUrl,
      latestVersion,
      isOffered: latestVersion !== null && !isSkipped,
      isSkipped,
      setIsSkipped,
      installing,
      refresh,
      check,
      checking,
      checkError,
    }),
    [release, releaseUrl, latestVersion, isSkipped, setIsSkipped, installing, refresh, check, checking, checkError]
  );
}
