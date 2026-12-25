import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import {
  ApiError,
  browseFolder,
  cancelPreview,
  getPreview,
  getRunStatus,
  getSettings,
  startPreview,
  startSort,
  updateSettings,
} from '../../../api';
import {
  counts,
  finishedPreview,
  idlePreview,
  libraryResponse,
  runningStatus,
  settingsResponse,
} from '../../../test/fixtures';
import { renderApp } from '../../../test/renderApp';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

async function openSortPage(options) {
  const view = renderApp(options);
  fireEvent.click(await screen.findByRole('button', { name: 'Sort' }));
  await screen.findByRole('heading', { name: 'Sort', level: 1 });
  return view;
}

const previewCard = async () => within((await screen.findByRole('heading', { name: 'Preview' })).closest('section'));
const button = (name) => screen.getByRole('button', { name });
const runningPreview = () => ({ ...idlePreview(), state: 'running', startedUtc: new Date().toISOString(), totalBooks: 40, currentBook: 10, percentage: 25 });

const legion = { title: 'We Are Legion', author: 'Dennis E. Taylor', seriesName: 'Bobiverse', seriesSequence: '1' };

describe('previewing a sort', () => {
  beforeEach(() => vi.clearAllMocks());

  it.each(['running', 'finished'])('shows a %s one that does not say when it started', async (state) => {
    const preview = { ...(state === 'running' ? runningPreview() : finishedPreview()), startedUtc: undefined };
    await openSortPage({ preview });
    expect(await previewCard()).toBeTruthy();
  });

  it('asks for one, follows it, and says what a sort would do with each book', async () => {
    await openSortPage();
    expect(screen.queryByRole('heading', { name: 'Preview' })).toBeNull();

    vi.mocked(startPreview).mockResolvedValue(runningPreview());
    vi.mocked(getPreview).mockResolvedValueOnce(runningPreview()).mockResolvedValue(finishedPreview());
    fireEvent.click(button('Preview'));

    const card = await previewCard();
    expect(await card.findByText('10 of 40 books')).toBeTruthy();
    await card.findByRole('group', { name: 'Show' });

    expect(card.getByText(/Nothing has been copied or moved yet\.$/)).toBeTruthy();
    const [first, second] = card.getAllByRole('listitem');
    expect(first.textContent).toBe('NewWe Are Legion (We Are Bob)In Dennis E. Taylor/Bobiverse/Book 1410 MB');
    expect(second.textContent).toBe('MovedFor We Are ManyFrom Dennis E. Taylor/For We Are Manyto Dennis E. Taylor/Bobiverse/Book 2');
    // The bar that Start sorting is on says the same, and it is read out once.
    expect(screen.getByText('Preview: 1 new · 1 moved · 410 MB to copy')).toBeTruthy();
    expect(screen.getByText('Preview ready: 1 new · 1 moved · 410 MB to copy').getAttribute('aria-live')).toBe('polite');
  });

  it('counts a library of one book in the singular', async () => {
    await openSortPage({ preview: { ...runningPreview(), currentBook: 1, totalBooks: 1 } });
    expect(await (await previewCard()).findByText('1 of 1 book')).toBeTruthy();
  });

  it('starts with the books that change, and filters by what happens to them', async () => {
    const preview = finishedPreview();
    preview.items.push(
      { title: 'Emma', action: 'notFound', from: null, to: null, bytes: 0, message: 'No file for this book' },
      { title: 'Dune', action: 'upToDate', from: null, to: 'Frank Herbert/Dune/Book 1', bytes: 0, message: null }
    );
    await openSortPage({ preview: { ...preview, counts: counts({ new: 1, moved: 1, notFound: 1, upToDate: 1 }) } });
    const card = await previewCard();
    const titles = () => card.getAllByRole('listitem').map((row) => row.querySelector('.font-medium').textContent);

    expect(titles()).toEqual(['We Are Legion (We Are Bob)', 'For We Are Many']);
    fireEvent.click(card.getByRole('button', { name: /^Moved\s*1$/ }));
    expect(titles()).toEqual(['For We Are Many']);
    fireEvent.click(card.getByRole('button', { name: /^Not found\s*1$/ }));
    expect(titles()).toEqual(['Emma']);
    expect(card.getByText('No file for this book')).toBeTruthy();
    fireEvent.click(card.getByRole('button', { name: /^All books\s*4$/ }));
    expect(titles()).toHaveLength(4);
    expect(card.queryByRole('button', { name: /^Failed/ })).toBeNull();
  });

  it('puts only the rows on screen in the page, and says how many there are', async () => {
    const items = Array.from({ length: 5000 }, (_, i) => ({ title: `Book ${i}`, action: 'new', from: null, to: `A/${i}`, bytes: 1, message: null }));
    await openSortPage({ preview: finishedPreview({ items, counts: counts({ new: 5000 }) }) });

    const rows = (await previewCard()).getAllByRole('listitem');
    expect(rows.length).toBeLessThan(50);
    expect(rows[0].getAttribute('aria-setsize')).toBe('5000');
  });

  it('says why a book cannot be sorted instead of where it would have gone', async () => {
    const items = [{ title: 'Dune', action: 'failed', from: null, to: 'Frank Herbert/Dune', bytes: 0, message: 'Another file is in the way.' }];
    await openSortPage({ preview: finishedPreview({ items, counts: counts({ failed: 1 }) }) });

    const card = await previewCard();
    expect(card.getByText('Another file is in the way.')).toBeTruthy();
    expect(card.queryByText('Frank Herbert/Dune')).toBeNull();
  });

  it('offers a new preview when the one on screen is out of date', async () => {
    await openSortPage({ preview: finishedPreview({ isStale: true }) });
    const card = await previewCard();
    expect(screen.getByText('The preview is out of date.')).toBeTruthy();

    vi.mocked(startPreview).mockResolvedValue(runningPreview());
    fireEvent.click(card.getByRole('button', { name: 'Preview again' }));
    await waitFor(() => expect(startPreview).toHaveBeenCalledTimes(1));
  });

  it('shows every button that asked for one as busy while a change is being saved, and asks once', async () => {
    await openSortPage({ preview: finishedPreview({ isStale: true }) });
    vi.mocked(startPreview).mockResolvedValue(runningPreview());
    vi.mocked(updateSettings).mockResolvedValueOnce(settingsResponse({ folderLayout: 'authorTitle' }));
    fireEvent.click(screen.getByRole('radio', { name: /^Author and title/ }));
    await screen.findByRole('button', { name: 'See what moves' });

    let answer;
    vi.mocked(updateSettings).mockImplementationOnce(() => new Promise((resolve) => (answer = resolve)));
    fireEvent.click(screen.getByRole('radio', { name: 'Gentle' }));
    await waitFor(() => expect(answer).toBeTypeOf('function'));

    const names = ['Preview again', 'See what moves', 'Preview'];
    for (const name of [...names, ...names]) fireEvent.click(screen.getByRole('button', { name }));
    for (const name of names) expect(screen.getByRole('button', { name }).getAttribute('aria-busy')).toBe('true');
    // Also when Start sorting is pressed as well, and waits for the same change.
    vi.mocked(startSort).mockRejectedValue(new ApiError('The folder is not there.', { status: 400 }));
    for (const name of ['Start sorting', 'Preview']) fireEvent.click(screen.getByRole('button', { name }));
    expect(screen.getByRole('button', { name: 'Preview' }).getAttribute('aria-busy')).toBe('true');
    expect(startPreview).not.toHaveBeenCalled();

    await act(async () => answer(settingsResponse({ folderLayout: 'authorTitle', copySpeed: 'gentle' })));
    await waitFor(() => expect(startPreview).toHaveBeenCalled());
    await act(async () => {});
    expect(startPreview).toHaveBeenCalledTimes(1);
  });

  it('keeps each folder of a path apart, so that names written from right to left stay in their places', async () => {
    const [author, series] = ['نجيب محفوظ', 'ثلاثية القاهرة'];
    const [first] = finishedPreview().items;
    const items = [{ ...first, action: 'moved', from: `${author}/Old`, to: `${author}/${series}/Book 1` }];
    await openSortPage({ preview: finishedPreview({ items, counts: counts({ moved: 1 }) }) });

    const card = await previewCard();
    const folders = (element) => [...element.childNodes].filter(({ className }) => className !== 'sr-only').map((node) => [node.nodeName, node.textContent]);
    const [from, to] = card.getAllByText(author).map((name) => name.parentElement);
    expect(folders(from)).toEqual([['BDI', author], ['#text', '/'], ['BDI', 'Old']]);
    expect(folders(to)).toEqual([['BDI', author], ['#text', '/'], ['BDI', series], ['#text', '/'], ['BDI', 'Book 1']]);
    expect(to.title).toBe(`\u2068${author}\u2069/\u2068${series}\u2069/\u2068Book 1\u2069`);
  });

  it('goes once a sort has started, which made it history', async () => {
    const preview = finishedPreview({ startedUtc: '2026-12-24T10:00:00Z' });
    await openSortPage({
      preview,
      status: { ...runningStatus(), state: 'finished', startedUtc: '2026-12-24T10:05:00Z', finishedUtc: '2026-12-24T10:09:00Z' },
    });

    expect(await screen.findByRole('heading', { name: 'Progress' })).toBeTruthy();
    await waitFor(() => expect(getPreview).toHaveBeenCalled());
    expect(screen.queryByRole('heading', { name: 'Preview' })).toBeNull();
  });

  it('can be canceled, which takes it away and keeps focus on the page', async () => {
    await openSortPage({ preview: runningPreview() });
    const cancel = (await previewCard()).getByRole('button', { name: 'Cancel' });
    vi.mocked(cancelPreview).mockResolvedValue({});
    vi.mocked(getPreview).mockResolvedValue({ ...finishedPreview({ items: [] }), isCanceled: true });

    cancel.focus();
    fireEvent.click(cancel);

    await waitFor(() => expect(screen.queryByRole('heading', { name: 'Preview' })).toBeNull());
    expect(document.activeElement).toBe(button('Preview'));
  });

  it('shows a refused one under the path it was about', async () => {
    await openSortPage();
    vi.mocked(startPreview).mockRejectedValue(
      new ApiError('The source folder is inside the destination.', { status: 400, code: 'nested', field: 'sourcePath' })
    );
    fireEvent.click(button('Preview'));

    expect(await screen.findByText("Couldn't make the preview: The source folder is inside the destination.")).toBeTruthy();
    expect(screen.getByLabelText('Source folder').getAttribute('aria-invalid')).toBe('true');
  });

  it('follows the sort instead when one turns out to be running', async () => {
    await openSortPage();
    vi.mocked(startPreview).mockRejectedValue(new ApiError('A sort is running.', { status: 409, code: 'alreadyRunning' }));
    vi.mocked(getRunStatus).mockResolvedValue(runningStatus());
    fireEvent.click(button('Preview'));

    expect(await screen.findByRole('heading', { name: 'Progress' })).toBeTruthy();
    expect(screen.queryByText(/Couldn't make the preview/)).toBeNull();
  });
});

describe('the folder layout', () => {
  beforeEach(() => vi.clearAllMocks());

  const layouts = () => screen.getByRole('radiogroup', { name: 'Folder layout' });
  const choose = (name) => fireEvent.click(within(layouts()).getByRole('radio', { name }));
  const saves = () =>
    vi.mocked(updateSettings).mockImplementation(async (patch) => {
      const saved = settingsResponse(patch);
      vi.mocked(getSettings).mockResolvedValue(saved);
      return saved;
    });

  it('shows each layout with a series book from the library', async () => {
    await openSortPage({ library: libraryResponse([{ title: 'Emma', author: 'Jane Austen' }, legion]) });

    const example = (name) =>
      document.getElementById(within(layouts()).getByRole('radio', { name }).getAttribute('aria-describedby')).textContent;
    await waitFor(() =>
      expect(example('Book number')).toBe('For example Dennis E. Taylor / Bobiverse / Book 1 / We Are Legion.m4b')
    );
    expect(example('Number and title')).toBe('For example Dennis E. Taylor / Bobiverse / Book 1 - We Are Legion / We Are Legion.m4b');
    expect(example('Author and title')).toBe('For example Dennis E. Taylor / We Are Legion / We Are Legion.m4b');
  });

  it('names the book as each layout does when another has the same short title', async () => {
    const thrawn = {
      asin: '1', title: 'Star Wars: Thrawn', shortTitle: 'Star Wars', author: 'Timothy Zahn', seriesName: 'Thrawn', seriesSequence: '1',
    };
    await openSortPage({ library: libraryResponse([thrawn, { ...thrawn, asin: '2', title: 'Star Wars: Treason', seriesSequence: '3' }]) });

    const example = (name) =>
      document.getElementById(within(layouts()).getByRole('radio', { name }).getAttribute('aria-describedby')).textContent;
    await waitFor(() => expect(example('Book number')).toBe('For example Timothy Zahn / Thrawn / Book 1 / Star Wars.m4b'));
    expect(example('Number and title')).toBe('For example Timothy Zahn / Thrawn / Book 1 - Star Wars / Star Wars.m4b');
    expect(example('Series and title')).toBe('For example Timothy Zahn / Thrawn / Star Wars Thrawn / Star Wars Thrawn.m4b');
    expect(example('Author and title')).toBe('For example Timothy Zahn / Star Wars Thrawn / Star Wars Thrawn.m4b');
  });

  it('says that changing it moves the books already sorted, until it is changed back', async () => {
    await openSortPage();
    saves();
    expect(screen.queryByText(/will move into the new folders/)).toBeNull();

    choose('Author and title');
    expect(await screen.findByText(/They are moved, not copied\s+again/)).toBeTruthy();
    expect(updateSettings).toHaveBeenCalledWith({ folderLayout: 'authorTitle' });

    vi.mocked(startPreview).mockResolvedValue(runningPreview());
    fireEvent.click(button('See what moves'));
    await waitFor(() => expect(startPreview).toHaveBeenCalledTimes(1));

    await waitFor(() => expect(layouts().getAttribute('aria-disabled')).toBeNull());
    choose('Book number');
    await waitFor(() => expect(screen.queryByText(/will move into the new folders/)).toBeNull());
  });

  it('says nothing about moving when the change was refused, but why', async () => {
    await openSortPage();
    vi.mocked(updateSettings).mockRejectedValue(new ApiError('That layout is not known.', { status: 400, field: 'folderLayout' }));
    choose('Author and title');

    expect(await screen.findByText('That layout is not known.')).toBeTruthy();
    expect(screen.queryByText(/will move into the new folders/)).toBeNull();
    expect(within(layouts()).getByRole('radio', { name: 'Book number' }).getAttribute('aria-checked')).toBe('true');
  });

  it('is one Tab stop whose arrows choose', async () => {
    await openSortPage();
    saves();
    const first = within(layouts()).getByRole('radio', { name: 'Book number' });
    first.focus();
    fireEvent.keyDown(first, { key: 'ArrowLeft' });

    const last = within(layouts()).getByRole('radio', { name: 'Author and title' });
    expect(document.activeElement).toBe(last);
    await waitFor(() => expect(last.getAttribute('aria-checked')).toBe('true'));
    expect(within(layouts()).getAllByRole('radio').map((radio) => radio.tabIndex)).toEqual([-1, -1, -1, 0]);
  });
});

describe('the other options', () => {
  beforeEach(() => vi.clearAllMocks());

  it.each([
    ['Copy cover pictures', 'copyCovers'],
    ['Write details files', 'writeDetails'],
  ])('saves "%s"', async (name, field) => {
    await openSortPage();
    vi.mocked(updateSettings).mockResolvedValue(settingsResponse({ [field]: true }));

    const toggle = screen.getByRole('switch', { name });
    expect(toggle.getAttribute('aria-checked')).toBe('false');
    fireEvent.click(toggle);

    await waitFor(() => expect(toggle.getAttribute('aria-checked')).toBe('true'));
    expect(updateSettings).toHaveBeenCalledWith({ [field]: true });
  });
});

describe('choosing paths in a browser', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(browseFolder).mockResolvedValue({ path: '/new', parent: '/', entries: [], roots: ['/'], truncated: false });
  });

  it('browses the folders of the server when it allows that, and saves the choice', async () => {
    await openSortPage({ settings: settingsResponse({ canBrowse: true }) });
    vi.mocked(updateSettings).mockResolvedValue(settingsResponse({ canBrowse: true, sourcePath: '/new' }));

    fireEvent.click(button('Browse for the source folder'));
    const dialog = within(await screen.findByRole('dialog', { name: 'Choose the source folder' }));
    await dialog.findByText('No folders in here.');
    fireEvent.click(dialog.getByRole('button', { name: 'Use this folder' }));

    await waitFor(() => expect(screen.getByLabelText('Source folder').value).toBe('/new'));
    expect(updateSettings).toHaveBeenCalledWith({ sourcePath: '/new' });
  });

  it('asks for the paths by name where they can be chosen, not by their variables', async () => {
    await openSortPage({ settings: settingsResponse({ canBrowse: true, sourcePath: null, pathStatus: { csv: 'ok', source: 'notSet', destination: 'ok' } }) });

    expect(screen.getByText('Choose the source folder first.')).toBeTruthy();
    expect(screen.queryByText(/SOURCE_PATH/)).toBeNull();
    // Neither can go ahead without it.
    expect(button('Preview').getAttribute('aria-disabled')).toBe('true');
    expect(button('Start sorting').getAttribute('aria-disabled')).toBe('true');
  });

  it('has no Browse when the server sets the paths', async () => {
    await openSortPage({ settings: settingsResponse({ locks: { paths: true, schedule: false } }) });
    expect(screen.queryByRole('button', { name: /^Browse/ })).toBeNull();
  });
});
