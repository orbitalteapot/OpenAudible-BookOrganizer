import Disclosure from '../ui/Disclosure';

// The worst first: a failure needs acting on, a missing file usually just means not downloaded yet.
const GROUPS = [
  { kind: 'library', label: 'Your library' },
  { kind: 'failed', label: 'Could not be copied' },
  { kind: 'notFound', label: 'No file in the source folder' },
  { kind: 'warning', label: 'Warnings' },
];

/** From this many books on, what is wrong with all of them is said once. */
const SHARED_FROM = 4;

const kindOf = (problem) => (problem.isAboutLibrary ? 'library' : problem.kind);

/** `[message, problems]` for each thing that went wrong, in the order each was first seen. */
function byMessage(problems) {
  const groups = new Map();
  for (const problem of problems) groups.set(problem.message, [...(groups.get(problem.message) ?? []), problem]);
  return [...groups];
}

/** The books something went wrong with, by what went wrong. */
export function ProblemGroups({ problems }) {
  return GROUPS.map(({ kind, label }) => {
    const items = problems.filter((problem) => kindOf(problem) === kind);
    if (items.length === 0) return null;

    return (
      <section key={kind}>
        <h3 className="mb-2 text-xs font-medium text-fg-muted">{label}</h3>
        <ul className="space-y-2 border-l border-line pl-3">
          {byMessage(items).map(([message, books]) =>
            books.length < SHARED_FROM ? (
              books.map((problem, index) => (
                <li key={`${index} ${message}`} className="text-sm">
                  {kind !== 'library' && <span className="block break-words text-fg">{problem.book}</span>}
                  <span className={`block break-words ${kind === 'library' ? 'text-fg' : 'text-xs text-fg-subtle'}`}>{message}</span>
                </li>
              ))
            ) : (
              <li key={message} className="text-sm">
                <span className="block break-words text-xs text-fg-subtle">{message}</span>
                <ul className="mt-1 space-y-1">
                  {books.map((problem, index) => (
                    <li key={index} className="break-words text-fg">
                      {problem.book}
                    </li>
                  ))}
                </ul>
              </li>
            )
          )}
        </ul>
      </section>
    );
  });
}

/**
 * What the list of them is called, with how many there are. Books that are only not there yet are no
 * problem, so a run with nothing else in its list does not say it had any.
 */
export function describeProblems({ problemCount, counts }) {
  const label = problemCount === counts?.notFound ? 'Not found' : 'Problems';
  return `${label} (${problemCount.toLocaleString()})`;
}

/** "…and 12 more.", for the problems the backend counted but did not send. */
export function MoreProblems({ problems, problemCount }) {
  const more = problemCount - problems.length;
  return more > 0 ? <p className="text-xs text-fg-subtle">…and {more.toLocaleString()} more.</p> : null;
}

/**
 * The books a run had trouble with, and why. While a run is going the backend sends only the most
 * recent few; the full list (up to the backend's cap) arrives when it finishes.
 */
export default function ProblemsList({ problems = [], problemCount = 0, counts, running = false }) {
  if (problemCount === 0) return null;

  return (
    <Disclosure summary={describeProblems({ problemCount, counts })}>
      <div className="space-y-4">
        {running && problemCount > problems.length && (
          <p className="text-xs text-fg-subtle">The latest {problems.length} so far:</p>
        )}
        <ProblemGroups problems={problems} />
        {!running && <MoreProblems problems={problems} problemCount={problemCount} />}
      </div>
    </Disclosure>
  );
}
