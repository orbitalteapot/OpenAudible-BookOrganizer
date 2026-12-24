import Disclosure from '../ui/Disclosure';

// The worst first: a failure needs acting on, a missing file usually just means not downloaded yet.
const GROUPS = [
  { kind: 'failed', label: 'Could not be copied' },
  { kind: 'notFound', label: 'No file in the source folder' },
  { kind: 'warning', label: 'Warnings' },
];

/** The books something went wrong with, by what went wrong. */
export function ProblemGroups({ problems }) {
  return GROUPS.map(({ kind, label }) => {
    const items = problems.filter((problem) => problem.kind === kind);
    if (items.length === 0) return null;

    return (
      <section key={kind}>
        <h3 className="mb-2 text-xs font-medium text-fg-muted">{label}</h3>
        <ul className="space-y-2 border-l border-line pl-3">
          {items.map((problem, index) => (
            <li key={index} className="text-sm">
              <span className="block break-words text-fg">{problem.book}</span>
              <span className="block break-words text-xs text-fg-subtle">{problem.message}</span>
            </li>
          ))}
        </ul>
      </section>
    );
  });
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
export default function ProblemsList({ problems = [], problemCount = 0, running = false }) {
  if (problemCount === 0) return null;

  return (
    <Disclosure summary={`Problems (${problemCount.toLocaleString()})`}>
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
