import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { FilterChips } from '../FilterChip';
import IconButton from '../IconButton';
import Select from '../Select';

describe('FilterChips', () => {
  it('says which filter is on and how many each would show', () => {
    const onChange = vi.fn();
    render(
      <FilterChips
        label="Show"
        value="all"
        onChange={onChange}
        options={[
          { value: 'all', label: 'All', count: 1204 },
          { value: 'missing', label: 'Not downloaded', count: 4 },
        ]}
      />
    );

    expect(screen.getByRole('button', { name: /^All/ }).getAttribute('aria-pressed')).toBe('true');
    const missing = screen.getByRole('button', { name: /^Not downloaded\s*4$/ });
    expect(missing.getAttribute('aria-pressed')).toBe('false');
    fireEvent.click(missing);
    expect(onChange).toHaveBeenCalledWith('missing');
  });
});

describe('Select', () => {
  it('reports the chosen value', () => {
    const onChange = vi.fn();
    render(
      <Select
        label="Sort by"
        value="title"
        onChange={onChange}
        options={[
          { value: 'title', label: 'Title' },
          { value: 'author', label: 'Author' },
        ]}
      />
    );

    fireEvent.change(screen.getByRole('combobox', { name: 'Sort by' }), { target: { value: 'author' } });
    expect(onChange).toHaveBeenCalledWith('author');
  });
});

describe('IconButton', () => {
  it('is named by its label, and says why it is off instead when it is', () => {
    const Icon = () => <svg />;
    const { rerender } = render(<IconButton icon={Icon} label="Next book" />);
    expect(screen.getByRole('button', { name: 'Next book' }).title).toBe('Next book');

    rerender(<IconButton icon={Icon} label="Next book" disabledReason="This is the last book." />);
    expect(screen.getByRole('button', { name: 'Next book' }).title).toBe('This is the last book.');
  });
});
