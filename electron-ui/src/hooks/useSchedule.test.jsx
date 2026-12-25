import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, getSchedule } from '../api';
import { scheduleResponse, settingsResponse } from '../test/fixtures';
import useSchedule from './useSchedule';

vi.mock('../api', async (original) => (await import('../test/mockApi')).mockApi(original));

const pass = (ms) => act(() => vi.advanceTimersByTimeAsync(ms));
const inMs = (ms) => new Date(Date.now() + ms).toISOString();

describe('useSchedule', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers();
  });
  afterEach(() => vi.useRealTimers());

  const render = async (schedule, props = {}) => {
    vi.mocked(getSchedule).mockResolvedValue(schedule);
    const onDue = vi.fn();
    const update = vi.fn(async () => null);
    const base = { settings: settingsResponse(), update, fieldErrors: {}, runFinishedUtc: null, onDue, ...props };
    const view = renderHook((given) => useSchedule(given), { initialProps: base });
    await pass(0);
    return { ...view, base, onDue, update };
  };

  it('expects no sort because a schedule is on, only when its time comes', async () => {
    const { onDue } = await render(scheduleResponse({ mode: 'daily', nextRunUtc: inMs(60_000) }));

    await pass(59_000);
    expect(onDue).not.toHaveBeenCalled();
    await pass(1_000);
    expect(onDue).toHaveBeenCalledTimes(1);
  });

  it('looks at once for a sort missed while the app was closed', async () => {
    const { onDue } = await render(scheduleResponse({ mode: 'daily', nextRunUtc: inMs(-3_600_000) }));
    await pass(0);
    expect(onDue).toHaveBeenCalledTimes(1);
  });

  it('expects nothing by the clock from a schedule that has no time', async () => {
    const { onDue } = await render(scheduleResponse({ mode: 'changes' }));
    await pass(3_600_000);
    expect(onDue).not.toHaveBeenCalled();
  });

  it('leaves a time far off to a later answer', async () => {
    // Longer than a browser's timer can count, which would otherwise go off at once.
    const { onDue } = await render(scheduleResponse({ mode: 'interval', nextRunUtc: inMs(60 * 86_400_000) }));
    await pass(3_600_000);
    expect(onDue).not.toHaveBeenCalled();
  });

  it('saves the schedule as one setting, and only the part that changes', async () => {
    const { result, update } = await render(scheduleResponse());

    await act(async () => expect(await result.current.changeSchedule({ mode: 'daily', time: '21:30' })).toBe(true));
    expect(update).toHaveBeenCalledWith({ schedule: { mode: 'daily', time: '21:30' } });
  });

  it('turns off what only serves the schedule along with it', async () => {
    const { result, update } = await render(scheduleResponse({ mode: 'daily' }));

    await act(() => result.current.changeSchedule({ mode: 'off' }));
    expect(update).toHaveBeenCalledWith({ schedule: { mode: 'off' }, keepRunningInBackground: false, openAtLogin: false });
  });

  it('says why a change was refused for as long as that is so', async () => {
    const refusal = new ApiError('Choose a time.', { status: 400, field: 'schedule' });
    const { result, rerender, base } = await render(scheduleResponse(), { update: vi.fn(async () => refusal) });

    await act(async () => expect(await result.current.changeSchedule({ time: '25:00' })).toBe(false));
    rerender({ ...base, fieldErrors: { schedule: 'Choose a time.' } });
    expect(result.current.error).toBe('Choose a time.');

    rerender({ ...base, fieldErrors: {} });
    expect(result.current.error).toBeNull();
  });
});
