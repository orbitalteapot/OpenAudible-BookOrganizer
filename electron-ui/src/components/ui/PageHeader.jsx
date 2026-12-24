/**
 * The top of a page: its title, one quiet line about it, and what can be done from there. `children`
 * go in the line's place when it needs more than text. The actions move under the title when they do
 * not fit beside it.
 */
export default function PageHeader({ title, description, actions, titleRef, children }) {
  return (
    <header className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
      <div className="min-w-0">
        <h1 ref={titleRef} tabIndex={titleRef ? -1 : undefined} className="title text-2xl">
          {title}
        </h1>
        {description && <p className="mt-1 max-w-3xl text-sm text-fg-muted">{description}</p>}
        {children}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </header>
  );
}
