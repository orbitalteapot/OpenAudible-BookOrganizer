/**
 * One filter, on or off. `count` is how many it would show. A toggle button rather than a tab: it
 * narrows the list below it, and does not swap one panel for another.
 */
export function FilterChip({ selected, onClick, count, disabled = false, children }) {
  return (
    <button
      type="button"
      aria-pressed={selected}
      disabled={disabled}
      onClick={onClick}
      className={[
        'inline-flex h-control-inner shrink-0 items-center gap-2 whitespace-nowrap rounded border px-3 text-sm',
        'transition-colors duration-150 disabled:cursor-not-allowed disabled:opacity-45',
        selected
          ? 'border-accent bg-accent/10 font-medium text-fg'
          : 'border-line text-fg-muted hover:border-line-strong/60 hover:text-fg',
      ].join(' ')}
    >
      {children}
      {count !== undefined && (
        <span className={`tabular text-xs font-normal ${selected ? 'text-fg-muted' : 'text-fg-subtle'}`}>
          {count.toLocaleString()}
        </span>
      )}
    </button>
  );
}

/**
 * A row of filters of which one is always on ("All" and its parts). `options` are
 * `{ value, label, count?, disabled? }`. It scrolls sideways when it does not fit, rather than wrapping
 * and pushing the list down; the padding keeps the focus outline from being cut off by that.
 */
export function FilterChips({ label, value, options, onChange, className = '' }) {
  return (
    <div role="group" aria-label={label} className={`-m-1 flex gap-2 overflow-x-auto p-1 ${className}`}>
      {options.map((option) => (
        <FilterChip
          key={option.value}
          selected={option.value === value}
          count={option.count}
          disabled={option.disabled}
          onClick={() => onChange(option.value)}
        >
          {option.label}
        </FilterChip>
      ))}
    </div>
  );
}

export default FilterChip;
