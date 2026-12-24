import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import Button from '../Button';
import Menu from '../Menu';

function renderMenu(onSelect = vi.fn()) {
  const items = ['System', 'Light', 'Dark'].map((label) => ({
    value: label,
    label,
    checked: label === 'Light',
    onSelect: () => onSelect(label),
  }));
  render(<Menu label="Theme" items={items} renderButton={(props) => <Button {...props}>Theme</Button>} />);
  const button = screen.getByRole('button', { name: 'Theme' });
  fireEvent.click(button);
  return { button, onSelect, item: (name) => screen.getByRole('menuitemradio', { name }) };
}

describe('Menu', () => {
  it('opens on the chosen option and marks it', () => {
    const { button, item } = renderMenu();

    expect(button.getAttribute('aria-expanded')).toBe('true');
    expect(document.activeElement).toBe(item('Light'));
    expect(item('Light').getAttribute('aria-checked')).toBe('true');
    expect(item('Dark').getAttribute('aria-checked')).toBe('false');
  });

  it('moves with the arrows, round the ends, and by first letter', () => {
    const { item } = renderMenu();

    fireEvent.keyDown(item('Light'), { key: 'ArrowDown' });
    expect(document.activeElement).toBe(item('Dark'));
    fireEvent.keyDown(item('Dark'), { key: 'ArrowDown' });
    expect(document.activeElement).toBe(item('System'));
    fireEvent.keyDown(item('System'), { key: 'd' });
    expect(document.activeElement).toBe(item('Dark'));
  });

  it('chooses, closes and hands focus back to its button', () => {
    const { button, item, onSelect } = renderMenu();

    fireEvent.click(item('Dark'));

    expect(onSelect).toHaveBeenCalledWith('Dark');
    expect(screen.queryByRole('menu')).toBeNull();
    expect(document.activeElement).toBe(button);
  });

  it('closes on a press elsewhere without choosing', () => {
    const { onSelect } = renderMenu();

    fireEvent.pointerDown(document.body);

    expect(screen.queryByRole('menu')).toBeNull();
    expect(onSelect).not.toHaveBeenCalled();
  });
});
