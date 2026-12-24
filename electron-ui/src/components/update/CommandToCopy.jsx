import { useRef, useState } from 'react';
import { Check, Copy } from 'lucide-react';
import Button from '../ui/Button';

/** Copies the text of `element` the old way, which also works on a page served over plain HTTP. */
function copySelection(element) {
  const selection = window.getSelection();
  selection.removeAllRanges();
  const range = document.createRange();
  range.selectNodeContents(element);
  selection.addRange(range);
  return document.execCommand?.('copy') ?? false;
}

/**
 * A command to run elsewhere, with a button that copies it. Browsers give the clipboard only to pages
 * on HTTPS or on the same computer, and a home server is usually neither; there the command is selected
 * and copied from the page, and if the browser refuses that too it is left selected, one key press away.
 */
export default function CommandToCopy({ command, label }) {
  const codeRef = useRef(null);
  // 'copied', or 'selected' when the browser would not copy it.
  const [result, setResult] = useState(null);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(command);
      setResult('copied');
    } catch {
      setResult(copySelection(codeRef.current) ? 'copied' : 'selected');
    }
  };

  return (
    <div>
      <div className="flex flex-col gap-2 rounded border border-line bg-raised p-2 sm:flex-row sm:items-center sm:gap-3 sm:pl-3">
        <pre
          aria-label={label}
          className="min-w-0 flex-1 whitespace-pre-wrap px-1 py-1 [overflow-wrap:anywhere] sm:px-0"
        >
          <code ref={codeRef} className="font-mono text-xs text-fg">
            {command}
          </code>
        </pre>
        <Button icon={result === 'copied' ? Check : Copy} onClick={copy} className="max-sm:w-full">
          {result === 'copied' ? 'Copied' : 'Copy'}
        </Button>
      </div>
      <p role="status" className="mt-1 text-xs text-fg-muted empty:hidden">
        {result === 'copied' && <span className="sr-only">Copied.</span>}
        {result === 'selected' &&
          'Your browser does not let this page copy. The command is selected: press Ctrl+C or Cmd+C.'}
      </p>
    </div>
  );
}
