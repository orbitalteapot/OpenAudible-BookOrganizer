import { useId, useLayoutEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { Check } from 'lucide-react';

const GAP = 4;
const EDGE = 8;

/** Where the list goes: under the button where there is room, else above it, and never off the window. */
function placeBeside(button, list) {
  const at = button.getBoundingClientRect();
  const { offsetWidth: width, offsetHeight: height } = list;
  const below = at.bottom + GAP;
  const top = below + height + EDGE <= window.innerHeight ? below : at.top - GAP - height;
  const left = Math.min(at.left, window.innerWidth - width - EDGE);
  return { top: Math.max(EDGE, top), left: Math.max(EDGE, left) };
}

/**
 * A button that opens a short list. `items` are `{ value, label, icon?, checked?, onSelect }`: with
 * `checked` given they are the options of one choice and the chosen one is ticked, without it they are
 * plain commands.
 *
 * `renderButton(props)` draws the button and must spread the props on it, `ref` included. Arrow keys,
 * Home, End and the first letter move through the list; Escape, Tab or a press elsewhere close it, and
 * focus goes back to the button.
 */
export default function Menu({ label, items, renderButton }) {
  const [open, setOpen] = useState(false);
  const [position, setPosition] = useState(null);
  const buttonRef = useRef(null);
  const listRef = useRef(null);
  const id = useId();

  const close = () => {
    setOpen(false);
    setPosition(null);
    buttonRef.current?.focus();
  };

  // Measured and placed before it is painted, then focused: a hidden element cannot take focus.
  useLayoutEffect(() => {
    if (open) setPosition(placeBeside(buttonRef.current, listRef.current));
  }, [open]);

  useLayoutEffect(() => {
    if (!position) return undefined;
    const list = listRef.current;
    (list.querySelector('[aria-checked="true"]') ?? list.querySelector('[role^="menuitem"]'))?.focus();

    const dismiss = () => {
      setOpen(false);
      setPosition(null);
    };
    // The button's own click closes it; a press on it must not do so first and have the click open it.
    const dismissOutside = ({ target }) => {
      if (!list.contains(target) && !buttonRef.current?.contains(target)) dismiss();
    };
    document.addEventListener('pointerdown', dismissOutside, true);
    // It would otherwise be left behind when the page under it scrolls or changes size.
    document.addEventListener('scroll', dismissOutside, true);
    window.addEventListener('resize', dismiss);
    return () => {
      document.removeEventListener('pointerdown', dismissOutside, true);
      document.removeEventListener('scroll', dismissOutside, true);
      window.removeEventListener('resize', dismiss);
    };
  }, [position]);

  const handleKeyDown = (event) => {
    const options = [...listRef.current.querySelectorAll('[role^="menuitem"]')];
    const current = options.indexOf(document.activeElement);
    const { key } = event;

    if (key === 'Escape' || key === 'Tab') {
      // Marked as dealt with, so a dialog the menu is in does not close as well.
      event.preventDefault();
      close();
    } else if (key === 'ArrowDown' || key === 'ArrowUp') {
      event.preventDefault();
      const step = key === 'ArrowDown' ? 1 : -1;
      options[(current + step + options.length) % options.length].focus();
    } else if (key === 'Home' || key === 'End') {
      event.preventDefault();
      options.at(key === 'Home' ? 0 : -1).focus();
    } else if (key.length === 1 && /\S/.test(key)) {
      const following = [...options.slice(current + 1), ...options.slice(0, current + 1)];
      following.find((option) => option.textContent.toLowerCase().startsWith(key.toLowerCase()))?.focus();
    }
  };

  return (
    <>
      {renderButton({
        ref: buttonRef,
        'aria-haspopup': 'menu',
        'aria-expanded': open,
        'aria-controls': open ? id : undefined,
        onClick: () => (open ? close() : setOpen(true)),
      })}
      {open &&
        createPortal(
          <ul
            ref={listRef}
            id={id}
            role="menu"
            aria-label={label}
            onKeyDown={handleKeyDown}
            style={position ?? { top: 0, left: 0, visibility: 'hidden' }}
            className="fixed z-50 min-w-40 rounded border border-line-strong/40 bg-surface p-1 shadow-overlay"
          >
            {items.map(({ value, label: text, icon: Icon, checked, onSelect }) => (
              <li key={value} role="none">
                <button
                  type="button"
                  role={checked === undefined ? 'menuitem' : 'menuitemradio'}
                  aria-checked={checked}
                  tabIndex={-1}
                  onClick={() => {
                    close();
                    onSelect();
                  }}
                  className="flex min-h-control-inner w-full items-center gap-3 rounded-sm px-2 text-left text-sm text-fg hover:bg-raised focus-visible:bg-raised focus-visible:outline-offset-[-2px]"
                >
                  {Icon && <Icon size={16} className="shrink-0 text-fg-muted" aria-hidden="true" />}
                  <span className="flex-1 whitespace-nowrap">{text}</span>
                  {checked !== undefined && (
                    <Check size={15} className={`shrink-0 text-accent ${checked ? '' : 'invisible'}`} aria-hidden="true" />
                  )}
                </button>
              </li>
            ))}
          </ul>,
          document.body
        )}
    </>
  );
}
