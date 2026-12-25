import { useId, useState } from 'react';
import { AlertCircle, CalendarClock, Download, Eye, Hand, RefreshCw, RotateCw } from 'lucide-react';
import { formatDateTime, summariseRun, summariseSchedule } from '../../format';
import { isRunning } from '../../hooks';
import { canChoosePaths, pathsBlockedReason } from '../../paths';
import Button from '../ui/Button';
import { Banner, Card } from '../ui/Surface';
import ScheduleChoices from './ScheduleChoices';

const STATES = {
  off: { icon: Hand, className: 'text-fg-subtle' },
  running: { icon: RefreshCw, className: 'text-brass' },
  next: { icon: CalendarClock, className: 'text-accent' },
  waiting: { icon: Eye, className: 'text-accent' },
  settling: { icon: Download, className: 'text-accent' },
  retrying: { icon: RotateCw, className: 'text-caution' },
  unavailable: { icon: AlertCircle, className: 'text-caution' },
  blocked: { icon: AlertCircle, className: 'text-caution' },
};

/** Where automatic sorting stands, in one sentence, with what is in the way under it. */
function Standing({ state, text, detail }) {
  const { icon: Icon, className } = STATES[state];

  return (
    <div className="flex items-start gap-3">
      <span className={`flex h-[22px] shrink-0 items-center ${className}`}>
        <Icon size={18} aria-hidden="true" />
      </span>
      <div className="min-w-0 break-words">
        <p className="text-base font-medium text-fg">{text}</p>
        {detail && <p className="mt-0.5 text-sm text-fg-muted">{detail}</p>}
      </div>
    </div>
  );
}

/** The last sort the schedule started or waited for. */
function LastSort({ lastRun, onNavigate }) {
  return (
    <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 border-t border-line pt-4 text-sm">
      <p className="min-w-0 flex-1 basis-72 break-words text-fg-muted">
        {lastRun
          ? `${lastRun.trigger === 'manual' ? 'Last sort' : 'Last automatic sort'} ${formatDateTime(lastRun.finishedUtc ?? lastRun.startedUtc)}. ${summariseRun(lastRun).headline}`
          : 'No automatic sort yet.'}
      </p>
      <Button variant="ghost" className="-mx-3 -my-2" onClick={() => onNavigate('history')}>
        Past sorts
      </Button>
    </div>
  );
}

/**
 * When books are sorted, and where that stands. Automatic sorts use the same settings as Start sorting.
 *
 * Nothing chosen here starts a sort: one starts when its condition is met. Someone who has just turned
 * automatic sorting on may be waiting for one all the same, so that is said, with the way to sort now.
 */
export default function ScheduleCard({ scheduleState, settings, runStatus, isElectron, onNavigate }) {
  const { schedule, error, errorField, changeSchedule } = scheduleState;
  const hintId = useId();
  // The sort there was when automatic sorting was turned on, `{ startedUtc }`: once there is another, or
  // one is running, "nothing is sorted now" is no longer so.
  const [turnedOn, setTurnedOn] = useState(null);

  const chosen = settings.schedule;
  const isOff = chosen.mode === 'off';
  const locked = Boolean(settings.locks?.schedule);
  const blocked = isOff && !locked ? pathsBlockedReason(settings, isElectron) : null;
  const standing = summariseSchedule(chosen, schedule, runStatus);
  const lastStartedUtc = runStatus?.startedUtc ?? null;
  const saysNothingNow =
    turnedOn !== null && !isOff && turnedOn.startedUtc === lastStartedUtc && !isRunning(runStatus);

  // One that was just named is made by the first sort, which only someone at the page can start: it asks first.
  const mayBeNew =
    errorField === 'destinationPath' && settings.pathStatus?.destination === 'notFound' && !settings.locks?.paths;

  const change = async (next) => {
    const isNewMode = next.mode && next.mode !== chosen.mode;
    const saved = await changeSchedule(next);
    if (saved && isNewMode) setTurnedOn(next.mode === 'off' ? null : { startedUtc: lastStartedUtc });
    return saved;
  };

  const goToSort = <Button onClick={() => onNavigate('sort')}>Go to Sort</Button>;

  return (
    <Card title="When should books be sorted?">
      <div className="space-y-4">
        {locked && (
          <p id={hintId} className="-mt-2 text-sm text-fg-muted">
            Set on the server with SORT_SCHEDULE or SORT_INTERVAL, so it can&apos;t be changed here.
          </p>
        )}
        {blocked && (
          <Banner tone="neutral" live={false} actions={canChoosePaths(settings, isElectron) && goToSort}>
            <span id={hintId}>{blocked}</span>
          </Banner>
        )}

        <ScheduleChoices
          chosen={chosen}
          timeZone={schedule?.timeZone}
          locked={locked}
          disabledReason={blocked}
          describedBy={locked || blocked ? hintId : undefined}
          onChange={change}
        />
        {error && (
          <Banner tone="critical" actions={mayBeNew && goToSort}>
            {error}
            {mayBeNew && ' If the folder is new, start one sort yourself first: it creates the folder.'}
          </Banner>
        )}

        <div className="space-y-3 border-t border-line pt-4">
          <Standing {...standing} />
          {/* Always here, so that a screen reader is already listening when the message comes. The sentence
              above is not in it: it says when it last looked, and would be read out every minute. */}
          <div role="status">
            {saysNothingNow && (
              <Banner tone="neutral" live={false} actions={goToSort}>
                Nothing is sorted now. To sort right away, press Start sorting.
              </Banner>
            )}
          </div>
        </div>

        {/* A failed attempt is already described by the retry. */}
        {schedule && (!isOff || schedule.lastRun) && standing.state !== 'retrying' && (
          <LastSort lastRun={schedule.lastRun} onNavigate={onNavigate} />
        )}
      </div>
    </Card>
  );
}
