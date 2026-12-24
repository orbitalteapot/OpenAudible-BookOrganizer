import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { getHistory } from '../../api';
import { historyRun, runningStatus, settingsResponse } from '../../test/fixtures';
import { renderApp } from '../../test/renderApp';

vi.mock('../../api', async (original) => (await import('../../test/mockApi')).mockApi(original));

const pageTitle = (name) => screen.findByRole('heading', { name, level: 1 });

describe('Sidebar', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.localStorage.clear();
  });

  it('leads to every page and marks the one shown', async () => {
    renderApp({ history: { runs: [historyRun()] } });

    for (const name of ['Sort', 'Automation', 'History']) {
      fireEvent.click(screen.getByRole('button', { name }));
      expect(await pageTitle(name)).toBeTruthy();
      expect(screen.getByRole('button', { name }).getAttribute('aria-current')).toBe('page');
      expect(document.title).toBe(`${name} · OpenAudible Book Organizer`);
    }
    expect(getHistory).toHaveBeenCalled();
    expect(await screen.findByText('Sort complete: 1 new, 4 up to date.')).toBeTruthy();
  });

  it('goes back with the browser, and opens on the page the address names', async () => {
    window.history.replaceState(null, '', '/#automation');
    renderApp();
    expect(await pageTitle('Automation')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Sort' }));
    expect(await pageTitle('Sort')).toBeTruthy();

    act(() => window.history.back());
    expect(await pageTitle('Automation')).toBeTruthy();
  });

  it('says how far a sort is in the title of the tab', async () => {
    renderApp({ status: runningStatus() });

    await waitFor(() => expect(document.title).toBe('42% sorted · OpenAudible Book Organizer'));
  });

  it('changes the theme, and remembers it', async () => {
    renderApp();

    fireEvent.click(await screen.findByRole('button', { name: 'Theme: System' }));
    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Dark' }));

    expect(document.documentElement.dataset.theme).toBe('dark');
    expect(window.localStorage.getItem('oabo.theme')).toBe('dark');
    expect(screen.getByRole('button', { name: 'Theme: Dark' })).toBeTruthy();
  });

  it('shows the version without the commit the build added to it', async () => {
    renderApp({ settings: settingsResponse({ version: '4.0.0+3f2a1c9' }) });

    expect(await screen.findByText('v4.0.0')).toBeTruthy();
  });
});
