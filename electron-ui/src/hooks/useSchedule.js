import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { getSchedule } from '../api';

// A sort due within this long gets a timer of its own; one further off is looked at again with the next
// answer, which comes sooner than that.
const NEAR_MS = 5 * 60_000;

/**
 * Automatic sorting: where it stands, and changing when it happens. Changing it never starts a sort. One
 * starts when its condition is met, which only the backend can tell.
 *
 * When to sort is a setting like any other, so it is changed through `useSettings`. Every settings
 * response (a save, or one of the app's regular refreshes) and every finished run can move the next
 * sort, so the schedule is asked for again whenever `settings` or `runFinishedUtc` changes. That also
 * keeps "Checked a minute ago" and a retry after a failed run current without a page reload.
 *
 * `onDue` is called when the time of the next sort comes (or has passed already, as when one was missed
 * while the app was closed), so that the page looks for a sort just then.
 *
 * `schedule` is null until the backend has answered.
 *
 * `error` says why the last change was refused. A refusal about a path ("The destination folder
 * does not exist") is the one `fieldErrors` holds for that path, shown until that one goes: a
 * different path is picked, or the folder turns up. A refusal about no one setting (the settings
 * file cannot be written, the backend is unreachable) is left to `useSettings`' own `error`. `errorField`
 * is the path it is about.
 */
export default function useSchedule({ settings, update, fieldErrors, runFinishedUtc, onDue }) {
  const [schedule, setSchedule] = useState(null);
  const [refusedField, setRefusedField] = useState(null);
  const latest = useRef(0);

  const refresh = useCallback(async () => {
    // Only the newest request may answer: a timer's request sent before a save must not land after
    // the save's own and show the schedule as it was.
    const id = ++latest.current;
    try {
      const next = await getSchedule();
      if (id === latest.current) setSchedule(next);
    } catch {
      // Keep showing the last schedule the backend reported; the next refresh tries again.
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh, settings, runFinishedUtc]);

  // On `schedule`, a new object with every answer, rather than on the time alone: a laptop that was asleep
  // when the time came has a late timer, but asks again as soon as it is back.
  useEffect(() => {
    if (!schedule?.nextRunUtc) return undefined;
    const wait = new Date(schedule.nextRunUtc).getTime() - Date.now();
    if (wait > NEAR_MS) return undefined;
    const timer = setTimeout(onDue, Math.max(0, wait));
    return () => clearTimeout(timer);
  }, [schedule, onDue]);

  /**
   * Saves part of the schedule: `{ mode: 'daily', time: '03:00' }`. Resolves to whether it was taken.
   *
   * Turning it off also turns off running in the background and starting at sign-in: those only exist to
   * keep the schedule going, and their switches are hidden while it is off, so leaving them on would keep
   * the app in the tray with nothing on screen to explain why.
   */
  const changeSchedule = useCallback(
    async (change) => {
      setRefusedField(null);
      const refused = await update({
        schedule: change,
        ...(change.mode === 'off' ? { keepRunningInBackground: false, openAtLogin: false } : {}),
      });
      setRefusedField(refused?.field ?? null);
      return !refused;
    },
    [update]
  );

  const error = refusedField ? (fieldErrors?.[refusedField] ?? null) : null;

  return useMemo(() => ({ schedule, error, errorField: error && refusedField, changeSchedule }), [schedule, error, refusedField, changeSchedule]);
}
