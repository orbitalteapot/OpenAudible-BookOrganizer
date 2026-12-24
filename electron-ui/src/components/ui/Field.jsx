import { forwardRef, useId, useLayoutEffect, useRef } from 'react';
import Button from './Button';
import StatusDot from './StatusDot';

/**
 * A labelled control. The label is bound to the control by id rather than by wrapping, so the
 * control can sit beside a button in the same row.
 *
 * Set `group` when the child is a composite (a radiogroup, say) rather than a single form control:
 * a <label for> pointing at a group is not a valid association, and the group carries its own
 * accessible name instead.
 *
 * `description` says what the setting is for, under the label; `hint` says how it stands (a status,
 * why it is disabled), under the control.
 *
 * `children(id, describedBy)`: the control takes `id` and puts `describedBy` in its aria-describedby,
 * so the description and the hint are read out with it. `describedBy` is undefined when there is
 * neither.
 */
export function Field({ label, description, hint, group = false, children, className = '' }) {
  const id = useId();
  const descriptionId = description ? `${id}-description` : undefined;
  const hintId = hint ? `${id}-hint` : undefined;
  const describedBy = [descriptionId, hintId].filter(Boolean).join(' ') || undefined;

  return (
    <div className={className}>
      {group ? (
        <span className="mb-1.5 block text-sm font-medium text-fg">{label}</span>
      ) : (
        <label htmlFor={id} className="mb-1.5 block text-sm font-medium text-fg">
          {label}
        </label>
      )}
      {description && (
        <p id={descriptionId} className="-mt-1 mb-2 text-xs text-fg-subtle">
          {description}
        </p>
      )}
      {children(id, describedBy)}
      {hint && (
        <div id={hintId} className="mt-2 text-xs text-fg-subtle">
          {hint}
        </div>
      )}
    </div>
  );
}

/**
 * A read-only path display with an optional leading icon.
 *
 * The end of a path is the part that identifies it, so the field is scrolled to its end rather
 * than showing the first few characters of a long home directory. Scrolling rather than
 * `direction: rtl`, which does keep the tail in view but reorders the leading separator to the
 * wrong end, rendering "/home/me/books.csv" as "home/me/books.csv/".
 */
export function PathInput({ id, value, placeholder, icon: Icon, invalid = false, describedBy }) {
  const inputRef = useRef(null);

  useLayoutEffect(() => {
    const input = inputRef.current;
    if (input) input.scrollLeft = input.scrollWidth;
  }, [value]);

  return (
    <div className="relative min-w-0 flex-1">
      {Icon && (
        <Icon
          size={15}
          aria-hidden="true"
          className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-fg-subtle"
        />
      )}
      <input
        ref={inputRef}
        id={id}
        type="text"
        readOnly
        value={value ?? ''}
        placeholder={placeholder}
        aria-invalid={invalid || undefined}
        aria-describedby={describedBy}
        title={value || undefined}
        className={[
          'h-control w-full rounded border bg-surface pr-3 text-sm text-fg',
          'placeholder:text-fg-subtle',
          Icon ? 'pl-9' : 'pl-3',
          invalid ? 'border-critical' : 'border-line-strong/60',
        ].join(' ')}
      />
    </div>
  );
}

/**
 * A file or folder the app works with: what it is for, the path in use, how it stands, and a button to
 * choose another.
 *
 * `status` is `{ tone, text }` as `describePath` gives it. Without `onBrowse` there is no button, for a
 * page that cannot choose paths. `browseBlockedReason` keeps the button but says why it is off, and
 * `browseLabel` names it for screen readers, since every row's button reads "Browse".
 */
export function PathField({
  label,
  description,
  icon,
  value,
  placeholder = 'Not set',
  status,
  onBrowse,
  browseLabel,
  browseBlockedReason,
  className = '',
}) {
  return (
    <Field
      label={label}
      description={description}
      hint={status && <StatusDot tone={status.tone}>{status.text}</StatusDot>}
      className={className}
    >
      {(id, describedBy) => (
        <div className="flex gap-2">
          <PathInput
            id={id}
            icon={icon}
            value={value}
            placeholder={placeholder}
            invalid={status?.tone === 'critical'}
            describedBy={describedBy}
          />
          {onBrowse && (
            <Button disabledReason={browseBlockedReason} onClick={onBrowse} aria-label={browseLabel}>
              Browse
            </Button>
          )}
        </div>
      )}
    </Field>
  );
}

export const TextInput = forwardRef(function TextInput({ id, icon: Icon, className = '', ...props }, ref) {
  return (
    <div className={`relative ${className}`}>
      {Icon && (
        <Icon
          size={15}
          aria-hidden="true"
          className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-fg-subtle"
        />
      )}
      <input
        ref={ref}
        id={id}
        className={[
          'h-control w-full rounded border border-line-strong/60 bg-surface pr-3 text-sm text-fg',
          'placeholder:text-fg-subtle',
          Icon ? 'pl-9' : 'pl-3',
        ].join(' ')}
        {...props}
      />
    </div>
  );
});
