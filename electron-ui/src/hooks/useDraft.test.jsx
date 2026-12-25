import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import useDraft, { DRAFT_SETTLE_MS } from './useDraft';

const pass = (ms) => act(() => vi.advanceTimersByTimeAsync(ms));

describe('useDraft', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  const render = (save = vi.fn(async () => true)) => {
    const view = renderHook(({ saved }) => useDraft(saved, save, (value) => value !== ''), {
      initialProps: { saved: '03:00' },
    });
    const type = (value) => act(() => view.result.current[1](value));
    return { ...view, save, type, shown: () => view.result.current[0], field: () => view.result.current[2] };
  };

  it('saves nothing while it is being typed, and once when it is left alone', async () => {
    const { save, type, shown } = render();

    for (const value of ['01:00', '13:00', '13:04', '13:45']) {
      type(value);
      await pass(DRAFT_SETTLE_MS - 100);
    }
    expect(shown()).toBe('13:45');
    expect(save).not.toHaveBeenCalled();

    await pass(100);
    expect(save.mock.calls).toEqual([['13:45']]);
  });

  it('saves once for Enter followed by leaving the field, and not again when left alone', async () => {
    const { save, type, field } = render();
    type('13:45');

    await act(() => field().finish());
    await act(() => field().finish());
    await pass(DRAFT_SETTLE_MS * 2);

    expect(save.mock.calls).toEqual([['13:45']]);
  });

  it('does not save the value it started from, nor one that cannot be', async () => {
    const { save, type } = render();
    type('');
    await pass(DRAFT_SETTLE_MS);
    type('03:00');
    await pass(DRAFT_SETTLE_MS);

    expect(save).not.toHaveBeenCalled();
  });

  it('keeps a refused value in the field and lets it be sent again', async () => {
    const { save, type, shown, field } = render(vi.fn(async () => false));
    type('13:45');
    await act(() => field().finish());
    expect(shown()).toBe('13:45');

    await act(() => field().finish());
    expect(save).toHaveBeenCalledTimes(2);
  });

  it('goes back to what is saved when discarded, and follows a value saved elsewhere', async () => {
    const { save, type, shown, field, rerender } = render();
    type('13:45');
    act(() => field().discard());
    expect(shown()).toBe('03:00');

    type('14:00');
    rerender({ saved: '05:00' });
    expect(shown()).toBe('05:00');
    await pass(DRAFT_SETTLE_MS);
    expect(save).not.toHaveBeenCalled();
  });

  it('saves what was typed when the page is left', () => {
    const { save, type, unmount } = render();
    type('13:45');
    unmount();
    expect(save.mock.calls).toEqual([['13:45']]);
  });
});
