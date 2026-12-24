import { forwardRef } from 'react';
import { ChevronDown } from 'lucide-react';

/**
 * A choice from a list too long or too minor for a SegmentedControl. The platform's own <select>, so
 * its list opens the way the person's system opens lists, on a phone included.
 *
 * `options` are `{ value, label }`; `onChange` gets the value. Name it with `label`, or, inside a Field,
 * with the Field's `id`. `icon` says what kind of choice it is when the value alone does not.
 */
const Select = forwardRef(function Select(
  { id, label, value, options, onChange, icon: Icon, disabled = false, describedBy, className = '' },
  ref
) {
  return (
    <div className={`relative min-w-0 ${className}`}>
      {Icon && (
        <Icon
          size={15}
          aria-hidden="true"
          className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-fg-subtle"
        />
      )}
      <select
        ref={ref}
        id={id}
        aria-label={label}
        title={label}
        aria-describedby={describedBy}
        value={value}
        disabled={disabled}
        onChange={(event) => onChange(event.target.value)}
        className={[
          'h-control w-full cursor-pointer appearance-none truncate rounded border border-line-strong/50 bg-surface pr-8',
          'text-sm font-medium text-fg transition-colors duration-150 hover:border-line-strong hover:bg-raised',
          'disabled:cursor-not-allowed disabled:opacity-45',
          Icon ? 'pl-9' : 'pl-3',
        ].join(' ')}
      >
        {options.map((option) => (
          <option key={option.value} value={option.value} className="bg-surface text-fg">
            {option.label}
          </option>
        ))}
      </select>
      <ChevronDown
        size={15}
        aria-hidden="true"
        className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-fg-subtle"
      />
    </div>
  );
});

export default Select;
