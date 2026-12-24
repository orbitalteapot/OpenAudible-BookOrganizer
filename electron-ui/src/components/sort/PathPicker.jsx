import { useCallback, useEffect, useRef, useState } from 'react';
import { ChevronRight, CornerLeftUp, FileSpreadsheet, Folder, FolderPlus, X } from 'lucide-react';
import { browseFolder, isUnanswered } from '../../api';
import { choosePath } from '../../desktop';
import Button from '../ui/Button';
import Dialog from '../ui/Dialog';
import { Field, TextInput } from '../ui/Field';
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

/** Whether paths on that computer are written the way Windows writes them. */
const isWindowsPath = (path) => path.includes('\\');

/** "/books" and "sorted" as "/books/sorted". */
function pathInside(folder, name) {
  const separator = isWindowsPath(folder) ? '\\' : '/';
  return folder.endsWith(separator) ? `${folder}${name}` : `${folder}${separator}${name}`;
}

/** "/books/sorted/" as `{ folder: '/books', name: 'sorted' }`; null when there is no folder it would be in. */
function splitPath(path) {
  const trimmed = path.replace(/[\\/]+$/, '');
  const folder = folderOf(trimmed);
  return folder ? { folder, name: trimmed.slice(folder.length).replace(/^[\\/]/, '') } : null;
}

const hasFolder = ({ entries }, name) =>
  entries.some((entry) => entry.kind === 'folder' && entry.name.toLowerCase() === name.toLowerCase());

/** Why a new folder in `listing` cannot be called `name`, or null when it can. */
function newNameProblem(listing, name) {
  if (name === '') return 'Give the new folder a name.';
  if (hasFolder(listing, name)) return 'There is already a folder with this name. Open it from the list to use it.';
  if (/^\.+$/.test(name)) return "A folder can't be called that.";
  if (isWindowsPath(listing.path)) {
    return /[<>:"/\\|?*]/.test(name) ? 'A folder name can\'t have any of these in it: < > : " / \\ | ? *' : null;
  }
  return /[/\\]/.test(name) ? "A folder name can't have / or \\ in it." : null;
}

const listFolder = async (path, files) => ({ listing: await browseFolder({ path, files }) });

/** The folder at `path`, or, when it is not there, the one it would be in with the `name` it would have. */
async function listOrName(path) {
  try {
    return await listFolder(path, 'none');
  } catch (err) {
    // Something else is there, such as a file, or it could not be looked at.
    if (err.code !== 'notFound') throw err;
    const wanted = splitPath(path);
    const { listing } = wanted ? await listFolder(wanted.folder, 'none').catch(() => ({})) : {};
    if (!listing) throw err;
    return { listing, name: wanted.name };
  }
}

/**
 * The folder at `path`, or, when that is the path of an export, the folder it is in with the export as
 * `file`. Added to the entries when it is not among them: a folder can hold more than are listed.
 */
async function listOrFile(path) {
  try {
    return await listFolder(path, 'export');
  } catch (err) {
    const wanted = splitPath(path);
    if (err.code || isUnanswered(err) || !wanted || !/\.(csv|json)$/i.test(wanted.name)) throw err;
    const { listing } = await listFolder(wanted.folder, 'export').catch(() => ({}));
    if (!listing) throw err;
    const file = listing.entries.find((entry) => entry.kind === 'file' && entry.name === wanted.name);
    if (file) return { listing, file: file.path };
    const added = { name: wanted.name, path: pathInside(listing.path, wanted.name), kind: 'file' };
    return { listing: { ...listing, entries: [...listing.entries, added] }, file: added.path };
  }
}

/**
 * Why no folder can be made at `path`, or null when one can. The listing does not say: it has no files, no
 * hidden folders, and only so many of the others. Rejects when the organizer did not answer.
 */
async function newFolderProblem(path) {
  try {
    await browseFolder({ path, files: 'none' });
    return 'There is already a folder with this name. To use it, type its path above.';
  } catch (err) {
    if (isUnanswered(err)) throw err;
    return err.code === 'notFound' ? null : err.message;
  }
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
 *
 * The destination may also be a folder that is not there yet: one named here, or a typed path in a folder
 * that is. Nothing is made here; the first sort creates it. Not with automatic sorting on (`sortsOnItsOwn`):
 * nobody is there to say that a folder is new rather than on a drive that is missing.
 */
function ServerPathDialog({ pathField, currentPath, sortsOnItsOwn, onChosen, onClose }) {
  const { noun, kind } = pathField;
  const choosesFile = kind === 'file';
  const isDestination = pathField.field === 'destinationPath';
  const canBeNew = isDestination && !sortsOnItsOwn;
  const [listing, setListing] = useState(null);
  const [typed, setTyped] = useState('');
  const [selected, setSelected] = useState(null);
  const [error, setError] = useState(null);
  const [loading, setLoading] = useState(true);
  // The name of a folder to be made in the one that is open, and whether it was typed as one (`isTyped`)
  // rather than taken from a path; null when the open folder itself is meant.
  const [newFolder, setNewFolder] = useState(null);
  const newName = newFolder?.name ?? null;
  // The last path no new folder could be made at, as `{ path, why }`.
  const [taken, setTaken] = useState(null);
  // The entry Tab lands on; the arrows move it.
  const [stop, setStop] = useState(0);

  const latest = useRef(0);
  const listRef = useRef(null);
  const newNameRef = useRef(null);
  const newFolderButtonRef = useRef(null);
  // Set when moving to another folder takes away the entry that had focus: which entry gets it instead.
  const focusNext = useRef(null);

  const open = useCallback(
    async (path, { comingFrom = null, takeFocus = false, fallBack = false, orNew = false } = {}) => {
      const id = ++latest.current;
      setLoading(true);
      setError(null);
      try {
        const { listing: next, name, file = null } = await (choosesFile
          ? listOrFile(path)
          : orNew
            ? listOrName(path)
            : listFolder(path, 'none'));
        if (id !== latest.current) return;
        // A name typed as one goes along to another folder. One taken from a path was for that path only, and
        // a path says all there is to say.
        setNewFolder((current) => (name ? { name, isTyped: false } : !orNew && current?.isTyped ? current : null));
        const index = Math.max(0, next.entries.findIndex((entry) => entry.path === (file ?? comingFrom)));
        if (takeFocus || file) focusNext.current = index;
        setStop(index);
        setListing(next);
        setTyped(next.path);
        setSelected(file);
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
    open(choosesFile && currentPath ? folderOf(currentPath) : (currentPath ?? ''), {
      fallBack: true,
      orNew: canBeNew,
    });
    return () => {
      latest.current++;
    };
  }, [open, choosesFile, canBeNew, currentPath]);

  useEffect(() => {
    if (focusNext.current === null) return;
    const entry = listRef.current?.querySelectorAll('button')[focusNext.current];
    focusNext.current = null;
    (entry ?? listRef.current)?.focus();
  }, [listing]);

  const isNaming = newName !== null;
  useEffect(() => {
    if (isNaming) newNameRef.current?.focus();
  }, [isNaming]);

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

  const name = newName?.trim();
  const wantedPath = listing && newName !== null ? pathInside(listing.path, name) : null;
  const nameProblem = wantedPath && (newNameProblem(listing, name) ?? (taken?.path === wantedPath ? taken.why : null));
  const newPath = nameProblem ? null : wantedPath;
  const changeNewName = (value) => {
    setNewFolder({ name: value, isTyped: true });
    setError(null);
  };
  const closeNewFolder = () => {
    setNewFolder(null);
    setError(null);
    newFolderButtonRef.current?.focus();
  };

  const chosenPath = choosesFile ? selected : (newPath ?? listing?.path);
  const blocked = unopened
    ? 'Open the folder you typed first.'
    : nameProblem
      ? nameProblem
      : chosenPath || loading
      ? null
      : choosesFile
        ? 'Choose a file first.'
        : 'Open a folder first.';

  const choose = async () => {
    if (newPath) {
      const id = ++latest.current;
      setLoading(true);
      setError(null);
      try {
        const why = await newFolderProblem(newPath);
        if (id !== latest.current) return;
        setLoading(false);
        if (why) {
          setTaken({ path: newPath, why });
          return;
        }
      } catch (err) {
        if (id !== latest.current) return;
        setLoading(false);
        setError(err.message);
        return;
      }
    }
    onChosen(chosenPath);
  };

  return (
    <Dialog
      open
      size="md"
      title={`Choose the ${noun}`}
      description="These are the folders of the computer the organizer runs on, not of this device."
      onClose={onClose}
      footer={
        <>
          {canBeNew && (
            <Button
              ref={newFolderButtonRef}
              icon={FolderPlus}
              className="mr-auto"
              disabledReason={newName === null ? (listing ? null : 'Open a folder first.') : 'Name the new folder above.'}
              onClick={() => changeNewName('')}
            >
              New folder
            </Button>
          )}
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" loading={loading} disabledReason={blocked} onClick={choose}>
            {choosesFile ? 'Use this file' : newName === null ? 'Use this folder' : 'Use new folder'}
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
            open(typed.trim(), { orNew: canBeNew });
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

        {listing && newName !== null && (
          <form
            onSubmit={(event) => {
              event.preventDefault();
              if (!blocked && !loading) choose();
            }}
            // Escape backs out of the new folder first, and only then out of the dialog.
            onKeyDown={(event) => {
              if (event.key !== 'Escape') return;
              event.preventDefault();
              closeNewFolder();
            }}
          >
            <Field
              label="Name of the new folder"
              hint={
                <span role="status" className="block break-words">
                  {newPath
                    ? `${newPath} is created when you start sorting.`
                    : name === ''
                      ? `It goes in ${listing.path}.`
                      : nameProblem}
                </span>
              }
            >
              {(id, describedBy) => (
                <div className="flex gap-2">
                  <TextInput
                    ref={newNameRef}
                    id={id}
                    aria-describedby={describedBy}
                    className="min-w-0 flex-1"
                    value={newName}
                    spellCheck={false}
                    autoComplete="off"
                    onChange={(event) => changeNewName(event.target.value)}
                  />
                  <IconButton icon={X} label="No new folder" onClick={closeNewFolder} />
                </div>
              )}
            </Field>
          </form>
        )}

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
        {isDestination && sortsOnItsOwn && (
          <p className="text-xs text-fg-subtle">
            Automatic sorting is on, so this has to be a folder that is already there. To name a new one here, turn
            automatic sorting off first.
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
 * the question is dismissed; render `dialog` somewhere in the page that asks. Its third argument is what
 * else a browser's dialog has to know (see ServerPathDialog).
 */
export default function usePathPicker(isElectron) {
  const [request, setRequest] = useState(null);

  const pick = useCallback(
    (pathField, currentPath, { sortsOnItsOwn = false } = {}) =>
      isElectron
        ? choosePath(pathField, currentPath)
        : new Promise((resolve) => setRequest({ pathField, currentPath, sortsOnItsOwn, resolve })),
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
      sortsOnItsOwn={request.sortsOnItsOwn}
      onChosen={answer}
      onClose={() => answer(null)}
    />
  );

  return { pick, dialog };
}
