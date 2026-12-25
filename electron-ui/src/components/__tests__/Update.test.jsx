import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { checkForUpdate, getUpdate, updateSettings } from '../../api';
import { availableUpdate, runningStatus, settingsResponse, updateResponse } from '../../test/fixtures';
import { renderApp } from '../../test/renderApp';

vi.mock('../../api', async (original) => (await import('../../test/mockApi')).mockApi(original));

const RELEASE_PAGE = 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/tag/4.1.0';

const findNotice = () => screen.findByRole('button', { name: '4.1.0 is available. Show details' });
const openDialog = async () => {
  fireEvent.click(await findNotice());
  return within(await screen.findByRole('dialog'));
};
const openFromVersion = async () => {
  fireEvent.click(await screen.findByRole('button', { name: 'Version 4.0.0: updates' }));
  return within(await screen.findByRole('dialog'));
};

/** The part of the preload API the updater uses, and `change` to have it report something. */
function stubDesktop(method = 'installer') {
  let state = {
    method,
    phase: 'idle',
    version: null,
    downloaded: false,
    thenInstall: false,
    percent: null,
    transferred: 0,
    total: 0,
    error: null,
  };
  const handlers = new Set();
  const updates = {
    getState: vi.fn(async () => state),
    onStateChanged: (handler) => {
      handlers.add(handler);
      return () => handlers.delete(handler);
    },
    start: vi.fn(),
    install: vi.fn(),
    cancel: vi.fn(),
    openReleasePage: vi.fn(),
  };
  window.electronAPI = { isMaximized: async () => false, staysInBackground: async () => false, updates };
  const change = (next) =>
    act(() => {
      state = { ...state, ...next };
      handlers.forEach((handler) => handler(state));
    });
  return { updates, change };
}

describe('a new version', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.localStorage.clear();
  });
  afterEach(() => {
    delete window.electronAPI;
    delete navigator.clipboard;
  });

  it('is one line in the sidebar, and never opens anything by itself', async () => {
    renderApp({ release: availableUpdate() });

    expect(await findNotice()).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('is not mentioned when there is none, or when the organizer cannot say', async () => {
    renderApp();
    await screen.findByRole('button', { name: 'Version 4.0.0: updates' });
    expect(screen.queryByRole('button', { name: /Show details/ })).toBeNull();

    vi.mocked(getUpdate).mockRejectedValue(new Error('no such address'));
    const dialog = await openFromVersion();
    expect(dialog.getByText(/You have the newest version. Last looked today at/)).toBeTruthy();
  });

  it('shows what is new as text, whatever is in it', async () => {
    const notes = 'News\n\n• <img src=x onerror=alert(1)> here';
    renderApp({ release: availableUpdate({ notes }) });
    const dialog = await openDialog();

    expect(dialog.getByRole('heading', { name: 'Version 4.1.0 is available' })).toBeTruthy();
    expect(dialog.getByText('News')).toBeTruthy();
    expect(dialog.getByText('<img src=x onerror=alert(1)> here')).toBeTruthy();
    expect(document.querySelector('img[src="x"]')).toBeNull();
  });

  it('can be skipped, which is remembered for that version only', async () => {
    const { unmount } = renderApp({ release: availableUpdate() });
    const dialog = await openDialog();
    fireEvent.click(dialog.getByRole('button', { name: 'Skip this version' }));

    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByRole('button', { name: /Show details/ })).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Version 4.0.0: updates' }));

    // It can still be found, and wanted after all.
    fireEvent.click((await openFromVersion()).getByRole('button', { name: 'Stop skipping this version' }));
    expect(await findNotice()).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Skip this version' }));
    unmount();

    const again = renderApp({ release: availableUpdate() });
    await screen.findByRole('button', { name: 'Version 4.0.0: updates' });
    await act(async () => {});
    expect(screen.queryByRole('button', { name: /Show details/ })).toBeNull();
    again.unmount();

    renderApp({ release: availableUpdate({ latestVersion: '4.2.0' }) });
    expect(await screen.findByRole('button', { name: '4.2.0 is available. Show details' })).toBeTruthy();
  });

  describe('on a server', () => {
    it('gives the command to run, and copies it', async () => {
      const writeText = vi.fn(async () => {});
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
      renderApp({ release: availableUpdate() });
      const dialog = await openDialog();

      expect(dialog.getByText('docker compose pull && docker compose up -d')).toBeTruthy();
      expect(dialog.queryByRole('button', { name: 'Update now' })).toBeNull();
      expect(dialog.getByRole('link', { name: 'Release page' }).getAttribute('href')).toBe(RELEASE_PAGE);

      fireEvent.click(dialog.getByRole('button', { name: 'Copy' }));
      expect(await dialog.findByRole('button', { name: 'Copied' })).toBeTruthy();
      expect(writeText).toHaveBeenCalledWith('docker compose pull && docker compose up -d');
    });

    it('selects the command when the browser keeps the clipboard from the page', async () => {
      renderApp({
        release: availableUpdate({ edition: 'server', howTo: 'curl -fsSL https://example.com/install.sh | sh' }),
      });
      const dialog = await openDialog();
      fireEvent.click(dialog.getByRole('button', { name: 'Copy' }));

      expect(await dialog.findByText(/The command is selected/)).toBeTruthy();
      expect(window.getSelection().toString()).toBe('curl -fsSL https://example.com/install.sh | sh');
    });

    it('says that updating would stop a running sort', async () => {
      renderApp({ release: availableUpdate(), status: runningStatus() });
      const dialog = await openDialog();
      expect(await dialog.findByText(/updating would stop it/)).toBeTruthy();
    });

    it.each([
      'javascript:alert(1)',
      'https://evil.example/releases/tag/4.1.0',
      `${RELEASE_PAGE}/../../../../evil`,
      null,
    ])('links to the list of releases instead of %s', async (releaseUrl) => {
      renderApp({ release: availableUpdate({ releaseUrl }) });
      const dialog = await openDialog();
      expect(dialog.getByRole('link', { name: 'Release page' }).getAttribute('href')).toBe(
        'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases'
      );
    });
  });

  describe('in the desktop app', () => {
    const release = availableUpdate({ edition: 'desktop', howTo: null });

    it('is downloaded on a click, and installed on another', async () => {
      const { updates, change } = stubDesktop();
      renderApp({ release });
      const dialog = await openDialog();
      expect(updates.start).not.toHaveBeenCalled();

      const updateNow = await dialog.findByRole('button', { name: 'Update now' });
      updateNow.focus();
      fireEvent.click(updateNow);
      expect(updates.start).toHaveBeenCalledWith({ version: '4.1.0', thenInstall: false });

      change({ phase: 'downloading', version: '4.1.0', percent: 42, transferred: 60_000_000, total: 143_000_000 });
      // The button is gone, and keyboard focus went to what took its place rather than out of the dialog.
      expect(document.activeElement).toBe(dialog.getByText('Downloading 4.1.0. 60 MB of 143 MB.'));
      expect(dialog.getByRole('progressbar', { name: 'Update' }).getAttribute('aria-valuenow')).toBe('42');
      fireEvent.click(dialog.getByRole('button', { name: 'Continue in the background' }));
      expect(screen.queryByRole('dialog')).toBeNull();

      change({ phase: 'ready', percent: null, downloaded: true });
      expect(updates.install).not.toHaveBeenCalled();
      fireEvent.click(screen.getByRole('button', { name: '4.1.0 is ready to install. Show details' }));
      fireEvent.click(screen.getByRole('button', { name: 'Restart to update' }));
      expect(updates.install).toHaveBeenCalledTimes(1);
      expect(updates.start).toHaveBeenCalledTimes(1);
    });

    it('waits for a running sort, and can be called off', async () => {
      const { updates, change } = stubDesktop();
      renderApp({ release, status: runningStatus() });
      const dialog = await openDialog();

      fireEvent.click(await dialog.findByRole('button', { name: 'Install when the sort is done' }));
      expect(updates.start).toHaveBeenCalledWith({ version: '4.1.0', thenInstall: true });

      change({ phase: 'waiting', version: '4.1.0', thenInstall: true });
      expect(dialog.getAllByText(/Waiting for the sort to finish. Then 4.1.0 is installed/).length).toBeGreaterThan(0);
      fireEvent.click(dialog.getByRole('button', { name: 'Cancel update' }));
      expect(updates.cancel).toHaveBeenCalledTimes(1);
    });

    it('says what went wrong, and leaves the release page as the way out', async () => {
      const { updates, change } = stubDesktop();
      renderApp({ release });
      const dialog = await openDialog();
      change({ phase: 'failed', version: '4.1.0', error: 'The update could not be downloaded.' });

      expect(dialog.getByRole('alert').textContent).toMatch(
        /could not be downloaded. You can also get the new version/
      );
      fireEvent.click(dialog.getByRole('button', { name: 'Release page' }));
      expect(updates.openReleasePage).toHaveBeenCalledWith(RELEASE_PAGE);
      fireEvent.click(dialog.getByRole('button', { name: 'Try again' }));
      expect(updates.start).toHaveBeenCalledTimes(1);

      // What is on this computer already is not downloaded again.
      change({ downloaded: true, error: 'The update was not installed.' });
      fireEvent.click(dialog.getByRole('button', { name: 'Restart to update' }));
      expect(updates.install).toHaveBeenCalledTimes(1);
    });

    it('leads to the release page where the app cannot replace itself', async () => {
      const { updates } = stubDesktop(null);
      renderApp({ release });
      const dialog = await openDialog();

      expect(dialog.queryByRole('button', { name: 'Update now' })).toBeNull();
      fireEvent.click(dialog.getByRole('button', { name: 'Open the release page' }));
      expect(updates.openReleasePage).toHaveBeenCalledWith(RELEASE_PAGE);
      expect(updates.start).not.toHaveBeenCalled();
    });

    it('shows an update that was under way before the page was loaded again', async () => {
      const { change } = stubDesktop();
      change({ phase: 'ready', version: '4.1.0', downloaded: true });
      renderApp({ release });
      expect(await screen.findByRole('button', { name: '4.1.0 is ready to install. Show details' })).toBeTruthy();
    });
  });

  it('is looked for on request, and it says so when GitHub cannot be reached', async () => {
    renderApp({ release: updateResponse({ latestVersion: null, checkedUtc: null }) });
    const dialog = await openFromVersion();
    expect(dialog.getByText('Has not looked for a newer version yet.')).toBeTruthy();

    vi.mocked(checkForUpdate).mockResolvedValueOnce(
      updateResponse({ latestVersion: null, checkedUtc: null, error: 'GitHub could not be reached.' })
    );
    fireEvent.click(dialog.getByRole('button', { name: 'Look now' }));
    expect(await dialog.findByText('GitHub could not be reached.')).toBeTruthy();

    vi.mocked(checkForUpdate).mockResolvedValueOnce(availableUpdate());
    fireEvent.click(dialog.getByRole('button', { name: 'Look now' }));
    expect(await dialog.findByRole('heading', { name: 'Version 4.1.0 is available' })).toBeTruthy();
    expect(checkForUpdate).toHaveBeenCalledTimes(2);
  });

  it('is only looked for while the switch is on', async () => {
    renderApp({ release: availableUpdate() });
    vi.mocked(updateSettings).mockResolvedValue(settingsResponse({ checkForUpdates: false }));
    const dialog = await openDialog();

    const toggle = dialog.getByRole('switch', { name: 'Look for new releases' });
    expect(toggle.getAttribute('aria-checked')).toBe('true');
    vi.mocked(getUpdate).mockResolvedValue(updateResponse({ enabled: false, latestVersion: null, checkedUtc: null }));
    fireEvent.click(toggle);

    await waitFor(() => expect(updateSettings).toHaveBeenCalledWith({ checkForUpdates: false }));
    await waitFor(() => expect(toggle.getAttribute('aria-checked')).toBe('false'));
    expect(await dialog.findByText('Not looking for newer versions.')).toBeTruthy();
  });

  it('leaves the switch alone when the server has set it', async () => {
    renderApp({ settings: settingsResponse({ locks: { paths: false, schedule: false, checkForUpdates: true } }) });
    const dialog = await openFromVersion();
    fireEvent.click(dialog.getByRole('switch', { name: 'Look for new releases' }));

    expect(updateSettings).not.toHaveBeenCalled();
    expect(dialog.getByText('Set on the server with CHECK_FOR_UPDATES.')).toBeTruthy();
  });

  it('is not looked for by a development build', async () => {
    renderApp({ release: updateResponse({ edition: 'dev', enabled: false }) });
    const dialog = await openFromVersion();
    expect(dialog.getByText(/development build/)).toBeTruthy();
    expect(dialog.queryByRole('switch')).toBeNull();
  });
});
