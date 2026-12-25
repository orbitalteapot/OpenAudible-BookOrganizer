import { memo, useMemo, useRef } from 'react';
import { BookOpen, FileUp, RefreshCw } from 'lucide-react';
import { isSaidByApp } from '../../api';
import { useFocusFallback } from '../../hooks';
import { canChoosePaths, canSeeSource, CSV_FIELD, describePath, RUN_ACTIVE_PATH_REASON } from '../../paths';
import Button from '../ui/Button';
import Disclosure from '../ui/Disclosure';
import PageHeader from '../ui/PageHeader';
import { Banner, EmptyState } from '../ui/Surface';
import LibraryBrowser from './LibraryBrowser';
import { summarizeLibrary } from './summary';
import useChooseExport from './useChooseExport';
import Welcome from './Welcome';

/** Why it is not known which books are downloaded, by what the backend says of the source folder. */
const SOURCE_PROBLEMS = {
  notFound: 'The source folder was not found',
  notReadable: 'The organizer has no permission to open the source folder',
  empty: 'The source folder is empty',
};

/** Rows the export had that could not be read, with the reasons, folded away until asked for. */
function ImportNotice({ skippedRows, warnings }) {
  if (skippedRows === 0 && warnings.length === 0) return null;

  const summary =
    skippedRows > 0
      ? `${skippedRows.toLocaleString()} row${skippedRows === 1 ? '' : 's'} of the export could not be read and ${skippedRows === 1 ? 'was' : 'were'} skipped`
      : `${warnings.length.toLocaleString()} warning${warnings.length === 1 ? '' : 's'} while reading the export`;

  return (
    <Disclosure summary={summary}>
      <div
        role="region"
        aria-label="Warnings about the export"
        tabIndex={0}
        className="max-h-40 overflow-y-auto rounded border border-line bg-raised px-3 py-2 text-2xs text-fg-muted"
      >
        <ul className="space-y-1">
          {warnings.map((warning, index) => (
            <li key={index} className="break-words">
              {warning}
            </li>
          ))}
        </ul>
      </div>
    </Disclosure>
  );
}

/**
 * Reload, and where the page can choose paths "Choose export…". `buttonProps` go on both buttons. While
 * a sort runs the export can't be changed, as on the Folders card: the run goes on with the old one, and
 * its counts would sit beside the new one's books.
 */
function LibraryActions({ library, canChoose, onChoose, runActive, buttonProps }) {
  return (
    <>
      {/* Only its icon on a phone, where both buttons would not fit beside the title. */}
      <Button
        icon={RefreshCw}
        loading={library.loading}
        aria-label="Reload"
        title="Read the export again"
        onClick={library.reload}
        {...buttonProps}
      >
        <span className="hidden sm:inline">Reload</span>
      </Button>
      {canChoose && (
        <Button
          icon={FileUp}
          disabledReason={runActive ? RUN_ACTIVE_PATH_REASON : null}
          onClick={onChoose}
          {...buttonProps}
        >
          Choose export…
        </Button>
      )}
    </>
  );
}

/** Why there are no books, though an export is set. */
function emptyTitle(library) {
  if (library.loading) return 'Reading your library…';
  if (library.error) return "Couldn't read the library export";
  return library.loaded ? 'The export has no books' : 'No audiobooks loaded';
}

/**
 * The books in the export chosen in the settings — the same file the Sort page sorts from. It loads
 * on its own once the settings arrive; Reload reads it again, and "Choose export…" picks a different
 * one, which is then saved for both pages.
 *
 * `lostContact` says that the app itself already shows that the organizer does not answer.
 */
function LibraryPage({
  library,
  inSource,
  settings,
  update,
  fieldErrors,
  isElectron,
  runActive,
  lostContact = false,
  onNavigate,
}) {
  const { books } = library;
  const { csvPath } = settings;
  const { choose, dialog, refusalText, refusalCode } = useChooseExport({
    settings,
    update,
    fieldErrors,
    reload: library.reload,
    isElectron,
  });
  // The desktop app keeps the button when the server sets the paths: the refusal then says so.
  const canChoose = isElectron || canChoosePaths(settings, isElectron);

  // An export the backend cannot see is explained the way the Folders card does, which in the browser
  // names what the server sets it with; any other failure to read it is the backend's own words.
  const csvStatus = describePath(CSV_FIELD, settings, fieldErrors.csvPath, isElectron);
  const alreadySaid = (code) => lostContact && isSaidByApp(code);
  const error =
    refusalText && !alreadySaid(refusalCode)
      ? `Couldn't use this export: ${refusalText}`
      : csvStatus.tone === 'critical'
        ? csvStatus.text
        : alreadySaid(library.errorCode)
          ? null
          : library.error;

  // The empty page's buttons go when the books arrive; the search field is where the list starts.
  // The header's go while a different export is read, and the empty page's heading holds focus until
  // then, as it does for the welcome's button once there is an export to read.
  const searchRef = useRef(null);
  const emptyTitleRef = useRef(null);
  const emptyActionFocus = useFocusFallback(books.length > 0, searchRef);
  const headerActionFocus = useFocusFallback(books.length === 0, emptyTitleRef);
  const welcomeActionFocus = useFocusFallback(Boolean(csvPath), emptyTitleRef);

  const summary = useMemo(() => summarizeLibrary(books), [books]);

  if (books.length === 0) {
    return (
      <>
        {!csvPath ? (
          <Welcome
            canChoose={canChoose}
            onChoose={choose}
            chooseProps={welcomeActionFocus}
            titleRef={emptyTitleRef}
            runActive={runActive}
            error={error}
            onNavigate={onNavigate}
          />
        ) : (
          // It scrolls where a window is too short for it, as the page with books does.
          <div className="-mx-2 flex min-h-0 flex-1 flex-col overflow-y-auto px-2">
            <EmptyState
              icon={BookOpen}
              title={emptyTitle(library)}
              titleRef={emptyTitleRef}
              titleProps={emptyActionFocus}
              description={csvPath}
            >
              <div className="flex flex-wrap justify-center gap-2">
                <LibraryActions
                  library={library}
                  canChoose={canChoose}
                  onChoose={choose}
                  runActive={runActive}
                  buttonProps={emptyActionFocus}
                />
              </div>
              {error && <Banner tone="critical">{error}</Banner>}
              <ImportNotice skippedRows={library.skippedRows} warnings={library.warnings} />
            </EmptyState>
          </div>
        )}
        {dialog}
      </>
    );
  }

  // It scrolls only where a window is too short for the list's least height under all of the rest: a phone
  // with a notice, or on its side. The margins leave room for the focus outlines at the edges.
  return (
    <div className="-mx-2 -mt-1 flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto px-2 pt-1">
      <div>
        <PageHeader
          title="Library"
          actions={
            <LibraryActions
              library={library}
              canChoose={canChoose}
              onChoose={choose}
              runActive={runActive}
              buttonProps={headerActionFocus}
            />
          }
        />
        {/* Under the header rather than in it, so the buttons keep to the title's line in a narrow window. */}
        <p className="tabular mt-1 text-sm text-fg-muted">
          <span>{summary.count}</span>
          {summary.rest}
        </p>
        {/* Cut from the start, not the end: the file name is the part that says which export this is.
            The isolate keeps the path itself left to right inside the right-to-left box. */}
        <p className="hidden max-w-md truncate text-left text-xs text-fg-subtle sm:block" dir="rtl" title={csvPath}>
          <bdi dir="ltr">{csvPath}</bdi>
        </p>
      </div>

      {error && <Banner tone="critical">{error}</Banner>}
      {!canSeeSource(settings) && (
        <Banner tone="caution" actions={<Button onClick={() => onNavigate('sort')}>Go to Sort</Button>}>
          {SOURCE_PROBLEMS[settings.pathStatus.source]}
          , so the app can&apos;t tell which books are downloaded.
        </Banner>
      )}
      <ImportNotice skippedRows={library.skippedRows} warnings={library.warnings} />

      <LibraryBrowser books={books} inSource={inSource} settings={settings} searchRef={searchRef} />
      {dialog}
    </div>
  );
}

// Memoized so that polling a running sort — which updates state two and a half times a second in
// the shell above — does not re-render the whole library alongside it.
export default memo(LibraryPage);
