import { useCallback, useEffect, useRef, useState } from 'react';

/** How long a field has to be left alone before what is in it is taken as finished. */
export const DRAFT_SETTLE_MS = 1_500;

/**
 * What is being typed into a field that saves itself, held back until it is finished: when the field is
 * left, on Enter, or once it has been left alone for a moment (a phone's time picker closes without
 * leaving the field). Every keystroke of "13:45" is a valid time of its own, and none of them but the last
 * is what the person means.
 *
 * `saved` is the value in force and shows whenever nothing is being typed. `save(value)` gets the finished
 * one, once, and resolves to whether it was taken; a refused one stays in the field to be corrected.
 * `isValid` says whether a value can be saved at all; one that cannot is never sent.
 *
 * Returns `[value, setValue, { finish, discard }]`: `finish` for blur and Enter, `discard` to go back to
 * what is saved.
 */
export default function useDraft(saved, save, isValid) {
  const [draft, setDraft] = useState(null);
  // The value on its way to the backend, so that Enter followed by leaving the field saves once.
  const sent = useRef(null);

  // The backend has answered with another value, this field's own or one saved elsewhere.
  useEffect(() => {
    sent.current = null;
    setDraft(null);
  }, [saved]);

  const setValue = useCallback((value) => {
    sent.current = null;
    setDraft(value);
  }, []);

  const finish = async () => {
    if (draft === null || draft === sent.current || !isValid(draft)) return;
    if (draft === saved) {
      setDraft(null);
      return;
    }
    sent.current = draft;
    if (!(await save(draft)) && sent.current === draft) sent.current = null;
  };

  const latestFinish = useRef(finish);
  useEffect(() => {
    latestFinish.current = finish;
  });

  useEffect(() => {
    if (draft === null) return undefined;
    const timer = setTimeout(() => latestFinish.current(), DRAFT_SETTLE_MS);
    return () => clearTimeout(timer);
  }, [draft]);

  // Leaving the page takes the field away without a blur.
  useEffect(() => () => void latestFinish.current(), []);

  const discard = useCallback(() => setValue(null), [setValue]);

  return [draft ?? saved, setValue, { finish, discard }];
}
