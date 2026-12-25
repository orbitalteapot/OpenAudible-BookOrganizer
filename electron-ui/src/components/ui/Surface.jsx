import { AlertCircle, CheckCircle2, Info } from 'lucide-react';

/**
 * The look of every panel: hairline border, and in light mode a soft shadow. No blur or glow. For
 * containers that cannot be a Card because they lay out their own inside, such as the book table.
 */
export const PANEL = 'rounded-lg border border-line bg-surface shadow-card';

/** A titled panel. */
export function Card({ title, titleRef, description, actions, children, className = '', bodyClassName = '' }) {
  return (
    <section className={`flex min-h-0 flex-col ${PANEL} ${className}`}>
      {(title || actions) && (
        <header className="flex items-start justify-between gap-4 px-5 pt-5">
          <div className="min-w-0">
            {/* `titleRef` makes the heading a place focus can be moved to, though not a Tab stop. */}
            {title && (
              <h2 ref={titleRef} tabIndex={titleRef ? -1 : undefined} className="text-lg font-semibold text-fg">
                {title}
              </h2>
            )}
            {description && <p className="mt-0.5 text-sm text-fg-muted">{description}</p>}
          </div>
          {actions && <div className="flex shrink-0 items-center gap-2">{actions}</div>}
        </header>
      )}
      <div className={`min-h-0 flex-1 p-5 ${title || actions ? 'pt-4' : ''} ${bodyClassName}`}>{children}</div>
    </section>
  );
}

const BANNER_TONES = {
  critical: { icon: AlertCircle, frame: 'border-critical/40 bg-critical/10', glyph: 'text-critical' },
  caution: { icon: Info, frame: 'border-caution/40 bg-caution/10', glyph: 'text-caution' },
  positive: { icon: CheckCircle2, frame: 'border-positive/40 bg-positive/10', glyph: 'text-positive' },
  neutral: { icon: Info, frame: 'border-line bg-raised', glyph: 'text-fg-muted' },
};

/**
 * An inline message. Every tone carries an icon as well as a color, so the meaning survives for
 * anyone who cannot distinguish the hues. `neutral` is for something worth knowing that is neither
 * good nor bad news. `actions` are buttons that answer the message, beside it where there is room.
 *
 * The tone colors the icon, border and tint; the text stays in the body color. Status colors
 * clear 4.5:1 on the plain grounds but not on their own tint in light mode, and a message is
 * worth reading in full.
 *
 * A banner is announced when it appears. `live={false}` is for one that shows a stored state
 * something else already announced: it would otherwise be read again whenever its page opens.
 */
export function Banner({ tone = 'critical', live = true, actions, children, className = '' }) {
  const { icon: Icon, frame, glyph } = BANNER_TONES[tone] ?? BANNER_TONES.critical;

  return (
    <div
      role={live ? (tone === 'critical' ? 'alert' : 'status') : undefined}
      className={`flex flex-wrap items-center gap-x-4 gap-y-2 rounded border px-3 py-2 text-left text-sm text-fg ${frame} ${className}`}
    >
      <span className="flex min-w-0 flex-1 basis-60 items-start gap-2">
        <span className={`flex h-[1lh] shrink-0 items-center ${glyph}`}>
          <Icon size={16} aria-hidden="true" />
        </span>
        <span className="min-w-0 break-words">{children}</span>
      </span>
      {actions && <span className="flex shrink-0 flex-wrap items-center gap-2">{actions}</span>}
    </div>
  );
}

/**
 * What a page shows before it has anything to show: what is missing, and in `children` what to do
 * about it. `figure` is a picture above the title, in place of an `icon`. `titleRef` makes the heading
 * a place focus can be moved to (not a Tab stop), and `titleProps` go on it, such as a focus fallback's.
 */
export function EmptyState({ icon: Icon, figure, title, titleRef, titleProps, description, children }) {
  return (
    <div className="flex flex-1 items-center justify-center px-2 py-8">
      <div className="flex max-w-md flex-col items-center text-center">
        {figure ?? (Icon && <Icon size={30} strokeWidth={1.5} className="text-accent" aria-hidden="true" />)}
        <h2 ref={titleRef} tabIndex={titleRef ? -1 : undefined} className="title mt-4 text-xl" {...titleProps}>
          {title}
        </h2>
        {description && <p className="mt-2 max-w-full break-words text-base text-fg-muted">{description}</p>}
        {children && <div className="mt-6 flex w-full flex-col items-center gap-3">{children}</div>}
      </div>
    </div>
  );
}

const STAT_TONES = {
  default: 'text-fg',
  accent: 'text-accent',
  positive: 'text-positive',
  caution: 'text-caution',
  critical: 'text-critical',
};

/** One number with its label. Muted when zero so the eye lands on what actually happened. */
export function Stat({ label, value, tone = 'default' }) {
  const isZero = value === 0;

  return (
    <div className="min-w-0">
      <p className={`tabular truncate text-xl font-semibold ${isZero ? 'text-fg-subtle' : STAT_TONES[tone]}`}>
        {typeof value === 'number' ? value.toLocaleString() : value}
      </p>
      <p className="truncate text-xs text-fg-muted">{label}</p>
    </div>
  );
}

const FILLS = {
  brass: 'bg-brass',
  accent: 'bg-accent',
  positive: 'bg-positive',
  caution: 'bg-caution',
  critical: 'bg-critical',
};

/**
 * How far something has come. `brass` is for a sort that is running; the others say how it ended.
 * `indeterminate` is for work whose size is not known yet: the bar moves without claiming a number.
 */
export function ProgressBar({ value, tone = 'accent', label, indeterminate = false }) {
  const clamped = Math.max(0, Math.min(100, value || 0));

  return (
    <div
      role="progressbar"
      aria-valuenow={indeterminate ? undefined : Math.round(clamped)}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-label={label}
      className="h-1.5 w-full overflow-hidden rounded-full bg-line"
    >
      {/* Forced colors would drop the fill, leaving no bar at all; the system highlight keeps it. */}
      <div
        className={[
          'h-full rounded-full forced-color-adjust-none forced-colors:bg-[Highlight]',
          indeterminate ? 'w-1/3 animate-indeterminate' : 'transition-[width] duration-300 ease-out',
          FILLS[tone],
        ].join(' ')}
        style={indeterminate ? undefined : { width: `${clamped}%` }}
      />
    </div>
  );
}
