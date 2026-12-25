import { describe, expect, it } from 'vitest';
import { parseReleaseNotes } from './releaseNotes';

describe('release notes', () => {
  it('are points and paragraphs, with their broken lines joined', () => {
    const notes = [
      "What's new",
      '',
      '• Covers are copied, see the guide',
      '  and details files too',
      '• Faster previews',
      '',
      'Thanks to everyone',
      'who reported problems.',
    ].join('\n');

    expect(parseReleaseNotes(notes)).toEqual([
      { kind: 'text', text: "What's new" },
      { kind: 'point', text: 'Covers are copied, see the guide and details files too' },
      { kind: 'point', text: 'Faster previews' },
      { kind: 'text', text: 'Thanks to everyone who reported problems.' },
    ]);
  });

  it('keep whatever is in them as text', () => {
    expect(parseReleaseNotes('<img src=x onerror=alert(1)>')).toEqual([
      { kind: 'text', text: '<img src=x onerror=alert(1)>' },
    ]);
    expect(parseReleaseNotes(null)).toEqual([]);
  });
});
