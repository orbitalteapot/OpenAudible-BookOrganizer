import { act, renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, getBookFiles } from '../api';
import { filesResponse } from '../test/fixtures';
import useBookFiles from './useBookFiles';

vi.mock('../api', async (original) => (await import('../test/mockApi')).mockApi(original));

const books = [{ title: 'Dune' }, { title: 'Emma' }];
const props = (overrides) => ({ books, coverToken: 'token-1', sourcePath: '/books', runFinishedUtc: null, ...overrides });

describe('useBookFiles', () => {
  beforeEach(() => vi.clearAllMocks());

  it('says which books are in the source folder', async () => {
    vi.mocked(getBookFiles).mockResolvedValue(filesResponse([true, false]));
    const { result } = renderHook((given) => useBookFiles(given), { initialProps: props() });

    expect(result.current.inSource).toBeNull();
    await waitFor(() => expect(result.current.inSource).toEqual([true, false]));
    expect(getBookFiles).toHaveBeenCalledWith('token-1');
  });

  it('does not match an answer about another reading of the export, as long or not, with the books on screen', async () => {
    vi.mocked(getBookFiles).mockResolvedValue(filesResponse([true, false]));
    const { result, rerender } = renderHook((given) => useBookFiles(given), { initialProps: props() });
    await waitFor(() => expect(result.current.inSource).toEqual([true, false]));

    // Another window has read an export with the books in another order, and a sort has finished.
    const answer = Promise.resolve(filesResponse([false, true], { coverToken: 'token-2' }));
    vi.mocked(getBookFiles).mockReturnValue(answer);
    rerender(props({ runFinishedUtc: '2026-01-10T12:00:00Z' }));
    await act(() => answer);
    expect(getBookFiles).toHaveBeenCalledTimes(2);
    expect(result.current.inSource).toEqual([true, false]);
  });

  it('forgets the old answer at once when the export or the source folder changes', async () => {
    vi.mocked(getBookFiles).mockResolvedValue(filesResponse([true, false]));
    const { result, rerender } = renderHook((given) => useBookFiles(given), { initialProps: props() });
    await waitFor(() => expect(result.current.inSource).toBeTruthy());

    vi.mocked(getBookFiles).mockReturnValue(new Promise(() => {}));
    rerender(props({ sourcePath: '/elsewhere' }));
    expect(result.current.inSource).toBeNull();
  });

  it('asks for another reading of the export only when the books on screen are no longer known', async () => {
    const onForgotten = vi.fn();
    const failsWith = async (error, runFinishedUtc) => {
      vi.mocked(getBookFiles).mockRejectedValue(error);
      rerender(props({ onForgotten, runFinishedUtc }));
      await act(async () => {});
    };
    vi.mocked(getBookFiles).mockResolvedValue(filesResponse([true, false]));
    const { result, rerender } = renderHook((given) => useBookFiles(given), { initialProps: props({ onForgotten }) });
    await waitFor(() => expect(result.current.inSource).toBeTruthy());

    // The organizer is away, and so is what a proxy says is not there.
    await failsWith(new ApiError('Unreachable', { code: 'unreachable' }), '2026-01-10T12:00:00Z');
    await failsWith(new ApiError('Unreachable', { status: 404, code: 'unreachable' }), '2026-01-10T13:00:00Z');
    expect(onForgotten).not.toHaveBeenCalled();
    expect(result.current.inSource).toEqual([true, false]);

    await failsWith(new ApiError('The library export has changed.', { status: 404 }), '2026-01-10T14:00:00Z');
    expect(onForgotten).toHaveBeenCalledTimes(1);
  });

  it('asks nothing without books or a source folder', () => {
    renderHook((given) => useBookFiles(given), { initialProps: props({ sourcePath: null }) });
    renderHook((given) => useBookFiles(given), { initialProps: props({ books: [] }) });

    expect(getBookFiles).not.toHaveBeenCalled();
  });
});
