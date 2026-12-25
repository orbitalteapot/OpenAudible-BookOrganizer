import { afterEach } from 'vitest';
import { cleanup, configure } from '@testing-library/react';

// How long a test waits for something to appear. The usual second is too short on a busy machine, such as a
// build server; one that does appear is not waited for any longer than before.
configure({ asyncUtilTimeout: 10_000 });

// Testing Library only unmounts between tests on its own when the runner exposes globals.
afterEach(cleanup);

// The page is kept in the address, so a test would otherwise start on the page the one before it ended on.
afterEach(() => globalThis.window?.history.replaceState(null, '', '/'));

// jsdom does no layout, so it has no ResizeObserver. Nothing observed ever resizes there anyway.
if (!globalThis.ResizeObserver) {
  globalThis.ResizeObserver = class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
}
