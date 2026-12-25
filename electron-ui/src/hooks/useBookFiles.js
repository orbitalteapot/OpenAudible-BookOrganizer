import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { getBookFiles, isUnanswered } from '../api';

/**
 * Which of the library's books have been downloaded: `inSource[book.index]` is true when the book's
 * audio is in the source folder. `inSource` is null until that is known, so a page leaves out its
 * Downloaded filter rather than filtering by guesses. An answer about another reading of the export than
 * the one on screen, whose books may be in another order, is not used.
 *
 * Asked for apart from the books, because it looks through the source folder, which on a network
 * drive takes far longer than reading the export. Asked again whenever the export is read, the source
 * folder changes or a run finishes; `refresh` asks at any other time.
 *
 * `onForgotten` is called when the backend no longer knows the books on screen: it was restarted, and the export
 * has changed. Only reading the export again gives books it can answer about.
 */
export default function useBookFiles({ books, coverToken, sourcePath, runFinishedUtc, onForgotten }) {
  const [answer, setAnswer] = useState(null);
  const latest = useRef(0);
  // What an answer is about: this reading of the export, looked for in this folder.
  const subject = books.length > 0 && sourcePath ? JSON.stringify([coverToken, sourcePath]) : null;

  const refresh = useCallback(async () => {
    const id = ++latest.current;
    if (!subject) return;
    try {
      const files = await getBookFiles(coverToken);
      if (id === latest.current && files.coverToken === coverToken) setAnswer({ subject, inSource: files.inSource });
    } catch (err) {
      if (id === latest.current && err.status === 404 && !isUnanswered(err)) onForgotten();
      // Otherwise nothing is said: only a filter depends on it, and the page says elsewhere when the source folder is missing.
    }
  }, [subject, coverToken, onForgotten]);

  useEffect(() => {
    refresh();
  }, [refresh, runFinishedUtc]);

  const inSource = subject && answer?.subject === subject ? answer.inSource : null;
  return useMemo(() => ({ inSource, refresh }), [inSource, refresh]);
}
