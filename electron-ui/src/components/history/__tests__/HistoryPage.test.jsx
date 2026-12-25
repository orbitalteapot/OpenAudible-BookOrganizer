import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, clearHistory, getHistory } from '../../../api';
import { counts, historyRun } from '../../../test/fixtures';
import HistoryPage from '../HistoryPage';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

async function openHistory(runs, props) {
  vi.mocked(getHistory).mockResolvedValue({ runs });
  render(<HistoryPage runFinishedUtc={null} onNavigate={vi.fn()} {...props} />);
  await waitFor(() => expect(getHistory).toHaveBeenCalled());
}

const yesterday = () => new Date(Date.now() - 24 * 3_600_000).toISOString();

describe('HistoryPage', () => {
  beforeEach(() => vi.clearAllMocks());

  it('lists the sorts under their days, in the words used everywhere else', async () => {
    await openHistory([
      historyRun({ id: 'a' }),
      historyRun({ id: 'b', trigger: 'scheduled', finishedUtc: yesterday(), startedUtc: yesterday(), counts: counts({ upToDate: 5 }) }),
    ]);

    const today = within(await screen.findByRole('region', { name: 'Today' }));
    expect(today.getByText('Sort complete: 1 new, 4 up to date.')).toBeTruthy();
    expect(today.getByText('Started by hand · less than a minute · 5 books')).toBeTruthy();
    expect(within(screen.getByRole('region', { name: 'Yesterday' })).getByText(/^Automatic · /)).toBeTruthy();
  });

  it('keeps the problems of a sort one press away', async () => {
    await openHistory([
      historyRun({
        counts: counts({ new: 1, failed: 1 }),
        problemCount: 3,
        problems: [{ kind: 'failed', book: 'Dune — Frank Herbert', message: 'The disk is full.' }],
      }),
    ]);

    const toggle = await screen.findByRole('button', { name: 'Problems (3)' });
    expect(screen.getByText('The disk is full.').closest('[hidden]')).toBeTruthy();
    fireEvent.click(toggle);
    expect(screen.getByText('The disk is full.').closest('[hidden]')).toBeNull();
    expect(screen.getByText('…and 2 more.')).toBeTruthy();
  });

  it('counts a sort as gone well when some books were only not downloaded yet', async () => {
    const notFound = { kind: 'notFound', book: 'Emma — Jane Austen', message: 'No file for this book' };
    await openHistory([
      historyRun({ id: 'usual', counts: counts({ new: 1, notFound: 4 }), problemCount: 4, problems: [notFound] }),
      historyRun({ id: 'warned', counts: counts({ upToDate: 5 }), problemCount: 1, problems: [{ ...notFound, kind: 'warning' }] }),
      historyRun({ id: 'lost', counts: counts({ notFound: 5 }), problemCount: 5, problems: [notFound] }),
    ]);

    const icon = (headline) => screen.getByText(headline).closest('li').querySelector('span').className;
    await screen.findByText('Sort complete: 1 new, 4 not found.');
    expect(icon('Sort complete: 1 new, 4 not found.')).toContain('text-positive');
    expect(screen.getByRole('button', { name: 'Not found (4)' })).toBeTruthy();
    expect(icon('Sort complete: 5 up to date.')).toContain('text-caution');
    expect(screen.getByRole('button', { name: 'Problems (1)' })).toBeTruthy();
    // Not one book: the folder is wrong, which is worth a warning.
    expect(icon(/^Sort complete, but no book was found/)).toContain('text-critical');
  });

  it.each(['unreachable', 'signInNeeded'])('leaves it to the app to say that the organizer does not answer (%s), once it does', async (code) => {
    vi.mocked(getHistory).mockRejectedValue(new ApiError('No answer.', { code }));
    const page = (lostContact) => <HistoryPage runFinishedUtc={null} lostContact={lostContact} onNavigate={vi.fn()} />;
    const { rerender } = render(page(false));
    expect(await screen.findByText('No answer.')).toBeTruthy();

    rerender(page(true));
    expect(screen.queryByText('No answer.')).toBeNull();
  });

  it('says how often a failure repeated, rather than how long it took', async () => {
    await openHistory([
      historyRun({ trigger: 'scheduled', totalBooks: 0, counts: counts(), error: 'The drive is not connected.', repeats: 11, startedUtc: yesterday() }),
    ]);

    expect(await screen.findByText('Sort failed: The drive is not connected.')).toBeTruthy();
    expect(screen.getByText(/^Failed the same way 12 times in a row since yesterday at /)).toBeTruthy();
    expect(screen.getByText('Automatic')).toBeTruthy();
  });

  it('shows a sort that was cut off at the time it began, as nobody knows when it ended', async () => {
    await openHistory([
      historyRun({ trigger: 'scheduled', totalBooks: 0, counts: counts(), error: 'The organizer stopped before this sort was done.', startedUtc: yesterday(), finishedUtc: null }),
    ]);

    const day = within(await screen.findByRole('region', { name: 'Yesterday' }));
    expect(day.getByText('Automatic')).toBeTruthy();
    expect(day.getByText(/^\d{1,2}:\d{2}/)).toBeTruthy();
  });

  it('asks before clearing, starting on the answer that keeps everything', async () => {
    await openHistory([historyRun({ id: 'a' }), historyRun({ id: 'b' })]);
    fireEvent.click(await screen.findByRole('button', { name: 'Clear history' }));

    const dialog = within(screen.getByRole('alertdialog', { name: 'Clear the history?' }));
    expect(dialog.getByText(/removes the record of all 2 sorts/)).toBeTruthy();
    const keep = dialog.getByRole('button', { name: 'Keep it' });
    expect(document.activeElement).toBe(keep);
    fireEvent.click(keep);
    expect(screen.queryByRole('alertdialog')).toBeNull();
    expect(clearHistory).not.toHaveBeenCalled();
  });

  it('is empty once cleared, with focus on its title because the button is gone', async () => {
    vi.mocked(clearHistory).mockResolvedValue(null);
    const onNavigate = vi.fn();
    await openHistory([historyRun()], { onNavigate });
    fireEvent.click(await screen.findByRole('button', { name: 'Clear history' }));
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Clear history' }));

    expect(await screen.findByRole('heading', { name: 'No sorts yet' })).toBeTruthy();
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'History' })));
    fireEvent.click(screen.getByRole('button', { name: 'Go to Sort' }));
    expect(onNavigate).toHaveBeenCalledWith('sort');
  });

  it('keeps the list and says why when clearing is refused', async () => {
    vi.mocked(clearHistory).mockRejectedValue(new ApiError('The history file cannot be written.'));
    await openHistory([historyRun()]);
    fireEvent.click(await screen.findByRole('button', { name: 'Clear history' }));
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Clear history' }));

    expect(await screen.findByText('The history file cannot be written.')).toBeTruthy();
    expect(screen.queryByRole('alertdialog')).toBeNull();
    expect(screen.getByText('Sort complete: 1 new, 4 up to date.')).toBeTruthy();
  });
});
