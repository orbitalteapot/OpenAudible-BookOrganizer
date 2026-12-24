import { useId, useState } from 'react';
import { formatServerTime, INTERVAL_UNITS, splitInterval, WEEKDAYS } from '../../format';
import { useDraft } from '../../hooks';
import { Field, TextInput } from '../ui/Field';
import SegmentedControl from '../ui/SegmentedControl';
import Select from '../ui/Select';

/** Read after the word "Every" above them, which keeps the three on one line on a phone. */
const FREQUENCIES = [
  { value: 'interval', label: 'Few hours' },
  { value: 'daily', label: 'Day' },
  { value: 'weekly', label: 'Week' },
];

const CUSTOM = 'custom';
const INTERVALS = [
  { value: '360', label: '6 hours' },
  { value: '720', label: '12 hours' },
  { value: CUSTOM, label: 'Custom' },
];

// The backend's lower limit: sorting more often only wears the disks.
const SHORTEST_MINUTES = 15;
const LONGEST_MINUTES = 365 * 1440;

const isTime = (value) => /^\d\d:\d\d$/.test(value);

/** Saves on Enter and puts back what is saved on Escape, for a field that holds a draft. */
const draftKeys =
  ({ finish, discard }) =>
  (event) => {
    if (event.key === 'Enter') finish();
    else if (event.key === 'Escape') discard();
  };

function TimeField({ time, timeZone, onChange }) {
  const [value, setValue, draft] = useDraft(time, (next) => onChange({ time: next }), isTime);
  const serverTime = formatServerTime(timeZone);

  return (
    <Field label="Time" hint={serverTime && `By the server's clock (${timeZone}), where it is ${serverTime} now.`}>
      {(id, describedBy) => (
        <TextInput
          id={id}
          type="time"
          aria-describedby={describedBy}
          value={value}
          onChange={(event) => setValue(event.target.value)}
          onKeyDown={draftKeys(draft)}
          // Half a time is not one, and there is nothing to correct in it: back to the one in force.
          onBlur={() => (isTime(value) ? draft.finish() : draft.discard())}
          className="tabular w-32"
        />
      )}
    </Field>
  );
}

/** An amount and its unit as one value, "6 hour", since neither means anything without the other. */
const toMinutes = (interval) => {
  const [amount, unit] = interval.split(' ');
  return amount === '' ? NaN : Number(amount) * INTERVAL_UNITS.find(({ value }) => value === unit).minutes;
};
const isInterval = (interval) => {
  const minutes = toMinutes(interval);
  return Number.isInteger(minutes) && minutes >= SHORTEST_MINUTES && minutes <= LONGEST_MINUTES;
};

function CustomInterval({ intervalMinutes, onChange }) {
  const { amount: savedAmount, unit: savedUnit } = splitInterval(intervalMinutes);
  const [value, setValue, draft] = useDraft(
    `${savedAmount} ${savedUnit}`,
    (next) => onChange({ intervalMinutes: toMinutes(next) }),
    isInterval
  );
  const [amount, unit] = value.split(' ');
  // Not while the box is empty, which it is on the way to every new number.
  const isInvalid = amount !== '' && !isInterval(value);
  const errorId = useId();

  return (
    <div role="group" aria-label="Custom time between sorts">
      <div
        className="flex items-center gap-2"
        // The two are one value: moving from the number to its unit is not leaving it.
        onBlur={(event) => {
          if (event.currentTarget.contains(event.relatedTarget)) return;
          if (amount === '') draft.discard();
          else draft.finish();
        }}
      >
        <span className="text-sm text-fg-muted" aria-hidden="true">
          Every
        </span>
        <TextInput
          type="number"
          inputMode="decimal"
          min="1"
          step="any"
          aria-label="Amount"
          aria-invalid={isInvalid || undefined}
          aria-describedby={isInvalid ? errorId : undefined}
          value={amount}
          onChange={(event) => setValue(`${event.target.value} ${unit}`)}
          onKeyDown={draftKeys(draft)}
          className="tabular w-24"
        />
        <Select
          label="Unit"
          value={unit}
          options={INTERVAL_UNITS}
          onChange={(next) => setValue(`${amount} ${next}`)}
          className="w-32"
        />
      </div>
      <p id={errorId} role="status" className="text-xs text-critical">
        {isInvalid && <span className="mt-2 block">Choose between 15 minutes and 365 days.</span>}
      </p>
    </div>
  );
}

function IntervalField({ intervalMinutes, onChange }) {
  const [customOpen, setCustomOpen] = useState(false);
  const preset = INTERVALS.find(({ value }) => value === String(intervalMinutes));
  const isCustom = customOpen || !preset;

  return (
    <div className="space-y-3">
      <Field label="Time between sorts" group>
        {() => (
          <SegmentedControl
            label="Time between sorts"
            value={isCustom ? CUSTOM : preset.value}
            options={INTERVALS}
            className="flex max-w-sm flex-wrap"
            onChange={(value) => {
              setCustomOpen(value === CUSTOM);
              // The same one again when it was only looked away from, which is no change.
              if (value !== CUSTOM && Number(value) !== intervalMinutes) onChange({ intervalMinutes: Number(value) });
            }}
          />
        )}
      </Field>
      {isCustom && <CustomInterval intervalMinutes={intervalMinutes} onChange={onChange} />}
    </div>
  );
}

/** How often, and at what time: the part of the page only a schedule by the clock needs. */
export default function ScheduleTimes({ chosen, timeZone, onChange }) {
  const { mode, intervalMinutes, time, day } = chosen;

  const chooseFrequency = (next) => {
    // What the settings start out with is a whole day, which "every few hours" is not asking for.
    const isWholeDay = next === 'interval' && intervalMinutes === 1440;
    onChange(isWholeDay ? { mode: next, intervalMinutes: 360 } : { mode: next });
  };

  return (
    <div className="space-y-4 px-4 pb-4 sm:pl-11">
      <Field label="Every" group>
        {() => (
          <SegmentedControl
            label="Every"
            value={mode}
            options={FREQUENCIES}
            className="flex max-w-sm flex-wrap"
            onChange={chooseFrequency}
          />
        )}
      </Field>
      {mode === 'interval' ? (
        <IntervalField intervalMinutes={intervalMinutes} onChange={onChange} />
      ) : (
        <div className="flex flex-wrap gap-3">
          {mode === 'weekly' && (
            <Field label="Day" className="min-w-32 max-w-40 flex-1">
              {(id) => (
                <Select id={id} value={day} options={WEEKDAYS} onChange={(next) => onChange({ day: next })} />
              )}
            </Field>
          )}
          <TimeField time={time} timeZone={timeZone} onChange={onChange} />
        </div>
      )}
    </div>
  );
}
