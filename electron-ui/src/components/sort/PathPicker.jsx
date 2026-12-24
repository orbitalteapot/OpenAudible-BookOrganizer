import { useCallback, useEffect, useRef, useState } from 'react';
import { ChevronRight, CornerLeftUp, FileSpreadsheet, Folder } from 'lucide-react';
import { browseFolder } from '../../api';
import { choosePath } from '../../desktop';
import Button from '../ui/Button';
import Dialog from '../ui/Dialog';
import { TextInput } from '../ui/Field';
import IconButton from '../ui/IconButton';
import Select from '../ui/Select';
import { Banner } from '../ui/Surface';

/** The root a folder is in: the innermost one, since on Linux "/" holds "/mnt" and everything else too. */
function rootOf(path, roots) {
  const holds = (root) => path === root || path.startsWith(/[\\/]$/.test(root) ? root : `${root}/`);
  return roots.filter(holds).sort((a, b) => b.length - a.length)[0] ?? roots[0];
}

/** The folder a file is in, for "/books/export.csv" and "C:\Books\export.csv" alike. */
function folderOf(path) {
  const end = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'));
  if (end < 0) return '';
  const folder = path.slice(0, end);
  // The root keeps its separator: "" and "C:" are not folders.
  return folder === '' || folder.endsWith(':') ? path.slice(0, end + 1) : folder;
}

/** What one listing says when it is opened, for someone who cannot see it change. */
function describeListing({ path, entries }) {
  return `${path}, ${entries.length === 1 ? '1 item' : `${entries.length.toLocaleString()} items`}`;
}

/**
 * The folders of the computer the organizer runs on, to choose one of PATH_FIELDS from in a browser. A
 * browser's own picker shows the device it runs on, which is no help when that is a phone and the books
 * are on a server.
 *
 * Opens where `currentPath` is, or in the home folder when that is gone. `onChosen` gets the path.
 */
function ServerPathDialog({ pathField, currentPath, onChosen, onClose }) {
  const { noun, kind } = pathField;
  const choosesFile = kind === 'file';
  const [listing, setListing] = useState(null);
  const [typed, setTyped] = useState('');
  const [selected, setSelected] = useState(null);
  const [error, setError] = useState(null);
  const [loading, setLoading] = useState(true);
  // The entry Tab lands on; the arrows move it.
  const [stop, setStop] = useState(0);

  const latest = useRef(0);
  const listRef = useRef(null);
  // Set when moving to another folder takes away the entry that had focus: which entry gets it instead.
  const focusNext = useRef(null);

  const open = useCallback(
    async (path, { comingFrom = null, takeFocus = false, fallBack = false } = {}) => {
      const id = ++latest.current;
      setLoading(true);
      setError(null);
      try {
        const next = await browseFolder({ path, files: choosesFile ? 'export' : 'none' });
        if (id !== latest.current) return;
        const index = Math.max(0, next.entries.findIndex((entry) => entry.path === comingFrom));
        if (takeFocus) focusNext.current = index;
        setStop(index);
        setListing(next);
        setTyped(next.path);
        setSelected(null);
        setLoading(false);
      } catch (err) {
        if (id !== latest.current) return;
        // The saved path may be on a drive that is not there now. Start somewhere rather than nowhere.
        if (fallBack && path) {
          await open('');
          if (latest.current === id + 1) setError(err.message);
          return;
        }
        setError(err.message);
        setLoading(false);
      }
    },
    [choosesFile]
  );

  useEffect(() => {
    open(choosesFile && currentPath ? folderOf(currentPath) : (currentPath ?? ''), { fallBack: true });
    return () => {
      latest.current++;
    };
  }, [open, choosesFile, currentPath]);

  useEffect(() => {
    if (focusNext.current === null) return;
    const entry = listRef.current?.querySelectorAll('button')[focusNext.current];
    focusNext.current = null;
    (entry ?? listRef.current)?.focus();
  }, [listing]);

  const entries = listing?.entries ?? [];
  const unopened = Boolean(listing) && typed.trim() !== listing.path;
  const roots = listing?.roots ?? [];

  const handleListKeyDown = (event) => {
    const moves = { ArrowDown: stop + 1, ArrowUp: stop - 1, Home: 0, End: entries.length - 1 };
    if (!(event.key in moves) || entries.length === 0) return;
    event.preventDefault();
    const index = Math.min(entries.length - 1, Math.max(0, moves[event.key]));
    setStop(index);
    listRef.current.querySelectorAll('button')[index]?.focus();
  };

  const chosenPath = choosesFile ? selected : listing?.path;
  const blocked = unopened
    ? 'Open the folder you typed first.'
    : chosenPath || loading
      ? null
      : choosesFile
        ? 'Choose a file first.'
        : 'Open a folder first.';

  return (
    <Dialog
      open
      size="md"
      title={`Choose the ${noun}`}
      description="These are the folders of the computer the organizer runs on, not of this device."
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" loading={loading} disabledReason={blocked} onClick={() => onChosen(chosenPath)}>
            {choosesFile ? 'Use this file' : 'Use this folder'}
          </Button>
        </>
      }
    >
      {/* The space above keeps the scrolling body from cutting off the controls' focus outline. */}
      <div className="space-y-3 pt-1">
        <form
          className="flex flex-wrap gap-2"
          onSubmit={(event) => {
            event.preventDefault();
            open(typed.trim());
          }}
        >
          {roots.length > 1 && (
            <Select
              label="Drive"
              className="w-24 shrink-0"
              value={rootOf(listing.path, roots)}
              options={roots.map((root) => ({ value: root, label: root }))}
              onChange={(root) => open(root)}
            />
          )}
          <IconButton
            icon={CornerLeftUp}
            label="Up one folder"
            variant="secondary"
            disabledReason={listing?.parent ? undefined : 'This is the top folder.'}
            onClick={() => open(listing.parent, { comingFrom: listing.path })}
          />
          <TextInput
            aria-label="Folder"
            className="min-w-0 flex-1 basis-44"
            value={typed}
            spellCheck={false}
            autoCapitalize="none"
            autoComplete="off"
            onChange={(event) => setTyped(event.target.value)}
          />
          {unopened && <Button type="submit">Open</Button>}
        </form>

        {error && <Banner tone="critical">{error}</Banner>}

        <ul
          ref={listRef}
          tabIndex={-1}
          aria-label={listing ? `Contents of ${listing.path}` : 'Contents'}
          aria-busy={loading || undefined}
          onKeyDown={handleListKeyDown}
          className={[
            'h-72 overflow-y-auto rounded border border-line bg-canvas p-1 transition-opacity duration-150',
            loading && listing ? 'opacity-60' : '',
          ].join(' ')}
        >
          {entries.map((entry, index) => {
            const isFile = entry.kind === 'file';
            const isSelected = isFile && entry.path === selected;
            const Icon = isFile ? FileSpreadsheet : Folder;

            return (
              <li key={entry.path}>
                <button
                  type="button"
                  tabIndex={index === stop ? 0 : -1}
                  aria-pressed={isFile ? isSelected : undefined}
                  onFocus={() => setStop(index)}
                  onClick={() => (isFile ? setSelected(entry.path) : open(entry.path, { takeFocus: true }))}
                  onDoubleClick={isFile ? () => onChosen(entry.path) : undefined}
                  className={[
                    'flex min-h-control w-full items-center gap-3 rounded-sm px-3 py-1 text-left text-sm text-fg',
                    'transition-colors duration-150 focus-visible:outline-offset-[-2px]',
                    isSelected ? 'bg-accent/10 font-medium ring-1 ring-inset ring-accent' : 'hover:bg-raised',
                  ].join(' ')}
                >
                  <Icon size={16} aria-hidden="true" className={`shrink-0 ${isFile ? 'text-accent' : 'text-fg-subtle'}`} />
                  <span className="min-w-0 flex-1 break-words">{entry.name}</span>
                  {!isFile && <ChevronRight size={15} aria-hidden="true" className="shrink-0 text-fg-subtle" />}
                </button>
              </li>
            );
          })}
          {listing && entries.length === 0 && (
            <li className="px-3 py-10 text-center text-sm text-fg-subtle">
              {choosesFile ? 'No folders and no exports (.csv or .json) in here.' : 'No folders in here.'}
            </li>
          )}
        </ul>

        {listing?.truncated && (
          <p className="text-xs text-fg-subtle">
            Only the first {entries.length.toLocaleString()} are listed. To open another, type its path above.
          </p>
        )}
        <p aria-live="polite" className="sr-only">
          {listing && !loading && describeListing(listing)}
        </p>
      </div>
    </Dialog>
  );
}

/**
 * Asks for one of PATH_FIELDS in whatever way this app can: the system's own picker on the desktop, the
 * server's folders in a browser. `pick(pathField, currentPath)` resolves to the chosen path, or null when
 * the question is dismissed; render `dialog` somewhere in the page that asks.
 */
export default function usePathPicker(isElectron) {
  const [request, setRequest] = useState(null);

  const pick = useCallback(
    (pathField, currentPath) =>
      isElectron
        ? choosePath(pathField, currentPath)
        : new Promise((resolve) => setRequest({ pathField, currentPath, resolve })),
    [isElectron]
  );

  const answer = (path) => {
    setRequest(null);
    request.resolve(path);
  };

  const dialog = request && (
    <ServerPathDialog
      pathField={request.pathField}
      currentPath={request.currentPath}
      onChosen={answer}
      onClose={() => answer(null)}
    />
  );

  return { pick, dialog };
}
