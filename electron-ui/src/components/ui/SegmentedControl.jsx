import { useRef } from 'react';

/**
 * A two-or-more way choice, rendered as a real radiogroup so arrow keys move between options and
 * screen readers announce the selection. Roving tabindex keeps the group a single tab stop.
 *
 * Arrow keys choose as they move, so it is for a choice that is cheap to change (a theme, a speed).
 *
 * `disabled` refuses changes without the disabled attribute, so an option that has focus keeps it
 * while the group is busy saving, and a locked group can still be reached and its hint heard.
 *
 * `iconOnly` shows each option's icon alone, keeping its label as the accessible name and tooltip;
 * `className` lays the group out; by default options that do not fit on one line take another.
 */
export default function SegmentedControl({
  label,
  value,
  options,
  onChange,
  disabled = false,
  describedBy,
  iconOnly = false,
  className = 'flex flex-wrap',
}) {
  const buttonRefs = useRef([]);
  const currentIndex = Math.max(0, options.findIndex((option) => option.value === value));

  const choose = (option) => {
    if (!disabled && option.value !== value) onChange(option.value);
  };

  const moveTo = (index) => {
    choose(options[index]);
    // Focus has to follow. Without this the user is left on the option they moved away from, which
    // now reports aria-checked="false" — so a screen reader announces the deselected option and
    // never names the one that was actually chosen.
    buttonRefs.current[index]?.focus();
  };

  const handleKeyDown = (event) => {
    // The value would not follow, and focus has to stay on the option that is chosen.
    if (disabled) return;

    const { key } = event;

    if (key === 'ArrowRight' || key === 'ArrowDown') {
      event.preventDefault();
      moveTo((currentIndex + 1) % options.length);
    } else if (key === 'ArrowLeft' || key === 'ArrowUp') {
      event.preventDefault();
      moveTo((currentIndex - 1 + options.length) % options.length);
    } else if (key === 'Home') {
      event.preventDefault();
      moveTo(0);
    } else if (key === 'End') {
      event.preventDefault();
      moveTo(options.length - 1);
    }
  };

  return (
    <div
      role="radiogroup"
      aria-label={label}
      aria-describedby={describedBy}
      aria-disabled={disabled || undefined}
      onKeyDown={handleKeyDown}
      // Border, 2px of track and the options add up to the control height, so the group lines up with
      // buttons and inputs beside it. The options take a min-height, not a height: in a vertical
      // group flex-1 would otherwise shrink them to nothing.
      className={`${className} gap-0.5 rounded border border-line-strong/50 bg-surface p-0.5`}
    >
      {options.map((option, index) => {
        const selected = option.value === value;
        const Icon = option.icon;

        return (
          <button
            key={option.value}
            ref={(element) => {
              buttonRefs.current[index] = element;
            }}
            type="button"
            role="radio"
            aria-checked={selected}
            aria-label={iconOnly ? option.label : undefined}
            title={iconOnly ? option.label : undefined}
            tabIndex={index === currentIndex ? 0 : -1}
            aria-disabled={disabled || undefined}
            onClick={() => choose(option)}
            className={[
              'inline-flex min-h-control-inner flex-1 items-center justify-center gap-2 whitespace-nowrap rounded-sm px-2 sm:px-3',
              'text-sm transition-colors duration-150',
              'aria-disabled:cursor-not-allowed aria-disabled:opacity-45',
              // An outline in the accent, not a fill: a page has several of these, and filled they all
              // competed with its one primary button.
              selected
                ? 'bg-accent/10 font-medium text-fg ring-1 ring-inset ring-accent'
                : 'text-fg-muted hover:bg-raised hover:text-fg',
            ].join(' ')}
          >
            {Icon && <Icon size={15} className={`shrink-0 ${selected ? 'text-accent' : ''}`} aria-hidden="true" />}
            {!iconOnly && option.label}
          </button>
        );
      })}
    </div>
  );
}
