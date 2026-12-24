import { Fragment, useEffect, useRef } from 'react';
import { ExternalLink } from 'lucide-react';
import { formatBytes, formatDateTime, formatDay, shortVersion } from '../../format';
import { parseReleaseNotes } from '../../releaseNotes';
import Button from '../ui/Button';
import Dialog from '../ui/Dialog';
import { Banner, ProgressBar } from '../ui/Surface';
import Switch from '../ui/Switch';
import CommandToCopy from './CommandToCopy';

function ReleaseNotes({ notes }) {
  const blocks = parseReleaseNotes(notes);
  if (blocks.length === 0) return null;

  // A label, because what scrolls has to be reachable by keyboard, and what is reachable needs a name.
  return (
    <div
      role="group"
      aria-label="What's new"
      tabIndex={0}
      className="max-h-64 space-y-2 overflow-y-auto rounded border border-line px-4 py-3 text-sm text-fg-muted"
    >
      {blocks.map(({ kind, text }, index) =>
        kind === 'point' ? (
          <p key={index} className="flex gap-2">
            <span aria-hidden="true">•</span>
            <span className="min-w-0 break-words">{text}</span>
          </p>
        ) : (
          <p key={index} className="break-words pt-2 first:pt-0">
            {text}
          </p>
        )
      )}
    </div>
  );
}

/**
 * Opens the release in the browser: from the desktop app through its own check of the address. A quiet
 * link, or a button when it is what there is to do.
 */
function ReleasePage({ url, asButton = false }) {
  const updates = window.electronAPI?.updates;

  if (asButton) {
    return (
      <Button variant="primary" icon={ExternalLink} onClick={() => updates.openReleasePage(url)}>
        Open the release page
      </Button>
    );
  }

  const Link = updates ? 'button' : 'a';
  const target = updates
    ? { type: 'button', onClick: () => updates.openReleasePage(url) }
    : { href: url, target: '_blank', rel: 'noreferrer' };
  return (
    <Link
      {...target}
      className="inline-flex h-control items-center gap-2 rounded text-sm font-medium text-accent underline-offset-4 hover:underline"
    >
      <ExternalLink size={16} className="shrink-0" aria-hidden="true" />
      Release page
    </Link>
  );
}

/** "yesterday", "on Monday, October 3": the day of the release, inside a sentence. */
function releaseDay(publishedUtc) {
  const day = formatDay(publishedUtc);
  return day === 'Today' || day === 'Yesterday' ? day.toLowerCase() : `on ${day}`;
}

const IN_PROGRESS = new Set(['starting', 'waiting', 'downloading', 'installing']);

/** Where the desktop app's updater stands, in words. */
function describeInstalling({ method, phase, version, thenInstall, transferred, total }) {
  switch (phase) {
    case 'starting':
      return 'Getting ready…';
    case 'waiting':
      return thenInstall
        ? `Waiting for the sort to finish. Then ${version} is installed and Book Organizer restarts.`
        : 'Waiting for the sort to finish. Then the download starts.';
    case 'downloading': {
      const size = total > 0 ? ` ${formatBytes(transferred)} of ${formatBytes(total)}.` : '';
      const next = thenInstall ? ' Book Organizer restarts when it is done.' : '';
      return `Downloading ${version}.${size}${next}`;
    }
    case 'installing':
      return method === 'package'
        ? `Installing ${version}. Your computer may ask for your password.`
        : `Installing ${version}. Book Organizer closes and opens again.`;
    case 'ready':
      return `${version} is downloaded. Restart Book Organizer to finish the update.`;
    case 'installed':
      return `${version} is installed. You get it the next time Book Organizer starts.`;
    default:
      return null;
  }
}

function InstallProgress({ installing, statusRef }) {
  const text = describeInstalling(installing);
  if (!text) return null;

  const { phase, percent } = installing;
  return (
    <div className="space-y-2">
      {IN_PROGRESS.has(phase) && phase !== 'waiting' && (
        <ProgressBar value={percent} indeterminate={percent === null} label="Update" />
      )}
      {/* Where focus goes when the button that was pressed is replaced. */}
      <p ref={statusRef} tabIndex={-1} className="tabular text-sm text-fg focus-visible:outline-none">
        {text}
      </p>
      {/* Read out when it changes, without the size, which changes every second. */}
      <p role="status" className="sr-only">
        {describeInstalling({ ...installing, total: 0 })}
      </p>
    </div>
  );
}

/**
 * What there is to do in the desktop app that can update itself, for each step of the way. The keys keep
 * React from turning a button that has focus into another one: Enter would then do something else.
 */
function installActions({ installing, version, runActive, onSkip, onClose }) {
  const updates = window.electronAPI.updates;
  const hasIt = installing.downloaded && installing.version === version;
  const { phase } = installing;

  if (phase === 'installing' || phase === 'installed') return null;
  if (IN_PROGRESS.has(phase)) {
    return (
      <Fragment key="under way">
        <Button variant="ghost" onClick={() => updates.cancel()}>
          Cancel update
        </Button>
        <Button onClick={onClose}>Continue in the background</Button>
      </Fragment>
    );
  }

  const act = (thenInstall) => (hasIt ? updates.install() : updates.start({ version, thenInstall }));
  return (
    <Fragment key={hasIt ? 'install' : 'download'}>
      {!hasIt && onSkip}
      {runActive ? (
        <Button variant="primary" onClick={() => act(true)}>
          Install when the sort is done
        </Button>
      ) : (
        <Button variant="primary" onClick={() => act(false)}>
          {hasIt ? 'Restart to update' : phase === 'failed' ? 'Try again' : 'Update now'}
        </Button>
      )}
    </Fragment>
  );
}

/** How to get the new version where it cannot install itself. */
function ByHand({ release, runActive }) {
  const { edition, howTo } = release;

  if (edition === 'desktop' || !howTo) {
    return (
      <p className="text-sm text-fg-muted">
        Download the new version from the release page and install it over this one. Your settings and your books stay
        as they are.
      </p>
    );
  }

  return (
    <div className="space-y-2">
      <p className="text-sm text-fg-muted">
        {edition === 'docker'
          ? 'To update, run this on your server, in the folder with your docker-compose.yml:'
          : 'To update, run this on the computer Book Organizer runs on:'}
      </p>
      <CommandToCopy command={howTo} label="Command to update" />
      {edition === 'docker' && (
        <p className="text-sm text-fg-muted">
          If that file asks for an exact version instead of <code>latest</code>, change the number there first.
        </p>
      )}
      {runActive && (
        <p className="text-sm text-fg-muted">A sort is running, and updating would stop it. Let it finish first.</p>
      )}
    </div>
  );
}

function AvailableBody({ updateState, version, canInstall, runActive, statusRef }) {
  const { release, releaseUrl, installing } = updateState;
  const isIdle = installing.phase === 'idle' || installing.phase === 'failed';

  return (
    <>
      {installing.phase === 'failed' && (
        <div ref={statusRef} tabIndex={-1} className="focus-visible:outline-none">
          <Banner tone="critical">{installing.error} You can also get the new version from the release page.</Banner>
        </div>
      )}
      {canInstall && <InstallProgress installing={installing} statusRef={statusRef} />}
      {canInstall && isIdle && runActive && (
        <p className="text-sm text-fg-muted">
          A sort is running. The update waits until it is done, and then Book Organizer restarts.
        </p>
      )}
      {!canInstall && <ByHand release={release} runActive={runActive} />}
      {version === release?.latestVersion && <ReleaseNotes notes={release.notes} />}
      {canInstall && <ReleasePage url={releaseUrl} />}
    </>
  );
}

/** Whether this is the newest version, and how that is known. */
function UpToDateBody({ updateState }) {
  const { release, check, checking, checkError } = updateState;

  if (!release) {
    return <p className="text-sm text-fg-muted">The organizer has not said whether there is a newer version.</p>;
  }

  const { edition, enabled, checkedUtc } = release;
  if (edition === 'dev') {
    return <p className="text-sm text-fg-muted">This is a development build, which does not look for new releases.</p>;
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="min-w-0 flex-1 basis-48 text-sm text-fg-muted">
          {checkedUtc
            ? `You have the newest version. Last looked ${formatDateTime(checkedUtc)}.`
            : enabled
              ? 'Has not looked for a newer version yet.'
              : 'Not looking for newer versions.'}
        </p>
        <Button onClick={check} loading={checking}>
          Look now
        </Button>
      </div>
      {checkError && <Banner tone="caution">{checkError}</Banner>}
    </div>
  );
}

/**
 * The newest release and what can be done about it: in the desktop app a button that installs it, on a
 * server the command that does; and whether to look for releases at all. Opened by the user only.
 *
 * `settingsState` is useSettings' answer, for the switch. `returnFocusRef` is where focus goes when the
 * notice that opened it is gone, which is what skipping a version does.
 */
export default function UpdateDialog({ open, onClose, updateState, settingsState, runActive, returnFocusRef }) {
  const { release, releaseUrl, latestVersion, isSkipped, setIsSkipped, installing, refresh } = updateState;
  const { settings, update, fieldErrors } = settingsState;
  const statusRef = useRef(null);
  const { phase } = installing;

  // The buttons change with every step; focus stays in the dialog when the one that had it goes.
  useEffect(() => {
    if (open && document.activeElement === document.body) statusRef.current?.focus();
  }, [open, phase]);

  // What is being installed goes on being what the dialog is about, even if a newer one comes out.
  const version = phase === 'idle' || phase === 'failed' ? latestVersion : installing.version;
  const current = shortVersion(settings.version);
  const canInstall = Boolean(installing.method);

  const skipButton = isSkipped ? (
    <Button variant="ghost" onClick={() => setIsSkipped(false)}>
      Stop skipping this version
    </Button>
  ) : (
    <Button
      variant="ghost"
      onClick={() => {
        setIsSkipped(true);
        onClose();
      }}
    >
      Skip this version
    </Button>
  );

  const actions =
    version &&
    (canInstall ? (
      installActions({ installing, version, runActive, onSkip: skipButton, onClose })
    ) : (
      <>
        {skipButton}
        <ReleasePage
          url={releaseUrl}
          asButton={release.edition === 'desktop' && Boolean(window.electronAPI?.updates)}
        />
      </>
    ));

  const published = version && version === release?.latestVersion && release.publishedUtc;
  const lockedByServer = Boolean(settings.locks?.checkForUpdates);

  return (
    <Dialog
      open={open}
      onClose={onClose}
      size="md"
      title={version ? `Version ${version} is available` : `Version ${current}`}
      description={
        version
          ? `You have ${current}.${published ? ` The new version came out ${releaseDay(published)}.` : ''}`
          : undefined
      }
      footer={actions || undefined}
      returnFocusRef={returnFocusRef}
    >
      <div className="space-y-4">
        {version ? (
          <AvailableBody
            updateState={updateState}
            version={version}
            canInstall={canInstall}
            runActive={runActive}
            statusRef={statusRef}
          />
        ) : (
          <UpToDateBody updateState={updateState} />
        )}

        {release?.edition !== 'dev' && typeof settings.checkForUpdates === 'boolean' && (
          <div className="border-t border-line pt-4">
            <Switch
              label="Look for new releases"
              description={
                lockedByServer
                  ? 'Set on the server with CHECK_FOR_UPDATES.'
                  : 'Asks GitHub once a day, without saying anything about you or your books. Nothing is installed unless you choose to.'
              }
              checked={settings.checkForUpdates}
              disabled={lockedByServer}
              onChange={async (checkForUpdates) => {
                if (!(await update({ checkForUpdates }))) refresh();
              }}
            />
            {fieldErrors.checkForUpdates && (
              <Banner tone="critical" className="mt-3">
                {fieldErrors.checkForUpdates}
              </Banner>
            )}
          </div>
        )}
      </div>
    </Dialog>
  );
}
