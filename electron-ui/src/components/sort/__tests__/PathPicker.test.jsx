import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, browseFolder } from '../../../api';
import { CSV_FIELD, PATH_FIELDS } from '../../../paths';
import usePathPicker from '../PathPicker';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

const SOURCE_FIELD = PATH_FIELDS[1];
const FOLDERS = { '/': ['books', 'home'], '/books': ['new', 'old'], '/books/old': [], '/home': [] };

/** A small file system, with an export in /books. */
function browse({ path, files }) {
  const at = path || '/home';
  if (!(at in FOLDERS)) return Promise.reject(new ApiError(`${at} was not found.`, { status: 400 }));
  const child = (name) => (at === '/' ? `/${name}` : `${at}/${name}`);
  return Promise.resolve({
    path: at,
    parent: at === '/' ? null : at.replace(/\/[^/]+$/, '') || '/',
    roots: ['/'],
    truncated: false,
    entries: [
      ...FOLDERS[at].map((name) => ({ name, path: child(name), kind: 'folder' })),
      ...(files === 'export' && at === '/books' ? [{ name: 'books.csv', path: '/books/books.csv', kind: 'file' }] : []),
    ],
  });
}

function Harness({ field, currentPath, onAnswer, isElectron = false }) {
  const { pick, dialog } = usePathPicker(isElectron);
  return (
    <>
      <button onClick={async () => onAnswer(await pick(field, currentPath))}>Browse</button>
      {dialog}
    </>
  );
}

async function openPicker(props) {
  const onAnswer = vi.fn();
  render(<Harness onAnswer={onAnswer} {...props} />);
  screen.getByRole('button', { name: 'Browse' }).focus();
  fireEvent.click(screen.getByRole('button', { name: 'Browse' }));
  const dialog = within(await screen.findByRole('dialog'));
  await waitFor(() => expect(dialog.getByRole('list').getAttribute('aria-busy')).toBeNull());
  return { dialog, onAnswer };
}

const folderShown = (dialog) => dialog.getByRole('textbox', { name: 'Folder' }).value;

describe('the folder picker in a browser', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(browseFolder).mockImplementation(browse);
  });

  it('opens at the folder in use, goes into another and uses it', async () => {
    const { dialog, onAnswer } = await openPicker({ field: SOURCE_FIELD, currentPath: '/books' });
    expect(folderShown(dialog)).toBe('/books');
    // Files are only for choosing an export.
    expect(browseFolder).toHaveBeenLastCalledWith({ path: '/books', files: 'none' });

    fireEvent.click(dialog.getByRole('button', { name: 'old' }));
    await waitFor(() => expect(folderShown(dialog)).toBe('/books/old'));
    expect(dialog.getByText('No folders in here.')).toBeTruthy();
    // The entry that was pressed is gone, and focus with it unless it is put somewhere.
    expect(document.activeElement).toBe(dialog.getByRole('list'));

    fireEvent.click(dialog.getByRole('button', { name: 'Use this folder' }));
    await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/old'));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Browse' }));
  });

  it('names the innermost drive the folder is on, as "/" holds all the others', async () => {
    vi.mocked(browseFolder).mockImplementation(async (request) => ({ ...(await browse(request)), roots: ['/', '/book', '/books'] }));
    const { dialog } = await openPicker({ field: SOURCE_FIELD, currentPath: '/books/old' });
    expect(dialog.getByRole('combobox', { name: 'Drive' }).value).toBe('/books');
  });

  it('goes up to the folder above, and no further than the top', async () => {
    const { dialog } = await openPicker({ field: SOURCE_FIELD, currentPath: '/books/old' });

    fireEvent.click(dialog.getByRole('button', { name: 'Up one folder' }));
    await waitFor(() => expect(folderShown(dialog)).toBe('/books'));
    // Tab goes back to where one came from.
    expect(dialog.getByRole('button', { name: 'old' }).tabIndex).toBe(0);
    expect(dialog.getByRole('button', { name: 'new' }).tabIndex).toBe(-1);

    fireEvent.click(dialog.getByRole('button', { name: 'Up one folder' }));
    await waitFor(() => expect(folderShown(dialog)).toBe('/'));
    expect(dialog.getByRole('button', { name: 'Up one folder' }).getAttribute('aria-disabled')).toBe('true');
  });

  it('opens beside the export in use, and wants a file, not a folder', async () => {
    const { dialog, onAnswer } = await openPicker({ field: CSV_FIELD, currentPath: '/books/books.csv' });
    expect(folderShown(dialog)).toBe('/books');

    const use = dialog.getByRole('button', { name: 'Use this file' });
    expect(use.getAttribute('aria-disabled')).toBe('true');
    fireEvent.click(dialog.getByRole('button', { name: 'books.csv' }));
    expect(use.getAttribute('aria-disabled')).toBeNull();

    fireEvent.click(use);
    await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/books.csv'));
  });

  it('starts in the home folder when the one in use is gone, and says so', async () => {
    const { dialog } = await openPicker({ field: SOURCE_FIELD, currentPath: '/mnt/usb/books' });

    await waitFor(() => expect(folderShown(dialog)).toBe('/home'));
    expect(dialog.getByRole('alert').textContent).toBe('/mnt/usb/books was not found.');
  });

  it('opens a typed path, and keeps the list when there is no such folder', async () => {
    const { dialog } = await openPicker({ field: SOURCE_FIELD, currentPath: '/books' });
    const input = dialog.getByRole('textbox', { name: 'Folder' });

    fireEvent.change(input, { target: { value: '/nope' } });
    // Using it now would use /books, which is not what is written there.
    expect(dialog.getByRole('button', { name: 'Use this folder' }).getAttribute('aria-disabled')).toBe('true');
    fireEvent.submit(input.closest('form'));
    expect((await dialog.findByRole('alert')).textContent).toBe('/nope was not found.');
    expect(dialog.getByRole('button', { name: 'old' })).toBeTruthy();

    fireEvent.change(input, { target: { value: '/' } });
    fireEvent.submit(input.closest('form'));
    expect(await dialog.findByRole('button', { name: 'home' })).toBeTruthy();
    expect(dialog.queryByRole('alert')).toBeNull();
  });

  it('is one Tab stop, with the arrows moving through the list', async () => {
    const { dialog } = await openPicker({ field: CSV_FIELD, currentPath: '/books/books.csv' });
    const [first, second, file] = ['new', 'old', 'books.csv'].map((name) => dialog.getByRole('button', { name }));

    first.focus();
    fireEvent.keyDown(first, { key: 'ArrowDown' });
    expect(document.activeElement).toBe(second);
    fireEvent.keyDown(second, { key: 'End' });
    expect(document.activeElement).toBe(file);
    expect([first, second, file].map((button) => button.tabIndex)).toEqual([-1, -1, 0]);
  });

  it('answers with nothing when it is dismissed', async () => {
    const { onAnswer } = await openPicker({ field: SOURCE_FIELD, currentPath: null });

    fireEvent.keyDown(document.activeElement, { key: 'Escape' });
    await waitFor(() => expect(onAnswer).toHaveBeenCalledWith(null));
  });

  it('leaves the desktop app to its own picker', async () => {
    window.electronAPI = { openFolder: vi.fn().mockResolvedValue('/picked') };
    try {
      const onAnswer = vi.fn();
      render(<Harness field={SOURCE_FIELD} currentPath="/books" onAnswer={onAnswer} isElectron />);
      fireEvent.click(screen.getByRole('button', { name: 'Browse' }));

      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/picked'));
      expect(browseFolder).not.toHaveBeenCalled();
    } finally {
      delete window.electronAPI;
    }
  });
});
