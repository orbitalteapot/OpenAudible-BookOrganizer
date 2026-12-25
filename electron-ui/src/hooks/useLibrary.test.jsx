import { act, renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, healthCheck, parseLibrary } from '../api';
import useLibrary from './useLibrary';
import { BACK_POLL_MS } from './useRetryWhenBack';

vi.mock('../api', async (importOriginal) => ({
  ...(await importOriginal()),
  parseLibrary: vi.fn(),
  healthCheck: vi.fn(),
}));

const book = { title: 'Dune' };

describe('useLibrary', () => {
  beforeEach(() => {
    vi.mocked(parseLibrary).mockReset();
  });

  it('drops the previous export when a different one cannot be read', async () => {
    vi.mocked(parseLibrary).mockResolvedValueOnce({ books: [book] });
    const { result, rerender } = renderHook(({ path }) => useLibrary(path), {
      initialProps: { path: '/a.csv' },
    });
    await waitFor(() => expect(result.current.books).toHaveLength(1));

    vi.mocked(parseLibrary).mockRejectedValueOnce(new ApiError('Not a library export', { status: 400, code: 'csvInvalid' }));
    rerender({ path: '/b.csv' });
    await waitFor(() => expect(result.current.error).toBe('Not a library export'));
    expect(result.current.books).toHaveLength(0);
    expect(result.current.loaded).toBe(false);
  });

  it("gives every book its place in the export, and its picture's address, which a new reading changes", async () => {
    // The same book twice, as real exports have it: only the place tells them apart.
    vi.mocked(parseLibrary).mockResolvedValueOnce({ books: [book, book], coverToken: 'one' });
    const { result } = renderHook(() => useLibrary('/a.csv'));
    await waitFor(() => expect(result.current.books).toHaveLength(2));
    expect(result.current.books.map(({ index }) => index)).toEqual([0, 1]);
    expect(result.current.books[1].coverUrl).toBe('/api/books/cover?index=1&v=one');

    vi.mocked(parseLibrary).mockResolvedValueOnce({ books: [book], coverToken: 'two' });
    await act(() => result.current.reload());
    expect(result.current.books[0].coverUrl).toBe('/api/books/cover?index=0&v=two');
  });

  it('keeps the list on screen when re-reading the same export fails', async () => {
    vi.mocked(parseLibrary).mockResolvedValueOnce({ books: [book] });
    const { result } = renderHook(() => useLibrary('/a.csv'));
    await waitFor(() => expect(result.current.books).toHaveLength(1));

    vi.mocked(parseLibrary).mockRejectedValueOnce(new ApiError('Busy', { status: 409 }));
    await act(() => result.current.reload());
    await waitFor(() => expect(result.current.error).toBe('Busy'));
    expect(result.current.books).toHaveLength(1);
    expect(result.current.loaded).toBe(true);
  });

  it('reads the export again once it turns up after a failed read', async () => {
    vi.mocked(parseLibrary).mockRejectedValueOnce(new ApiError('The library export was not found', { status: 404 }));
    const { result, rerender } = renderHook(({ found }) => useLibrary('/a.csv', found), {
      initialProps: { found: false },
    });
    await waitFor(() => expect(result.current.error).toBe('The library export was not found'));

    vi.mocked(parseLibrary).mockResolvedValueOnce({ books: [book] });
    rerender({ found: true });
    await waitFor(() => expect(result.current.books).toHaveLength(1));
    expect(result.current.error).toBeNull();
    expect(parseLibrary).toHaveBeenCalledTimes(2);
  });

  it('reads the export again once an organizer that did not answer is back, but not after any other error', async () => {
    vi.useFakeTimers();
    try {
      vi.mocked(healthCheck).mockResolvedValue(true);
      vi.mocked(parseLibrary)
        .mockRejectedValueOnce(new ApiError('No answer.', { code: 'unreachable' }))
        .mockRejectedValueOnce(new ApiError('Not a library export', { status: 400, code: 'csvInvalid' }));
      const { result } = renderHook(() => useLibrary('/a.csv'));
      await act(() => vi.advanceTimersByTimeAsync(0));
      expect(result.current.errorCode).toBe('unreachable');

      await act(() => vi.advanceTimersByTimeAsync(BACK_POLL_MS));
      expect(result.current.error).toBe('Not a library export');
      await act(() => vi.advanceTimersByTimeAsync(BACK_POLL_MS * 3));
      expect(parseLibrary).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it('does not read a found export twice on launch', async () => {
    vi.mocked(parseLibrary).mockResolvedValue({ books: [book] });
    const { result, rerender } = renderHook(({ path, found }) => useLibrary(path, found), {
      initialProps: { path: undefined, found: false },
    });
    rerender({ path: '/a.csv', found: true });
    await waitFor(() => expect(result.current.books).toHaveLength(1));
    expect(parseLibrary).toHaveBeenCalledTimes(1);
  });

  it('asks for the path status again when it read an export the status says is missing', async () => {
    vi.mocked(parseLibrary).mockResolvedValue({ books: [book] });
    const refreshStatus = vi.fn();
    const { result, rerender } = renderHook(({ found }) => useLibrary('/a.csv', found, refreshStatus), {
      initialProps: { found: false },
    });
    await waitFor(() => expect(result.current.books).toHaveLength(1));
    expect(refreshStatus).toHaveBeenCalledTimes(1);

    // Once the status agrees, a reload has nothing to correct.
    rerender({ found: true });
    await act(() => result.current.reload());
    expect(refreshStatus).toHaveBeenCalledTimes(1);
  });
});
