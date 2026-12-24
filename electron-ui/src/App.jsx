import { useCallback, useEffect, useState } from 'react';
import Logo from './brand/Logo';
import TitleBar from './components/TitleBar';
import Sidebar, { PAGE_LABELS, PAGES } from './components/Sidebar';
import LibraryPage from './components/library/LibraryPage';
import SortPage from './components/sort/SortPage';
import AutomationPage from './components/automation/AutomationPage';
import HistoryPage from './components/history/HistoryPage';
import RunAnnouncer from './components/RunAnnouncer';
import AppNotices from './components/AppNotices';
import ErrorBoundary from './components/ErrorBoundary';
import ProgressCard from './components/sort/ProgressCard';
import { Banner, EmptyState } from './components/ui/Surface';
import { lookForCoversAgain } from './components/ui/BookCover';
import { canSeeSource } from './paths';
import {
  isRunning,
  useBackendStopped,
  useBookFiles,
  useIsElectron,
  useLostContact,
  useLibrary,
  usePage,
  usePreview,
  useRunStatus,
  useSchedule,
  useSettings,
  useTheme,
  useUpdate,
} from './hooks';

// How often the folder statuses (and with them the schedule) are asked for again.
const STATUS_REFRESH_MS = 30_000;

const APP_TITLE = 'OpenAudible Book Organizer';

/** What the browser's tab says: the page, or how far a sort is, for whoever looked away meanwhile. */
function documentTitle(page, status) {
  if (!isRunning(status)) return `${PAGE_LABELS[page]} · ${APP_TITLE}`;
  return status.preparing ? `Sorting… · ${APP_TITLE}` : `${Math.round(status.percentage || 0)}% sorted · ${APP_TITLE}`;
}

/**
 * Shown until the backend has answered with the settings, which every page is built from. One
 * message at a time: on the desktop the app itself restarts an organizer that is not there, and says
 * in a dialog if it never starts, so the page only says it is taking a while, until the app has given
 * up (`stopped` is then why); in the browser, only the page can say that the container is not
 * answering. An organizer that answers nothing in time is there but stuck on a folder, which only the
 * error's own message explains, on the desktop too.
 */
function Starting({ error, errorCode, stopped, isElectron }) {
  const figure = <Logo size={56} className="text-accent" />;

  if (stopped) {
    return <EmptyState figure={figure} title="The organizer didn't start" description={stopped} />;
  }

  if (error && isElectron && errorCode === 'unreachable') {
    return (
      <EmptyState
        figure={figure}
        title="Starting the organizer…"
        description="This is taking longer than usual. Still trying."
      />
    );
  }

  return (
    <EmptyState figure={figure} title="Starting the organizer…">
      {error && <Banner tone="critical">{error}</Banner>}
    </EmptyState>
  );
}

export default function App() {
  const isElectron = useIsElectron();
  const [currentPage, goToPage] = usePage(PAGES);
  const { theme, setTheme } = useTheme();
  const updateState = useUpdate();

  const settingsState = useSettings();
  const backendStopped = useBackendStopped();
  const { settings, refresh: refreshSettings } = settingsState;
  const run = useRunStatus();
  const runFinishedUtc = run.status?.state === 'finished' ? run.status.finishedUtc : null;
  // Said once above every page (see AppNotices), so the pages leave it out.
  const lostContact = useLostContact(run.error);
  const scheduleState = useSchedule({
    settings,
    update: settingsState.update,
    fieldErrors: settingsState.fieldErrors,
    runFinishedUtc,
    onDue: run.expectRun,
  });
  const library = useLibrary(settings?.csvPath, settings?.pathStatus?.csv === 'ok', refreshSettings);
  // Nothing to ask while the folder can't be seen: every book would count as not downloaded.
  const visibleSource = canSeeSource(settings) ? settings?.sourcePath : null;
  const { inSource } = useBookFiles({
    books: library.books,
    coverToken: library.coverToken,
    sourcePath: visibleSource,
    runFinishedUtc,
    onForgotten: library.reload,
  });
  // The covers are in the source folder too: one chosen or connected after they were asked for may have them.
  useEffect(() => {
    if (visibleSource) lookForCoversAgain();
  }, [visibleSource]);
  // Here rather than on the Sort page, so looking something up in the Library meanwhile does not lose it.
  const previewState = usePreview({ settings, coverToken: library.coverToken, runFinishedUtc });

  // A run can create the destination, and whatever it found out about the folders is worth
  // showing, so the path statuses are asked for again once it ends.
  useEffect(() => {
    if (runFinishedUtc) refreshSettings();
  }, [runFinishedUtc, refreshSettings]);

  // Folders also come and go on their own: a drive is plugged in or pulled out, a container's volume
  // comes back. So the statuses are asked for again every 30 seconds and whenever the window comes
  // back into view. The schedule follows every settings answer (see useSchedule), so the Sort and
  // Automation pages are always describing the same moment.
  useEffect(() => {
    const refreshIfVisible = () => {
      if (document.visibilityState === 'visible') refreshSettings();
    };
    const timer = setInterval(refreshSettings, STATUS_REFRESH_MS);
    window.addEventListener('focus', refreshSettings);
    document.addEventListener('visibilitychange', refreshIfVisible);
    return () => {
      clearInterval(timer);
      window.removeEventListener('focus', refreshSettings);
      document.removeEventListener('visibilitychange', refreshIfVisible);
    };
  }, [refreshSettings]);

  // Electron owns the tray and the login item, so it is told whenever the backend confirms a change.
  const settingsLoaded = settings !== null;
  const keepRunningInBackground = settings?.keepRunningInBackground;
  const openAtLogin = settings?.openAtLogin;
  useEffect(() => {
    if (settingsLoaded) window.electronAPI?.setBackgroundOptions?.({ keepRunningInBackground, openAtLogin });
  }, [settingsLoaded, keepRunningInBackground, openAtLogin]);

  const tabTitle = documentTitle(currentPage, run.status);
  useEffect(() => {
    document.title = tabTitle;
  }, [tabTitle]);

  // The run pill promises progress, which on a narrow window sits far below the top of the Sort
  // page; the Progress card takes focus (and so scrolls into view) once, then clears this. Until the
  // settings load, that card is the one shown under "Starting the organizer…".
  const [focusProgress, setFocusProgress] = useState(false);
  const handleShowProgress = useCallback(() => {
    goToPage('sort');
    setFocusProgress(true);
  }, [goToPage]);
  const handleProgressFocused = useCallback(() => setFocusProgress(false), []);

  return (
    <div className="flex h-full flex-col bg-canvas">
      {isElectron && <TitleBar />}

      {/* A phone has bars above and below the page and a wider window a sidebar beside it: see Sidebar.
          Marked as the part a dialog puts out of reach, which leaves out the title bar and the
          announcer below. */}
      <div
        data-app-content
        className="grid min-h-0 flex-1 grid-cols-[minmax(0,1fr)_auto] grid-rows-[auto_minmax(0,1fr)_auto] sm:flex"
      >
        <Sidebar
          currentPage={currentPage}
          onPageChange={goToPage}
          onShowProgress={handleShowProgress}
          runStatus={run.status}
          theme={theme}
          onThemeChange={setTheme}
          updateState={updateState}
          settingsState={settingsState}
        />

        <main className="col-span-2 row-start-2 flex min-h-0 min-w-0 flex-col px-4 pt-4 sm:flex-1 sm:px-6 sm:pt-6 lg:px-8">
          {settings && <AppNotices lostContact={run.error} serverWarnings={settings.serverWarnings} />}
          {/* A page that fails leaves the way to the others, and gets another try when it is opened again. */}
          <ErrorBoundary key={settings ? currentPage : 'starting'}>
            {!settings ? (
              <>
                <Starting
                  error={settingsState.error}
                  errorCode={settingsState.errorCode}
                  stopped={backendStopped}
                  isElectron={isElectron}
                />
                {/* The run status is only in memory, so it answers while the settings are stuck on a
                    stalled drive. A sort started before that (an automatic one, say) can then still be
                    followed and canceled, which the run pill promises and the browser has no other way to do. */}
                {run.status && run.status.state !== 'idle' && (
                  <div className="mx-auto w-full max-w-xl">
                    <ProgressCard
                      status={run.status}
                      cancel={run.cancel}
                      focusRequested={focusProgress}
                      onFocused={handleProgressFocused}
                    />
                  </div>
                )}
              </>
            ) : (
              <>
                {currentPage === 'library' && (
                  <LibraryPage
                    library={library}
                    inSource={inSource}
                    settings={settings}
                    update={settingsState.update}
                    fieldErrors={settingsState.fieldErrors}
                    isElectron={isElectron}
                    runActive={isRunning(run.status)}
                    lostContact={lostContact}
                    onNavigate={goToPage}
                  />
                )}
                {currentPage === 'sort' && (
                  <SortPage
                    settingsState={settingsState}
                    run={run}
                    previewState={previewState}
                    books={library.books}
                    isElectron={isElectron}
                    lostContact={lostContact}
                    focusProgress={focusProgress}
                    onProgressFocused={handleProgressFocused}
                    onNavigate={goToPage}
                  />
                )}
                {currentPage === 'automation' && (
                  <AutomationPage
                    settingsState={settingsState}
                    scheduleState={scheduleState}
                    run={run}
                    isElectron={isElectron}
                    lostContact={lostContact}
                    onNavigate={goToPage}
                  />
                )}
                {currentPage === 'history' && (
                  <HistoryPage runFinishedUtc={runFinishedUtc} lostContact={lostContact} onNavigate={goToPage} />
                )}
              </>
            )}
          </ErrorBoundary>
        </main>
      </div>

      <RunAnnouncer status={run.status} />
    </div>
  );
}
