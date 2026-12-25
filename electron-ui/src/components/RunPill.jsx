import { Loader2 } from 'lucide-react';
import { isRunning } from '../hooks';

/**
 * A small reminder, on every page, that a sort is running, which takes you to it. Only the percentage
 * where the sidebar is narrow, and in the bar at the top of a phone.
 */
export default function RunPill({ status, onOpen }) {
  if (!isRunning(status)) return null;

  // Before its first book a run reads the export and checks the folders; 0% there looked stuck.
  const percentage = status.preparing ? 0 : Math.round(status.percentage || 0);
  const percent = status.preparing ? '…' : `${percentage}%`;
  const progress = status.preparing ? 'getting ready' : percent;
  const automatic = status.trigger === 'scheduled';
  const text = automatic ? `Automatic sort running · ${progress}` : `Sorting… ${progress}`;
  // The sidebar has no room for all of an automatic sort's, which would lose its end: how far it is.
  const shown = !automatic ? text : status.preparing ? 'Automatic sort…' : `Automatic sort · ${percent}`;

  return (
    <button
      type="button"
      onClick={onOpen}
      aria-label={`${text}. Show progress`}
      title={text}
      className={[
        'relative flex h-control items-center justify-center gap-2 overflow-hidden rounded border border-line-strong bg-surface px-3',
        'text-xs font-medium text-fg transition-colors duration-150 hover:bg-raised',
        'sm:h-auto sm:w-full sm:flex-col sm:gap-1 sm:px-1 sm:py-2 lg:h-control lg:flex-row lg:justify-start lg:gap-2 lg:px-3 lg:py-0',
      ].join(' ')}
    >
      <Loader2 size={14} className="shrink-0 animate-spin text-brass" aria-hidden="true" />
      <span className="tabular hidden truncate lg:inline">{shown}</span>
      <span className="tabular lg:hidden">{percent}</span>
      <span
        className="absolute bottom-0 left-0 h-0.5 bg-brass transition-[width] duration-300 ease-out"
        style={{ width: `${percentage}%` }}
        aria-hidden="true"
      />
    </button>
  );
}
