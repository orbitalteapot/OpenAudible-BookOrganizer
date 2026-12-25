import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, cancelPreview, getPreview, startPreview } from '../api';
import { finishedPreview, idlePreview, settingsResponse } from '../test/fixtures';
import usePreview from './usePreview';
import { IDLE_POLL_MS, LOST_CONTACT_MS, RUNNING_POLL_MS } from './useRunStatus';

vi.mock('../api', async (original) => (await import('../test/mockApi')).mockApi(original));

const running = { ...idlePreview(), state: 'running', totalBooks: 10, currentBook: 3, percentage: 30 };
const pass = (ms) => act(() => vi.advanceTimersByTimeAsync(ms));

describe('usePreview', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers();
    vi.mocked(getPreview).mockResolvedValue(idlePreview());
  });
  afterEach(() => vi.useRealTimers());

  const render = (props) =>
    renderHook((given) => usePreview(given), {
      initialProps: { settings: settingsResponse(), coverToken: 'a', runFinishedUtc: null, ...props },
    });

  it('waits for the settings, then asks once and leaves an idle preview alone', async () => {
    const { result, rerender } = render({ settings: null });
    await pass(IDLE_POLL_MS * 3);
    expect(getPreview).not.toHaveBeenCalled();

    rerender({ settings: settingsResponse(), coverToken: 'a', runFinishedUtc: null });
    await pass(IDLE_POLL_MS * 5);
    expect(getPreview).toHaveBeenCalledTimes(1);
    expect(result.current.preview.state).toBe('idle');
  });

  it('follows a preview it started until it is finished', async () => {
    const { result } = render();
    await pass(0);
    vi.mocked(startPreview).mockResolvedValue(running);
    vi.mocked(getPreview).mockResolvedValue(running);

    await act(() => result.current.start());
    expect(result.current.preview.percentage).toBe(30);

    vi.mocked(getPreview).mockResolvedValue(finishedPreview());
    await pass(RUNNING_POLL_MS);
    expect(result.current.preview.items).toHaveLength(2);

    vi.mocked(getPreview).mockClear();
    await pass(IDLE_POLL_MS * 5);
    expect(getPreview).not.toHaveBeenCalled();
  });

  it('asks again when what it was worked out from changes, and only then', async () => {
    vi.mocked(getPreview).mockResolvedValue(finishedPreview());
    const { result, rerender } = render();
    await pass(0);
    vi.mocked(getPreview).mockClear();

    // The 30-second settings refresh: a new object that says the same.
    rerender({ settings: settingsResponse(), coverToken: 'a', runFinishedUtc: null });
    await pass(0);
    expect(getPreview).not.toHaveBeenCalled();

    vi.mocked(getPreview).mockResolvedValue(finishedPreview({ isStale: true }));
    rerender({ settings: settingsResponse({ folderLayout: 'authorTitle' }), coverToken: 'a', runFinishedUtc: null });
    await pass(0);
    expect(result.current.preview.isStale).toBe(true);
  });

  it('hands a refused start to the page', async () => {
    const { result } = render();
    await pass(0);
    vi.mocked(startPreview).mockRejectedValue(new ApiError('A sort is already running.', { status: 409, code: 'alreadyRunning' }));

    await expect(act(() => result.current.start())).rejects.toMatchObject({ code: 'alreadyRunning' });
    await pass(0);
    expect(result.current.starting).toBe(false);
  });

  it('says so when a running preview can no longer be followed, and picks it up again', async () => {
    vi.mocked(getPreview).mockResolvedValue(running);
    const { result } = render();
    await pass(0);
    vi.mocked(getPreview).mockRejectedValue(new ApiError('unreachable', { code: 'unreachable' }));

    await pass(LOST_CONTACT_MS.running + IDLE_POLL_MS * 2);
    expect(result.current.error).toMatch(/Can't reach the organizer/);

    vi.mocked(getPreview).mockResolvedValue(finishedPreview());
    await pass(IDLE_POLL_MS);
    expect(result.current.error).toBeNull();
    expect(result.current.preview.state).toBe('finished');
  });

  it('says at once that a running preview cannot be followed without the password', async () => {
    vi.mocked(getPreview).mockResolvedValue(running);
    const { result } = render();
    await pass(0);
    vi.mocked(getPreview).mockRejectedValue(new ApiError('A password is needed.', { status: 401, code: 'signInNeeded' }));

    await pass(IDLE_POLL_MS);
    expect(result.current.error).toBe('A password is needed.');
  });

  it('takes a cancel that came too late for a finished preview', async () => {
    const { result } = render();
    await pass(0);
    vi.mocked(cancelPreview).mockRejectedValue(new ApiError('No preview is running.', { status: 400 }));

    await act(() => result.current.cancel());
  });
});
