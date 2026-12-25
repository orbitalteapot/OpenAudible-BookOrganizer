import { useState } from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { formatClock } from '../../../format';
import { DRAFT_SETTLE_MS } from '../../../hooks/useDraft';
import { counts, idleStatus, runningStatus, scheduleResponse, scheduleSetting, settingsResponse } from '../../../test/fixtures';
import ScheduleCard from '../ScheduleCard';

const onNavigate = vi.fn();
/** Every change the card asks for. */
const changes = [];
beforeEach(() => {
  onNavigate.mockClear();
  changes.length = 0;
});

/**
 * The card with its hooks stood in for: a change is taken, the save's reply carries it, and the backend
 * then reports the schedule for it, with `status` over that. With `refuse` it is turned down instead.
 */
function Harness({ setting, status, settings: given, error = null, errorField = null, refuse = false, isElectron = false, runStatus = idleStatus() }) {
  const [settings, setSettings] = useState(settingsResponse({ schedule: scheduleSetting(setting), ...given }));
  const changeSchedule = async (change) => {
    changes.push(change);
    if (refuse) return false;
    setSettings((current) => ({ ...current, schedule: { ...current.schedule, ...change } }));
    return true;
  };

  return (
    <ScheduleCard
      scheduleState={{ schedule: scheduleResponse({ ...settings.schedule, ...status }), error, errorField, changeSchedule }}
      settings={settings}
      runStatus={runStatus}
      isElectron={isElectron}
      onNavigate={onNavigate}
    />
  );
}

const radio = (name) => screen.getByRole('radio', { name });
const isChosen = (name) => radio(name).getAttribute('aria-checked') === 'true';
const OFF = 'Only when I press Start';
const CHANGES = 'When new books arrive';
const TIMED = 'On a schedule';
const NOTHING_NOW = 'Nothing is sorted now. To sort right away, press Start sorting.';

describe('ScheduleCard', () => {
  it('asks one question with three answers, and says where the chosen one stands', () => {
    render(<Harness />);

    expect(screen.getByRole('radiogroup', { name: 'When should books be sorted?' })).toBeTruthy();
    expect(screen.getAllByRole('radio').map((option) => option.getAttribute('aria-label'))).toEqual([OFF, CHANGES, TIMED]);
    expect(isChosen(OFF)).toBe(true);
    expect(screen.getByText('Nothing is sorted until you press Start sorting.')).toBeTruthy();
  });

  it.each([
    [CHANGES, { mode: 'changes' }],
    [TIMED, { mode: 'daily' }],
  ])('says nothing is sorted now when "%s" is chosen, and leads to where it can be', async (name, change) => {
    render(<Harness />);
    expect(screen.queryByText(NOTHING_NOW)).toBeNull();

    fireEvent.click(radio(name));

    await waitFor(() => expect(isChosen(name)).toBe(true));
    expect(changes).toEqual([change]);
    expect(screen.getByText(NOTHING_NOW).closest('[role="status"]')).toBeTruthy();
    expect(document.body.textContent).not.toMatch(/sort(ing)? (starts|begins)|first sort/i);

    fireEvent.click(screen.getByRole('button', { name: 'Go to Sort' }));
    expect(onNavigate).toHaveBeenCalledWith('sort');
  });

  it('stops saying so once a sort has started, or it is turned off again', async () => {
    const { rerender } = render(<Harness />);
    fireEvent.click(radio(CHANGES));
    await screen.findByText(NOTHING_NOW);

    const run = runningStatus();
    rerender(<Harness runStatus={run} />);
    expect(screen.queryByText(NOTHING_NOW)).toBeNull();
    rerender(<Harness runStatus={{ ...run, state: 'finished', finishedUtc: new Date().toISOString() }} />);
    expect(screen.queryByText(NOTHING_NOW)).toBeNull();

    fireEvent.click(radio(TIMED));
    await screen.findByText(NOTHING_NOW);
    fireEvent.click(radio(OFF));
    await waitFor(() => expect(screen.queryByText(NOTHING_NOW)).toBeNull());
  });

  it.each([
    ['is named but not made yet', { pathStatus: { csv: 'ok', source: 'ok', destination: 'notFound' } }, true],
    ['is there after all', {}, false],
    ['may not be opened', { pathStatus: { csv: 'ok', source: 'ok', destination: 'notReadable' } }, false],
    [
      'is set by the server',
      { pathStatus: { csv: 'ok', source: 'ok', destination: 'notFound' }, locks: { paths: true, schedule: false } },
      false,
    ],
  ])('says how a new destination is made only when it %s', (_, settings, isSaid) => {
    render(<Harness refuse error="The destination folder does not exist." errorField="destinationPath" settings={settings} />);
    const alert = screen.getByRole('alert');
    expect(alert.textContent.includes('start one sort yourself first')).toBe(isSaid);
    if (!isSaid) return;
    fireEvent.click(within(alert).getByRole('button', { name: 'Go to Sort' }));
    expect(onNavigate).toHaveBeenCalledWith('sort');
  });

  it('does not say so when the choice was refused, but why it was', async () => {
    render(<Harness refuse error="The destination folder does not exist." />);
    fireEvent.click(radio(CHANGES));
    await waitFor(() => expect(changes).toHaveLength(1));

    expect(isChosen(OFF)).toBe(true);
    expect(screen.queryByText(NOTHING_NOW)).toBeNull();
    expect(screen.getByRole('alert').textContent).toBe('The destination folder does not exist.');
  });

  it('keeps what the watch last saw out of the live region, which would read it out every minute', () => {
    const watch = { state: 'waiting', lastCheckedUtc: new Date(Date.now() - 60_000).toISOString(), changeSeenUtc: null, message: null };
    render(<Harness setting={{ mode: 'changes' }} status={{ watch }} />);

    expect(screen.getByText('Waiting for new books. Checked a minute ago.').closest('[role="status"]')).toBeNull();
  });

  it('says what holds it up', () => {
    const { unmount } = render(
      <Harness
        setting={{ mode: 'changes' }}
        status={{ watch: { state: 'unavailable', lastCheckedUtc: null, changeSeenUtc: null, message: 'The source folder is empty.' } }}
      />
    );
    expect(screen.getByText("Can't look for new books: The source folder is empty.")).toBeTruthy();
    unmount();

    render(<Harness setting={{ mode: 'daily' }} status={{ blockedReason: 'CSV_PATH is not set.' }} />);
    expect(screen.getByText("Automatic sorting can't run: CSV_PATH is not set.")).toBeTruthy();
  });

  describe('by the keyboard', () => {
    it('looks through the choices with the arrows and chooses with Space or Enter', async () => {
      render(<Harness />);

      radio(OFF).focus();
      fireEvent.keyDown(radio(OFF), { key: 'ArrowDown' });
      fireEvent.keyDown(radio(CHANGES), { key: 'ArrowDown' });
      expect(document.activeElement).toBe(radio(TIMED));
      expect(radio(TIMED).tabIndex).toBe(0);
      expect(changes).toEqual([]);

      // Space or Enter on a button is a click.
      fireEvent.click(document.activeElement);
      await waitFor(() => expect(isChosen(TIMED)).toBe(true));
    });

    it('gives the Tab stop back to the chosen card on the way out', () => {
      render(<Harness />);
      radio(OFF).focus();
      fireEvent.keyDown(radio(OFF), { key: 'End' });
      act(() => document.activeElement.blur());

      expect(radio(OFF).tabIndex).toBe(0);
      expect(radio(TIMED).tabIndex).toBe(-1);
    });

    it('leaves the arrows to the fields inside a card', () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      const time = screen.getByLabelText('Time');
      time.focus();
      expect(fireEvent.keyDown(time, { key: 'ArrowUp' })).toBe(true);
      expect(document.activeElement).toBe(time);
    });
  });

  describe('on a schedule', () => {
    it('shows its fields only while it is chosen', async () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      expect(screen.getByLabelText('Time').value).toBe('03:00');
      expect(screen.queryByLabelText('Day')).toBeNull();

      fireEvent.click(radio(CHANGES));
      await waitFor(() => expect(screen.queryByLabelText('Time')).toBeNull());
    });

    it('goes from every day to a day of the week', async () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      fireEvent.click(radio('Week'));
      fireEvent.change(await screen.findByLabelText('Day'), { target: { value: 'friday' } });

      await waitFor(() => expect(screen.getByLabelText('Day').value).toBe('friday'));
      expect(changes).toEqual([{ mode: 'weekly' }, { day: 'friday' }]);
    });

    it('comes back to the kind of schedule that was left', async () => {
      render(<Harness setting={{ mode: 'weekly' }} />);
      fireEvent.click(radio(CHANGES));
      await waitFor(() => expect(isChosen(CHANGES)).toBe(true));
      fireEvent.click(radio(TIMED));
      await waitFor(() => expect(isChosen(TIMED)).toBe(true));

      expect(changes.at(-1)).toEqual({ mode: 'weekly' });
    });

    it('starts "every few hours" at six rather than the whole day the settings begin with', async () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      fireEvent.click(radio('Few hours'));
      await waitFor(() => expect(isChosen('6 hours')).toBe(true));
      expect(changes).toEqual([{ mode: 'interval', intervalMinutes: 360 }]);
    });

    it('keeps the hours chosen before', async () => {
      render(<Harness setting={{ mode: 'daily', intervalMinutes: 720 }} />);
      fireEvent.click(radio('Few hours'));
      await waitFor(() => expect(isChosen('12 hours')).toBe(true));
      expect(changes).toEqual([{ mode: 'interval' }]);
    });
  });

  describe('while typing', () => {
    beforeEach(() => vi.useFakeTimers());
    afterEach(() => vi.useRealTimers());
    const pass = (ms) => act(() => vi.advanceTimersByTimeAsync(ms));
    const type = (field, value) => fireEvent.change(field, { target: { value } });

    it('saves the time once it is finished, not at every keystroke', async () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      const time = screen.getByLabelText('Time');

      for (const value of ['01:00', '13:00', '13:04', '13:45']) type(time, value);
      expect(changes).toEqual([]);

      await act(async () => fireEvent.blur(time));
      expect(changes).toEqual([{ time: '13:45' }]);
      expect(screen.getAllByText(`Every day at ${formatClock('13:45')}.`)).not.toHaveLength(0);
      await pass(DRAFT_SETTLE_MS * 2);
      expect(changes).toHaveLength(1);
    });

    it('takes Enter, or a pause, as finished and Escape as never mind', async () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      const time = screen.getByLabelText('Time');

      type(time, '13:45');
      fireEvent.keyDown(time, { key: 'Escape' });
      expect(time.value).toBe('03:00');

      type(time, '13:45');
      await act(async () => fireEvent.keyDown(time, { key: 'Enter' }));
      type(time, '14:00');
      await pass(DRAFT_SETTLE_MS);
      expect(changes).toEqual([{ time: '13:45' }, { time: '14:00' }]);
    });

    it('goes back to the time in force when half a time is left behind', async () => {
      render(<Harness setting={{ mode: 'daily' }} />);
      const time = screen.getByLabelText('Time');
      type(time, '');
      await act(async () => fireEvent.blur(time));

      expect(time.value).toBe('03:00');
      expect(changes).toEqual([]);
    });

    it('takes an interval of its own, the number and its unit as one', async () => {
      render(<Harness setting={{ mode: 'interval', intervalMinutes: 360 }} />);
      fireEvent.click(radio('Custom'));
      const amount = screen.getByLabelText('Amount');
      const unit = screen.getByLabelText('Unit');
      expect([amount.value, unit.value]).toEqual(['6', 'hour']);

      type(amount, '2');
      fireEvent.blur(amount, { relatedTarget: unit });
      type(unit, 'day');
      expect(changes).toEqual([]);
      await act(async () => fireEvent.blur(unit));
      expect(changes).toEqual([{ intervalMinutes: 2880 }]);
      expect([amount.value, unit.value]).toEqual(['2', 'day']);
    });

    it.each([
      // 4.1 × 60 is 245.99999999999997 to a computer.
      ['4.1', 'hour', 246],
      ['2.3', 'day', 3312],
      ['1.33', 'hour', 80],
    ])('takes %s %ss, to the minute', async (amount, unit, intervalMinutes) => {
      render(<Harness setting={{ mode: 'interval', intervalMinutes: 2700 }} />);
      type(screen.getByLabelText('Unit'), unit);
      type(screen.getByLabelText('Amount'), amount);

      expect(screen.queryByText('Choose between 15 minutes and 365 days.')).toBeNull();
      await pass(DRAFT_SETTLE_MS);
      expect(changes).toEqual([{ intervalMinutes }]);
    });

    it('does not send an interval the backend would refuse, and says what is possible', async () => {
      render(<Harness setting={{ mode: 'interval', intervalMinutes: 2700 }} />);
      expect(isChosen('Custom')).toBe(true);
      const amount = screen.getByLabelText('Amount');
      type(screen.getByLabelText('Unit'), 'minute');
      type(amount, '5');

      expect(amount.getAttribute('aria-invalid')).toBe('true');
      expect(screen.getByText('Choose between 15 minutes and 365 days.')).toBeTruthy();
      await act(async () => fireEvent.blur(amount));
      await pass(DRAFT_SETTLE_MS);
      expect(changes).toEqual([]);

      type(amount, '15');
      await pass(DRAFT_SETTLE_MS);
      expect(changes).toEqual([{ intervalMinutes: 15 }]);
    });
  });

  it('cannot be turned on until the folders are chosen, and leads to where they are', () => {
    render(<Harness settings={{ csvPath: null }} isElectron />);

    expect(radio(CHANGES).getAttribute('aria-disabled')).toBe('true');
    expect(radio(OFF).getAttribute('aria-disabled')).toBeNull();
    fireEvent.click(radio(CHANGES));
    expect(changes).toEqual([]);
    expect(screen.getByText('Choose the library export first.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Go to Sort' }));
    expect(onNavigate).toHaveBeenCalledWith('sort');
  });

  it('can still be turned off when a folder is missing', async () => {
    render(<Harness setting={{ mode: 'daily' }} settings={{ csvPath: null }} isElectron />);
    fireEvent.click(radio(OFF));
    await waitFor(() => expect(isChosen(OFF)).toBe(true));
  });

  it('shows a schedule the server sets in words, and changes nothing', () => {
    render(<Harness setting={{ mode: 'weekly' }} settings={{ locks: { paths: false, schedule: true } }} />);

    expect(screen.getByText("Set on the server with SORT_SCHEDULE or SORT_INTERVAL, so it can't be changed here.")).toBeTruthy();
    expect(screen.getByText(`Every Sunday at ${formatClock('03:00')}.`, { selector: '[id$="-timed"]' })).toBeTruthy();
    expect(screen.queryByLabelText('Time')).toBeNull();
    for (const name of [OFF, CHANGES, TIMED]) {
      expect(radio(name).getAttribute('aria-disabled')).toBe('true');
      fireEvent.click(radio(name));
    }
    expect(changes).toEqual([]);
  });

  const lastRun = (overrides) => ({
    startedUtc: new Date().toISOString(),
    finishedUtc: new Date().toISOString(),
    trigger: 'scheduled',
    counts: counts({ new: 3, upToDate: 120 }),
    problemCount: 0,
    isCanceled: false,
    error: null,
    errorCode: null,
    ...overrides,
  });

  it('reports the last automatic sort in the same words as everywhere else, and leads to the others', () => {
    render(<Harness setting={{ mode: 'changes' }} status={{ lastRun: lastRun() }} />);

    expect(screen.getByText(/^Last automatic sort today at .*\. Sort complete: 3 new, 120 up to date\.$/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Past sorts' }));
    expect(onNavigate).toHaveBeenCalledWith('history');
  });

  it('says once why a sort failed that is being retried', () => {
    render(
      <Harness
        setting={{ mode: 'daily' }}
        status={{
          retrying: true,
          nextRunUtc: new Date(Date.now() + 15 * 60_000).toISOString(),
          lastRun: lastRun({ counts: counts(), error: 'The disk is full.' }),
        }}
      />
    );

    expect(screen.getByText(/^Retrying (today|tomorrow) at /)).toBeTruthy();
    expect(screen.getAllByText(/The disk is full/)).toHaveLength(1);
  });
});
