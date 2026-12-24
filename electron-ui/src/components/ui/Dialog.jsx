import { useId } from 'react';
import { createPortal } from 'react-dom';
import { X } from 'lucide-react';
import { useModal } from '../../hooks';
import IconButton from './IconButton';

/**
 * The page behind, dimmed. A press on it closes the panel, but only a press that also began there:
 * selecting text in a dialog and letting go outside it is not a wish to close.
 */
function Scrim({ onClose, className, children }) {
  return createPortal(
    <div
      className={`fixed inset-x-0 bottom-0 top-[var(--titlebar-height)] z-40 flex animate-fade-in bg-scrim/60 ${className}`}
      onPointerDown={(event) => {
        if (event.target === event.currentTarget && event.button === 0) {
          // Or the press goes on to move focus to the page, after it was handed back to the opener.
          event.preventDefault();
          onClose();
        }
      }}
    >
      {children}
    </div>,
    document.body
  );
}

function PanelHeader({ titleId, title, description, descriptionId, onClose, actions }) {
  return (
    <header className="flex items-start justify-between gap-3 px-5 pb-4 pt-4">
      <div className="min-w-0 pt-1">
        <h2 id={titleId} className="title break-words text-xl">
          {title}
        </h2>
        {description && (
          <p id={descriptionId} className="mt-1 text-sm text-fg-muted">
            {description}
          </p>
        )}
      </div>
      <div className="-mr-2 flex shrink-0 items-center gap-1">
        {actions}
        <IconButton icon={X} label="Close" onClick={onClose} />
      </div>
    </header>
  );
}

const WIDTHS = { sm: 'max-w-md', md: 'max-w-xl', lg: 'max-w-3xl' };

function DialogPanel({ title, description, onClose, size, footer, children, initialFocusRef, returnFocusRef, role }) {
  const id = useId();
  const panelRef = useModal({ onClose, initialFocusRef, returnFocusRef });

  return (
    <Scrim onClose={onClose} className="items-end justify-center p-0 sm:items-center sm:p-6">
      <section
        ref={panelRef}
        role={role}
        aria-modal="true"
        aria-labelledby={`${id}-title`}
        aria-describedby={description ? `${id}-description` : undefined}
        tabIndex={-1}
        className={[
          'flex max-h-[92%] w-full animate-rise-in flex-col rounded-t-lg border border-line bg-surface shadow-overlay',
          'focus-visible:outline-none sm:max-h-full sm:rounded-lg',
          WIDTHS[size],
        ].join(' ')}
      >
        <PanelHeader
          titleId={`${id}-title`}
          descriptionId={`${id}-description`}
          title={title}
          description={description}
          onClose={onClose}
        />
        {children && <div className="min-h-0 flex-1 overflow-y-auto px-5 pb-5">{children}</div>}
        {footer && (
          <footer className="flex flex-wrap justify-end gap-2 border-t border-line px-5 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))]">
            {footer}
          </footer>
        )}
      </section>
    </Scrim>
  );
}

/**
 * A question or a small task that has to be dealt with before going on. Focus stays inside, Escape,
 * the Close button and a press outside all call `onClose`, and focus then returns to the control that
 * opened it (or to `returnFocusRef` when that is gone). On a phone it rises from the bottom.
 *
 * `size` is sm, md or lg; `footer` holds the buttons, the one that acts last. `initialFocusRef` is what
 * to focus first, the dialog itself if not given: for a question about deleting, the button that does
 * not. Pass `role="alertdialog"` for such a question, so its description is read out at once.
 */
export default function Dialog({ open, size = 'sm', role = 'dialog', ...props }) {
  // Mounted only while open, so everything in it starts afresh each time.
  return open ? <DialogPanel size={size} role={role} {...props} /> : null;
}

function DrawerPanel({ title, label, contentLabel, onClose, actions, footer, children, initialFocusRef, returnFocusRef }) {
  const id = useId();
  const panelRef = useModal({ onClose, initialFocusRef, returnFocusRef });

  return (
    <Scrim onClose={onClose} className="justify-end">
      <aside
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-label={label}
        aria-labelledby={label ? undefined : `${id}-title`}
        tabIndex={-1}
        className="flex h-full w-full animate-slide-in flex-col border-l border-line bg-surface shadow-overlay focus-visible:outline-none sm:max-w-[26rem]"
      >
        {title ? (
          <PanelHeader titleId={`${id}-title`} title={title} actions={actions} onClose={onClose} />
        ) : (
          <div className="flex items-center justify-end gap-1 px-3 pt-3">
            {actions}
            <IconButton icon={X} label="Close" onClick={onClose} />
          </div>
        )}
        {/* A Tab stop, because the content may be only text, and would then only scroll by pointer. */}
        <div
          role="region"
          aria-label={contentLabel}
          tabIndex={0}
          className="min-h-0 flex-1 overflow-y-auto px-5 pb-6 focus-visible:outline-offset-[-2px]"
        >
          {children}
        </div>
        {footer && (
          <footer className="flex items-center justify-between gap-2 border-t border-line px-5 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))]">
            {footer}
          </footer>
        )}
      </aside>
    </Scrim>
  );
}

/**
 * Details of one thing in the page behind, from the right edge; the whole width on a phone. Closes and
 * keeps focus as Dialog does.
 *
 * Give it a `title`, or a `label` when the content has its own heading. `contentLabel` names the part that
 * scrolls, which the keyboard has to be able to reach. `actions` sit beside Close (next
 * and previous, say), and `footer` stays in place while the content scrolls.
 */
export function Drawer({ open, ...props }) {
  return open ? <DrawerPanel {...props} /> : null;
}
