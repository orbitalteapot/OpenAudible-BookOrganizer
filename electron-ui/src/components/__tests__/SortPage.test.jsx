import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import {
  ApiError,
  browseFolder,
  cancelSort,
  getPreview,
  getRunStatus,
  getSettings,
  healthCheck,
  startPreview,
  startSort,
  updateSettings,
} from '../../api';
import { IDLE_POLL_MS, LOST_CONTACT_MS, RUNNING_POLL_MS } from '../../hooks/useRunStatus';
import { BACK_POLL_MS } from '../../hooks/useRetryWhenBack';
import { unreachableMessage } from '../../mode';
import { finishedPreview, idleStatus, runningStatus, scheduleSetting, settingsResponse } from '../../test/fixtures';
import { renderApp } from '../../test/renderApp';

vi.mock('../../api', async (original) => (await import('../../test/mockApi')).mockApi(original));

async function openSortPage(options) {
  renderApp(options);
  fireEvent.click(await screen.findByRole('button', { name: 'Sort' }));
  return screen.findByRole('heading', { name: 'Sort', level: 1 });
}

/** The status line under a path's field: the last of the descriptions it points at. */
const statusLine = (input) => document.getElementById(input.getAttribute('aria-describedby').split(' ').pop());

const progressCard = () => screen.getByRole('heading', { name: 'Progress' }).closest('section');
/** The card once there is a sort for it to show. */
const progressCardShown = async (options) =>
  (await screen.findByRole('heading', { name: 'Progress' }, options)).closest('section');

const withDestination = (destination, overrides) =>
  settingsResponse({ pathStatus: { csv: 'ok', source: 'ok', destination }, ...overrides });
const destinationMissing = () =>
  new ApiError('The destination folder does not exist. Is the drive connected?', {
    status: 400,
    code: 'destinationMissing',
    field: 'destinationPath',
  });

describe('SortPage', () => {
  beforeEach(() => vi.clearAllMocks());

  it('shows an automatic sort it did not start, with Cancel, and holds Start back', async () => {
    await openSortPage({ status: runningStatus({ trigger: 'scheduled' }) });

    const card = progressCard();
    expect(await within(card).findByText(/Automatic sort running · started/)).toBeTruthy();
    expect(within(card).getByText('42 of 100 books')).toBeTruthy();
    expect(within(card).getByText('We Are Legion (We Are Bob) — Dennis E. Taylor')).toBeTruthy();

    const start = screen.getByRole('button', { name: 'Start sorting' });
    expect(start.getAttribute('aria-disabled')).toBe('true');
    expect(screen.getByText('A sort is already running.')).toBeTruthy();

    // The status pill says so on every page, and takes you here.
    expect(screen.getByRole('button', { name: /Automatic sort running · 42%/ })).toBeTruthy();

    vi.mocked(cancelSort).mockResolvedValueOnce({});
    fireEvent.click(within(card).getByRole('button', { name: 'Cancel' }));
    await waitFor(() => expect(cancelSort).toHaveBeenCalledTimes(1));
  });

  it('is there before the organizer has said whether a sort is running', async () => {
    await openSortPage({ status: new Promise(() => {}) });

    expect(screen.getByRole('heading', { name: 'Folders' })).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Progress' })).toBeNull();
  });

  it('stays when the organizer goes away in the middle of a sort', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openSortPage({ status: runningStatus() });
      await progressCardShown();
      vi.mocked(getRunStatus).mockRejectedValue(new ApiError(unreachableMessage(), { code: 'unreachable' }));
      await act(() => vi.advanceTimersByTimeAsync(LOST_CONTACT_MS.running + RUNNING_POLL_MS * 2));

      expect(screen.getByText(unreachableMessage())).toBeTruthy();
      expect(screen.getByRole('heading', { name: 'Folders' })).toBeTruthy();
      expect(screen.queryByRole('heading', { name: 'Progress' })).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('follows the sort already running when Start is refused with 409', async () => {
    await openSortPage();
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('A sort is already running.', { status: 409, code: 'alreadyRunning' })
    );
    vi.mocked(getRunStatus).mockResolvedValue(runningStatus({ trigger: 'scheduled' }));

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));

    expect(await within(await progressCardShown()).findByText(/Automatic sort running/)).toBeTruthy();
    expect(screen.queryByText(/Couldn't start the sort/)).toBeNull();
  });

  it('asks before creating a missing destination, then sorts with it created', async () => {
    await openSortPage();
    vi.mocked(startSort)
      .mockRejectedValueOnce(
        new ApiError('The destination folder does not exist. Is the drive connected?', {
          status: 400,
          code: 'destinationMissing',
          field: 'destinationPath',
        })
      )
      .mockResolvedValueOnce(runningStatus());
    // The drive was unplugged after the page last heard about the folders.
    vi.mocked(getSettings).mockResolvedValue(
      settingsResponse({ pathStatus: { csv: 'ok', source: 'ok', destination: 'notFound' } })
    );

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    const create = await screen.findByRole('button', { name: 'Create folder and sort' });
    expect(screen.getByText("The destination folder doesn't exist. Is the drive connected?")).toBeTruthy();
    expect(document.activeElement).toBe(create);

    // The row agrees with the question instead of still saying "Found".
    const destination = screen.getByLabelText('Destination folder');
    const hint = statusLine(destination);
    await waitFor(() => expect(hint.textContent).toMatch(/^Folder not found/));

    fireEvent.click(create);
    await waitFor(() => expect(startSort).toHaveBeenLastCalledWith({ createDestination: true }));
  });

  it('asks before sorting into a destination that has lost the file earlier sorts left, and says so on its row', async () => {
    await openSortPage();
    vi.mocked(startSort)
      .mockRejectedValueOnce(
        new ApiError('The destination folder /books/sorted no longer holds the .openaudible-organizer file…', {
          status: 400,
          code: 'destinationUnmounted',
          field: 'destinationPath',
        })
      )
      .mockResolvedValueOnce(runningStatus());
    vi.mocked(getSettings).mockResolvedValue(
      settingsResponse({ pathStatus: { csv: 'ok', source: 'ok', destination: 'unmounted' } })
    );

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    const confirm = await screen.findByRole('button', { name: 'Sort into it anyway' });
    expect(screen.getByText(/the drive may not be mounted\. Sort into it anyway\?$/)).toBeTruthy();
    expect(document.activeElement).toBe(confirm);

    const hint = statusLine(screen.getByLabelText('Destination folder'));
    await waitFor(() => expect(hint.textContent).toMatch(/^The file earlier sorts left here is gone/));

    fireEvent.click(confirm);
    await waitFor(() => expect(startSort).toHaveBeenLastCalledWith({ confirmUnmounted: true }));
  });

  it('says of a destination that is not there that a sort can make it, unless the server sets it', async () => {
    const pathStatus = { csv: 'ok', source: 'ok', destination: 'notFound' };
    await openSortPage({ settings: settingsResponse({ pathStatus }) });
    const destination = screen.getByLabelText('Destination folder');
    expect(statusLine(destination).textContent).toMatch(/^Folder not found\. If it is new, the first sort creates it\./);
    // It is no mistake to put right, or not one the page can know of.
    expect(destination.getAttribute('aria-invalid')).toBeNull();

    vi.mocked(getSettings).mockResolvedValue(settingsResponse({ pathStatus, locks: { paths: true, schedule: false } }));
    fireEvent.focus(window);
    await waitFor(() => expect(statusLine(destination).textContent).toBe('Folder not found'));
    expect(destination.getAttribute('aria-invalid')).toBe('true');
  });

  it('goes back to Start sorting when the create-folder question is dismissed', async () => {
    await openSortPage({ settings: withDestination('notFound') });
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('The destination folder does not exist. Is the drive connected?', {
        status: 400,
        code: 'destinationMissing',
        field: 'destinationPath',
      })
    );

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    await screen.findByRole('button', { name: 'Create folder and sort' });
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));

    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Start sorting' })));
  });

  describe('when a question is no longer one', () => {
    const question = () => screen.queryByText("The destination folder doesn't exist. Is the drive connected?");
    const start = () => screen.getByRole('button', { name: 'Start sorting' });

    async function openWithQuestion(settings = withDestination('notFound')) {
      await openSortPage({ settings });
      vi.mocked(startSort).mockRejectedValueOnce(destinationMissing());
      fireEvent.click(start());
      await waitFor(() => expect(question()).toBeTruthy());
    }

    it('drops it when another folder is chosen, and leaves focus where it is', async () => {
      await openWithQuestion();
      const elsewhere = screen.getByRole('radio', { name: 'Gentle' });
      elsewhere.focus();
      vi.mocked(getSettings).mockResolvedValue(withDestination('notFound', { destinationPath: '/books/other' }));
      fireEvent.focus(window);

      await waitFor(() => expect(question()).toBeNull());
      expect(start()).toBeTruthy();
      expect(document.activeElement).toBe(elsewhere);
    });

    it('drops it when the folder is there after all, with focus on Start sorting in its place', async () => {
      await openWithQuestion();
      vi.mocked(getSettings).mockResolvedValue(withDestination('ok'));
      fireEvent.focus(window);

      await waitFor(() => expect(question()).toBeNull());
      expect(document.activeElement).toBe(start());
    });

    it('drops it when a sort is started elsewhere', async () => {
      await openWithQuestion();
      vi.mocked(getRunStatus).mockResolvedValue(runningStatus());
      await progressCardShown();
      expect(question()).toBeNull();
    });

    it('keeps it while the page still says "Found" about a folder that has just gone, and once it has heard', async () => {
      await openSortPage();
      vi.mocked(startSort).mockRejectedValueOnce(destinationMissing());
      let answer;
      vi.mocked(getSettings).mockImplementationOnce(() => new Promise((resolve) => (answer = resolve)));
      fireEvent.click(start());

      await waitFor(() => expect(answer).toBeTypeOf('function'));
      expect(question()).toBeTruthy();
      const hint = statusLine(screen.getByLabelText('Destination folder'));
      expect(hint.textContent).toBe('Found');
      await act(async () => answer(withDestination('notFound')));
      expect(hint.textContent).toMatch(/^Folder not found/);
      expect(question()).toBeTruthy();
    });

    it('takes no answer while another folder is on its way, which the answer is not about', async () => {
      await openWithQuestion();
      let answer;
      vi.mocked(updateSettings).mockImplementationOnce(() => new Promise((resolve) => (answer = resolve)));
      fireEvent.click(screen.getByRole('radio', { name: 'Gentle' }));
      await waitFor(() => expect(answer).toBeTypeOf('function'));

      const confirm = screen.getByRole('button', { name: 'Create folder and sort' });
      expect(confirm.getAttribute('aria-busy')).toBe('true');
      fireEvent.click(confirm);
      await act(async () => answer(withDestination('notFound', { copySpeed: 'gentle' })));
      expect(confirm.getAttribute('aria-busy')).toBeNull();
      expect(startSort).toHaveBeenCalledTimes(1);
    });
  });

  describe('right after a setting has been changed', () => {
    /** Chooses another layout, whose save is answered when the test says so, and presses `name`. */
    async function changeAndPress(name) {
      await openSortPage();
      const save = {};
      vi.mocked(updateSettings).mockImplementationOnce(
        () => new Promise((resolve, reject) => Object.assign(save, { resolve, reject }))
      );
      fireEvent.click(screen.getByRole('radio', { name: /^Author and title/ }));
      await waitFor(() => expect(save.resolve).toBeTypeOf('function'));
      fireEvent.click(screen.getByRole('button', { name }));
      return save;
    }

    it.each([
      ['Start sorting', startSort, runningStatus()],
      ['Preview', startPreview, finishedPreview()],
    ])('holds %s back until the change is saved', async (name, request, answer) => {
      vi.mocked(request).mockResolvedValue(answer);
      const save = await changeAndPress(name);
      expect(screen.getByRole('button', { name }).getAttribute('aria-busy')).toBe('true');
      expect(request).not.toHaveBeenCalled();

      await act(async () => save.resolve(settingsResponse({ folderLayout: 'authorTitle' })));
      await waitFor(() => expect(request).toHaveBeenCalledTimes(1));
    });

    it.each([
      ['Start sorting', startSort],
      ['Preview', startPreview],
    ])('starts nothing with %s when the change is refused, and says why it was', async (name, request) => {
      const save = await changeAndPress(name);
      await act(async () => save.reject(new ApiError('The settings file cannot be written.', { status: 500 })));

      expect(await screen.findByText('The settings file cannot be written.')).toBeTruthy();
      expect(screen.getByRole('button', { name }).getAttribute('aria-busy')).toBeNull();
      expect(request).not.toHaveBeenCalled();
    });

    it.each([
      ['Start sorting', "Couldn't start the sort"],
      ['Preview', "Couldn't make the preview"],
    ])('says beside %s that nothing started, until something else is changed', async (name, couldNot) => {
      const save = await changeAndPress(name);
      const reason = 'The folder layout is not one the organizer knows.';
      await act(async () => save.reject(new ApiError(reason, { status: 400, field: 'folderLayout' })));

      const said = await screen.findByText(`${couldNot}, because your last change wasn't saved: ${reason}`);
      expect(said.closest('.overflow-y-auto')).toBeNull();

      vi.mocked(updateSettings).mockResolvedValue(settingsResponse({ copySpeed: 'gentle' }));
      fireEvent.click(screen.getByRole('radio', { name: 'Gentle' }));
      await waitFor(() => expect(said.isConnected).toBe(false));
    });
  });

  it('says what each folder is for, and that the source is only read', async () => {
    await openSortPage();

    expect(screen.getByText('Made in OpenAudible with File > Export Book List.')).toBeTruthy();
    expect(screen.getByText(/Files here are only read, never changed\./)).toBeTruthy();
    expect(screen.getByText(/The source folder is never changed\./)).toBeTruthy();
  });

  it('says the record of folders is hidden only where a leading dot hides it', async () => {
    await openSortPage();

    // Windows shows .openaudible-organizer, so calling it hidden would send people looking for nothing.
    const text = screen.getByText(/records which book is in which folder/).textContent;
    expect(text).toContain('(hidden on macOS and Linux)');
    expect(text).not.toMatch(/A hidden/);
  });

  it('asks for the folder statuses again when the window comes back into view', async () => {
    await openSortPage();
    const destination = screen.getByLabelText('Destination folder');
    expect(statusLine(destination).textContent).toBe('Found');

    // The drive was pulled out while the window was in the background.
    vi.mocked(getSettings).mockResolvedValue(
      settingsResponse({ pathStatus: { csv: 'ok', source: 'ok', destination: 'notFound' } })
    );
    fireEvent.focus(window);

    await waitFor(() => expect(statusLine(destination).textContent).toMatch(/^Folder not found/));
  });

  it('shows a refused start under the path it was about', async () => {
    await openSortPage({ status: idleStatus() });
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('Cannot write to the destination folder: Access denied', {
        status: 400,
        code: 'notWritable',
        field: 'destinationPath',
      })
    );

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));

    const destination = await screen.findByLabelText('Destination folder');
    await waitFor(() => expect(destination.getAttribute('aria-invalid')).toBe('true'));
    const hint = statusLine(destination);
    expect(hint.textContent).toBe('Cannot write to the destination folder: Access denied');
  });

  it('says what a finished run did and lists the books that were not found', async () => {
    await openSortPage({
      status: {
        ...runningStatus(),
        state: 'finished',
        finishedUtc: new Date().toISOString(),
        currentTitle: null,
        counts: { new: 1, updated: 0, moved: 2, upToDate: 5, notFound: 1, failed: 0 },
        problems: [{ kind: 'notFound', book: 'Heaven’s River — Dennis E. Taylor', message: 'No file for this book in the source folder' }],
        problemCount: 1,
      },
    });

    const card = progressCard();
    expect(await within(card).findByText('Sort complete: 1 new, 2 moved, 5 up to date, 1 not found.')).toBeTruthy();
    expect(within(card).getByText('2 books already in the destination folder were moved to where they now belong: the folder layout or their author, series, number or title changed, or an older version left them loose or sharing a Book N folder.')).toBeTruthy();

    fireEvent.click(within(card).getByRole('button', { name: 'Not found (1)' }));
    expect(within(card).getByText('No file in the source folder')).toBeTruthy();
    expect(within(card).getByText('Heaven’s River — Dennis E. Taylor')).toBeTruthy();
  });

  it('holds the arrows on an option until the backend has answered the last choice', async () => {
    await openSortPage();
    let reply;
    vi.mocked(updateSettings)
      .mockReturnValueOnce(new Promise((resolve) => (reply = resolve)))
      .mockResolvedValue(settingsResponse({ comparisonMode: 'full' }));

    const group = screen.getByRole('radiogroup', { name: 'Update check' });
    const quick = within(group).getByRole('radio', { name: 'Quick' });
    quick.focus();
    fireEvent.keyDown(quick, { key: 'ArrowRight' });
    // Back again before the reply: counting from the old value, this would choose Verify again.
    fireEvent.keyDown(document.activeElement, { key: 'ArrowLeft' });

    reply(settingsResponse({ comparisonMode: 'full' }));
    const verify = within(group).getByRole('radio', { name: 'Verify contents' });
    await waitFor(() => expect(verify.getAttribute('aria-checked')).toBe('true'));
    expect(document.activeElement).toBe(verify);
    expect(updateSettings).toHaveBeenCalledTimes(1);
  });

  it('offers no new folder in place of one it has no permission to open, and drops that once it has', async () => {
    const closed = { pathStatus: { csv: 'ok', source: 'ok', destination: 'notReadable' } };
    await openSortPage({ settings: settingsResponse(closed) });
    const destination = screen.getByLabelText('Destination folder');
    expect(statusLine(destination).textContent).toBe('The organizer has no permission to open this folder');

    const message = 'The organizer has no permission to open the destination folder: /books/library';
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError(message, { status: 400, code: 'notReadable', field: 'destinationPath' })
    );
    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    await waitFor(() => expect(statusLine(destination).textContent).toBe(message));
    expect(screen.queryByRole('button', { name: 'Create folder and sort' })).toBeNull();

    vi.mocked(getSettings).mockResolvedValue(settingsResponse());
    fireEvent.focus(window);
    await waitFor(() => expect(statusLine(destination).textContent).toBe('Found'));
    expect(screen.queryByText(/Couldn't start the sort/)).toBeNull();
  });

  it('drops a refused start once the folder it was about turns up', async () => {
    const unplugged = settingsResponse({ pathStatus: { csv: 'ok', source: 'notFound', destination: 'ok' } });
    await openSortPage({ settings: unplugged });
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('The source folder was not found: /books/source', {
        status: 400,
        code: 'notFound',
        field: 'sourcePath',
      })
    );

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    const source = screen.getByLabelText('Source folder');
    await waitFor(() => expect(statusLine(source).textContent).toBe('The source folder was not found: /books/source'));
    expect(screen.getByText(/Couldn't start the sort/)).toBeTruthy();

    // The drive is plugged back in and the window comes back into view.
    vi.mocked(getSettings).mockResolvedValue(settingsResponse());
    fireEvent.focus(window);

    await waitFor(() => expect(statusLine(source).textContent).toBe('Found'));
    expect(screen.queryByText(/Couldn't start the sort/)).toBeNull();
  });

  it('keeps a refused start while the folder statuses on screen are older than the refusal', async () => {
    // The drive was unplugged after the last refresh, so the page still says "Found".
    await openSortPage();
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('The source folder was not found: /books/source', { status: 400, code: 'notFound', field: 'sourcePath' })
    );
    let answer;
    vi.mocked(getSettings).mockImplementationOnce(() => new Promise((resolve) => (answer = resolve)));

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    expect(await screen.findByText(/Couldn't start the sort/)).toBeTruthy();
    await waitFor(() => expect(answer).toBeTypeOf('function'));
    // Still there while the page asks again, with the old "Found" on screen.
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.getByText(/Couldn't start the sort/)).toBeTruthy();

    answer(settingsResponse({ pathStatus: { csv: 'ok', source: 'notFound', destination: 'ok' } }));
    const source = screen.getByLabelText('Source folder');
    await waitFor(() => expect(statusLine(source).textContent).toBe('The source folder was not found: /books/source'));
    expect(screen.getByText(/Couldn't start the sort/)).toBeTruthy();
  });

  it('drops a start that got no answer once the sort it started after all shows up', async () => {
    await openSortPage();
    let started = false;
    vi.mocked(getRunStatus).mockImplementation(() => Promise.resolve(started ? runningStatus() : idleStatus()));
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('The organizer did not answer in time.', { code: 'timeout' })
    );
    // Stuck on the same share, the folders do not answer either.
    vi.mocked(getSettings).mockImplementation(() => new Promise(() => {}));

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    expect(await screen.findByText(/Couldn't start the sort/)).toBeTruthy();

    // The backend got through its check and started the run; the next poll finds it.
    started = true;
    const card = await progressCardShown({ timeout: IDLE_POLL_MS + 1_000 });
    expect(await within(card).findByText(/Sorting…/)).toBeTruthy();
    expect(screen.queryByText(/Couldn't start the sort/)).toBeNull();
  }, 10_000);

  it('drops a start the organizer could not be reached for once it answers again', async () => {
    await openSortPage();
    const unreachable = () => new ApiError(unreachableMessage(), { code: 'unreachable' });
    vi.mocked(startSort).mockRejectedValueOnce(unreachable());
    vi.mocked(getSettings).mockRejectedValue(unreachable());

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
    expect(await screen.findByText(/Couldn't start the sort/)).toBeTruthy();

    // The container is back, and the window is looked at again.
    vi.mocked(getSettings).mockResolvedValue(settingsResponse());
    fireEvent.focus(window);

    await waitFor(() => expect(screen.queryByText(/Couldn't start the sort/)).toBeNull());
  });

  it('says once, not twice, that the organizer cannot be reached', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openSortPage();
      const unreachable = () => new ApiError(unreachableMessage(), { code: 'unreachable' });
      vi.mocked(updateSettings).mockRejectedValue(unreachable());
      vi.mocked(getSettings).mockRejectedValue(unreachable());
      vi.mocked(getRunStatus).mockRejectedValue(unreachable());

      const speed = screen.getByRole('radiogroup', { name: 'Copy speed' });
      fireEvent.click(within(speed).getByRole('radio', { name: 'Gentle' }));
      await act(() => vi.advanceTimersByTimeAsync(LOST_CONTACT_MS.idle + IDLE_POLL_MS * 2));

      expect(screen.getAllByText(unreachableMessage())).toHaveLength(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('says once, not twice, that a password is needed, while a preview runs too', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const preview = { ...finishedPreview(), state: 'running', finishedUtc: null };
      await openSortPage({ preview });
      const message = 'This organizer needs a password. Reload the page to sign in.';
      [startSort, updateSettings, getSettings, getRunStatus, getPreview].forEach((request) =>
        vi.mocked(request).mockRejectedValue(new ApiError(message, { status: 401, code: 'signInNeeded' }))
      );

      fireEvent.click(screen.getByRole('radio', { name: 'Gentle' }));
      fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
      await act(() => vi.advanceTimersByTimeAsync(IDLE_POLL_MS * 2));
      expect(screen.getAllByText(new RegExp(message))).toHaveLength(1);
      expect(screen.queryByText(unreachableMessage())).toBeNull();

      fireEvent.click(screen.getByRole('button', { name: 'Automation' }));
      expect(screen.getAllByText(new RegExp(message))).toHaveLength(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('does not say so again once the organizer is back, here or on Automation', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openSortPage();
      const unreachable = () => new ApiError(unreachableMessage(), { code: 'unreachable' });
      [startSort, updateSettings, getSettings, getRunStatus].forEach((request) =>
        vi.mocked(request).mockRejectedValue(unreachable())
      );
      vi.mocked(healthCheck).mockResolvedValue(false);

      fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
      const speed = screen.getByRole('radiogroup', { name: 'Copy speed' });
      fireEvent.click(within(speed).getByRole('radio', { name: 'Gentle' }));
      await act(() => vi.advanceTimersByTimeAsync(LOST_CONTACT_MS.idle + IDLE_POLL_MS * 2));
      expect(screen.getAllByText(new RegExp(unreachableMessage()))).toHaveLength(1);

      vi.mocked(getRunStatus).mockResolvedValue(idleStatus());
      vi.mocked(getSettings).mockResolvedValue(settingsResponse());
      vi.mocked(healthCheck).mockResolvedValue(true);
      await act(() => vi.advanceTimersByTimeAsync(IDLE_POLL_MS));
      // Well before the settings are asked for again on their own.
      for (let waited = 0; waited < 4 * BACK_POLL_MS; waited += 500) {
        expect(screen.queryByText(new RegExp(unreachableMessage()))).toBeNull();
        await act(() => vi.advanceTimersByTimeAsync(500));
      }
      fireEvent.click(screen.getByRole('button', { name: 'Automation' }));
      expect(screen.queryByText(unreachableMessage())).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('drops a start that got no answer soon after an outage too short for the app to mention', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      await openSortPage();
      vi.mocked(startSort).mockRejectedValueOnce(new ApiError(unreachableMessage(), { code: 'unreachable' }));
      vi.mocked(getSettings)
        .mockRejectedValueOnce(new ApiError(unreachableMessage(), { code: 'unreachable' }))
        .mockResolvedValue(settingsResponse());
      vi.mocked(healthCheck).mockResolvedValue(true);

      fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));
      expect(await screen.findByText(/Couldn't start the sort/)).toBeTruthy();
      await act(() => vi.advanceTimersByTimeAsync(BACK_POLL_MS + 100));
      expect(screen.queryByText(/Couldn't start the sort/)).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('takes a missing destination for a new one only while no sort starts on its own', async () => {
    const pathStatus = { csv: 'ok', source: 'ok', destination: 'notFound' };
    await openSortPage({ settings: settingsResponse({ pathStatus }) });
    const line = () => statusLine(screen.getByLabelText('Destination folder')).textContent;
    expect(line()).toMatch(/^Folder not found\. If it is new, the first sort creates it\./);

    vi.mocked(getSettings).mockResolvedValue(settingsResponse({ pathStatus, schedule: scheduleSetting({ mode: 'daily' }) }));
    fireEvent.focus(window);
    await waitFor(() => expect(line()).toBe('Folder not found'));
  });

  it.each([
    ['off', true],
    ['changes', false],
  ])('lets a new destination be named with automatic sorting %s: %s', async (mode, isOffered) => {
    await openSortPage({ settings: settingsResponse({ canBrowse: true, schedule: scheduleSetting({ mode }) }) });
    vi.mocked(browseFolder).mockResolvedValue({ path: '/books', parent: '/', roots: ['/'], truncated: false, entries: [] });

    fireEvent.click(screen.getByRole('button', { name: 'Browse for the destination folder' }));
    await screen.findByText('No folders in here.');
    expect(Boolean(screen.queryByRole('button', { name: 'New folder' }))).toBe(isOffered);
  });

  it('never offers to create a destination the server sets', async () => {
    await openSortPage({ settings: settingsResponse({ locks: { paths: true, schedule: false } }) });
    vi.mocked(startSort).mockRejectedValueOnce(
      new ApiError('The destination folder /destination was not found inside the container. Check the volume mapping for DESTINATION_PATH.', {
        status: 400,
        code: 'destinationMissing',
        field: 'destinationPath',
      })
    );

    fireEvent.click(screen.getByRole('button', { name: 'Start sorting' }));

    expect(await screen.findByText(/Couldn't start the sort: The destination folder \/destination was not found inside the container/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Create folder and sort' })).toBeNull();
  });

  it('keeps Start sorting out of the scrolling cards, so it is always on screen', async () => {
    await openSortPage();

    const start = screen.getByRole('button', { name: 'Start sorting' });
    const cards = screen.getByRole('heading', { name: 'Folders' }).closest('section').parentElement.parentElement;
    expect(cards.contains(start)).toBe(false);
  });

  it('takes the run pill to the Progress card, from any page', async () => {
    renderApp({ status: runningStatus() });

    fireEvent.click(await screen.findByRole('button', { name: /Sorting… 42%\. Show progress/ }));

    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'Progress' })));
  });
});
