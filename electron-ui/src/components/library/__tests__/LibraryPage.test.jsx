import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, browseFolder, getBookFiles, getRunStatus, getSettings, healthCheck, parseLibrary, updateSettings } from '../../../api';
import { IDLE_POLL_MS, LOST_CONTACT_MS } from '../../../hooks/useRunStatus';
import { BACK_POLL_MS } from '../../../hooks/useRetryWhenBack';
import { unreachableMessage } from '../../../mode';
import { filesResponse, idleStatus, libraryResponse, settingsResponse } from '../../../test/fixtures';
import { renderApp } from '../../../test/renderApp';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

const BOOKS = [
  {
    title: 'Leviathan Wakes',
    author: 'James S. A. Corey',
    narratedBy: 'Jefferson Mays',
    seriesName: 'The Expanse',
    seriesSequence: '1',
    duration: '20:56:00',
    aveRating: 4.7,
    ratingCount: 1931,
    releaseDate: '2011-06-15T00:00:00',
    publisher: 'Recorded Books',
    language: 'english',
    genre: 'Science Fiction',
    description: '<p>Humanity has <b>colonized</b> the planets.</p><img src=x onerror="window.hacked = true">',
    m4B: 'Leviathan Wakes.m4b',
  },
  { title: "Abaddon's Gate", author: 'James S. A. Corey', seriesName: 'The Expanse', seriesSequence: '3', duration: '19:42:00', language: 'english', genre: 'Science Fiction' },
  { title: 'Emma', author: 'Jane Austen', narratedBy: 'Rosamund Pike', duration: '15:41:00', language: 'german', genre: 'Classics' },
];
const FILES = filesResponse([true, false, true]);

const finishedStatus = () => ({ ...idleStatus(), state: 'finished', finishedUtc: new Date().toISOString() });

/** The books on the page, by name, in the order they are read. */
const shown = () => [...document.querySelectorAll('[data-item]')].map((item) => item.getAttribute('aria-label') ?? item.textContent);
/** The line under a series' heading. */
const factsOf = (series) => screen.getByRole('heading', { name: series }).nextElementSibling;
const chooseView = (name) => fireEvent.click(screen.getByRole('radio', { name }));

async function openLibrary(options = {}) {
  renderApp({ library: libraryResponse(BOOKS), files: FILES, ...options });
  await screen.findByRole('button', { name: /^Emma/ });
}

describe('Library page', () => {
  beforeEach(() => vi.clearAllMocks());
  afterEach(() => {
    window.localStorage.clear();
    delete window.electronAPI;
  });

  it('says what the library holds in one sentence', async () => {
    await openLibrary();
    expect(screen.getByText('3 audiobooks').parentElement.textContent).toBe(
      '3 audiobooks by 2 authors, with 1 series and 56 hours of listening'
    );
  });

  it('opens on the covers, each named by what a sighted reader sees on it', async () => {
    await openLibrary();
    await waitFor(() =>
      expect(shown()).toEqual([
        "Abaddon's Gate, James S. A. Corey, The Expanse 3, 19h 42m, not downloaded",
        'Emma, Jane Austen, 15h 41m',
        'Leviathan Wakes, James S. A. Corey, The Expanse 1, 20h 56m',
      ])
    );
  });

  it.each([
    ['gone', 'notFound', 'The source folder was not found'],
    ['closed to the organizer', 'notReadable', 'The organizer has no permission to open the source folder'],
    ['empty, as the place of a drive that is not mounted', 'empty', 'The source folder is empty'],
  ])('says that the source folder is %s, rather than that no book is downloaded', async (_, source, problem) => {
    const pathStatus = { csv: 'ok', source, destination: 'ok' };
    // What the organizer finds in a folder it cannot see.
    await openLibrary({ settings: settingsResponse({ pathStatus }), files: filesResponse([false, false, false]) });

    const notice = screen.getByText(`${problem}, so the app can't tell which books are downloaded.`);
    expect(shown().some((name) => name.includes('not downloaded'))).toBe(false);
    expect(screen.queryByRole('group', { name: 'Downloaded' })).toBeNull();
    expect(getBookFiles).not.toHaveBeenCalled();

    // It has been put right, and the window looked at.
    vi.mocked(getBookFiles).mockResolvedValue(FILES);
    vi.mocked(getSettings).mockResolvedValue(settingsResponse());
    fireEvent.focus(window);
    expect(await screen.findByRole('group', { name: 'Downloaded' })).toBeTruthy();
    expect(notice.isConnected).toBe(false);
  });

  it('says once, not twice, that the organizer cannot be reached', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openLibrary();
      const unreachable = () => new ApiError(unreachableMessage(), { code: 'unreachable' });
      [parseLibrary, getSettings, getRunStatus].forEach((request) => vi.mocked(request).mockRejectedValue(unreachable()));

      fireEvent.click(screen.getByRole('button', { name: 'Reload' }));
      expect(await screen.findByText(unreachableMessage())).toBeTruthy();
      await act(() => vi.advanceTimersByTimeAsync(LOST_CONTACT_MS.idle + IDLE_POLL_MS * 2));
      expect(screen.getAllByText(unreachableMessage())).toHaveLength(1);
      expect(shown()).toHaveLength(3);
    } finally {
      vi.useRealTimers();
    }
  });

  it('says once, and at once, that the organizer wants its password', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openLibrary();
      const message = 'This organizer needs a password. Reload the page to sign in.';
      [parseLibrary, getSettings, getRunStatus].forEach((request) =>
        vi.mocked(request).mockRejectedValue(new ApiError(message, { status: 401, code: 'signInNeeded' }))
      );

      fireEvent.click(screen.getByRole('button', { name: 'Reload' }));
      for (const wait of [IDLE_POLL_MS, LOST_CONTACT_MS.idle]) {
        await act(() => vi.advanceTimersByTimeAsync(wait));
        expect(screen.getAllByText(new RegExp(message))).toHaveLength(1);
        expect(screen.queryByText(unreachableMessage())).toBeNull();
      }
    } finally {
      vi.useRealTimers();
    }
  });

  it('does not say again that a new export got no answer once the organizer is back', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openLibrary({ settings: settingsResponse({ canBrowse: true }) });
      const folder = { path: '/books', parent: '/', roots: ['/'], truncated: false };
      const entries = [{ name: 'new.csv', path: '/books/new.csv', kind: 'file' }];
      vi.mocked(browseFolder).mockResolvedValue({ ...folder, entries });
      fireEvent.click(screen.getByRole('button', { name: 'Choose export…' }));
      fireEvent.click(await screen.findByRole('button', { name: 'new.csv' }));

      const unreachable = () => new ApiError(unreachableMessage(), { code: 'unreachable' });
      [updateSettings, getSettings, getRunStatus].forEach((request) => vi.mocked(request).mockRejectedValue(unreachable()));
      vi.mocked(healthCheck).mockResolvedValue(false);
      fireEvent.click(screen.getByRole('button', { name: 'Use this file' }));
      expect(await screen.findByText(/^Couldn't use this export/)).toBeTruthy();
      await act(() => vi.advanceTimersByTimeAsync(LOST_CONTACT_MS.idle + IDLE_POLL_MS * 2));
      expect(screen.queryByText(/^Couldn't use this export/)).toBeNull();

      vi.mocked(getRunStatus).mockResolvedValue(idleStatus());
      vi.mocked(getSettings).mockResolvedValue(settingsResponse({ canBrowse: true }));
      vi.mocked(healthCheck).mockResolvedValue(true);
      await act(() => vi.advanceTimersByTimeAsync(IDLE_POLL_MS));
      for (let waited = 0; waited < 4 * BACK_POLL_MS; waited += 500) {
        expect(screen.queryByText(new RegExp(unreachableMessage()))).toBeNull();
        await act(() => vi.advanceTimersByTimeAsync(500));
      }
    } finally {
      vi.useRealTimers();
    }
  });

  it('remembers the view', async () => {
    await openLibrary();
    chooseView('List');
    expect(screen.getByRole('table', { name: 'Audiobooks' }).getAttribute('aria-rowcount')).toBe('4');

    fireEvent.click(screen.getByRole('button', { name: 'Sort' }));
    fireEvent.click(screen.getByRole('button', { name: 'Library' }));
    expect(screen.getByRole('table', { name: 'Audiobooks' })).toBeTruthy();
  });

  it('shows a series as a shelf, with a gap where a book is missing', async () => {
    await openLibrary();
    chooseView('Series');

    const shelf = screen.getByRole('list', { name: 'The Expanse' });
    expect(within(shelf).getAllByRole('listitem').map((item) => item.querySelector('button')?.title ?? item.textContent)).toEqual([
      'Leviathan Wakes',
      '2 not in your library',
      "Abaddon's Gate",
    ]);
    expect(factsOf('The Expanse').textContent).toBe('James S. A. Corey · 2 books · 1 gap · 41 hours');
    expect(within(screen.getByRole('list', { name: 'Not in a series' })).getByTitle('Emma')).toBeTruthy();
  });

  it('keeps a name written from right to left apart from the words and numbers after it', async () => {
    const by = (author, seriesName, seriesSequence) => ({ title: `${seriesName} ${seriesSequence}`, author, seriesName, seriesSequence });
    const books = [
      by('نجيب محفوظ', 'Cairo', '1'),
      ...[by('نجيب محفوظ', 'Pair', '1'), by('طه حسين', 'Pair', '2')],
      ...[by('נחום גוטמן', 'Trio', '1'), by('Jane Austen', 'Trio', '2'), by('Andy Weir', 'Trio', '3')],
    ];
    await openLibrary({ library: libraryResponse([...books, { title: 'Emma' }]), files: filesResponse() });
    chooseView('Series');

    const names = (name) => [...factsOf(name).querySelectorAll('bdi')].map((each) => each.textContent);
    expect([names('Cairo'), factsOf('Cairo').textContent]).toEqual([['نجيب محفوظ'], 'نجيب محفوظ · 1 book']);
    expect([names('Pair'), factsOf('Pair').textContent]).toEqual([['نجيب محفوظ', 'طه حسين'], 'نجيب محفوظ and طه حسين · 2 books']);
    expect([names('Trio'), factsOf('Trio').textContent]).toEqual([['נחום גוטמן'], 'נחום גוטמן and 2 others · 3 books']);
    expect(factsOf('Not in a series').textContent).toBe('1 book');
  });

  describe('finding a book', () => {
    it('sorts from the menu and from the column headers, and says so', async () => {
      await openLibrary();
      fireEvent.change(screen.getByRole('combobox', { name: 'Sort by' }), { target: { value: 'aveRating' } });
      // The best rated first, since that is what sorting by rating is for.
      expect(screen.getByText('3 books, sorted by rating, descending')).toBeTruthy();

      chooseView('List');
      fireEvent.click(screen.getByRole('button', { name: 'Duration, sort ascending' }));
      expect(shown()[0]).toMatch(/^Emma/);
      expect(screen.getByRole('columnheader', { name: 'Duration' }).getAttribute('aria-sort')).toBe('ascending');
      fireEvent.click(screen.getByRole('button', { name: /^Ascending order/ }));
      expect(shown()[0]).toMatch(/^Leviathan Wakes/);
    });

    it('filters by what is downloaded, by author and by language, and clears it all at once', async () => {
      await openLibrary();
      fireEvent.click(await screen.findByRole('button', { name: /^Not downloaded/ }));
      expect(shown()).toHaveLength(1);
      expect(screen.getByText('1 of 3 books')).toBeTruthy();
      expect(screen.getByText('1 of 3 books shown, sorted by title, ascending')).toBeTruthy();

      fireEvent.change(screen.getByRole('combobox', { name: 'Author' }), { target: { value: 'Jane Austen' } });
      expect(screen.getByRole('heading', { name: 'No books match' })).toBeTruthy();

      fireEvent.click(screen.getByRole('button', { name: 'Clear search and filters' }));
      expect(shown()).toHaveLength(3);
      expect(document.activeElement).toBe(screen.getByRole('searchbox', { name: 'Search books' }));
    });

    it('reads the export again once the organizer no longer knows the books on the page', async () => {
      await openLibrary({ files: filesResponse([false, false, true]) });
      fireEvent.click(await screen.findByRole('button', { name: /^Not downloaded/ }));
      expect(shown()).toHaveLength(2);

      // Restarted since, with a new export whose books are in another order.
      vi.mocked(parseLibrary).mockResolvedValue(libraryResponse([...BOOKS].reverse(), { coverToken: 'token-2' }));
      vi.mocked(getBookFiles).mockImplementation(async (token) => {
        if (token === 'token-2') return filesResponse([true, true, false], { coverToken: token });
        throw new ApiError('The library export has changed since this list of books was read.', { status: 404 });
      });
      vi.mocked(getRunStatus).mockResolvedValue(finishedStatus());

      await waitFor(() => expect(shown()).toEqual([expect.stringMatching(/^Leviathan Wakes/)]));
      expect(parseLibrary).toHaveBeenCalledTimes(2);
    });

    it('offers only what there is a choice of, and no Downloaded filter until the files are known', async () => {
      await openLibrary({
        library: libraryResponse(BOOKS.map((book) => ({ ...book, language: 'english', genre: null }))),
        files: new Promise(() => {}),
      });
      expect(screen.getByRole('combobox', { name: 'Author' })).toBeTruthy();
      expect(screen.queryByRole('combobox', { name: 'Language' })).toBeNull();
      expect(screen.queryByRole('combobox', { name: 'Genre' })).toBeNull();
      expect(screen.queryByRole('group', { name: 'Downloaded' })).toBeNull();
    });

    it('searches, says how many match, and explains when none do', async () => {
      await openLibrary();
      const search = screen.getByRole('searchbox', { name: 'Search books' });

      fireEvent.change(search, { target: { value: 'pike' } });
      expect(await screen.findByText('1 of 3 books match pike, sorted by title, ascending')).toBeTruthy();
      expect(shown()).toHaveLength(1);

      fireEvent.change(search, { target: { value: 'zzz' } });
      expect(await screen.findByText('No title, author, series or narrator has “zzz” in it.')).toBeTruthy();
    });

    it('goes to the search field with "/", unless a book is open over it', async () => {
      await openLibrary();
      const search = screen.getByRole('searchbox', { name: 'Search books' });

      fireEvent.click(screen.getByRole('button', { name: /^Emma/ }));
      fireEvent.keyDown(document.body, { key: '/' });
      expect(document.activeElement).toBe(screen.getByRole('dialog'));
      fireEvent.keyDown(document.body, { key: 'Escape' });

      fireEvent.keyDown(document.body, { key: '/' });
      expect(document.activeElement).toBe(search);
    });
  });

  it('is one Tab stop, and the arrows go through the books', async () => {
    await openLibrary();
    chooseView('List');
    const items = [...document.querySelectorAll('[data-item]')];
    expect(items.map((item) => item.tabIndex)).toEqual([0, -1, -1]);

    act(() => items[0].focus());
    fireEvent.keyDown(items[0], { key: 'ArrowDown' });
    expect(document.activeElement).toBe(items[1]);
    fireEvent.keyDown(items[1], { key: 'End' });
    expect(document.activeElement).toBe(items[2]);
    expect(items.map((item) => item.tabIndex)).toEqual([-1, -1, 0]);
  });

  describe('the details of a book', () => {
    it('shows everything the export says, the description as text only, and where a sort puts it', async () => {
      await openLibrary({ settings: settingsResponse({ folderLayout: 'bookNumberTitle' }) });
      fireEvent.click(screen.getByRole('button', { name: /^Leviathan Wakes/ }));

      const details = within(screen.getByRole('dialog', { name: 'Details of Leviathan Wakes' }));
      expect(details.getByRole('heading', { name: 'Leviathan Wakes' })).toBeTruthy();
      expect(details.getByText('Jefferson Mays')).toBeTruthy();
      expect(details.getByText('4.7 of 5 from 1,931 ratings')).toBeTruthy();
      expect(details.getByText('English')).toBeTruthy();
      expect(details.getByText('Book 1').parentElement.textContent).toBe('Book 1 in The Expanse, one of 2 you have');

      expect(details.getByText('Humanity has colonized the planets.')).toBeTruthy();
      expect(document.querySelector('[role="dialog"] img[src="x"]')).toBeNull();
      expect(window.hacked).toBeUndefined();

      expect(details.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
        '/books/sorted',
        'James S. A. Corey',
        'The Expanse',
        'Book 1 - Leviathan Wakes',
        'Leviathan Wakes.m4b',
      ]);
    });

    it('never takes a column that only says "Yes" for the name of the file', async () => {
      renderApp({ library: libraryResponse([{ title: 'Emma', author: 'Jane Austen', m4B: 'Yes', filename: 'B00EMMA' }]) });
      fireEvent.click(await screen.findByRole('button', { name: /^Emma/ }));

      const details = within(screen.getByRole('dialog', { name: 'Details of Emma' }));
      expect(details.getByText('B00EMMA')).toBeTruthy();
      expect(details.queryByText('Yes')).toBeNull();
    });

    it('goes through the books in the order on the page, and gives focus back to the last one', async () => {
      await openLibrary();
      fireEvent.click(screen.getByRole('button', { name: /^Abaddon's Gate/ }));
      expect(screen.getByRole('button', { name: 'Previous book' }).getAttribute('aria-disabled')).toBe('true');

      fireEvent.click(screen.getByRole('button', { name: 'Next book' }));
      expect(screen.getByRole('dialog', { name: 'Details of Emma' })).toBeTruthy();
      fireEvent.keyDown(document.body, { key: 'ArrowRight' });
      expect(screen.getByRole('dialog', { name: 'Details of Leviathan Wakes' })).toBeTruthy();
      expect(screen.getByText('Leviathan Wakes, 3 of 3')).toBeTruthy();

      fireEvent.click(screen.getByRole('button', { name: 'Close' }));
      expect(screen.queryByRole('dialog')).toBeNull();
      await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: /^Leviathan Wakes/ })));
    });

    it('stays with its book, and its place, when a sort takes the book out of the list', async () => {
      await openLibrary({ files: filesResponse([false, false, true]) });
      fireEvent.click(await screen.findByRole('button', { name: /^Not downloaded/ }));
      fireEvent.click(screen.getByRole('button', { name: /^Abaddon's Gate/ }));
      const details = () => within(screen.getByRole('dialog'));
      expect(details().getByText("Abaddon's Gate, 1 of 2")).toBeTruthy();
      expect(details().getByText(/^Not downloaded/)).toBeTruthy();

      vi.mocked(getBookFiles).mockResolvedValue(filesResponse([false, true, true]));
      vi.mocked(getRunStatus).mockResolvedValue(finishedStatus());
      await waitFor(() => expect(details().queryByText(/^Not downloaded/)).toBeNull());
      expect(shown()).toHaveLength(1);
      expect(details().getByText("Abaddon's Gate, 1 of 2")).toBeTruthy();

      fireEvent.click(screen.getByRole('button', { name: 'Next book' }));
      expect(details().getByText('Leviathan Wakes, 2 of 2')).toBeTruthy();
      fireEvent.click(screen.getByRole('button', { name: 'Close' }));
      await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: /^Leviathan Wakes/ })));

      // Closed on a book that is no longer there to go back to.
      fireEvent.click(document.activeElement);
      vi.mocked(getBookFiles).mockResolvedValue(filesResponse([true, true, true]));
      vi.mocked(getRunStatus).mockResolvedValue(finishedStatus());
      expect(await screen.findByRole('heading', { name: 'No books match', hidden: true })).toBeTruthy();
      fireEvent.click(screen.getByRole('button', { name: 'Close' }));
      await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('searchbox', { name: 'Search books' })));
    }, 20_000);

    it('closes when the export is read again, as other books may be in their places', async () => {
      await openLibrary();
      fireEvent.click(screen.getByRole('button', { name: /^Emma/ }));
      expect(screen.getByRole('dialog', { name: 'Details of Emma' })).toBeTruthy();

      vi.mocked(parseLibrary).mockResolvedValue(libraryResponse([...BOOKS].reverse(), { coverToken: 'token-2' }));
      fireEvent.click(screen.getByRole('button', { name: 'Reload', hidden: true }));
      await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    });

    it('lets the keyboard into the part that scrolls', async () => {
      await openLibrary();
      fireEvent.click(screen.getByRole('button', { name: /^Emma/ }));

      const content = screen.getByRole('region', { name: 'Book details' });
      expect(content.contains(screen.getByRole('heading', { name: 'Emma' }))).toBe(true);
      expect(content.tabIndex).toBe(0);
      // Tab goes round the drawer, and this is the last stop on the way.
      content.focus();
      fireEvent.keyDown(content, { key: 'Tab' });
      expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Previous book' }));
      fireEvent.keyDown(document.activeElement, { key: 'Tab', shiftKey: true });
      expect(document.activeElement).toBe(content);
    });

    it('goes shelf by shelf from the series view', async () => {
      await openLibrary();
      chooseView('Series');
      fireEvent.click(screen.getByTitle('Leviathan Wakes'));
      fireEvent.click(screen.getByRole('button', { name: 'Next book' }));
      expect(screen.getByRole('dialog', { name: "Details of Abaddon's Gate" })).toBeTruthy();
    });
  });

  describe('before there is an export', () => {
    const settings = settingsResponse({ csvPath: null, pathStatus: { csv: 'notSet', source: 'ok', destination: 'ok' } });

    it('says what the app is for and the three things to do', async () => {
      renderApp({ settings });

      expect(await screen.findByRole('heading', { name: 'Put your audiobooks in order' })).toBeTruthy();
      expect(screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent)).toEqual([
        'Export your book list from OpenAudible',
        'Open the export here',
        'Choose your folders and sort',
      ]);

      fireEvent.click(screen.getByRole('button', { name: 'Go to Sort' }));
      expect(screen.getByRole('heading', { name: 'Sort', level: 1 })).toBeTruthy();
    });

    it("lets a browser choose the export from the server's folders when the server allows it", async () => {
      vi.mocked(browseFolder).mockResolvedValue({
        path: '/home/me',
        parent: '/home',
        roots: ['/'],
        truncated: false,
        entries: [{ name: 'books.csv', path: '/home/me/books.csv', kind: 'file' }],
      });
      vi.mocked(updateSettings).mockResolvedValue(settingsResponse({ csvPath: '/home/me/books.csv' }));
      renderApp({ settings: { ...settings, canBrowse: true }, library: libraryResponse(BOOKS) });

      const choose = await screen.findByRole('button', { name: 'Choose export…' });
      choose.focus();
      fireEvent.click(choose);
      fireEvent.click(await screen.findByRole('button', { name: 'books.csv' }));
      fireEvent.click(screen.getByRole('button', { name: 'Use this file' }));

      expect(await screen.findByRole('button', { name: /^Emma/ })).toBeTruthy();
      expect(vi.mocked(updateSettings).mock.calls[0][0]).toEqual({ csvPath: '/home/me/books.csv' });
      // The button the dialog gave focus back to is gone; the search field is where the list starts.
      await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('searchbox', { name: 'Search books' })));
    });
  });
});
