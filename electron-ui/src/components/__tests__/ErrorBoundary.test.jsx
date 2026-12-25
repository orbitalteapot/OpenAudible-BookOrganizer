import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { getHistory } from '../../api';
import { renderApp } from '../../test/renderApp';
import ErrorBoundary from '../ErrorBoundary';

vi.mock('../../api', async (original) => (await import('../../test/mockApi')).mockApi(original));

function Broken() {
  throw new Error('Cannot read properties of null');
}

describe('ErrorBoundary', () => {
  beforeEach(() => {
    // React reports what it caught there, which here is the point.
    vi.spyOn(console, 'error').mockImplementation(() => {});
  });
  afterEach(() => {
    vi.restoreAllMocks();
    delete window.electronAPI;
  });

  it('keeps the way to the other pages when one of them fails', async () => {
    renderApp();
    vi.mocked(getHistory).mockResolvedValue({ runs: [null] });
    fireEvent.click(await screen.findByRole('button', { name: 'History' }));

    expect(await screen.findByRole('heading', { name: 'This page stopped working' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Reload' })).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Sort' }));
    expect(screen.getByRole('heading', { name: 'Sort', level: 1 })).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('brings the title bar of the desktop window when nothing else is left', async () => {
    window.electronAPI = { isMaximized: async () => false, close: vi.fn() };
    render(
      <ErrorBoundary wholeApp>
        <Broken />
      </ErrorBoundary>
    );
    await act(() => Promise.resolve());

    expect(screen.getByRole('alert').textContent).toMatch(/^This page stopped working/);
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    expect(window.electronAPI.close).toHaveBeenCalledTimes(1);
    // What dialogs and the window's own layout go by.
    expect(document.documentElement.hasAttribute('data-desktop')).toBe(true);
  });

  it('has no title bar to bring in a browser', () => {
    render(
      <ErrorBoundary wholeApp>
        <Broken />
      </ErrorBoundary>
    );
    expect(screen.getByRole('button', { name: 'Reload' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Close' })).toBeNull();
    expect(document.documentElement.hasAttribute('data-desktop')).toBe(false);
  });
});
