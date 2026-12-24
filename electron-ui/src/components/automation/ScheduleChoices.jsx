import { useId, useRef, useState } from 'react';
import { describeSchedule } from '../../format';
import ScheduleTimes from './ScheduleTimes';

/** The three answers to when books are sorted. The last stands for three modes, told apart inside it. */
const CHOICES = [
  { value: 'off', label: 'Only when I press Start', description: 'Nothing is sorted on its own.' },
  {
    value: 'changes',
    label: 'When new books arrive',
    recommended: true,
    description:
      'Watches the export and the source folder, and sorts a couple of minutes after the last download has finished.',
  },
  { value: 'timed', label: 'On a schedule', description: 'Every few hours, every day or every week.' },
];

const choiceOf = (mode) => (mode === 'off' || mode === 'changes' ? mode : 'timed');

/** A radio button's circle: filled in when chosen, so the choice does not rest on color alone. */
function Dot({ selected }) {
  return (
    <span className="flex h-5 shrink-0 items-center" aria-hidden="true">
      <span
        className={`flex h-4 w-4 items-center justify-center rounded-full border ${selected ? 'border-accent forced-colors:border-[HighlightText]' : 'border-line-strong'}`}
      >
        {/* Forced colors fill the whole chosen button in the highlight color, so the dot takes the text's. */}
        {selected && (
          <span className="h-2 w-2 rounded-full bg-accent forced-color-adjust-none forced-colors:bg-[HighlightText]" />
        )}
      </span>
    </span>
  );
}

/**
 * When books are sorted, as radio cards. Choosing saves at once, and no sort starts because of it.
 *
 * One Tab stop, as any radio group, but the arrows only move between the cards, and Space or Enter
 * chooses: passing over "Only when I press Start" would otherwise turn off running in the background on
 * the way to somewhere else. The arrows are listened for on the buttons rather than the group, because
 * the last card holds fields with uses of their own for them.
 *
 * `disabledReason` keeps everything but "Only when I press Start" from being chosen, and `locked` keeps
 * all of it; the element `describedBy` names says why.
 */
export default function ScheduleChoices({ chosen, timeZone, locked, disabledReason, describedBy, onChange }) {
  const id = useId();
  const buttonRefs = useRef([]);
  const current = CHOICES.findIndex(({ value }) => value === choiceOf(chosen.mode));
  // The card the arrows have moved to without choosing it, which then holds the Tab stop.
  const [visited, setVisited] = useState(null);
  const tabStop = visited ?? current;

  // The schedule left for another choice, so that coming back to it is coming back to the same one.
  const lastTimed = useRef('daily');
  if (choiceOf(chosen.mode) === 'timed') lastTimed.current = chosen.mode;

  const isDisabled = (value) => locked || (Boolean(disabledReason) && value !== 'off');

  const choose = (value) => {
    if (isDisabled(value) || value === choiceOf(chosen.mode)) return;
    onChange({ mode: value === 'timed' ? lastTimed.current : value });
  };

  const handleKeyDown = (event) => {
    const last = CHOICES.length - 1;
    const moves = {
      ArrowDown: tabStop === last ? 0 : tabStop + 1,
      ArrowRight: tabStop === last ? 0 : tabStop + 1,
      ArrowUp: tabStop === 0 ? last : tabStop - 1,
      ArrowLeft: tabStop === 0 ? last : tabStop - 1,
      Home: 0,
      End: last,
    };
    if (!(event.key in moves)) return;
    event.preventDefault();
    setVisited(moves[event.key]);
    buttonRefs.current[moves[event.key]]?.focus();
  };

  return (
    <div
      role="radiogroup"
      aria-label="When should books be sorted?"
      aria-describedby={describedBy}
      aria-disabled={locked || undefined}
      className="space-y-2"
      // Leaving the group hands the Tab stop back to the chosen card.
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget)) setVisited(null);
      }}
    >
      {CHOICES.map(({ value, label, recommended, description }, index) => {
        const selected = index === current;
        const disabled = isDisabled(value);
        const hasFields = selected && value === 'timed' && !locked;

        return (
          <div
            key={value}
            className={[
              'rounded border transition-colors duration-150',
              selected ? 'border-accent ring-1 ring-inset ring-accent' : 'border-line-strong/50',
              selected ? 'bg-accent/10' : !disabled && 'hover:border-line-strong hover:bg-raised',
            ]
              .filter(Boolean)
              .join(' ')}
          >
            <button
              ref={(element) => {
                buttonRefs.current[index] = element;
              }}
              type="button"
              role="radio"
              aria-checked={selected}
              aria-label={label}
              aria-describedby={`${id}-${value}`}
              aria-disabled={disabled || undefined}
              tabIndex={index === tabStop ? 0 : -1}
              onClick={() => choose(value)}
              onKeyDown={handleKeyDown}
              className="flex w-full items-start gap-3 rounded px-4 py-3 text-left aria-disabled:cursor-not-allowed"
            >
              <Dot selected={selected} />
              {/* The chosen card stays readable when it cannot be changed: it says what is in force. */}
              <span className={`min-w-0 ${disabled && !selected ? 'opacity-45' : ''}`}>
                <span className="block text-sm font-semibold text-fg">{label}</span>
                <span id={`${id}-${value}`} className="mt-0.5 block text-xs text-fg-muted">
                  {selected && value === 'timed' ? (
                    `${describeSchedule(chosen)}.`
                  ) : (
                    <>
                      {recommended && 'Recommended for most people. '}
                      {description}
                    </>
                  )}
                </span>
              </span>
            </button>
            {hasFields && <ScheduleTimes chosen={chosen} timeZone={timeZone} onChange={onChange} />}
          </div>
        );
      })}
    </div>
  );
}
