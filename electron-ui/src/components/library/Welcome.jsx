import { ArrowRight, FileUp } from 'lucide-react';
import { RUN_ACTIVE_PATH_REASON } from '../../paths';
import { clothStyle } from '../../cloth';
import Button from '../ui/Button';
import StatusDot from '../ui/StatusDot';
import { Banner, PANEL } from '../ui/Surface';

/** A shelf with a book missing. The names stand for nothing: each picks a cloth (see src/cloth.js). */
const FIGURE = [
  { series: 'fig', width: 26 },
  { series: 'fig', width: 34 },
  { series: null, width: 26 },
  { series: 'fig', width: 30 },
  { series: 'elm', width: 44 },
  { series: 'sea', width: 24 },
  { series: 'sea', width: 28 },
];

function ShelfFigure() {
  return (
    <div aria-hidden="true" className="flex w-60 items-end justify-center gap-1 border-b-4 border-line">
      {FIGURE.map(({ series, width }, index) =>
        series ? (
          <span
            key={index}
            className="cloth flex flex-col justify-between rounded-t-sm py-2"
            style={{ ...clothStyle({ seriesName: series }), width, height: 92 }}
          >
            <span className="h-px w-full bg-foil/70" />
            <span className="h-px w-full bg-foil/70" />
          </span>
        ) : (
          <span
            key={index}
            className="rounded-sm border border-dashed border-line-strong/70"
            style={{ width, height: 92 }}
          />
        )
      )}
    </div>
  );
}

function Step({ number, title, children }) {
  return (
    <li className="flex gap-4 px-5 py-4">
      <span className="title tabular w-5 shrink-0 text-xl text-accent" aria-hidden="true">
        {number}
      </span>
      <div className="min-w-0 flex-1">
        <h3 className="text-base font-semibold text-fg">{title}</h3>
        <div className="mt-1 text-sm text-fg-muted">{children}</div>
      </div>
    </li>
  );
}

/**
 * What the app opens on before it knows of an export: what it does, and the three things to do, the
 * second of them right here. `canChoose` is off where only the server can say which export to read.
 */
export default function Welcome({ titleRef, canChoose, onChoose, chooseProps, runActive, error, onNavigate }) {
  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-y-auto pb-4 sm:pb-6">
      <div className="m-auto flex w-full max-w-xl flex-col items-center py-4">
        <ShelfFigure />
        <h1 ref={titleRef} tabIndex={-1} className="title mt-6 text-center text-2xl">
          Put your audiobooks in order
        </h1>
        <p className="mt-2 max-w-md text-center text-base text-fg-muted">
          Copies the books OpenAudible downloaded into tidy folders by author and series, ready for your player or
          server. Your OpenAudible files are only read.
        </p>

        {error && (
          <Banner tone="critical" className="mt-5 w-full">
            {error}
          </Banner>
        )}

        <ol className={`mt-6 w-full divide-y divide-line ${PANEL}`}>
          <Step number={1} title="Export your book list from OpenAudible">
            In OpenAudible, use <span className="font-medium text-fg">File &gt; Export Book List</span> and save the list as a CSV or
            JSON file.
          </Step>
          <Step number={2} title="Open the export here">
            {canChoose ? (
              <p>It tells the organizer what each file is, and fills this page with your books.</p>
            ) : (
              <p>Set CSV_PATH on the server to your OpenAudible export to browse your books here.</p>
            )}
            <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2">
              {canChoose && (
                <Button
                  variant="primary"
                  icon={FileUp}
                  disabledReason={runActive ? RUN_ACTIVE_PATH_REASON : null}
                  onClick={onChoose}
                  {...chooseProps}
                >
                  Choose export…
                </Button>
              )}
              <StatusDot>No library export chosen</StatusDot>
            </div>
          </Step>
          <Step number={3} title="Choose your folders and sort">
            <p>Say where the books are and where the sorted copy goes. A preview shows every change before it is made.</p>
            <Button variant="ghost" icon={ArrowRight} className="-ml-3 mt-1" onClick={() => onNavigate('sort')}>
              Go to Sort
            </Button>
          </Step>
        </ol>
      </div>
    </div>
  );
}
