import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { isSaidByApp, isUnanswered } from '../../api';
import { summarisePreview } from '../../format';
import { isRunning, useFocusFallback, useLatest, useRetryWhenBack } from '../../hooks';
import { isFoundAgain, pathsBlockedReason } from '../../paths';
import ActionBar from './ActionBar';
import FoldersCard from './FoldersCard';
import LayoutCard from './LayoutCard';
import OptionsCard from './OptionsCard';
import PreviewCard, { isPreviewShown } from './PreviewCard';
import ProgressCard from './ProgressCard';
import PageHeader from '../ui/PageHeader';
import { Banner } from '../ui/Surface';

/** How the preview stands, for the action bar to say beside its buttons; null when there is none. */
function describePreview(preview, shown) {
  if (!shown || preview.error) return null;
  if (isRunning(preview)) return 'Working out what a sort would do…';
  if (preview.isStale) return 'The preview is out of date.';
  return `Preview: ${summarisePreview(preview).headline}`;
}

/**
 * Where sorting is set up, tried out, started and followed. Everything on it reads from the backend: the
 * settings, the run in progress (whoever started it) and the preview.
 *
 * `lostContact` says that the app already tells the organizer cannot be reached. `focusProgress` asks for the Progress card to take focus, and `onProgressFocused` says it has.
 */
export default function SortPage({
  settingsState,
  run,
  previewState,
  books,
  isElectron,
  lostContact = false,
  focusProgress,
  onProgressFocused,
}) {
  const { settings, update: save, saved, refresh, saving, fieldErrors, error: settingsError, errorCode } = settingsState;
  const { preview, start: startPreview, starting: previewStarting } = previewState;
  // The last refused start of a sort or a preview (`action`, `error`), whether the backend has looked at
  // the folders since (`checked`), and the settings on screen when it was refused (`settingsThen`). Until
  // the backend has looked, the statuses on screen are from before the refusal, up to 30 seconds old, and can
  // still say "Found" about the drive that was just unplugged. `unsaved` marks one that was never asked for,
  // because the change made just before it was refused.
  const [refusal, setRefusal] = useState(null);
  const startError = refusal?.error ?? null;
  const runActive = isRunning(run.status);
  const latestSettings = useLatest(settings);

  // A start refused because the drive was unplugged goes once the backend finds the folder again,
  // by the same rule as a refused save's error about it. One that got no answer goes once the
  // backend answers again (new settings), or shows the sort it started after all: it may have
  // started, and "Couldn't start the sort" beside it, long after, says the opposite.
  const pathStatus = settings?.pathStatus;
  useEffect(() => {
    if (!refusal) return;
    const answered = isUnanswered(refusal.error) && (runActive || settings !== refusal.settingsThen);
    if (answered || (refusal.checked && isFoundAgain(refusal.error, pathStatus))) setRefusal(null);
  }, [refusal, settings, pathStatus, runActive]);

  useRetryWhenBack(startError, refresh);

  // A refusal means the folders are not what the page last heard, so they are asked about again,
  // and the refusal can be answered by what comes back. `error` is null when the refusal is shown
  // some other way (the question whether to create the destination).
  const handleRefused = useCallback(
    (error, action = 'sort') => {
      const refused = error && { action, error, checked: false, settingsThen: latestSettings.current };
      setRefusal(refused);
      refresh().then((answered) => {
        if (answered && refused) setRefusal((shown) => (shown === refused ? { ...refused, checked: true } : shown));
      });
    },
    [refresh, latestSettings]
  );

  // Progress and previews appear above the settings, out of sight of someone who has scrolled down to
  // change one, so asking for either goes back up to where the answer will be.
  const scrollRef = useRef(null);
  const showTop = () => {
    if (scrollRef.current) scrollRef.current.scrollTop = 0;
  };
  const handleStart = () => {
    setRefusal(null);
    showTop();
  };

  // A sort and a preview go by what the backend has saved, and a choice made a moment ago can still be on its
  // way there. If that one is refused nothing starts, and the action bar says why: the setting itself can be
  // out of sight by then. `waiting` says which actions are held back meanwhile.
  const [waiting, setWaiting] = useState({ sort: false, preview: false });
  const whenSaved = async (action) => {
    setWaiting((current) => ({ ...current, [action]: true }));
    const error = await saved();
    setWaiting((current) => ({ ...current, [action]: false }));
    if (error) setRefusal({ action, error, unsaved: true, settingsThen: latestSettings.current });
    return !error;
  };

  // Another change is another chance, so what is said about the last one goes.
  const update = useCallback(
    (patch) => {
      setRefusal((current) => (current?.unsaved ? null : current));
      return save(patch);
    },
    [save]
  );

  const { expectRun } = run;
  const handlePreview = async () => {
    setRefusal(null);
    showTop();
    if (!(await whenSaved('preview'))) return;
    try {
      await startPreview();
    } catch (err) {
      // A sort the page has not heard of yet: following it says more than an error would.
      if (err.code === 'alreadyRunning') expectRun();
      else handleRefused(err, 'preview');
    }
  };

  const previewShown = isPreviewShown(preview, run.status);
  const previewRunning = previewShown && isRunning(preview);
  const previewing = previewStarting || previewRunning || waiting.preview;
  const previewButtonRef = useRef(null);
  const cancelPreviewProps = useFocusFallback(!previewRunning, previewButtonRef);
  const blocked = runActive ? 'A sort is already running.' : pathsBlockedReason(settings, isElectron);
  // Said once when it ends: the page can be anywhere but at the preview by then.
  const previewOutcome =
    previewShown && !previewRunning && !preview.error && !preview.isStale
      ? `Preview ready: ${summarisePreview(preview).headline}`
      : null;

  // A start refused because of one path is shown under that path too, until a newer save speaks
  // for it, a different path is picked there, or the folder turns up.
  const pathErrors = useMemo(
    () => ({ ...(startError?.field ? { [startError.field]: startError.message } : {}), ...fieldErrors }),
    [startError, fieldErrors]
  );

  const handlePicked = useCallback(
    (field) => setRefusal((current) => (current?.error.field === field ? null : current)),
    []
  );

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4 pb-4 sm:pb-6">
      {/* Not the organizer being out of reach while the app's own notice already says so. */}
      {settingsError && !(lostContact && isSaidByApp(errorCode)) && <Banner tone="critical">{settingsError}</Banner>}

      <div ref={scrollRef} className="-mx-1 min-h-0 flex-1 space-y-4 overflow-y-auto px-1 pb-1">
        <PageHeader
          title="Sort"
          description="Copies your books into a folder of their own each, laid out the way you choose. The source folder is never changed."
        />

        {previewShown && (
          <PreviewCard
            previewState={previewState}
            lostContact={lostContact}
            cancelProps={cancelPreviewProps}
            previewing={previewing}
            onAgain={handlePreview}
            againBlocked={blocked}
          />
        )}
        <ProgressCard
          status={run.status}
          cancel={run.cancel}
          focusRequested={focusProgress}
          onFocused={onProgressFocused}
        />

        <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
          <FoldersCard
            settings={settings}
            update={update}
            errors={pathErrors}
            runActive={runActive}
            isElectron={isElectron}
            onPicked={handlePicked}
          />
          <LayoutCard
            settings={settings}
            update={update}
            saving={saving}
            error={fieldErrors.folderLayout}
            runActive={runActive}
            runStarted={run.status?.startedUtc}
            books={books}
            previewed={previewShown && !previewRunning && !preview.isStale}
            previewing={previewing}
            onPreview={handlePreview}
          />
          <OptionsCard
            settings={settings}
            update={update}
            saving={saving}
            fieldErrors={fieldErrors}
            runActive={runActive}
          />
        </div>
      </div>

      {/* Outside the scrolling cards, so it is always on screen: below them it sat under the fold
          at every window size, with nothing to say it was there. */}
      <ActionBar
        settings={settings}
        run={run}
        reason={blocked}
        note={describePreview(preview, previewShown)}
        refusal={lostContact && isSaidByApp(startError?.code) ? null : refusal}
        previewing={previewing}
        starting={run.starting || waiting.sort}
        saving={saving}
        whenSaved={() => whenSaved('sort')}
        previewRef={previewButtonRef}
        onPreview={handlePreview}
        onStart={handleStart}
        onRefused={handleRefused}
      />
      <p aria-live="polite" className="sr-only">
        {previewOutcome}
      </p>
    </div>
  );
}
