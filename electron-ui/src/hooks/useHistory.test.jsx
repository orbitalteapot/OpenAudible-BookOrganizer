import { act, renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, clearHistory, getHistory } from '../api';
import { historyRun } from '../test/fixtures';
import useHistory from './useHistory';

vi.mock('../api', async (original) => (await import('../test/mockApi')).mockApi(original));

describe('useHistory', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(getHistory).mockResolvedValue({ runs: [historyRun()] });
  });

  it('reads the runs, and again when one finishes', async () => {
    const { result, rerender } = renderHook((finished) => useHistory(finished), { initialProps: null });
    expect(result.current.runs).toBeNull();
    await waitFor(() => expect(result.current.runs).toHaveLength(1));

    vi.mocked(getHistory).mockResolvedValue({ runs: [historyRun({ id: 'run-2' }), historyRun()] });
    rerender('2026-12-24T12:00:00Z');
    await waitFor(() => expect(result.current.runs).toHaveLength(2));
  });

  it('keeps the runs on screen when clearing them is refused', async () => {
    const { result } = renderHook(() => useHistory(null));
    await waitFor(() => expect(result.current.runs).toHaveLength(1));
    vi.mocked(clearHistory).mockRejectedValue(new ApiError('The history file cannot be written.'));

    let cleared;
    await act(async () => {
      cleared = await result.current.clear();
    });

    expect(cleared).toBe(false);
    expect(result.current.error).toBe('The history file cannot be written.');
    expect(result.current.runs).toHaveLength(1);
  });

  it('does not let an answer from before a clear bring the runs back', async () => {
    const { result } = renderHook(() => useHistory(null));
    await waitFor(() => expect(result.current.runs).toHaveLength(1));
    let answer;
    vi.mocked(getHistory).mockReturnValueOnce(new Promise((resolve) => (answer = resolve)));
    vi.mocked(clearHistory).mockResolvedValue(null);

    await act(async () => {
      const refreshing = result.current.refresh();
      await result.current.clear();
      answer({ runs: [historyRun()] });
      await refreshing;
    });

    expect(result.current.runs).toEqual([]);
  });
});
