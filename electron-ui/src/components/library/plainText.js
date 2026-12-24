// What starts a new paragraph in a publisher's text, whichever tags it is written with.
const BLOCKS = 'p, div, li, ul, ol, h1, h2, h3, h4, h5, h6, blockquote, tr';

/**
 * A book's description as paragraphs of plain text. Exports carry the publisher's HTML, which is somebody
 * else's and is never put on the page: it is read in a document of its own, where no script runs and
 * nothing is fetched, and only its text is taken.
 */
export function plainParagraphs(html) {
  const source = String(html ?? '');
  if (!source.trim()) return [];

  const { body } = new DOMParser().parseFromString(source, 'text/html');
  body.querySelectorAll('script, style, template, noscript').forEach((element) => element.remove());

  // Line breaks in the source only mean something when no tag says where the paragraphs are.
  const tagged = body.querySelector(`br, ${BLOCKS}`) !== null;
  if (tagged) {
    const walker = body.ownerDocument.createTreeWalker(body, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) walker.currentNode.data = walker.currentNode.data.replace(/\s+/g, ' ');
    body.querySelectorAll('br').forEach((element) => element.replaceWith('\n'));
    body.querySelectorAll(BLOCKS).forEach((element) => {
      element.prepend('\n');
      element.append('\n');
    });
  }

  return body.textContent
    .split('\n')
    .map((line) => line.replace(/\s+/g, ' ').trim())
    .filter(Boolean);
}
