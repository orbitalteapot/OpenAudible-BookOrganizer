import { forwardRef, useId } from 'react';
import { Loader2 } from 'lucide-react';

// Every variant carries a border, transparent where there is nothing to outline: forced-colors mode
// paints every border in the system text color, which is then the only thing outlining the button.
const VARIANTS = {
  primary: 'border-transparent bg-accent font-semibold text-accent-fg hover:bg-accent-hover',
  secondary: 'border-line-strong/50 bg-surface font-medium text-fg hover:border-line-strong hover:bg-raised',
  ghost: 'border-transparent font-medium text-fg-muted hover:bg-raised hover:text-fg',
  danger: 'border-transparent bg-critical-solid font-semibold text-critical-solid-fg hover:bg-critical-solid/90',
};

/**
 * The only button in the app. Every variant is the same height so buttons, inputs and selects
 * sit on one line without per-site padding overrides.
 *
 * One `primary` per view, for the thing the page is for; `secondary` for the rest; `ghost` where a row
 * of outlines would be noise (toolbars, a dialog's Close); `danger` only for the button that confirms
 * something being deleted.
 *
 * `disabledReason` disables the button and says why. Unlike `disabled`, it keeps the button
 * focusable (aria-disabled), so keyboard and screen-reader users can land on it and hear the
 * reason instead of finding the control silently missing from the tab order. When the page already
 * shows the reason, pass that element's id as `reasonId` and the button points at it instead of
 * carrying a hidden copy of its own.
 *
 * `loading` refuses clicks the same way, and marks the button busy: it keeps focus while its action
 * runs, rather than dropping it back to the top of the page the moment Enter is pressed.
 */
const Button = forwardRef(function Button(
  {
    variant = 'secondary',
    icon: Icon,
    loading = false,
    disabled = false,
    disabledReason,
    reasonId: shownReasonId,
    children,
    className = '',
    type = 'button',
    title,
    onClick,
    'aria-describedby': describedBy,
    ...props
  },
  ref
) {
  const ownReasonId = useId();
  const iconOnly = !children;
  const blocked = Boolean(disabledReason);
  const inactive = blocked || loading;
  const reasonId = shownReasonId ?? ownReasonId;

  return (
    <>
      <button
        ref={ref}
        type={type}
        disabled={disabled}
        aria-disabled={inactive || undefined}
        aria-busy={loading || undefined}
        aria-describedby={[blocked && reasonId, describedBy].filter(Boolean).join(' ') || undefined}
        title={disabledReason ?? title}
        onClick={inactive ? undefined : onClick}
        className={[
          'inline-flex h-control shrink-0 items-center justify-center gap-2 whitespace-nowrap rounded border',
          'text-sm transition-colors duration-150',
          'disabled:cursor-not-allowed disabled:opacity-45',
          'aria-disabled:cursor-not-allowed aria-disabled:opacity-45',
          iconOnly ? 'w-control' : 'px-3',
          VARIANTS[variant],
          className,
        ].join(' ')}
        {...props}
      >
        {loading ? (
          <Loader2 size={16} className="shrink-0 animate-spin" aria-hidden="true" />
        ) : (
          Icon && <Icon size={16} className="shrink-0" aria-hidden="true" />
        )}
        {children}
      </button>
      {/* Outside the button, or it would become part of the button's name. */}
      {blocked && !shownReasonId && (
        <span id={reasonId} hidden>
          {disabledReason}
        </span>
      )}
    </>
  );
});

export default Button;
