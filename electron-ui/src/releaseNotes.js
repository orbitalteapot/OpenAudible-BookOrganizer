/**
 * A release's notes as points and paragraphs, `[{ kind: 'point' | 'text', text }]`. The organizer has
 * made plain text of them, with "•" for a list; here the lines that were broken for an editor's sake are
 * joined again. They come from the internet, so every `text` is only ever for showing as it is.
 */
export function parseReleaseNotes(notes) {
  const blocks = [];
  let open = null;

  for (const line of (notes ?? '').split('\n').map((raw) => raw.trim())) {
    if (!line) {
      open = null;
    } else if (open && !line.startsWith('•')) {
      open.text += ` ${line}`;
    } else {
      open = line.startsWith('•') ? { kind: 'point', text: line.slice(1).trim() } : { kind: 'text', text: line };
      blocks.push(open);
    }
  }
  return blocks;
}
