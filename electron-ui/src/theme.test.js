import { globSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { CLOTH_COUNT, clothIndex } from './cloth';

// The palettes are checked where they are defined, so a color tweak that breaks contrast fails here
// rather than in front of someone who cannot read the result.
const css = readFileSync(join(dirname(fileURLToPath(import.meta.url)), 'index.css'), 'utf8');

/** The `--color-*` channel triplets declared in the first block opened by `selector`. */
function tokensIn(selector) {
  const start = css.indexOf(`${selector} {`);
  if (start < 0) throw new Error(`No "${selector}" block in index.css`);
  const body = css.slice(start, css.indexOf('}', start));

  return Object.fromEntries(
    [...body.matchAll(/--color-([\w-]+):\s*(\d+) (\d+) (\d+);/g)].map(([, name, ...rgb]) => [name, rgb.map(Number)])
  );
}

/** WCAG 2.x relative luminance and contrast ratio. */
function luminance(rgb) {
  const [r, g, b] = rgb.map((channel) => {
    const c = channel / 255;
    return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(a, b) {
  const [light, dark] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (light + 0.05) / (dark + 0.05);
}

const light = tokensIn('\n  :root');
const darkExplicit = tokensIn(":root[data-theme='dark']");
const darkSystem = tokensIn(":root:not([data-theme='light'])");

// Dark only overrides the colors that differ, so it inherits the rest from :root.
const PALETTES = { light, dark: { ...light, ...darkExplicit } };

const GROUNDS = ['canvas', 'surface', 'raised'];
const TEXT = ['fg', 'fg-muted', 'fg-subtle', 'accent', 'accent-hover', 'brass', 'positive', 'caution', 'critical'];
// Edges that identify a control, and the focus ring (drawn in the accent).
const BOUNDARIES = ['line-strong', 'accent'];
// Text or icons drawn on a filled color.
const ON_FILL = [
  ['accent-fg', 'accent'],
  ['accent-fg', 'accent-hover'],
  ['critical-solid-fg', 'critical-solid'],
];
// The covers made for books without a picture: the title and author, and the number stamped in foil.
const CLOTHS = Array.from({ length: CLOTH_COUNT }, (_, index) => `cloth-${index}`);
const ON_CLOTH = CLOTHS.flatMap((cloth) => [
  ['cloth-fg', cloth],
  ['foil', cloth],
]);
// The same in both themes, so the dark palette leaves them to :root.
const SHARED = ['critical-solid', 'critical-solid-fg', 'cloth-fg', 'foil', ...CLOTHS];

describe('theme tokens', () => {
  it('writes the dark palette identically for Dark and for System on a dark system', () => {
    expect(darkSystem).toEqual(darkExplicit);
  });

  it('gives the dark palette a value for every color the light one themes', () => {
    expect(Object.keys(darkExplicit).sort()).toEqual(Object.keys(light).filter((name) => !SHARED.includes(name)).sort());
  });

  it('defines every cloth a book can be bound in', () => {
    expect(Object.keys(light).filter((name) => /^cloth-\d+$/.test(name))).toEqual(CLOTHS);
  });

  it('binds a series in one cloth, whoever its authors are, and always the same', () => {
    const first = clothIndex({ title: 'Leviathan Wakes', author: 'James S. A. Corey', seriesName: 'The Expanse' });

    expect(clothIndex({ title: "Caliban's War", author: 'J. Corey', seriesName: 'the expanse ' })).toBe(first);
    expect(first).toBeLessThan(CLOTH_COUNT);
    // A book with nothing but a title still gets one.
    expect(clothIndex({ title: 'Untitled' })).toBeGreaterThanOrEqual(0);
  });

  it.each(ON_CLOTH)('%s stamped on %s clears 4.5:1', (lettering, cloth) => {
    expect(contrast(light[lettering], light[cloth])).toBeGreaterThanOrEqual(4.5);
  });

  describe.each(Object.entries(PALETTES))('%s', (_, palette) => {
    it.each(TEXT.flatMap((fg) => GROUNDS.map((ground) => [fg, ground])))(
      '%s text on %s clears 4.5:1',
      (fg, ground) => {
        expect(contrast(palette[fg], palette[ground])).toBeGreaterThanOrEqual(4.5);
      }
    );

    it.each(BOUNDARIES.flatMap((edge) => GROUNDS.map((ground) => [edge, ground])))(
      '%s as a boundary on %s clears 3:1',
      (edge, ground) => {
        expect(contrast(palette[edge], palette[ground])).toBeGreaterThanOrEqual(3);
      }
    );

    it.each(ON_FILL)('%s on %s clears 4.5:1', (fg, fill) => {
      expect(contrast(palette[fg], palette[fill])).toBeGreaterThanOrEqual(4.5);
    });
  });
});

describe('the edges of controls', () => {
  const root = dirname(fileURLToPath(import.meta.url));
  const edges = globSync('components/**/*.jsx', { cwd: root })
    .filter((file) => !file.includes('__tests__'))
    .flatMap((file) =>
      [...readFileSync(join(root, file), 'utf8').matchAll(/(?<![\w-])border-line-strong\/\d+/g)].map((match) => `${file.replaceAll('\\', '/')}: ${match[0]}`)
    );

  it('are never thinned with an opacity, which takes them below 3:1', () => {
    // What is left is no control: the lines of a folder tree, a gap on a shelf, the frame of a menu.
    expect(edges.sort()).toEqual([
      'components/library/BookDrawer.jsx: border-line-strong/60',
      'components/library/SeriesShelves.jsx: border-line-strong/70',
      'components/library/Welcome.jsx: border-line-strong/70',
      'components/sort/LayoutCard.jsx: border-line-strong/60',
      'components/ui/FilterChip.jsx: border-line-strong/60',
      'components/ui/Menu.jsx: border-line-strong/40',
    ]);
  });
});

describe('index.html', () => {
  const html = readFileSync(join(dirname(fileURLToPath(import.meta.url)), '../index.html'), 'utf8');
  const policy = /http-equiv="Content-Security-Policy" content="([^"]+)"/.exec(html)[1];

  it('lets the page load nothing from the internet', () => {
    expect(policy).not.toMatch(/https:|\*(?![;\s]|$)|http:(?!\/\/(127\.0\.0\.1|localhost):)/);
    expect(policy).toContain("font-src 'self'");
  });

  it("colors a phone's toolbar as the page", () => {
    const hex = ([r, g, b]) => `#${[r, g, b].map((channel) => channel.toString(16).padStart(2, '0')).join('')}`;

    expect(html).toContain(`content="${hex(light.canvas)}"`);
    expect(html).toContain(`content="${hex(darkExplicit.canvas)}"`);
  });

  it("matches the desktop window's background, so opening it does not flash", () => {
    const main = readFileSync(join(dirname(fileURLToPath(import.meta.url)), '../electron/main.js'), 'utf8');
    const [, dark, bright] = /WINDOW_BACKGROUND = \{ dark: '(#\w+)', light: '(#\w+)' \}/.exec(main);

    expect(html).toContain(`content="${bright}"`);
    expect(html).toContain(`content="${dark}"`);
  });
});
