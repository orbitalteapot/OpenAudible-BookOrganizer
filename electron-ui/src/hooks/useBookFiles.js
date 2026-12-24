import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { getBookFiles } from '../api';

/**
 * Which of the library's books have been downloaded: `inSource[book.index]` is true when the book's
 * audio is in the source folder. `inSource` is null until that is known, and while the backend's
 * answer is about another reading of the export than the one on screen, so a page leaves out its
 * Downloaded filter rather than filtering by guesses.
 *
 * Asked for apart from the books, because it looks through the source folder, which on a network
 * drive takes far longer than reading the export. Asked again whenever the export is read, the source
 * folder changes or a run finishes; `refresh` asks at any other time.
 */
export default function useBookFiles({ books, coverToken, sourcePath, runFinishedUtc }) {
  const [answer, setAnswer] = useState(null);
  const latest = useRef(0);
  const count = books.length;
  // What an answer is about: this reading of the export, looked for in this folder.
  const subject = count > 0 && sourcePath ? JSON.stringify([coverToken, sourcePath, count]) : null;

  const refresh = useCallback(async () => {
    const id = ++latest.current;
    if (!subject) return;
    try {
      const files = await getBookFiles();
      if (id === latest.current && files.count === count) setAnswer({ subject, inSource: files.inSource });
    } catch {
      // Only a filter depends on it, and the page says elsewhere when the source folder is missing.
    }
  }, [subject, count]);

  useEffect(() => {
    refresh();
  }, [refresh, runFinishedUtc]);

  const inSource = subject && answer?.subject === subject ? answer.inSource : null;
  return useMemo(() => ({ inSource, refresh }), [inSource, refresh]);
}
