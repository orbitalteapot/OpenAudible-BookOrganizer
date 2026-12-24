import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, getRunStatus, getSchedule, startSort, updateSettings } from '../../../api';
import { EXPECT_RUN_MS, IDLE_POLL_MS } from '../../../hooks/useRunStatus';
import { idleStatus, runningStatus, scheduleResponse, scheduleSetting, settingsResponse } from '../../../test/fixtures';
import { renderApp } from '../../../test/renderApp';
import AutomationPage from '../AutomationPage';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

function renderPage({ mode = 'off', settings, state, isElectron = false } = {}) {
  const update = vi.fn();
  const schedule = scheduleSetting({ mode });
  render(
    <AutomationPage
      settingsState={{ settings: settingsResponse({ schedule, ...settings }), update, saving: false, error: null, errorCode: null, ...state }}
      scheduleState={{ schedule: scheduleResponse(schedule), error: null, changeSchedule: vi.fn() }}
      run={{ status: idleStatus(), error: null }}
      isElectron={isElectron}
      onNavigate={vi.fn()}
    />
  );
  return update;
}

describe('AutomationPage', () => {
  it('tells someone running a server what can be set there', () => {
    renderPage();
    expect(screen.getByText('SORT_SCHEDULE')).toBeTruthy();
    expect(screen.getByText('weekly sunday 03:00')).toBeTruthy();
    expect(screen.getByText('WEBHOOK_URL')).toBeTruthy();
  });

  it('does not explain how to fix a schedule that is fixed already', () => {
    renderPage({ settings: { locks: { paths: false, schedule: true } } });
    expect(screen.queryByText('SORT_SCHEDULE')).toBeNull();
  });

  it('leaves server settings out of the desktop app, which ignores them', () => {
    renderPage({ isElectron: true });
    expect(screen.queryByRole('heading', { name: 'Where the organizer runs' })).toBeNull();
  });

  it('offers to carry on without the window on the desktop, while there is something to carry on with', () => {
    const update = renderPage({ mode: 'daily', isElectron: true });
    fireEvent.click(screen.getByRole('switch', { name: 'Keep running in the background' }));
    expect(update).toHaveBeenCalledWith({ keepRunningInBackground: true });
    expect(screen.getByRole('switch', { name: 'Start when I sign in' })).toBeTruthy();
    expect(screen.getByText('Sorts only while the app is open. A sort missed while it is closed runs when you open it.')).toBeTruthy();
  });

  it.each([
    ['off', true],
    ['daily', false],
  ])('has no background options with the schedule %s, desktop %s', (mode, isElectron) => {
    renderPage({ mode, isElectron });
    expect(screen.queryByRole('switch')).toBeNull();
  });

  it('says that a new destination has to be sorted into once before it can be sorted into automatically', async () => {
    renderApp({ settings: settingsResponse({ pathStatus: { csv: 'ok', source: 'ok', destination: 'notFound' } }) });
    vi.mocked(updateSettings).mockRejectedValueOnce(
      new ApiError('The destination folder does not exist. Is the drive connected?', {
        status: 400,
        code: 'destinationMissing',
        field: 'destinationPath',
      })
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Automation' }));
    fireEvent.click(await screen.findByRole('radio', { name: 'When new books arrive' }));

    expect((await screen.findByRole('alert')).textContent).toMatch(
      /Is the drive connected\? If the folder is new, start one sort yourself first: it creates the folder\./
    );
  });

  it('keeps focus on a switch that is busy saving', () => {
    renderPage({ mode: 'daily', isElectron: true, state: { saving: true } });
    const button = screen.getByRole('switch', { name: 'Start when I sign in' });
    expect(button.disabled).toBe(false);
    expect(button.getAttribute('aria-disabled')).toBe('true');
  });

  it('says when a change could not be saved at all', () => {
    renderPage({ state: { error: 'The settings file cannot be written.' } });
    expect(screen.getByRole('alert').textContent).toBe('The settings file cannot be written.');
  });
});

describe('automatic sorting in the app', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => vi.useRealTimers());

  const pass = (ms) => act(() => vi.advanceTimersByTimeAsync(ms));

  it('starts no sort when an answer is chosen, and does not go looking for one', async () => {
    renderApp();
    fireEvent.click(await screen.findByRole('button', { name: 'Automation' }));

    for (const [name, change] of [
      ['When new books arrive', { mode: 'changes' }],
      ['On a schedule', { mode: 'daily' }],
    ]) {
      const schedule = scheduleSetting(change);
      vi.mocked(updateSettings).mockResolvedValueOnce(settingsResponse({ schedule }));
      vi.mocked(getSchedule).mockResolvedValue(
        scheduleResponse({ ...schedule, nextRunUtc: change.mode === 'daily' ? new Date(Date.now() + 6 * 3_600_000).toISOString() : null })
      );
      vi.mocked(getRunStatus).mockClear();
      fireEvent.click(screen.getByRole('radio', { name }));
      await waitFor(() => expect(screen.getByRole('radio', { name }).getAttribute('aria-checked')).toBe('true'));
      expect(updateSettings).toHaveBeenLastCalledWith({ schedule: change });
      expect(screen.getByText('Nothing is sorted now. To sort right away, press Start sorting.')).toBeTruthy();

      // Asked about at the idle pace, as ever.
      await pass(EXPECT_RUN_MS);
      expect(vi.mocked(getRunStatus).mock.calls.length).toBeLessThanOrEqual(Math.ceil(EXPECT_RUN_MS / IDLE_POLL_MS) + 1);
    }
    expect(startSort).not.toHaveBeenCalled();
  });

  it('shows a sort by the clock as soon as it starts', async () => {
    const schedule = scheduleSetting({ mode: 'daily' });
    // Just after an idle poll, so that the next one is almost its whole wait away.
    const nextRunUtc = new Date(Date.now() + IDLE_POLL_MS + 100).toISOString();
    renderApp({ settings: settingsResponse({ schedule }), schedule: scheduleResponse({ ...schedule, nextRunUtc }) });
    fireEvent.click(await screen.findByRole('button', { name: 'Automation' }));
    await pass(IDLE_POLL_MS + 50);

    vi.mocked(getRunStatus).mockResolvedValue(runningStatus({ trigger: 'scheduled' }));
    await pass(600);
    expect(screen.getByText('The scheduled sort is running now.')).toBeTruthy();
  });
});
