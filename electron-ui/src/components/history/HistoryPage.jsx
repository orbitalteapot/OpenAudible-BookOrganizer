import { useRef, useState } from 'react';
import { AlertCircle, CheckCircle2, CircleSlash, History, Info, Trash2 } from 'lucide-react';
import { isSaidByApp } from '../../api';
import { formatDateTime, formatDay, formatElapsed, formatTime, pluralBooks, summariseRun } from '../../format';
import { useHistory } from '../../hooks';
import { describeProblems, MoreProblems, ProblemGroups } from '../sort/ProblemsList';
import Button from '../ui/Button';
import Dialog from '../ui/Dialog';
import Disclosure from '../ui/Disclosure';
import PageHeader from '../ui/PageHeader';
import { Banner, EmptyState, PANEL } from '../ui/Surface';

const TONES = {
  positive: { icon: CheckCircle2, className: 'text-positive' },
  caution: { icon: Info, className: 'text-caution' },
  critical: { icon: AlertCircle, className: 'text-critical' },
};

/** When a run ended, or when it began: nobody knows when one was cut off. */
const endOf = (run) => run.finishedUtc ?? run.startedUtc;

/** The runs with a heading for each day, the newest day first, as the runs themselves are. */
function groupByDay(runs) {
  const days = [];
  for (const run of runs) {
    const day = formatDay(endOf(run));
    if (days.at(-1)?.day !== day) days.push({ day, runs: [] });
    days.at(-1).runs.push(run);
  }
  return days;
}

/** "Automatic · 3 min · 48 books". */
function describeRun({ trigger, startedUtc, finishedUtc, totalBooks, repeats }) {
  return [
    trigger === 'scheduled' ? 'Automatic' : 'Started by hand',
    // A repeated failure spans every attempt, which is not how long any of them took.
    !repeats && finishedUtc && formatElapsed(startedUtc, finishedUtc),
    totalBooks > 0 && pluralBooks(totalBooks),
  ]
    .filter(Boolean)
    .join(' · ');
}

function RunEntry({ run }) {
  const { headline, details, tone } = summariseRun(run);
  const { problems = [], problemCount = 0, repeats = 0 } = run;
  const { icon, className } = TONES[tone];
  const Icon = run.isCanceled ? CircleSlash : icon;

  return (
    <li className="flex gap-3 px-4 py-4 sm:px-5">
      <span className={`flex h-5 shrink-0 items-center ${className}`}>
        <Icon size={16} aria-hidden="true" />
      </span>
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-baseline gap-x-4">
          <p className="min-w-0 flex-1 basis-60 break-words text-sm font-medium text-fg">{headline}</p>
          <time dateTime={endOf(run)} className="tabular shrink-0 text-xs text-fg-subtle">
            {formatTime(endOf(run))}
          </time>
        </div>
        <p className="mt-0.5 text-xs text-fg-muted">{describeRun(run)}</p>
        {repeats > 0 && (
          <p className="mt-0.5 text-xs text-fg-muted">
            Failed the same way {(repeats + 1).toLocaleString()} times in a row since {formatDateTime(run.startedUtc)}.
          </p>
        )}
        {(details.length > 0 || problemCount > 0) && (
          <Disclosure
            className="mt-1"
            summary={problemCount > 0 ? describeProblems(run) : 'Details'}
          >
            <div className="space-y-4 pb-1">
              {details.length > 0 && (
                <div className="max-w-3xl space-y-1 text-sm text-fg-muted">
                  {details.map((detail) => (
                    <p key={detail}>{detail}</p>
                  ))}
                </div>
              )}
              <ProblemGroups problems={problems} />
              <MoreProblems problems={problems} problemCount={problemCount} />
            </div>
          </Disclosure>
        )}
      </div>
    </li>
  );
}

function ClearDialog({ count, open, clearing, onClear, onClose, returnFocusRef }) {
  const keepRef = useRef(null);

  return (
    <Dialog
      open={open}
      onClose={onClose}
      role="alertdialog"
      title="Clear the history?"
      description={`This removes the record of ${count === 1 ? 'the one sort' : `all ${count.toLocaleString()} sorts`} listed here. Your books, folders and settings stay as they are.`}
      initialFocusRef={keepRef}
      returnFocusRef={returnFocusRef}
      footer={
        <>
          <Button ref={keepRef} onClick={onClose}>
            Keep it
          </Button>
          <Button variant="danger" icon={Trash2} loading={clearing} onClick={onClear}>
            Clear history
          </Button>
        </>
      }
    />
  );
}

/**
 * The sorts that have finished, newest first, whoever or whatever started them. `lostContact` says that the
 * app itself already shows that the organizer does not answer.
 */
export default function HistoryPage({ runFinishedUtc, lostContact = false, onNavigate }) {
  const { runs, error, errorCode, clearing, clear } = useHistory(runFinishedUtc);
  const [asking, setAsking] = useState(false);
  // The button that asks goes with the last entry, so focus has to have somewhere else to go.
  const titleRef = useRef(null);
  const count = runs?.length ?? 0;

  const handleClear = async () => {
    await clear();
    setAsking(false);
  };

  return (
    <div className="-mx-1 min-h-0 flex-1 overflow-y-auto px-1 pb-4 sm:pb-6">
      {/* No wider than reads well, except the empty page, which centers in all there is. */}
      <div className={`flex min-h-full flex-col gap-4 ${count > 0 ? 'max-w-4xl' : ''}`}>
        <PageHeader
          title="History"
          titleRef={titleRef}
          description="How each sort went, newest first. The last 100 are kept."
          actions={
            count > 0 && (
              <Button icon={Trash2} onClick={() => setAsking(true)}>
                Clear history
              </Button>
            )
          }
        />

        {error && !(lostContact && isSaidByApp(errorCode)) && <Banner tone="critical">{error}</Banner>}

        {runs !== null && count === 0 && (
          <EmptyState
            icon={History}
            title="No sorts yet"
            description="Each sort is listed here when it finishes, with what it did and anything that went wrong."
          >
            <Button onClick={() => onNavigate('sort')}>Go to Sort</Button>
          </EmptyState>
        )}

        {count > 0 && (
          <div className="space-y-6">
            {groupByDay(runs).map(({ day, runs: ofDay }) => (
              <section key={day} aria-label={day}>
                <h2 className="mb-2 text-sm font-medium text-fg-muted">{day}</h2>
                <ul className={`divide-y divide-line ${PANEL}`}>
                  {ofDay.map((run) => (
                    <RunEntry key={run.id} run={run} />
                  ))}
                </ul>
              </section>
            ))}
          </div>
        )}
      </div>

      <ClearDialog
        open={asking}
        count={count}
        clearing={clearing}
        onClear={handleClear}
        onClose={() => setAsking(false)}
        returnFocusRef={titleRef}
      />
    </div>
  );
}
