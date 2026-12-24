/**
 * Where the window is, how large, and whether it is maximised, kept for the next start.
 */
const { app, screen } = require('electron');
const fs = require('fs');
const path = require('path');

// Moving or resizing a window reports every step of the way; only where it ends up is written.
const SETTLE_MS = 500;
// On a screen scaled to 125% or 150%, a window reports a place and size a little off what it was given.
// Taken for a move, that would have it grow at every start.
const ROUNDING = 4;

function stateFile() {
  return path.join(app.getPath('userData'), 'window-state.json');
}

/**
 * `saved` made to fit the screen it is mostly on, all of it: the window is frameless, so one whose title
 * bar is out of reach could not be moved back. That screen may have become smaller, or be scaled
 * differently. When it is gone, only the size is kept, and the window opens in the middle of the main one.
 */
function fitToScreen(saved, { minWidth, minHeight }) {
  const { x, y, width, height } = saved;
  if (![x, y, width, height].every(Number.isInteger)) return {};

  const { workArea: area } = screen.getDisplayMatching(saved);
  const size = {
    width: Math.max(minWidth, Math.min(width, area.width)),
    height: Math.max(minHeight, Math.min(height, area.height)),
  };
  const isOnScreen =
    x < area.x + area.width && x + width > area.x && y < area.y + area.height && y + height > area.y;
  if (!isOnScreen) return size;

  return {
    x: Math.max(area.x, Math.min(x, area.x + area.width - size.width)),
    y: Math.max(area.y, Math.min(y, area.y + area.height - size.height)),
    ...size,
  };
}

/** `{ bounds, maximized }` for the new window; no bounds when there are none to go back to. */
function readWindowState(minSize) {
  try {
    const { bounds, maximized } = JSON.parse(fs.readFileSync(stateFile(), 'utf8'));
    return { bounds: fitToScreen(bounds, minSize), maximized: maximized === true };
  } catch {
    return { bounds: {}, maximized: false };
  }
}

/** `bounds` at the same place on the screen that `other` is on, for a window maximised on another one. */
function moveToScreenOf(other, bounds) {
  const [from, to] = [bounds, other].map((rect) => screen.getDisplayMatching(rect).workArea);
  return { ...bounds, x: bounds.x - from.x + to.x, y: bounds.y - from.y + to.y };
}

/** Writes down where `window`, opened at `openedAt`, is whenever that changes, and as it closes. */
function keepWindowState(window, openedAt) {
  let bounds = { ...window.getBounds(), ...openedAt };
  let timer;

  const save = () => {
    clearTimeout(timer);
    // In the tray, minimised or full screen it is not where the next start should put it.
    if (window.isDestroyed() || !window.isVisible() || window.isMinimized() || window.isFullScreen()) return;

    const maximized = window.isMaximized();
    const current = window.getBounds();
    if (maximized) {
      // Not getNormalBounds(): on Linux that is the whole screen once a maximised window was minimised.
      bounds = moveToScreenOf(current, bounds);
    } else if (Object.keys(bounds).some((key) => Math.abs(current[key] - bounds[key]) > ROUNDING)) {
      bounds = current;
    }
    try {
      fs.writeFileSync(stateFile(), JSON.stringify({ bounds, maximized }));
    } catch (err) {
      console.error('[window] Could not remember where the window is:', err.message);
    }
  };

  for (const event of ['move', 'resize', 'maximize', 'unmaximize']) {
    window.on(event, () => {
      clearTimeout(timer);
      timer = setTimeout(save, SETTLE_MS);
    });
  }
  window.on('close', save);
}

module.exports = { keepWindowState, readWindowState };
