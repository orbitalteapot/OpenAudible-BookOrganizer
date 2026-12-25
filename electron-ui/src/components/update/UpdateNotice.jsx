import { ArrowUpCircle } from 'lucide-react';

/** What the line says: that there is a new version, or how far installing it has come. Null for nothing. */
function noticeText({ isOffered, latestVersion, installing }) {
  const { phase, version, percent } = installing;
  switch (phase) {
    case 'starting':
    case 'downloading':
      return percent === null ? `Downloading ${version}` : `Downloading ${version}: ${Math.round(percent)}%`;
    case 'waiting':
      return `${version} waits for the sort`;
    case 'ready':
      return `${version} is ready to install`;
    case 'installing':
      return `Installing ${version}`;
    case 'installed':
      return `${version} starts next time`;
    case 'failed':
      return `${version} was not installed`;
    default:
      return isOffered ? `${latestVersion} is available` : null;
  }
}

/**
 * One quiet line that leads to the new version, wherever the user happens to be. No color that asks for
 * attention and no count: it can wait for as long as they like. In the bar at the top of a phone it is
 * only its icon.
 */
export default function UpdateNotice({ updateState, onOpen }) {
  const text = noticeText(updateState);
  if (!text) return null;

  return (
    <button
      type="button"
      onClick={onOpen}
      aria-label={`${text}. Show details`}
      title={text}
      className={[
        'flex h-control w-control shrink-0 items-center justify-center gap-2 rounded text-2xs text-fg-muted transition-colors duration-150',
        'hover:bg-raised hover:text-fg sm:h-auto sm:min-h-control sm:w-full sm:flex-col sm:gap-1 sm:px-1 sm:py-2',
        'lg:flex-row lg:justify-start lg:gap-2 lg:px-3 lg:py-1 lg:text-left lg:text-xs',
      ].join(' ')}
    >
      <ArrowUpCircle size={16} className="shrink-0 text-accent" aria-hidden="true" />
      <span className="tabular hidden min-w-0 break-words sm:inline">{text}</span>
    </button>
  );
}
