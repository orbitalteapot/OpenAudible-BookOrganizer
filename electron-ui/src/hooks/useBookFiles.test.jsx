import { renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { getBookFiles } from '../api';
import useBookFiles from './useBookFiles';

vi.mock('../api', async (original) => (await import('../test/mockApi')).mockApi(original));

const books = [{ title: 'Dune' }, { title: 'Emma' }];
const props = (overrides) => ({ books, coverToken: 'a', sourcePath: '/books', runFinishedUtc: null, ...overrides });

describe('useBookFiles', () => {
  beforeEach(() => vi.clearAllMocks());

  it('says which books are in the source folder', async () => {
    vi.mocked(getBookFiles).mockResolvedValue({ inSource: [true, false], count: 2 });
    const { result } = renderHook((given) => useBookFiles(given), { initialProps: props() });

    expect(result.current.inSource).toBeNull();
    await waitFor(() => expect(result.current.inSource).toEqual([true, false]));
  });

  it('does not match an answer about another list with the books on screen', async () => {
    vi.mocked(getBookFiles).mockResolvedValue({ inSource: [true, false, true], count: 3 });
    const { result } = renderHook((given) => useBookFiles(given), { initialProps: props() });

    await waitFor(() => expect(getBookFiles).toHaveBeenCalled());
    await vi.waitFor(() => Promise.resolve());
    expect(result.current.inSource).toBeNull();
  });

  it('forgets the old answer at once when the export or the source folder changes', async () => {
    vi.mocked(getBookFiles).mockResolvedValue({ inSource: [true, false], count: 2 });
    const { result, rerender } = renderHook((given) => useBookFiles(given), { initialProps: props() });
    await waitFor(() => expect(result.current.inSource).toBeTruthy());

    vi.mocked(getBookFiles).mockReturnValue(new Promise(() => {}));
    rerender(props({ sourcePath: '/elsewhere' }));
    expect(result.current.inSource).toBeNull();
  });

  it('asks nothing without books or a source folder', () => {
    renderHook((given) => useBookFiles(given), { initialProps: props({ sourcePath: null }) });
    renderHook((given) => useBookFiles(given), { initialProps: props({ books: [] }) });

    expect(getBookFiles).not.toHaveBeenCalled();
  });
});
