import { Fragment, memo, useEffect, useMemo, useState } from 'react';
import { AlertCircle, ArrowRight, Check, CircleDashed, FolderInput, Plus, RefreshCw, X } from 'lucide-react';
import { CHANGE_KEYS, describeRoom, formatBytes, formatDateTime, pluralBooks, RUN_COUNTS, summarisePreview } from '../../format';
import { isRunning, useElementWidth, useVirtualRows } from '../../hooks';
import Button from '../ui/Button';
import Disclosure from '../ui/Disclosure';
import { FilterChips } from '../ui/FilterChip';
import { Banner, Card, ProgressBar } from '../ui/Surface';
import { ProblemGroups } from './ProblemsList';

const ACTIONS = {
  new: { icon: Plus, tone: 'text-positive' },
  updated: { icon: RefreshCw, tone: 'text-accent' },
  moved: { icon: FolderInput, tone: 'text-accent' },
  upToDate: { icon: Check, tone: 'text-fg-subtle' },
  notFound: { icon: CircleDashed, tone: 'text-fg-subtle' },
  failed: { icon: AlertCircle, tone: 'text-critical' },
};
const ACTION_LABELS = Object.fromEntries(RUN_COUNTS.map(({ key, label }) => [key, label]));

// Below this the columns no longer fit side by side, and each book gets a taller row of its own.
const WIDE_LIST = 680;
const ROW_HEIGHT = { wide: 52, narrow: 84 };
const LIST_MAX_HEIGHT = 416;

/** The two views of the list that are not one outcome: everything a sort would do, and every book. */
const CHANGES = 'changes';
const ALL = 'all';

const FILTERS = {
  [CHANGES]: (item) => CHANGE_KEYS.includes(item.action),
  [ALL]: () => true,
};

/** Each folder kept to itself: names written from right to left would otherwise trade places. */
function FolderPath({ path }) {
  return path.split('/').map((name, index) => (
    <Fragment key={index}>
      {index > 0 && '/'}
      <bdi>{name}</bdi>
    </Fragment>
  ));
}

/** The same for a tooltip, which takes no elements: each name between the characters that isolate it. */
const isolatedPath = (path) => path.split('/').map((name) => `\u2068${name}\u2069`).join('/');

/** Where a book goes, and where it comes from when it moves; or why it goes nowhere. */
function Destination({ item }) {
  const { action, from, to, message } = item;
  if (!to || (action === 'failed' && message)) {
    return (
      <span className="line-clamp-2 text-fg-subtle" title={message ?? undefined}>
        {message}
      </span>
    );
  }

  // A book that only gets a new file name "moves" within its own folder.
  const leaves = from && from !== to;
  return (
    <>
      {leaves && (
        <span className="block truncate text-fg-subtle" title={isolatedPath(from)}>
          <span className="sr-only">From </span>
          <FolderPath path={from} />
        </span>
      )}
      <span className="flex min-w-0 items-center gap-1">
        {leaves && <ArrowRight size={13} aria-hidden="true" className="shrink-0 text-fg-subtle" />}
        <span className="truncate text-fg-muted" title={isolatedPath(to)}>
          <span className="sr-only">{leaves ? 'to ' : 'In '}</span>
          <FolderPath path={to} />
        </span>
      </span>
    </>
  );
}

const Row = memo(function Row({ item, position, count, wide }) {
  const { icon: Icon, tone } = ACTIONS[item.action] ?? ACTIONS.failed;
  const action = (
    <span className={`flex shrink-0 items-center gap-2 text-xs ${tone}`}>
      <Icon size={14} aria-hidden="true" className="shrink-0" />
      {ACTION_LABELS[item.action] ?? item.action}
    </span>
  );
  const size = item.bytes > 0 && <span className="tabular shrink-0 text-xs text-fg-subtle">{formatBytes(item.bytes)}</span>;
  // What is worth knowing about a book that does get a folder; one that gets none shows it in the folder's place.
  const note = item.to ? (item.message ?? undefined) : undefined;

  return (
    <li
      aria-posinset={position}
      aria-setsize={count}
      style={{ height: wide ? ROW_HEIGHT.wide : ROW_HEIGHT.narrow }}
      className={
        wide
          ? 'grid grid-cols-[6.5rem_minmax(0,5fr)_minmax(0,6fr)_4.5rem] items-center gap-4 border-b border-line/60 px-4 last:border-b-0'
          : 'flex flex-col justify-center border-b border-line/60 px-3 last:border-b-0'
      }
    >
      {wide ? (
        <>
          {action}
          <span className="one-line text-sm font-medium text-fg" title={note ? `${item.title}\n${note}` : item.title}>
            {item.title}
          </span>
          <span className="min-w-0 text-xs">
            <Destination item={item} />
          </span>
          <span className="text-right">{size}</span>
        </>
      ) : (
        <>
          <span className="flex items-center gap-3">
            <span className="min-w-0 flex-1 one-line text-sm font-medium text-fg" title={item.title}>
              {item.title}
            </span>
            {size}
            {action}
          </span>
          <span className="min-w-0 text-xs">
            <Destination item={item} />
          </span>
        </>
      )}
    </li>
  );
});

/** The books of a preview, only those on screen in the page at once: a library can hold ten thousand. */
function PreviewList({ items, label, resetKey }) {
  const [frameRef, width] = useElementWidth();
  // Wide until measured, as most windows are.
  const wide = width === 0 || width >= WIDE_LIST;
  const rowHeight = wide ? ROW_HEIGHT.wide : ROW_HEIGHT.narrow;
  const { scrollRef, start, end, paddingTop, paddingBottom, scrollToTop } = useVirtualRows({
    count: items.length,
    rowHeight,
  });

  useEffect(() => {
    scrollToTop();
  }, [resetKey, scrollToTop]);

  return (
    <div ref={frameRef} className="overflow-hidden rounded border border-line">
      {/* A Tab stop, because nothing inside is one and the list would otherwise only scroll by pointer. */}
      <div
        ref={scrollRef}
        role="region"
        aria-label={label}
        tabIndex={0}
        style={{ height: Math.min(items.length * rowHeight, LIST_MAX_HEIGHT) }}
        className="overflow-y-auto focus-visible:outline-offset-[-2px]"
      >
        <ul>
          {paddingTop > 0 && <li role="presentation" style={{ height: paddingTop }} />}
          {items.slice(start, end).map((item, index) => (
            <Row key={start + index} item={item} position={start + index + 1} count={items.length} wide={wide} />
          ))}
          {paddingBottom > 0 && <li role="presentation" style={{ height: paddingBottom }} />}
        </ul>
      </div>
    </div>
  );
}

/** The filters that have something to show, with how much. */
function filterOptions(counts, total, changes) {
  const outcomes = RUN_COUNTS.filter(({ key }) => counts[key] > 0).map(({ key, label }) => ({
    value: key,
    label,
    count: counts[key],
  }));
  if (outcomes.length < 2) return outcomes;

  const kinds = outcomes.filter(({ value }) => CHANGE_KEYS.includes(value)).length;
  return [
    ...(kinds > 1 ? [{ value: CHANGES, label: 'Changes', count: changes }] : []),
    ...outcomes,
    { value: ALL, label: 'All books', count: total },
  ];
}

function PreviewResult({ preview, onAgain, againBlocked, previewing }) {
  const { headline, details, changes } = summarisePreview(preview);
  const { items, counts, problems, startedUtc } = preview;
  const room = describeRoom(preview);
  const options = useMemo(() => filterOptions(counts, items.length, changes), [counts, items, changes]);
  // Kept with the preview it was chosen in: the next one may not have that outcome at all.
  const [choice, setChoice] = useState(null);
  const chosen = choice && choice.preview === startedUtc ? choice.filter : null;
  const filter = options.some(({ value }) => value === chosen) ? chosen : (options[0]?.value ?? ALL);
  const shown = useMemo(
    () => items.filter(FILTERS[filter] ?? ((item) => item.action === filter)),
    [items, filter]
  );
  const warnings = problems.filter((problem) => problem.kind === 'warning');

  return (
    <div className="space-y-4">
      {preview.isStale && (
        <Banner
          tone="caution"
          actions={
            <Button icon={RefreshCw} loading={previewing} disabledReason={againBlocked} onClick={onAgain}>
              Preview again
            </Button>
          }
        >
          The settings or the library have changed since, so a sort may do something else.
        </Banner>
      )}

      {room && <Banner tone="caution">{room}</Banner>}

      <div>
        {/* Each count in one piece with the dot after it, so a narrow page breaks the line between them. */}
        <p className="title tabular text-xl">
          {headline.split(' · ').map((part, index, parts) => (
            <Fragment key={part}>
              {index > 0 && ' '}
              <span className="inline-block">{index < parts.length - 1 ? `${part} ·` : part}</span>
            </Fragment>
          ))}
        </p>
        {details.length > 0 && <p className="mt-1 text-sm text-fg-muted">{details.join(' ')}</p>}
      </div>

      {options.length > 1 && (
        <FilterChips
          label="Show"
          value={filter}
          options={options}
          onChange={(value) => setChoice({ preview: startedUtc, filter: value })}
        />
      )}
      {shown.length > 0 && (
        <PreviewList
          items={shown}
          label={`${options.find(({ value }) => value === filter)?.label ?? 'Books'} in the preview`}
          resetKey={`${startedUtc} ${filter}`}
        />
      )}

      {warnings.length > 0 && (
        <Disclosure summary={`Worth knowing (${warnings.length.toLocaleString()})`}>
          <ProblemGroups problems={warnings} />
        </Disclosure>
      )}
    </div>
  );
}

/**
 * Whether a preview has something to show: it is running, or it finished and no sort has started since,
 * which would have made it history. One that was canceled has nothing.
 */
export function isPreviewShown(preview, runStatus) {
  if (!preview || preview.state === 'idle' || isRunning(runStatus)) return false;
  if (isRunning(preview)) return true;
  const sortedSince = runStatus?.startedUtc && new Date(runStatus.startedUtc) >= new Date(preview.startedUtc);
  return !preview.isCanceled && !sortedSince;
}

/**
 * What a sort would do with each book, worked out without touching a file.
 *
 * `cancelProps` go on Cancel, which disappears with the end of the preview, as this card does when it is
 * canceled. `lostContact` says that the app already tells why the preview cannot be followed. `onAgain`
 * asks for a new preview, unless `againBlocked` says why it cannot be; `previewing` says that one is on its way.
 */
export default function PreviewCard({ previewState, lostContact = false, cancelProps, previewing, onAgain, againBlocked }) {
  const { preview, cancel, error } = previewState;
  const running = isRunning(preview);
  const [cancelFailure, setCancelFailure] = useState(null);
  const cancelError = cancelFailure && cancelFailure.preview === preview.startedUtc ? cancelFailure.message : null;

  const handleCancel = async () => {
    setCancelFailure(null);
    try {
      await cancel();
    } catch (err) {
      setCancelFailure({ preview: preview.startedUtc, message: err.message });
    }
  };

  // Until it knows how many books there are, it is reading the export and looking through the folders.
  const preparing = preview.preparing || !preview.totalBooks;

  return (
    <Card
      title="Preview"
      description={
        running
          ? 'Working out what a sort would do. No file is touched.'
          : `Worked out ${formatDateTime(preview.finishedUtc)}. Nothing has been copied or moved yet.`
      }
      actions={
        running && (
          <Button icon={X} onClick={handleCancel} {...cancelProps}>
            Cancel
          </Button>
        )
      }
    >
      {running ? (
        <div>
          <div className="tabular mb-2 flex items-baseline gap-2 text-sm">
            <span className="font-medium text-fg">{preparing ? 'Getting ready' : 'Checking'}</span>
            {!preparing && (
              <>
                <span className="text-fg-subtle">
                  {preview.currentBook.toLocaleString()} of {pluralBooks(preview.totalBooks)}
                </span>
                <span className="ml-auto font-medium text-fg">{Math.round(preview.percentage)}%</span>
              </>
            )}
          </div>
          <ProgressBar value={preview.percentage} indeterminate={preparing} label="Preview progress" />
        </div>
      ) : preview.error ? (
        <Banner tone="critical" live={false}>
          The preview could not be finished: {preview.error}
        </Banner>
      ) : (
        <PreviewResult preview={preview} onAgain={onAgain} againBlocked={againBlocked} previewing={previewing} />
      )}
      {(cancelError || (error && !lostContact)) && (
        <Banner tone="critical" className="mt-4">
          {cancelError ? `Couldn't cancel: ${cancelError}` : error}
        </Banner>
      )}
    </Card>
  );
}
