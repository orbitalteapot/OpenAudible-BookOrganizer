import { render } from '@testing-library/react';
import { vi } from 'vitest';
import * as api from '../api';
import App from '../App';
import { idlePreview, idleStatus, scheduleResponse, settingsResponse, updateResponse } from './fixtures';

/**
 * The whole app against a stubbed backend. The test file mocks the api module with `mockApi` (see
 * mockApi.js); this sets what every endpoint answers unless the test says otherwise.
 */
export function renderApp({
  settings = settingsResponse(),
  status = idleStatus(),
  schedule = scheduleResponse(),
  library = { books: [], skippedRows: 0, warnings: [] },
  files = { inSource: [], count: 0 },
  preview = idlePreview(),
  history = { runs: [] },
  release = updateResponse(),
} = {}) {
  vi.mocked(api.getSettings).mockResolvedValue(settings);
  vi.mocked(api.getRunStatus).mockResolvedValue(status);
  vi.mocked(api.getSchedule).mockResolvedValue(schedule);
  vi.mocked(api.parseLibrary).mockResolvedValue(library);
  vi.mocked(api.getBookFiles).mockResolvedValue(files);
  vi.mocked(api.getPreview).mockResolvedValue(preview);
  vi.mocked(api.getHistory).mockResolvedValue(history);
  vi.mocked(api.getUpdate).mockResolvedValue(release);
  return render(<App />);
}
