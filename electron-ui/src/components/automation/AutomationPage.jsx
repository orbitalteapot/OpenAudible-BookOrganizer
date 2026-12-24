import { isSaidByApp } from '../../api';
import PageHeader from '../ui/PageHeader';
import { Banner, Card } from '../ui/Surface';
import BackgroundCard from './BackgroundCard';
import ScheduleCard from './ScheduleCard';

const Code = ({ children }) => (
  <code className="whitespace-nowrap rounded-sm bg-raised px-1 py-0.5 font-mono text-xs text-fg">{children}</code>
);

const SCHEDULE_EXAMPLES = ['changes', '6h', 'daily 03:00', 'weekly sunday 03:00'];

/**
 * Browser only: what can only be set up where the organizer runs, not on this page.
 * The desktop app ignores these variables, so it says nothing about them.
 */
function ServerCard({ scheduleLocked }) {
  return (
    <Card title="Where the organizer runs">
      <div className="space-y-3 text-sm text-fg-muted">
        <p>
          Sorts run on the computer or server the organizer is installed on, so this page can be closed. They stop only
          while the organizer itself is not running.
        </p>
        {!scheduleLocked && (
          <p>
            To fix the schedule where nobody can change it here, set <Code>SORT_SCHEDULE</Code> in the organizer&apos;s
            environment, for example to{' '}
            {SCHEDULE_EXAMPLES.map((example, index) => (
              <span key={example}>
                {index > 0 && (index === SCHEDULE_EXAMPLES.length - 1 ? ' or ' : ', ')}
                <Code>{example}</Code>
              </span>
            ))}
            . Times are by the clock there. In Docker, <Code>TZ</Code> sets the time zone.
          </p>
        )}
        <p>
          To hear about new books and failed sorts, set <Code>WEBHOOK_URL</Code> to a webhook address, such as one from
          Slack or Discord.
        </p>
      </div>
    </Card>
  );
}

/** Where automatic sorting is turned on and followed. */
export default function AutomationPage({ settingsState, scheduleState, run, isElectron, lostContact = false, onNavigate }) {
  const { settings, update, saving, error, errorCode } = settingsState;

  return (
    <div className="-mx-1 min-h-0 flex-1 overflow-y-auto px-1 pb-4 sm:pb-6">
      <div className="max-w-3xl space-y-4">
        <PageHeader
          title="Automation"
          description="Let the organizer sort on its own, with the folders and options from the Sort page."
        />
        {/* Not the organizer being out of reach while the app's own notice already says so. */}
        {error && !(lostContact && isSaidByApp(errorCode)) && <Banner tone="critical">{error}</Banner>}
        <ScheduleCard
          scheduleState={scheduleState}
          settings={settings}
          runStatus={run.status}
          isElectron={isElectron}
          onNavigate={onNavigate}
        />
        {isElectron && settings.schedule.mode !== 'off' && (
          <BackgroundCard settings={settings} update={update} saving={saving} />
        )}
        {!isElectron && <ServerCard scheduleLocked={Boolean(settings.locks?.schedule)} />}
      </div>
    </div>
  );
}
