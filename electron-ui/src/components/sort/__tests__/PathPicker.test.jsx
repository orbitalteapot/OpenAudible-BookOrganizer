import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, browseFolder } from '../../../api';
import { CSV_FIELD, PATH_FIELDS } from '../../../paths';
import usePathPicker from '../PathPicker';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

const [, SOURCE_FIELD, DESTINATION_FIELD] = PATH_FIELDS;
const FOLDERS = { '/': ['books', 'home'], '/books': ['new', 'old'], '/books/new': [], '/books/old': [], '/books/.hidden': [], '/home': [] };
const FILE = '/books/notes.txt';

/** A small file system, with an export, another file and a hidden folder in /books. */
function browse({ path, files }) {
  const at = path || '/home';
  if (at === FILE) return Promise.reject(new ApiError(`This is a file, not a folder: ${at}`, { status: 400 }));
  if (!(at in FOLDERS)) return Promise.reject(new ApiError(`${at} was not found.`, { status: 400, code: 'notFound' }));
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

function Harness({ field, currentPath, onAnswer, isElectron = false, sortsOnItsOwn }) {
  const { pick, dialog } = usePathPicker(isElectron);
  return (
    <>
      <button onClick={async () => onAnswer(await pick(field, currentPath, { sortsOnItsOwn }))}>Browse</button>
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

  it('takes the path of an export for that file, also when the list leaves it out', async () => {
    for (const path of ['/books/books.csv', '/books/hidden.json']) {
      vi.mocked(browseFolder).mockImplementation((request) =>
        request.path === path ? Promise.reject(new ApiError(`This is a file, not a folder: ${path}`, { status: 400 })) : browse(request)
      );
      const { dialog, onAnswer } = await openPicker({ field: CSV_FIELD, currentPath: '' });
      fireEvent.change(dialog.getByRole('textbox', { name: 'Folder' }), { target: { value: path } });
      fireEvent.click(dialog.getByRole('button', { name: 'Open' }));
      await waitFor(() => expect(folderShown(dialog)).toBe('/books'));
      expect(dialog.queryByRole('alert')).toBeNull();
      const file = dialog.getByRole('button', { name: path.slice(7) });
      expect(file.getAttribute('aria-pressed')).toBe('true');
      expect(document.activeElement).toBe(file);
      fireEvent.click(dialog.getByRole('button', { name: 'Use this file' }));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith(path));
      cleanup();
    }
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

  describe('for a destination that is not there yet', () => {
    const use = (dialog) => dialog.getByRole('button', { name: /^Use (this|new) folder$/ });
    const nameField = (dialog) => dialog.getByRole('textbox', { name: 'Name of the new folder' });
    const openTyped = (dialog, path) => {
      const input = dialog.getByRole('textbox', { name: 'Folder' });
      fireEvent.change(input, { target: { value: path } });
      fireEvent.submit(input.closest('form'));
    };

    it('names a new folder in the one that is open', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/books' });
      fireEvent.click(dialog.getByRole('button', { name: 'New folder' }));

      const input = nameField(dialog);
      expect(document.activeElement).toBe(input);
      expect(use(dialog).getAttribute('aria-disabled')).toBe('true');
      fireEvent.change(input, { target: { value: ' Sorted ' } });
      expect(dialog.getByRole('status').textContent).toBe('/books/Sorted is created when you start sorting.');

      // It goes along to another folder.
      fireEvent.click(dialog.getByRole('button', { name: 'old' }));
      await dialog.findByText('/books/old/Sorted is created when you start sorting.');
      fireEvent.click(use(dialog));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/old/Sorted'));
    });

    it('takes a typed path whose folder is there as the name of a new one', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/home' });
      const input = dialog.getByRole('textbox', { name: 'Folder' });
      fireEvent.change(input, { target: { value: '/books/Sorted/' } });
      fireEvent.submit(input.closest('form'));

      expect((await dialog.findByRole('textbox', { name: 'Name of the new folder' })).value).toBe('Sorted');
      expect(folderShown(dialog)).toBe('/books');
      expect(dialog.queryByRole('alert')).toBeNull();
      fireEvent.submit(nameField(dialog).closest('form'));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/Sorted'));
    });

    it('forgets the name of a saved folder that is gone once another folder is opened', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/books/Library' });
      expect(nameField(dialog).value).toBe('Library');

      fireEvent.click(dialog.getByRole('button', { name: 'old' }));
      await waitFor(() => expect(folderShown(dialog)).toBe('/books/old'));
      expect(dialog.queryByRole('textbox', { name: 'Name of the new folder' })).toBeNull();
      fireEvent.click(dialog.getByRole('button', { name: 'Use this folder' }));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/old'));
    });

    it('forgets the name of a typed path once the path of another folder is typed', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/home' });
      openTyped(dialog, '/books/fresh');
      expect((await dialog.findByRole('textbox', { name: 'Name of the new folder' })).value).toBe('fresh');

      openTyped(dialog, '/books/old');
      await waitFor(() => expect(folderShown(dialog)).toBe('/books/old'));
      fireEvent.click(dialog.getByRole('button', { name: 'Use this folder' }));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/old'));
    });

    it('takes no path of a file for a new folder', async () => {
      const { dialog } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/home' });
      openTyped(dialog, FILE);
      expect((await dialog.findByRole('alert')).textContent).toBe(`This is a file, not a folder: ${FILE}`);
      expect(dialog.queryByRole('textbox', { name: 'Name of the new folder' })).toBeNull();
    });

    it('asks whether a name is free before using it, as the list does not show everything', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/books' });
      fireEvent.click(dialog.getByRole('button', { name: 'New folder' }));

      for (const [name, why] of [
        ['notes.txt', /^This is a file/],
        ['.hidden', /^There is already a folder with this name/],
      ]) {
        fireEvent.change(nameField(dialog), { target: { value: name } });
        fireEvent.click(use(dialog));
        await waitFor(() => expect(dialog.getByRole('status').textContent).toMatch(why));
        expect(use(dialog).getAttribute('aria-disabled')).toBe('true');
      }

      fireEvent.change(nameField(dialog), { target: { value: 'Sorted' } });
      vi.mocked(browseFolder).mockRejectedValueOnce(new ApiError('No answer.', { code: 'unreachable' }));
      fireEvent.click(use(dialog));
      expect((await dialog.findByRole('alert')).textContent).toBe('No answer.');
      expect(onAnswer).not.toHaveBeenCalled();
      fireEvent.click(use(dialog));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/Sorted'));
    });

    it('wants a folder that is there while books are sorted automatically, and says so', async () => {
      const { dialog, onAnswer } = await openPicker({
        field: DESTINATION_FIELD,
        currentPath: '/books',
        sortsOnItsOwn: true,
      });
      expect(dialog.queryByRole('button', { name: 'New folder' })).toBeNull();
      expect(dialog.getByText(/^Automatic sorting is on/)).toBeTruthy();

      openTyped(dialog, '/books/Sorted');
      expect((await dialog.findByRole('alert')).textContent).toBe('/books/Sorted was not found.');
      openTyped(dialog, '/books/old');
      await waitFor(() => expect(folderShown(dialog)).toBe('/books/old'));
      fireEvent.click(use(dialog));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books/old'));
    });

    it('says when there is no folder for it to go in either', async () => {
      const { dialog } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/home' });
      const input = dialog.getByRole('textbox', { name: 'Folder' });
      for (const path of ['/nope/Sorted', 'Sorted']) {
        fireEvent.change(input, { target: { value: path } });
        fireEvent.submit(input.closest('form'));
        expect(await dialog.findByText(`${path} was not found.`)).toBeTruthy();
        expect(dialog.queryByRole('textbox', { name: 'Name of the new folder' })).toBeNull();
      }
    });

    it('refuses a name that is taken or is no name', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/books' });
      fireEvent.click(dialog.getByRole('button', { name: 'New folder' }));

      for (const [name, why] of [
        ['OLD', /^There is already a folder with this name/],
        ['a/b', /can't have \/ or \\ in it/],
        ['..', /can't be called that/],
      ]) {
        fireEvent.change(nameField(dialog), { target: { value: name } });
        expect(dialog.getByRole('status').textContent).toMatch(why);
        fireEvent.submit(nameField(dialog).closest('form'));
      }
      expect(onAnswer).not.toHaveBeenCalled();
    });

    it('writes the path the way Windows does, and knows what it allows in a name', async () => {
      vi.mocked(browseFolder).mockImplementation(({ path }) =>
        path === 'D:\\'
          ? Promise.resolve({ path, parent: null, roots: [path], truncated: false, entries: [] })
          : Promise.reject(new ApiError(`${path} was not found.`, { status: 400, code: 'notFound' }))
      );
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: 'D:\\' });
      fireEvent.click(dialog.getByRole('button', { name: 'New folder' }));

      fireEvent.change(nameField(dialog), { target: { value: 'Books: sorted' } });
      expect(dialog.getByRole('status').textContent).toMatch(/^A folder name can't have any of these/);
      fireEvent.change(nameField(dialog), { target: { value: 'Sorted' } });
      fireEvent.click(use(dialog));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('D:\\Sorted'));
    });

    it('backs out of the new folder with Escape, and only then out of the dialog', async () => {
      const { dialog, onAnswer } = await openPicker({ field: DESTINATION_FIELD, currentPath: '/books' });
      fireEvent.click(dialog.getByRole('button', { name: 'New folder' }));
      fireEvent.keyDown(nameField(dialog), { key: 'Escape' });

      expect(onAnswer).not.toHaveBeenCalled();
      expect(document.activeElement).toBe(dialog.getByRole('button', { name: 'New folder' }));
      fireEvent.click(use(dialog));
      await waitFor(() => expect(onAnswer).toHaveBeenCalledWith('/books'));
    });

    it('is offered for nothing else: the books and the export have to be there', async () => {
      const { dialog } = await openPicker({ field: SOURCE_FIELD, currentPath: '/books' });
      expect(dialog.queryByRole('button', { name: 'New folder' })).toBeNull();
    });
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
