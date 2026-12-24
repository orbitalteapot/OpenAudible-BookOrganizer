import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { healthCheck } from '../../../api';
import { BACK_POLL_MS } from '../../../hooks/useRetryWhenBack';
import BookCover, { lookForCoversAgain } from '../BookCover';

vi.mock('../../../api', async (original) => (await import('../../../test/mockApi')).mockApi(original));

const book = (overrides) => ({
  title: 'Leviathan Wakes',
  author: 'James S. A. Corey',
  seriesName: 'The Expanse',
  seriesSequence: '1',
  coverUrl: null,
  ...overrides,
});
const picture = (container) => container.querySelector('img');

describe('BookCover', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    vi.runAllTimers();
    vi.useRealTimers();
  });

  it('binds a book without a picture in cloth, with its title, author and number', () => {
    const { container } = render(<BookCover book={book()} />);

    expect(picture(container)).toBeNull();
    expect(container.textContent).toContain('Leviathan Wakes');
    expect(container.textContent).toContain('James S. A. Corey');
    expect(container.firstChild.style.backgroundColor).toMatch(/--color-cloth-\d/);
    // The title is beside it on the page, so it is not read out twice.
    expect(container.firstChild.getAttribute('aria-hidden')).toBe('true');
  });

  it('is named when the title is not beside it', () => {
    render(<BookCover book={book()} alt="Leviathan Wakes, book 1 of The Expanse" />);

    expect(screen.getByRole('img', { name: 'Leviathan Wakes, book 1 of The Expanse' })).toBeTruthy();
  });

  it('shows the picture once it has loaded, never a broken one', () => {
    const { container } = render(<BookCover book={book({ coverUrl: '/api/books/cover?index=1&v=a' })} />);

    expect(picture(container).className).toContain('opacity-0');
    fireEvent.load(picture(container));
    expect(picture(container).className).toContain('opacity-100');
  });

  it('asks only once for a picture the backend does not have', async () => {
    const missing = book({ coverUrl: '/api/books/cover?index=2&v=a' });
    const { container, unmount } = render(<BookCover book={missing} />);
    await act(async () => fireEvent.error(picture(container)));
    expect(picture(container)).toBeNull();
    unmount();

    // Scrolled out of the list and back in.
    const again = render(<BookCover book={missing} />);
    expect(picture(again.container)).toBeNull();

    // The export was read again, which may well have found it.
    again.rerender(<BookCover book={{ ...missing, coverUrl: '/api/books/cover?index=2&v=b' }} />);
    expect(picture(again.container)).toBeTruthy();
  });

  it('asks again for the missing pictures once there is another source folder, and keeps the others', async () => {
    const [first, second, third] = [21, 22, 23].map((index) => book({ coverUrl: `/api/books/cover?index=${index}&v=a` }));
    const covers = [first, second, third].map((each) => render(<BookCover book={each} />));
    await act(async () => fireEvent.error(picture(covers[0].container)));
    fireEvent.load(picture(covers[1].container));
    const shown = picture(covers[1].container);
    const asked = picture(covers[2].container);
    expect(picture(covers[0].container)).toBeNull();

    act(() => lookForCoversAgain());
    expect(picture(covers[0].container)).toBeTruthy();
    expect(picture(covers[1].container)).toBe(shown);
    expect(shown.className).toContain('opacity-100');
    expect(picture(covers[2].container)).toBe(asked);

    // Still not there, which is remembered again.
    await act(async () => fireEvent.error(picture(covers[0].container)));
    expect(picture(render(<BookCover book={first} />).container)).toBeNull();
  });

  it('asks again for a picture it could not get because the organizer was away', async () => {
    vi.mocked(healthCheck).mockClear().mockResolvedValue(false);
    const books = [3, 4].map((index) => book({ coverUrl: `/api/books/cover?index=${index}&v=a` }));
    const covers = books.map((each) => render(<BookCover book={each} />));
    await act(async () => covers.forEach(({ container }) => fireEvent.error(picture(container))));
    covers.forEach(({ container }) => expect(picture(container)).toBeNull());
    covers.forEach(({ unmount }) => unmount());
    expect(healthCheck).toHaveBeenCalledTimes(1);

    books.forEach((each) => expect(picture(render(<BookCover book={each} />).container)).toBeTruthy());
    vi.mocked(healthCheck).mockResolvedValue(true);
  });

  it('shows the pictures it could not get once the organizer is back, without anyone scrolling', async () => {
    vi.mocked(healthCheck).mockClear().mockResolvedValue(false);
    const address = (index) => `/api/books/cover?index=${index}&v=away`;
    const covers = [5, 6, 7].map((index) => render(<BookCover book={book({ coverUrl: address(index) })} />));
    await act(async () => covers.forEach(({ container }) => fireEvent.error(picture(container))));
    // One of them has come to show another book meanwhile.
    covers[2].rerender(<BookCover book={book({ coverUrl: address(8) })} />);

    await act(() => vi.advanceTimersByTimeAsync(2 * BACK_POLL_MS));
    covers.slice(0, 2).forEach(({ container }) => expect(picture(container)).toBeNull());
    // Asked for all of them together.
    expect(healthCheck).toHaveBeenCalledTimes(3);

    vi.mocked(healthCheck).mockResolvedValue(true);
    await act(() => vi.advanceTimersByTimeAsync(BACK_POLL_MS));
    expect(covers.map(({ container }) => picture(container)?.getAttribute('src'))).toEqual([5, 6, 8].map(address));

    // Away again later, which is waited for again.
    vi.mocked(healthCheck).mockResolvedValueOnce(false);
    await act(async () => fireEvent.error(picture(covers[0].container)));
    expect(picture(covers[0].container)).toBeNull();
    await act(() => vi.advanceTimersByTimeAsync(BACK_POLL_MS));
    expect(picture(covers[0].container)).toBeTruthy();
  });

  it('makes do with a book that has nearly nothing', () => {
    const { container } = render(<BookCover book={{ title: null, author: null, seriesSequence: null }} />);

    expect(container.textContent).toContain('Untitled');
  });

  it('does not stamp a number too long to fit', () => {
    const { container } = render(<BookCover book={book({ seriesSequence: '1, 2, 3 and 4' })} />);

    expect(container.textContent).not.toContain('1, 2, 3');
  });

  it('sets the title small enough for its longest word to stay whole, going by how wide its letters are', () => {
    const size = (title) => {
      const { container, unmount } = render(<BookCover book={book({ title })} />);
      const style = container.querySelector('.cloth-words > span').getAttribute('style');
      unmount();
      return Number(/font-size: ([\d.]+)cqw/.exec(style)[1]);
    };
    // As wide as the browser draws them, in type one unit high.
    expect(size('Greenmantle') * 6.4).toBeLessThan(78);
    expect(size('Emma')).toBe(14);
    expect(size('Mammamammam')).toBeLessThan(size('Illiterally'));
  });
});
