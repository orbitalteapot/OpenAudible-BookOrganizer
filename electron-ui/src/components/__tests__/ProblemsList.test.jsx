import { describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import { ProblemGroups } from '../sort/ProblemsList';

const failed = (book, message) => ({ kind: 'failed', book, message });

describe('ProblemGroups', () => {
  it('says what is wrong with many books once, and names each', () => {
    const noRoom = 'There is not enough room for it.';
    render(
      <ProblemGroups problems={[...['A', 'B', 'C', 'D'].map((book) => failed(book, noRoom)), failed('E', 'In use.'), failed('F', 'In use.')]} />
    );

    const list = screen.getByText(noRoom).closest('li');
    expect(within(list).getAllByRole('listitem').map((item) => item.textContent)).toEqual(['A', 'B', 'C', 'D']);
    expect(screen.getAllByText('In use.')).toHaveLength(2);
  });

  it('puts what is wrong with the whole library first', () => {
    const full = { kind: 'warning', book: 'Destination folder', message: 'The disk is full.', isAboutLibrary: true };
    render(<ProblemGroups problems={[failed('A', 'In use.'), full]} />);

    expect(screen.getAllByRole('heading').map((heading) => heading.textContent)).toEqual(['Your library', 'Could not be copied']);
    expect(screen.queryByText('Destination folder')).toBeNull();
  });
});
