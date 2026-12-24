import { useRef, useState } from 'react';
import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import Button from '../Button';
import Dialog, { Drawer } from '../Dialog';
import Menu from '../Menu';

function Page({ onClose = vi.fn(), openerGoes = false }) {
  const [open, setOpen] = useState(false);
  const headingRef = useRef(null);
  const close = () => {
    onClose();
    setOpen(false);
  };

  return (
    <>
      <div data-app-content data-testid="page">
        <h1 ref={headingRef} tabIndex={-1}>
          History
        </h1>
        {!(open && openerGoes) && <Button onClick={() => setOpen(true)}>Clear…</Button>}
      </div>
      <Dialog
        open={open}
        onClose={close}
        title="Clear the history?"
        description="Your books are not touched."
        returnFocusRef={headingRef}
        footer={
          <>
            <Button onClick={close}>Keep it</Button>
            <Button variant="danger">Clear</Button>
          </>
        }
      />
    </>
  );
}

const openDialog = () => {
  const opener = screen.getByRole('button', { name: 'Clear…' });
  opener.focus();
  fireEvent.click(opener);
  return screen.getByRole('dialog', { name: 'Clear the history?' });
};

describe('Dialog', () => {
  it('takes focus, says what it is, and puts the page behind it out of reach', () => {
    render(<Page />);
    const dialog = openDialog();

    expect(document.activeElement).toBe(dialog);
    expect(document.getElementById(dialog.getAttribute('aria-describedby')).textContent).toBe('Your books are not touched.');
    expect(screen.getByTestId('page').inert).toBe(true);
  });

  it('keeps Tab inside, round both ends', () => {
    render(<Page />);
    const dialog = openDialog();
    const close = screen.getByRole('button', { name: 'Close' });
    const last = screen.getByRole('button', { name: 'Clear' });

    // From the dialog itself, backwards: it must not go to the page.
    fireEvent.keyDown(dialog, { key: 'Tab', shiftKey: true });
    expect(document.activeElement).toBe(last);
    fireEvent.keyDown(last, { key: 'Tab' });
    expect(document.activeElement).toBe(close);
  });

  it('closes on Escape and gives focus and the page back', () => {
    const onClose = vi.fn();
    render(<Page onClose={onClose} />);
    openDialog();

    fireEvent.keyDown(document.activeElement, { key: 'Escape' });

    expect(onClose).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Clear…' }));
    expect(screen.getByTestId('page').inert).toBe(false);
  });

  it('closes on a press outside, but not on one inside it', () => {
    render(<Page />);
    const dialog = openDialog();

    fireEvent.pointerDown(dialog);
    expect(screen.queryByRole('dialog')).toBeTruthy();
    fireEvent.pointerDown(dialog.parentElement, { button: 0 });
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('gives focus to the fallback when the control that opened it is gone', () => {
    // The opener is taken off the page while the dialog is up, as a row scrolled out of a list is.
    render(<Page openerGoes />);
    openDialog();

    fireEvent.keyDown(document.activeElement, { key: 'Escape' });

    expect(document.activeElement).toBe(screen.getByRole('heading', { name: 'History' }));
  });

  it('closes only the one on top when two are open', () => {
    const closeDrawer = vi.fn();
    const closeDialog = vi.fn();
    render(
      <>
        <Drawer open onClose={closeDrawer} title="Dune">
          <p>Frank Herbert</p>
        </Drawer>
        <Dialog open onClose={closeDialog} title="Sure?" />
      </>
    );

    expect(screen.getByRole('dialog', { name: 'Dune' }).inert).toBe(true);
    fireEvent.keyDown(document.activeElement, { key: 'Escape' });
    expect(closeDialog).toHaveBeenCalledTimes(1);
    expect(closeDrawer).not.toHaveBeenCalled();
  });

  it('stays open when Escape closes a menu inside it', () => {
    const onClose = vi.fn();
    render(
      <Drawer open onClose={onClose} title="Dune">
        <Menu
          label="Sort by"
          items={[{ value: 'title', label: 'Title', onSelect: vi.fn() }]}
          renderButton={(props) => <Button {...props}>Sort by</Button>}
        />
      </Drawer>
    );

    fireEvent.click(screen.getByRole('button', { name: 'Sort by' }));
    fireEvent.keyDown(screen.getByRole('menuitem', { name: 'Title' }), { key: 'Escape' });

    expect(screen.queryByRole('menu')).toBeNull();
    expect(onClose).not.toHaveBeenCalled();
  });
});
