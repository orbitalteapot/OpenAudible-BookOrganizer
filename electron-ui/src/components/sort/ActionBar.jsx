import { useEffect, useId, useRef, useState } from 'react';
import { Eye, FolderInput, FolderPlus, Play } from 'lucide-react';
import { isRunning, useLatest } from '../../hooks';
import Button from '../ui/Button';
import { Banner, PANEL } from '../ui/Surface';

/**
 * The questions a refused start can turn into, by the backend's error code: what to ask, the button
 * that answers yes, and what that answer sends. A destination that does not exist is only created,
 * and one that has lost the file earlier sorts left in it only sorted into, once the user says so:
 * the likeliest reason for either is a drive that is unplugged or not mounted, and sorting onto the
 * internal disk instead would quietly fill it (and, under a mount point, hide the copy).
 */
const QUESTIONS = {
  destinationMissing: {
    text: "The destination folder doesn't exist. Is the drive connected?",
    confirm: 'Create folder and sort',
    icon: FolderPlus,
    options: { createDestination: true },
  },
  destinationUnmounted: {
    text: 'The destination folder no longer holds the file earlier sorts left in it; the drive may not be mounted. Sort into it anyway?',
    confirm: 'Sort into it anyway',
    icon: FolderInput,
    options: { confirmUnmounted: true },
  },
};

/**
 * Whether a question no longer needs an answer: another folder has been chosen, this one is found after all,
 * or a sort has started without one. What the page had heard of the folder before it asked does not count,
 * as that can still be "Found".
 */
function isMoot({ settingsThen }, settings, status) {
  const isFound = settings !== settingsThen && settings.pathStatus?.destination === 'ok';
  return isFound || settings.destinationPath !== settingsThen.destinationPath || isRunning(status);
}

/** What a refused request was for, for the message about it. */
const REFUSED = { sort: "Couldn't start the sort", preview: "Couldn't make the preview" };

/**
 * What the page is for: Preview and Start sorting, with the saved settings. A start asks first when the
 * destination looks like a stand-in for a missing drive (see QUESTIONS).
 *
 * `reason` is why neither can be done now, and `note` what there is to say otherwise; with neither, the
 * bar says what a preview is, where there is room to. `refusal` (`{ action, error, unsaved }`) is the last
 * request the backend refused, which the page also shows under the path it was about, or with `unsaved` the one
 * that was not made because a change before it was refused. `onStart` is told when a
 * start is asked for, and `onRefused` whenever the backend refuses one: with the error to show, or null
 * when this asks a question about the destination instead. `whenSaved` resolves once what was changed on the
 * page has been saved, to whether a sort can start with it; `starting` covers that wait, and `saving` is set
 * while any change is on its way.
 */
export default function ActionBar({
  settings,
  run,
  reason,
  note,
  refusal,
  previewing,
  starting,
  saving,
  whenSaved,
  previewRef,
  onPreview,
  onStart,
  onRefused,
}) {
  // What to ask, with the settings on screen when the start was refused (`settingsThen`).
  const [question, setQuestion] = useState(null);
  const latestSettings = useLatest(settings);
  if (question && isMoot(question, settings, run.status)) setQuestion(null);
  const asking = question !== null;
  const confirmRef = useRef(null);
  const startRef = useRef(null);
  const wasConfirming = useRef(false);
  const reasonId = useId();
  const questionId = useId();

  // Move to the question, so keyboard and screen-reader users are not left on a button that
  // appears to have done nothing; and back to Start sorting once it is answered, since the
  // question's buttons disappear with it and would drop focus to the top of the page. Not when the
  // question went by itself while focus was elsewhere, as when another folder is chosen.
  useEffect(() => {
    if (asking) confirmRef.current?.focus();
    else if (wasConfirming.current && document.activeElement === document.body) startRef.current?.focus();
    wasConfirming.current = asking;
  }, [asking]);

  const begin = async (options) => {
    setQuestion(null);
    onStart();
    if (!(await whenSaved())) return;
    try {
      await run.start(options);
    } catch (err) {
      // A destination the server sets is a container mount, which the backend never creates: a
      // missing one is a mapping to fix, not a folder to make.
      const ask = err.code === 'destinationMissing' && settings.locks?.paths ? null : (QUESTIONS[err.code] ?? null);
      setQuestion(ask && { ...ask, settingsThen: latestSettings.current });
      onRefused(ask ? null : err);
    }
  };

  return (
    <div className={`space-y-3 p-3 sm:px-5 ${PANEL}`}>
      {asking ? (
        // Escape answers like Cancel, the key keyboard users expect to back out of a question.
        <div
          className="flex flex-wrap items-center gap-3 rounded border border-caution/40 bg-caution/10 p-3"
          onKeyDown={(e) => e.key === 'Escape' && setQuestion(null)}
        >
          <p id={questionId} className="min-w-0 flex-1 basis-72 text-sm text-fg">
            {question.text}
          </p>
          <div className="flex flex-wrap gap-2">
            <Button onClick={() => setQuestion(null)}>Cancel</Button>
            {/* Focus lands here, so the button carries the question: otherwise a screen reader
                says only "Create folder and sort" and never why it is being asked. */}
            <Button
              ref={confirmRef}
              variant="primary"
              icon={question.icon}
              // Another folder may be on its way, which this would answer for unasked.
              loading={saving}
              aria-describedby={questionId}
              onClick={() => begin(question.options)}
            >
              {question.confirm}
            </Button>
          </div>
        </div>
      ) : (
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2">
          <p
            id={reasonId}
            className={`tabular min-w-0 flex-1 basis-64 text-xs text-fg-muted ${reason || note ? '' : 'hidden sm:block'}`}
          >
            {reason ?? note ?? 'A preview shows what a sort would do with each book, without changing anything.'}
          </p>
          <div className="flex w-full gap-2 sm:w-auto">
            <Button
              ref={previewRef}
              icon={Eye}
              className="flex-1 sm:flex-none"
              loading={previewing}
              disabledReason={reason}
              reasonId={reasonId}
              onClick={onPreview}
            >
              Preview
            </Button>
            <Button
              ref={startRef}
              variant="primary"
              icon={Play}
              className="flex-1 sm:flex-none sm:px-5"
              loading={starting}
              disabledReason={reason}
              reasonId={reasonId}
              onClick={() => begin({ createDestination: false })}
            >
              Start sorting
            </Button>
          </div>
        </div>
      )}

      {refusal && (
        <Banner tone="critical">
          {REFUSED[refusal.action]}
          {refusal.unsaved && ", because your last change wasn't saved"}: {refusal.error.message}
        </Banner>
      )}
    </div>
  );
}
