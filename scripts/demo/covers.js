/**
 * Draws the covers of the demo library: original pictures, made of a few flat shapes each, for books whose
 * real covers belong to somebody. A series is one design in several versions, as a publisher's would be.
 *
 * `renderCovers` needs a Playwright browser, which sets the titles in the app's own Literata; the
 * pictures themselves are SVG. Nothing is random: what looks it comes from a generator seeded per book.
 */
const fs = require('fs');
const path = require('path');

const FONTS = path.join(__dirname, '..', '..', 'electron-ui', 'node_modules', '@fontsource-variable');
const PIXELS = 800;

// One palette for the whole shelf: the app's bottle green and brass, and the inks that sit well with them.
const INK = '#14211d';
const NIGHT = '#17262f';
const BOTTLE = '#14523e';
const MOSS = '#4f6b4a';
const SAGE = '#a9b99a';
const TEAL = '#1f5a5e';
const SEA = '#5d8f8c';
const MIST = '#c9d3c4';
const CREAM = '#f3ead6';
const SAND = '#e2cfa4';
const BRASS = '#d9a441';
const AMBER = '#c9792f';
const RUST = '#a5472c';
const OXBLOOD = '#6b2529';
const ROSE = '#c98b7b';
const PLUM = '#46304c';

/** Mulberry32: numbers from 0 to 1 that are the same on every run. */
function seeded(seed) {
  let state = seed;
  return () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const n = (value) => Number(value.toFixed(1));
const range = (count) => Array.from({ length: count }, (_, index) => index);
const polar = (cx, cy, radius, degrees) => {
  const angle = ((degrees - 90) * Math.PI) / 180;
  return [n(cx + radius * Math.cos(angle)), n(cy + radius * Math.sin(angle))];
};

const paper = (fill) => `<rect width="1000" height="1000" fill="${fill}"/>`;
const box = (x, y, width, height, fill, more = '') => `<rect x="${n(x)}" y="${n(y)}" width="${n(width)}" height="${n(height)}" fill="${fill}" ${more}/>`;
const disc = (cx, cy, r, fill, more = '') => `<circle cx="${n(cx)}" cy="${n(cy)}" r="${n(r)}" fill="${fill}" ${more}/>`;
const ring = (cx, cy, r, stroke, width, more = '') => `<circle cx="${n(cx)}" cy="${n(cy)}" r="${n(r)}" fill="none" stroke="${stroke}" stroke-width="${width}" ${more}/>`;
const shape = (d, fill, more = '') => `<path d="${d}" fill="${fill}" ${more}/>`;
const line = (d, stroke, width, more = '') => `<path d="${d}" fill="none" stroke="${stroke}" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round" ${more}/>`;
const at = (x, y, rotation, body, scale = 1) => `<g transform="translate(${n(x)} ${n(y)}) rotate(${n(rotation)}) scale(${scale})">${body}</g>`;

/** A curve through points across the page, `height` giving its y at each x. */
function crest(height, step = 25) {
  const points = range(1000 / step + 1).map((index) => [index * step, n(height(index * step))]);
  return points.map(([x, y]) => `${x} ${y}`).join('L');
}

/** Land or water from a rolling edge down to the foot of the page. */
const hills = (y, swell, seed, fill) => {
  const random = seeded(seed);
  const waves = [1, 2, 3.3].map((frequency) => ({ frequency: frequency * (0.8 + random() * 0.5), phase: random() * 6.3, size: swell / frequency }));
  const height = (x) => y + waves.reduce((sum, wave) => sum + wave.size * Math.sin((x / 1000) * 6.283 * wave.frequency * 0.8 + wave.phase), 0);
  return shape(`M0 1000L${crest(height)}L1000 1000Z`, fill);
};

/** Stars, but none behind a title at the top left. */
const stars = (count, seed, bottom) => {
  const random = seeded(seed);
  return range(count)
    .map(() => [random() * 1000, random() * bottom, 1.6 + random() * 3, 0.4 + random() * 0.6])
    .filter(([x, y]) => x > 700 || y > 390)
    .map(([x, y, r, opacity]) => disc(x, y, r, CREAM, `opacity="${n(opacity)}"`))
    .join('');
};

/** A leaf standing up from 0,0. */
const leaf = (length, width) => `M0 0C${width} ${-length * 0.3} ${width * 0.8} ${-length * 0.75} 0 ${-length}C${-width * 0.8} ${-length * 0.75} ${-width} ${-length * 0.3} 0 0Z`;

/** A big dog walking to the left. */
const HOUND = [
  'M322 372C318 366 322 360 330 358L344 348C348 340 356 334 364 332L362 312L378 322L386 308L394 328',
  'C408 330 420 326 434 324C466 322 500 336 532 330C552 326 572 322 590 330C606 322 622 306 634 284C638 276 646 280 644 290C638 318 624 340 604 350',
  'C604 372 616 384 626 398C632 408 628 424 630 446L640 454L614 454L612 412C598 400 584 392 576 378C570 392 562 402 556 414L560 446L570 454L544 454L538 410C544 396 546 384 544 372',
  'C520 380 494 382 470 376C464 392 460 404 456 416L460 446L470 454L444 454L438 414L440 384C430 396 418 402 408 414L396 434L406 444L382 440L390 410C398 396 402 384 400 368C388 366 378 372 366 374C352 378 336 380 322 372Z',
].join('');

/* ---- Sherlock Holmes: one round window on the night, and something in it to be looked into. ---- */

const holmes = (inside, { ground = NIGHT, glass = '#22383f' } = {}) => ({
  art: [
    paper(ground),
    `<clipPath id="lens"><circle cx="500" cy="365" r="265"/></clipPath><g transform="translate(20 0) scale(.96)">`,
    disc(500, 365, 265, glass),
    `<g clip-path="url(#lens)">${inside}</g>`,
    ring(500, 365, 265, BRASS, 7),
    ring(500, 365, 288, BRASS, 2),
    '</g>',
  ].join(''),
  title: { top: 666, color: CREAM, align: 'center' },
});

const HOLMES = {
  // The scarlet thread, wound through a colorless skein.
  'A Study in Scarlet': () =>
    holmes(
      [
        ...range(9).map((index) => line(`M180 ${165 + index * 50}C340 ${115 + index * 50} 420 ${225 + index * 50} 560 ${165 + index * 50}S760 ${115 + index * 50} 840 ${175 + index * 50}`, '#6f8a8b', 4, 'opacity=".55"')),
        line('M180 480C330 560 330 230 470 250S500 520 610 470S640 210 850 260', '#c33d32', 13),
      ].join('')
    ),
  // Four marks at the four corners of a plan.
  'The Sign of the Four': () =>
    holmes(
      [
        ...range(4).map((index) => at(500, 365, index * 90, `${line('M0 -20L0 -250', SAND, 4, 'opacity=".8"')}${disc(0, -140, 34, BRASS)}${line('M-19 -140L19 -140M0 -159L0 -121', NIGHT, 7)}`)),
        range(4).map((index) => at(500, 365, 45 + index * 90, shape('M0 0L26 -62L0 -225L-26 -62Z', '#8fa7a1', 'opacity=".45"'))).join(''),
        disc(500, 365, 17, CREAM),
      ].join(''),
      { ground: '#3a2a1f', glass: '#54402c' }
    ),
  // Pipe smoke over the roofs of Baker Street.
  'The Adventures of Sherlock Holmes': () =>
    holmes(
      [
        disc(610, 270, 74, CREAM),
        ...[[220, 455, 90], [318, 420, 80], [406, 475, 96], [510, 435, 88], [606, 480, 84], [698, 440, 100]].map(([x, y, width], index) =>
          [
            shape(`M${x} 700L${x} ${y}L${x + width / 2} ${y - 46}L${x + width} ${y}L${x + width} 700Z`, index % 2 ? '#101c22' : '#16272d'),
            box(x + width * 0.68, y - 62, 17, 50, '#101c22'),
            box(x + width * 0.24, y + 34, 15, 26, BRASS), box(x + width * 0.58, y + 34, 15, 26, index % 3 ? '#2f474b' : BRASS),
          ].join('')
        ),
        line('M383 372C340 320 430 290 380 240S420 160 370 90', '#9fb3ad', 15, 'opacity=".5"'),
        line('M580 390C545 345 610 320 570 270', '#9fb3ad', 11, 'opacity=".4"'),
      ].join(''),
      { ground: '#1d3b38', glass: '#2d5550' }
    ),
  // Two eyes on the moor.
  'The Hound of the Baskervilles': () =>
    holmes(
      [
        disc(500, 300, 128, '#e9dfb8'),
        disc(500, 300, 170, '#e9dfb8', 'opacity=".16"'),
        shape('M200 640L200 480C300 440 350 470 420 440C500 405 560 420 640 450C710 470 760 455 820 480L820 640Z', '#0e1719'),
        // The hound on the ridge, its head low.
        shape(HOUND, '#0e1719'),
        disc(352, 353, 5.5, BRASS),
        shape('M180 640L180 540C300 505 420 560 540 520S740 500 840 530L840 640Z', '#1c2f30'),
      ].join(''),
      { ground: '#101a1d', glass: '#33504f' }
    ),
  // The falls at Reichenbach.
  'The Return of Sherlock Holmes': () =>
    holmes(
      [
        shape('M200 60L440 60C420 200 450 330 415 660L200 660Z', '#152228'),
        shape('M800 60L575 60C600 190 560 340 600 660L800 660Z', '#101b20'),
        ...range(9).map((index) => line(`M${450 + index * 15} 60C${440 + index * 15} 250 ${452 + index * 14} 400 ${436 + index * 18} 660`, index % 3 === 1 ? '#ffffff' : '#a9c4c1', index % 3 === 1 ? 7 : 4, `opacity="${index % 2 ? 0.9 : 0.55}"`)),
        shape('M200 660L200 590C330 540 420 600 500 570S700 590 800 560L800 660Z', '#c9dad4', 'opacity=".5"'),
        // One man on the path above it.
        line('M610 288L800 268', BRASS, 6),
        shape('M668 278L672 236C672 226 690 226 690 236L694 276Z', CREAM), disc(681, 217, 10, CREAM),
      ].join(''),
      { ground: '#24343f', glass: '#3f5c66' }
    ),
  // The cases themselves, filed.
  'The Case-Book of Sherlock Holmes': () =>
    holmes(
      [[250, 56, RUST, 150], [310, 44, BOTTLE, 200], [358, 70, SAND, 180], [432, 38, '#27424a', 215], [474, 58, BRASS, 165], [536, 48, OXBLOOD, 205], [588, 66, SEA, 185], [658, 42, SAND, 160], [704, 54, BOTTLE, 210]]
        .map(([x, width, fill, top]) => [box(x, top + 20, width, 560 - top - 20, fill, 'rx="3"'), box(x, top + 48, width, 6, INK, 'opacity=".35"'), box(x, 490, width, 6, INK, 'opacity=".35"')].join(''))
        .concat(box(200, 552, 600, 14, '#0e1719'), box(200, 566, 600, 90, '#2a1c17'))
        .join(''),
      { ground: '#2b1e1c', glass: '#46322a' }
    ),
};

/* ---- Oz: the city on the horizon, in rays, each book in the colors of its own country. ---- */

const oz = ({ sky, rays, sun, towers, front, title }) => ({
  art: [
    paper(sky),
    ...range(24).map((index) => {
      const [x1, y1] = polar(500, 680, 1100, index * 15 - 3.75);
      const [x2, y2] = polar(500, 680, 1100, index * 15 + 3.75);
      return shape(`M500 680L${x1} ${y1}L${x2} ${y2}Z`, rays);
    }),
    disc(500, 680, 236, sun),
    range(13).map((index) => {
      const spread = Math.abs(index - 6);
      const height = 278 - spread * 32 + (index % 2) * 46;
      const width = 38;
      const x = 500 + (index - 6) * 42;
      const [left, right, top] = [x - width / 2, x + width / 2, 736 - height];
      return shape(`M${left} 780L${left} ${top + 46}C${left} ${top + 20} ${x - 5} ${top + 14} ${x} ${top - 22}C${x + 5} ${top + 14} ${right} ${top + 20} ${right} ${top + 46}L${right} 780Z`, towers[index % towers.length]);
    }).join(''),
    front,
  ].join(''),
  title: { top: 72, color: CREAM, align: 'center', ...title },
});

const ROAD = 'M486 690C520 730 380 770 420 830C450 880 330 930 250 1000L760 1000C700 930 610 890 590 830C570 770 560 730 514 690Z';

const OZ = {
  'The Wonderful Wizard of Oz': () =>
    oz({
      sky: '#1b6a50', rays: '#1f7559', sun: '#8cc9a0', towers: ['#0f4636', '#155642', '#0c3a2d'],
      front: [
        hills(752, 20, 4, '#0b3126'),
        // The road, laid in brick.
        '<g transform="translate(0 226) scale(1 .774)">',
        `<clipPath id="road"><path d="${ROAD}"/></clipPath>`, shape(ROAD, '#e4b84e'), '<g clip-path="url(#road)">',
        line('M476 712L526 712M446 742L548 742M416 778L568 778M414 818L586 818M424 862L606 862M372 912L648 912M300 962L716 962', '#b5842a', 4),
        line('M500 690L502 712M480 712L478 742M520 742L524 778M470 778L474 818M530 818L538 862M480 862L474 912M590 912L604 962M420 912L396 962M520 962L524 1000', '#b5842a', 4),
        '</g></g>',
      ].join(''),
    }),
  'The Marvelous Land of Oz': () =>
    oz({
      sky: '#4c3355', rays: '#573b60', sun: '#d98a3d', towers: ['#2c1c36', '#382343', '#24162c'],
      front: [
        hills(752, 20, 9, '#1f1226'),
        ...[[230, 868, 0.95], [770, 876, 1.15], [510, 910, 0.75]].map(([x, y, scale]) =>
          at(x, y, 0, [`<ellipse rx="96" ry="72" fill="#c4682a"/><ellipse rx="66" ry="72" fill="#d98a3d"/><ellipse rx="28" ry="72" fill="#e7a452"/>`, line('M0 -70C0 -92 12 -100 26 -104', '#5e7d4a', 13)].join(''), scale)),
      ].join(''),
    }),
  'Ozma of Oz': () =>
    oz({
      sky: '#a33a30', rays: '#af463a', sun: '#efcf96', towers: ['#5f1f22', '#702727', '#531a1e'],
      front: range(5).map((row) => shape(
        `M0 1000L0 ${752 + row * 54}${range(10).map((index) => `q50 ${row % 2 ? -44 : 44} 100 0`).join('')}L1000 1000Z`,
        [TEAL, '#2b6d6c', '#1a4a50', '#276163', '#123a40'][row])).join(''),
    }),
  'The Emerald City of Oz': () =>
    oz({
      sky: '#e6d9b4', rays: '#ecdfbd', sun: '#f7efd8', towers: ['#1d7a5a', '#2f946e', '#14523e'],
      title: { color: '#103a2c' },
      front: [
        hills(752, 16, 2, '#103a2c'),
        // A cut stone, for the city it is named after.
        at(500, 878, 0, [
          shape('M-150 -40L-96 -86L96 -86L150 -40L0 112Z', '#1d7a5a'),
          shape('M-96 -86L-56 -40L0 -86ZM96 -86L56 -40L0 -86Z', '#7cc7a0'),
          shape('M-56 -40L56 -40L0 112Z', '#4fae83'), shape('M-56 -40L0 -86L56 -40Z', '#b5e2c4'),
          shape('M-150 -40L-96 -86L-56 -40Z', '#36976f'), shape('M150 -40L96 -86L56 -40Z', '#36976f'),
        ].join(''), 0.82),
      ].join(''),
    }),
};

/* ---- Barsoom: a planet too close, two moons, and the dead sea bottom under them. ---- */

const barsoom = ({ sky, planet, bands, dust, dunes, x, moons }) => ({
  art: [
    paper(sky),
    stars(80, x, 760),
    `<clipPath id="planet"><circle cx="${x}" cy="650" r="280"/></clipPath>`,
    disc(x, 650, 280, planet),
    `<g clip-path="url(#planet)">${range(7).map((index) => shape(
      `M${x - 340} ${410 + index * 66}C${x - 160} ${375 + index * 66 + (index % 2) * 40} ${x + 130} ${450 + index * 66 - (index % 3) * 30} ${x + 340} ${400 + index * 66}l0 ${18 + (index % 3) * 13}C${x + 130} ${478 + index * 66} ${x - 160} ${422 + index * 66} ${x - 340} ${432 + index * 66}Z`, bands)).join('')}
     ${disc(x - 110, 600, 340, 'none', `stroke="${sky}" stroke-width="160" opacity=".3"`)}</g>`,
    ...moons.map(([mx, my, r]) => disc(mx, my, r, dust) + disc(mx + r * 0.36, my - r * 0.14, r * 0.86, sky, 'opacity=".82"')),
    dunes.map((fill, index) => hills(800 + index * 62, 38 - index * 8, x + index * 7, fill)).join(''),
  ].join(''),
  title: { top: 74, color: CREAM },
});

const BARSOOM = {
  'A Princess of Mars': () => barsoom({ sky: '#2a1a22', planet: '#c4562f', bands: '#a5402a', dust: CREAM, dunes: ['#7d2f26', '#5c2222', '#3d171b'], x: 660, moons: [[190, 500, 48], [292, 432, 20]] }),
  'The Gods of Mars': () => barsoom({ sky: '#12302f', planet: '#d9a441', bands: '#c0832f', dust: CREAM, dunes: ['#8a4a26', '#5f3322', '#33211d'], x: 340, moons: [[800, 480, 50], [700, 400, 20]] }),
  'The Warlord of Mars': () => barsoom({ sky: '#243447', planet: '#dfe2d2', bands: '#b9c8c2', dust: BRASS, dunes: ['#8ba5a5', '#5b7b82', '#334f5b'], x: 690, moons: [[214, 520, 44], [318, 448, 18]] }),
  'Thuvia, Maid of Mars': () => barsoom({ sky: '#3d2440', planet: '#d98873', bands: '#c26d60', dust: SAND, dunes: ['#6f7a52', '#48583f', '#28372d'], x: 380, moons: [[826, 510, 48], [724, 440, 20]] }),
};

/* ---- Anne: the island through the year. ---- */

const spruce = (x, y, height, fill) => at(x, y, 0, range(4).map((index) => {
  const [top, half] = [-height + index * height * 0.19, height * (0.12 + index * 0.065)];
  return shape(`M0 ${n(top)}L${n(half)} ${n(top + height * 0.36)}L${n(-half)} ${n(top + height * 0.36)}Z`, fill);
}).join('') + box(-height * 0.03, -height * 0.1, height * 0.06, height * 0.1, fill));

/** Rows running over a field towards the horizon. */
const furrows = (x, y, count, spread, stroke) =>
  range(count).map((index) => {
    const end = x + (index - (count - 1) / 2) * spread;
    return line(`M${x + (index - (count - 1) / 2) * spread * 0.16} ${y}Q${n((x + end) / 2)} ${n((y + 1000) / 2 - 20)} ${n(end)} 1010`, stroke, 7);
  }).join('');

const ANNE = {
  'Anne of Green Gables': () => {
    const random = seeded(7);
    return {
      art: [
        paper('#f0dfc3'),
        disc(720, 330, 92, '#e8b565'),
        hills(490, 30, 3, '#8fa678'), hills(560, 34, 12, '#5f8055'),
        // The house, with the gables it is known for.
        at(320, 560, 0, [
          shape('M-120 0L-120 -96L-60 -172L0 -96L0 0Z', CREAM), shape('M0 0L0 -108L112 -108L112 0Z', '#e4d8bd'),
          shape('M-136 -88L-60 -186L16 -88L0 -88L-60 -162L-120 -88Z', BOTTLE), shape('M-48 -172L104 -172L130 -100L10 -100Z', BOTTLE),
          box(70, -206, 24, 48, RUST), box(-76, -122, 32, 44, '#33584a'), box(-76, -48, 32, 48, '#33584a'), box(32, -76, 26, 34, '#33584a'), box(72, -76, 26, 34, '#33584a'),
        ].join('')),
        hills(640, 26, 21, '#b4533a'), furrows(560, 640, 13, 150, '#9c4230'),
        // Cherry in blossom along the top.
        line('M1010 40C860 70 760 60 640 120C590 145 560 150 520 146M810 64C780 110 740 140 690 160M905 52C900 120 860 170 830 200', '#5b4034', 13),
        range(70).map(() => { const along = random(); return disc(1000 - along * 480 + random() * 50 - 25, 40 + along * 105 + (random() - 0.35) * 130, 10 + random() * 15, random() > 0.45 ? '#fffaf0' : '#e9b3a4'); }).join(''),
      ].join(''),
      title: { bottom: 72, color: CREAM },
    };
  },
  'Anne of Avonlea': () => ({
    art: [
      paper('#a9cbbf'),
      disc(270, 250, 88, '#fbf3dc'),
      line('M560 210q28 -26 54 0q26 -26 54 0M690 280q20 -19 38 0q18 -19 38 0', '#355a52', 7),
      hills(470, 40, 31, '#6d9a78'), hills(560, 46, 14, '#e3bd62'),
      range(26).map((index) => { const x = 20 + index * 40; return line(`M${x} ${620 + (index % 3) * 12}l-8 -44M${x + 14} ${628 + (index % 2) * 12}l4 -48`, '#b88a33', 6); }).join(''),
      hills(664, 42, 41, '#c8993f'),
      spruce(120, 676, 210, '#1d4a3a'), spruce(214, 700, 160, '#27594a'), spruce(884, 668, 230, '#1d4a3a'), spruce(792, 690, 150, '#27594a'),
      hills(760, 26, 51, '#1d4a3a'),
    ].join(''),
    title: { bottom: 72, color: CREAM },
  }),
  'Anne of the Island': () => ({
    art: [
      paper('#e7b27f'),
      '<g transform="translate(0 -160)">',
      disc(500, 420, 128, '#f8e4b5'),
      box(0, 470, 1000, 530, '#3f7276'),
      range(8).map((index) => box(500 - 128 + index * 13, 486 + index * 24, 256 - index * 26, 8, '#f8e4b5', 'opacity=".85" rx="4"')).join(''),
      shape('M0 472L0 372C90 350 170 380 260 410C320 432 350 460 380 472Z', '#8e3b2c'), shape('M0 390C90 350 170 380 260 410L270 426C170 400 90 380 0 410Z', '#4f6b4a'),
      shape('M1000 472L1000 400C920 396 830 430 740 472Z', '#6f2c26'),
      // Maples on the near shore, turned.
      hills(716, 30, 61, '#2b2a28'),
      ...[[110, 690, 118, RUST], [230, 730, 84, AMBER], [900, 690, 130, '#b8502c'], [780, 735, 88, BRASS]].map(([x, y, r, fill]) => line(`M${x} ${y + 60}L${x} ${y - r}`, '#2b2a28', 12) + disc(x, y - r, r, fill) + line(`M${x} ${y - r * 0.3}l${-r * 0.4} ${-r * 0.5}M${x} ${y - r * 0.6}l${r * 0.4} ${-r * 0.5}`, '#2b2a28', 6)),
      box(0, 780, 1000, 400, '#2b2a28'),
      '</g>',
    ].join(''),
    title: { bottom: 72, color: CREAM },
  }),
  "Anne's House of Dreams": () => ({
    art: [
      paper('#2f4a5e'),
      stars(56, 77, 430),
      '<g transform="translate(0 -110)">',
      shape('M716 300L-20 150L-20 330Z', '#f4dc9b', 'opacity=".28"'), shape('M716 300L-20 205L-20 275Z', '#f4dc9b', 'opacity=".4"'),
      box(0, 560, 1000, 440, '#213a4d'),
      range(8).map((index) => line(`M${60 + ((index * 173) % 700)} ${590 + index * 15}l${60 + (index % 3) * 40} 0`, '#6f94a0', 4, 'opacity=".7"')).join(''),
      // The light on Four Winds Point.
      shape('M676 640L692 350L768 350L784 640Z', CREAM), shape('M686 470L774 470L779 550L681 550Z', RUST),
      box(680, 330, 100, 22, INK), box(700, 272, 60, 58, '#f8dc8d'), shape('M690 274L730 226L770 274Z', RUST),
      shape('M360 740C500 690 600 632 760 626S920 628 1000 640L1000 1200L360 1200Z', '#14252f'),
      hills(712, 18, 71, '#14252f'), box(0, 900, 1000, 300, '#14252f'),
      at(210, 700, 0, [shape('M-74 0L-74 -62L0 -122L74 -62L74 0Z', '#e8dfca'), shape('M-92 -52L0 -130L92 -52L74 -46L0 -108L-74 -46Z', '#4c6b62'), box(-16, -46, 32, 46, '#f3c65f'), box(38, -104, 18, 44, '#8c4636')].join('')),
      '</g>',
    ].join(''),
    title: { bottom: 72, color: CREAM },
  }),
};

/* ---- Father Brown: black, paper and one color, cut as simply as a parish notice. ---- */

const brown = (ground, art, ink = INK) => ({ art: [paper(ground), art].join(''), title: { top: 76, color: ink } });

const BROWN = {
  'The Innocence of Father Brown': () =>
    brown('#dfc78f', [
      // The umbrella.
      line('M500 520L500 838C500 900 588 900 588 838', INK, 24),
      shape('M150 690C150 470 320 370 500 370S850 470 850 690C800 640 730 640 675 690C630 640 550 640 500 690C450 640 370 640 325 690C270 640 200 640 150 690Z', INK),
      line('M500 376C410 450 350 560 325 684M500 376C590 450 650 560 675 684M500 376L500 684', '#dfc78f', 5),
      line('M500 370L500 332', INK, 16),
    ].join('')),
  'The Wisdom of Father Brown': () =>
    brown(TEAL, [
      // A rose window.
      disc(500, 660, 262, INK),
      range(12).map((index) => at(500, 660, index * 30, shape('M0 -92C40 -130 40 -196 0 -236C-40 -196 -40 -130 0 -92Z', [BRASS, '#e9dcbb', RUST][index % 3]))).join(''),
      range(6).map((index) => at(500, 660, index * 60, shape('M0 -26C24 -46 24 -66 0 -82C-24 -66 -24 -46 0 -26Z', index % 2 ? '#e9dcbb' : SEA))).join(''),
      disc(500, 660, 18, BRASS), ring(500, 660, 262, '#e9dcbb', 5),
    ].join(''), CREAM),
  'The Incredulity of Father Brown': () =>
    brown('#b4503a', [
      // A keyhole, and the light of the other side on the floor.
      disc(500, 560, 118, INK), shape('M452 610L548 610L606 1000L394 1000Z', INK),
      disc(500, 560, 64, '#f0d9a0'), shape('M482 590L518 590L560 1000L440 1000Z', '#f0d9a0'),
      line('M500 528L500 640M470 562L530 562', '#b4503a', 13),
    ].join(''), CREAM),
};

/* ---- The rest: one idea each. ---- */

const LUPIN = {
  'Ars\u00e8ne Lupin, Gentleman Burglar': () => ({
    art: [
      paper('#24182c'),
      shape('M0 1000L0 640L1000 360L1000 1000Z', '#33223d'),
      // A top hat and an eyeglass: there is nothing else to see of him.
      at(590, 680, -9, [
        `<ellipse cx="0" cy="52" rx="280" ry="46" fill="#0f0a14"/>`,
        shape('M-172 50C-180 -80 -190 -190 -200 -292C-110 -322 110 -322 200 -292C190 -190 180 -80 172 50C90 80 -90 80 -172 50Z', '#0f0a14'),
        shape('M-177 -22C-90 8 90 8 177 -22L172 42C90 70 -90 70 -172 42Z', OXBLOOD),
        line('M-196 -284C-110 -262 110 -262 196 -284', '#4b3a57', 5),
      ].join('')),
      ring(690, 842, 70, BRASS, 12), disc(690, 842, 64, '#f2e2b4', 'opacity=".22"'), line('M662 818L696 790', CREAM, 8, 'opacity=".8"'), line('M744 888C784 920 770 960 800 1010', BRASS, 5),
    ].join(''),
    title: { top: 74, color: CREAM, size: 92 },
  }),
  'The Hollow Needle': () => ({
    art: [
      paper('#d9c9a3'),
      disc(330, 480, 118, '#c65a3a'),
      // The rock off \u00c9tretat, and the arch beside it.
      shape('M560 830L606 560L636 392L650 340L668 396L704 560L752 830Z', CREAM), shape('M650 340L668 396L704 560L752 830L664 830L656 560Z', '#c9b98f'),
      shape('M1000 830L1000 330C940 336 900 350 872 380C836 430 830 520 818 610L842 830L900 830C890 740 900 640 930 600C960 640 966 740 960 830Z', '#efe4c6'),
      line('M640 470L664 470M628 540L676 540M618 610L690 610M606 690L706 690M872 440L1000 428M850 520L1000 508', '#ab9a6e', 5),
      box(0, 800, 1000, 200, '#27525a'),
      range(9).map((index) => line(`M${40 + ((index * 211) % 820)} ${826 + index * 18}l${80 + (index % 3) * 50} 0`, '#7da5a0', 5)).join(''),
    ].join(''),
    title: { top: 74, color: '#24343a' },
  }),
};

const SINGLES = {
  Frankenstein: () => ({
    art: [
      paper('#b9cbd0'),
      disc(500, 520, 210, '#e8eee9'),
      ...[[-60, 640, 420, '#8fabb5'], [600, 610, 460, '#7f9eab'], [260, 700, 330, '#a4bcc3']].map(([x, base, width, fill]) => shape(`M${x} ${base + 200}L${x + width * 0.32} ${base - 210}L${x + width * 0.5} ${base - 90}L${x + width * 0.66} ${base - 250}L${x + width} ${base + 200}Z`, fill)),
      shape('M0 1000L0 740L150 690L260 742L390 690L520 748L660 700L800 752L1000 690L1000 1000Z', '#eef2ee'),
      shape('M0 1000L0 850L190 800L330 860L560 815L760 870L1000 810L1000 1000Z', '#ccd9d8'),
      // Far off, and larger than a man should be.
      shape('M470 742L484 664C480 640 482 616 496 606L494 598C488 588 490 566 506 564C522 564 526 586 518 598L518 604C534 612 542 632 540 654L548 700L536 702L530 672L528 742L512 742L506 690L490 742Z', '#17262f'),
    ].join(''),
    title: { top: 74, color: '#17262f' },
  }),
  Dracula: () => ({
    art: [
      paper('#2a0f16'),
      disc(500, 470, 262, '#b8323a'), disc(500, 470, 262, 'none', 'stroke="#d8524e" stroke-width="3"'),
      shape('M0 1000L0 800C120 790 220 760 300 700C340 670 360 640 400 620L610 620C650 650 690 700 760 730C840 770 920 790 1000 780L1000 1000Z', '#14070c'),
      // The castle.
      shape('M396 640L396 470L418 420L440 470L440 540L468 540L468 380L496 300L524 380L524 500L556 500L556 440L580 384L604 440L604 640Z', '#14070c'),
      box(489, 410, 14, 30, BRASS), box(411, 492, 12, 24, BRASS), box(574, 470, 12, 24, BRASS),
      ...[[250, 330, 1], [742, 296, 0.75], [690, 400, 0.5], [330, 250, 0.45]].map(([x, y, scale]) => at(x, y, -8, shape('M0 0C14 -20 26 -22 34 -14C60 -40 96 -40 124 -14C96 -16 84 0 80 18C62 6 46 10 34 30C28 20 10 20 0 34C-10 20 -28 20 -34 30C-46 10 -62 6 -80 18C-84 0 -96 -16 -124 -14C-96 -40 -60 -40 -34 -14C-26 -22 -14 -20 0 0Z', '#14070c'), scale)),
    ].join(''),
    title: { bottom: 72, color: CREAM, align: 'center' },
  }),
  'Pride and Prejudice': () => {
    // A Regency wallpaper, and the label pasted on it.
    const sprig = [line('M0 60C6 20 -6 -10 0 -46', '#7d9274', 5), ...[-1, 1].flatMap((side) => [at(0, 30, side * 52, shape(leaf(44, 15), '#7d9274')), at(0, 4, side * 46, shape(leaf(36, 12), '#7d9274'))]), ...range(5).map((index) => at(0, -58, index * 72, shape(leaf(28, 15), '#d08f7f'))), disc(0, -58, 8, BRASS)].join('');
    return {
      art: [
        paper('#dfe4d0'),
        range(7).flatMap((row) => range(7).map((column) => at(column * 166 + (row % 2) * 83 - 40, row * 166 + 10, row % 2 ? 14 : -14, sprig))).join(''),
        box(150, 260, 700, 480, BOTTLE, 'rx="240"'), box(168, 278, 664, 444, 'none', `rx="222" stroke="${BRASS}" stroke-width="4"`),
      ].join(''),
      title: { middle: 500, color: CREAM, align: 'center', width: 540, size: 92 },
    };
  },
  'Moby-Dick': () => ({
    art: [
      paper('#d8d3b9'),
      // The ship, on the last strip of daylight.
      at(700, 268, 0, [shape('M-90 0L90 0L66 34L-68 34Z', INK), line('M-46 0L-46 -118M8 0L8 -150M56 0L56 -104', INK, 6), shape('M-78 -14C-66 -50 -66 -80 -74 -106L-24 -106C-16 -80 -16 -50 -22 -14ZM-22 -16C-10 -62 -10 -104 -20 -138L40 -138C50 -104 50 -62 42 -16ZM40 -14C48 -46 48 -70 42 -92L78 -92C84 -70 84 -46 78 -14Z', '#8f8a74')].join('')),
      `<path d="M0 1000L0 296q50 -26 100 0t100 0t100 0t100 0t100 0t100 0t100 0t100 0t100 0t100 0L1000 1000Z" fill="#2f6a70"/>`,
      hills(420, 26, 5, '#23565f'), hills(560, 26, 8, '#1a444e'), hills(760, 26, 13, '#12323c'),
      // And under it.
      '<g transform="translate(0 -44)">',
      shape('M96 640C100 500 260 430 440 452C590 470 700 540 800 560C850 566 880 540 900 500C930 520 936 560 926 592C950 600 966 622 968 654C930 660 896 650 870 628C800 660 700 690 590 706C420 734 100 760 96 640Z', '#eef0e2'),
      shape('M104 662C230 690 430 690 600 640C700 612 780 600 868 628C800 660 700 690 590 706C420 734 130 756 104 662Z', '#c6d2c8'),
      disc(250, 612, 9, INK), line('M112 640C170 664 220 664 262 650', '#8ca39f', 6), shape('M400 672C416 716 452 746 502 752C504 724 498 696 480 672Z', '#dfe5d8'),
      line('M420 480C440 470 470 474 486 484M520 500C545 494 566 502 580 514', '#a9bab2', 5),
      '</g>',
    ].join(''),
    title: { bottom: 72, color: CREAM },
  }),
  'Treasure Island': () => {
    // Soundings round an island, and the way to the spot.
    const coast = (scale) => `M${[[500, 250], [640, 262], [742, 350], [724, 452], [800, 540], [742, 668], [600, 700], [520, 772], [390, 742], [330, 640], [232, 580], [262, 450], [350, 392], [380, 290]].map(([x, y]) => [500 + (x - 510) * scale, 520 + (y - 510) * scale]).map(([x, y], index, all) => {
      const [nx, ny] = all[(index + 1) % all.length];
      return `${index ? '' : `${n((x + nx) / 2)} ${n((y + ny) / 2)}`}Q${n(nx)} ${n(ny)} ${n((nx + all[(index + 2) % all.length][0]) / 2)} ${n((ny + all[(index + 2) % all.length][1]) / 2)}`;
    }).join('')}Z`;
    return {
      art: [
        paper('#2a6468'),
        '<g transform="translate(24 -46) scale(.86)">',
        [1.62, 1.44, 1.28, 1.14].map((scale, index) => shape(coast(scale), ['#2f6e71', '#387a7b', '#468987', '#5d9c96'][index])).join(''),
        shape(coast(1), '#e7d3a0'), shape(coast(0.72), '#cdbf83'), shape(coast(0.42), '#a7ab6d'),
        line('M640 660C560 640 560 560 480 560S380 500 440 430S560 420 580 372', '#8c3527', 9, 'stroke-dasharray="2 26"'),
        line('M560 330L606 376M606 330L560 376', '#a83226', 15),
        '</g>',
        at(186, 812, 12, [range(8).map((index) => at(0, 0, index * 45, shape(`M0 ${index % 2 ? -48 : -86}L13 -13L0 0Z`, CREAM) + shape(`M0 ${index % 2 ? -48 : -86}L-13 -13L0 0Z`, BRASS))).join(''), ring(0, 0, 58, CREAM, 3)].join('')),
      ].join(''),
      title: { bottom: 64, color: CREAM, align: 'right', width: 560 },
    };
  },
  'The Time Machine': () => ({
    art: [
      paper('#173a35'),
      // Hours going by, faster the farther out.
      range(8).map((index) => {
        const radius = 66 + index * 50;
        const start = index * 41;
        const [x1, y1] = polar(690, 700, radius, start);
        const [x2, y2] = polar(690, 700, radius, start + 215 + index * 9);
        return line(`M${x1} ${y1}A${radius} ${radius} 0 1 1 ${x2} ${y2}`, [BRASS, '#e9d7a8', SEA][index % 3], 26 - index * 1.4, `opacity="${n(1 - index * 0.07)}"`);
      }).join(''),
      range(12).map((index) => { const [x, y] = polar(690, 700, 37, index * 30); return disc(x, y, 5, CREAM); }).join(''),
      disc(690, 700, 11, CREAM),
    ].join(''),
    title: { top: 74, color: CREAM },
  }),
  'The War of the Worlds': () => ({
    art: [
      paper('#d9793a'),
      disc(250, 560, 140, '#f3d08a'),
      hills(740, 20, 6, '#a8482b'),
      ...[[212, 770, 0.42, '#8a3a28'], [570, 876, 1.02, '#1d1a1c']].map(([x, y, scale, fill]) =>
        at(x, y, 0, [
          line('M-30 -330L-128 -170L-150 0M30 -330L120 -180L150 0M0 -330L16 -160L-8 0', fill, 17),
          shape('M-112 -352C-112 -420 -50 -446 0 -446S112 -420 112 -352C60 -326 -60 -326 -112 -352Z', fill),
          line('M-104 -346C-150 -300 -130 -250 -160 -220M104 -346C140 -310 130 -270 150 -240', fill, 8),
          disc(0, -386, 21, '#8fd6ae'),
        ].join(''), scale)),
      shape('M580 482L1000 640L1000 770Z', '#c9f0d4', 'opacity=".34"'),
      hills(850, 20, 16, '#1d1a1c'),
    ].join(''),
    title: { top: 74, color: '#2a1512' },
  }),
  'The Picture of Dorian Gray': () => ({
    art: [
      paper('#1e3a3a'),
      // The portrait of a peacock's feather, in a frame of its own.
      '<g transform="translate(0 22)">',
      box(270, 330, 460, 590, BRASS), box(292, 352, 416, 546, '#8a6424'), box(312, 372, 376, 506, '#122726'),
      `<clipPath id="canvas"><rect x="312" y="372" width="376" height="506"/></clipPath><g clip-path="url(#canvas)">`,
      line('M500 900C500 800 496 720 500 610', '#a98a45', 7),
      range(26).map((index) => { const side = index % 2 ? 1 : -1; const y = 880 - index * 9; return line(`M500 ${y}C${500 + side * 60} ${y - 40} ${500 + side * 120} ${y - 60} ${500 + side * (150 + (index % 5) * 9)} ${y - 130}`, index % 4 < 2 ? '#3d7d68' : '#7c9a52', 4, 'opacity=".8"'); }).join(''),
      `<ellipse cx="500" cy="560" rx="128" ry="156" fill="#3d7d68"/><ellipse cx="500" cy="568" rx="100" ry="122" fill="${BRASS}"/><ellipse cx="500" cy="582" rx="74" ry="88" fill="#2f8b8a"/><path d="M500 668C446 660 440 590 470 552C484 536 494 546 500 560C506 546 516 536 530 552C560 590 554 660 500 668Z" fill="#1d2147"/>`,
      '</g></g>',
    ].join(''),
    title: { top: 58, color: CREAM, align: 'center', size: 84 },
  }),
  'The Secret Garden': () => {
    const random = seeded(19);
    const leaves = range(330).map(() => [random() * 1000, random() * 1000, random() * 360, 46 + random() * 44, random()])
      // Kept off the door, except where the ivy has grown over its edge.
      .filter(([x, y]) => !(Math.abs(x - 500) < 160 + random() * 26 && y > 530) && Math.hypot(x - 500, Math.min(0, y - 530)) > 178);
    return {
      art: [
        paper('#12382b'),
        '<g transform="translate(0 62)">',
        shape('M330 1000L330 480C330 290 670 290 670 480L670 1000Z', '#7a4a2a'), shape('M352 1000L352 486C352 320 648 320 648 486L648 1000Z', '#8f5a33'),
        line('M426 350L426 1000M500 330L500 1000M574 350L574 1000', '#6b3f23', 6), box(352, 560, 296, 26, '#4b2c1a'), box(352, 830, 296, 26, '#4b2c1a'),
        disc(610, 726, 15, BRASS), shape('M604 730L616 730L621 768L599 768Z', BRASS),
        disc(610, 724, 60, '#f3d88d', 'opacity=".2"'),
        '</g>',
        leaves.map(([x, y, turn, length, tone]) => at(x, y, turn, shape(leaf(length, length * 0.36), ['#1d5a40', '#2b7150', '#184a36', '#4b8a5a', '#3b7d55'][Math.floor(tone * 5)]) + line(`M0 -6L0 ${n(-length * 0.8)}`, '#12382b', 2, 'opacity=".5"'))).join(''),
        range(16).map(() => [40 + random() * 920, 300 + random() * 660]).filter(([x]) => Math.abs(x - 500) > 210).map(([x, y]) => at(x, y, random() * 72, range(5).map((index) => at(0, 0, index * 72, shape(leaf(32, 19), '#e8b7a6'))).join('') + disc(0, 0, 9, BRASS))).join(''),
      ].join(''),
      title: { top: 70, color: CREAM, align: 'center' },
      shade: 'rgb(14 44 34 / .84)',
    };
  },
  'The Wind in the Willows': () => {
    const random = seeded(23);
    return {
      art: [
        paper('#e9dcae'),
        disc(690, 270, 104, '#f7efcf'),
        hills(370, 24, 81, '#9db487'), hills(424, 20, 91, '#7b9a70'),
        box(0, 460, 1000, 540, '#4f8580'), hills(700, 12, 33, '#3d706c'),
        range(7).map((index) => box(690 - 100 + index * 12, 478 + index * 24, 200 - index * 24, 9, '#f2e6b8', 'rx="4" opacity=".9"')).join(''),
        // Two in a boat.
        at(610, 552, 0, [shape('M-150 0C-90 16 90 16 150 0C126 48 86 58 0 58S-126 48 -150 0Z', '#5c3524'), shape('M-54 4C-60 -40 -44 -58 -30 -58S0 -40 -8 4Z', '#2c3b3a'), disc(-31, -72, 19, '#2c3b3a'), shape('M36 4C30 -34 44 -52 58 -52S88 -34 80 4Z', '#7d5a35'), disc(58, -66, 18, '#7d5a35'), line('M70 -30L182 44', '#5c3524', 7)].join('')),
        // The tree they are passing.
        range(30).map((index) => { const x = -30 + index * 17 + random() * 10; const length = 330 + random() * 270 - index * 8; return line(`M${n(x + 40)} -20C${n(x + 90)} ${n(length * 0.35)} ${n(x + 6)} ${n(length * 0.7)} ${n(x + 24)} ${n(length)}`, ['#2f5d45', '#44764f', '#5f8d57'][index % 3], 5) + range(Math.floor(length / 34)).map((step) => at(x + 52 - Math.sin(step * 0.16) * 24, 30 + step * 34, step % 2 ? 128 : 232, shape(leaf(34, 7), ['#2f5d45', '#44764f', '#5f8d57'][(index + step) % 3]))).join(''); }).join(''),
        range(9).map((index) => line(`M${820 + index * 24} 1000C${816 + index * 24} 900 ${826 + index * 22} 840 ${812 + index * 26 + (index % 3) * 8} ${720 + (index % 4) * 34}`, '#23493a', 7) + (index % 2 ? '' : `<ellipse cx="${812 + index * 26 + (index % 3) * 8}" cy="${712 + (index % 4) * 34}" rx="9" ry="34" fill="#5c3524"/>`)).join(''),
      ].join(''),
      title: { bottom: 66, color: CREAM },
    };
  },
  'Twenty Thousand Leagues Under the Seas': () => ({
    art: [
      paper('#a9cdbd'),
      ...['#7fb3a6', '#4f908b', '#327074', '#1d4f57', '#143c46', '#0d2a34'].map((fill, index) => hills(406 + index * 96, 22, index * 11 + 3, fill)),
      shape('M585 700L-20 590L-20 860Z', '#f3dc94', 'opacity=".3"'),
      // The Nautilus.
      at(690, 700, 0, [
        shape('M-190 0C-130 -62 40 -78 150 -34L214 -62L204 0L214 62L150 34C40 78 -130 62 -190 0Z', '#0a1d25'),
        shape('M-190 0L-250 0L-176 -12Z', '#0a1d25'), shape('M-40 -66L-26 -98L52 -98L66 -62Z', '#0a1d25'),
        disc(-92, 0, 25, '#f3dc94'), ring(-92, 0, 25, BRASS, 6), ...[-20, 34, 88].map((x) => disc(x, -4, 11, '#e2bb62')),
      ].join('')),
      ...[[842, 560, 11], [866, 512, 7], [836, 476, 5]].map(([x, y, r]) => ring(x, y, r, '#cfe5d6', 3)),
      line('M80 1000C40 900 120 860 80 760M150 1000C120 930 180 890 150 830M930 1000C970 920 890 870 930 800', '#1d4f57', 14),
    ].join(''),
    title: { top: 66, color: '#0d2a34', size: 84, width: 710 },
  }),
};

const DESIGNS = { ...HOLMES, ...OZ, ...BARSOOM, ...ANNE, ...BROWN, ...LUPIN, ...SINGLES };

const escapeHtml = (text) => text.replace(/'/g, '\u2019').replace(/[&<>"]/g, (character) => `&#${character.charCodeAt(0)};`);

/** The title's size on a page a thousand wide: large for a short one. */
const titleSize = (title) => (title.length <= 14 ? 124 : title.length <= 24 ? 104 : 92);

function page({ title: name, author }) {
  const { art, title, shade } = DESIGNS[name]();
  const { align = 'left', color, size = titleSize(name), width = 840 } = title;
  const place = 'top' in title ? `top:${title.top}px` : 'bottom' in title ? `bottom:${title.bottom}px` : `top:${title.middle}px;transform:translateY(-50%)`;
  const side = { left: 'left:80px', right: 'right:80px', center: `left:${(1000 - width) / 2}px` }[align];
  const glow = shade ? `text-shadow:${range(3).map(() => `0 0 44px ${shade}`).join(',')};` : '';

  return `<!doctype html><meta charset="utf-8"><style>
@font-face{font-family:Literata;font-weight:200 900;src:url(${font('literata/files/literata-latin-opsz-normal.woff2')})}
@font-face{font-family:Hanken;font-weight:100 900;src:url(${font('hanken-grotesk/files/hanken-grotesk-latin-wght-normal.woff2')})}
*{margin:0}body{width:1000px;height:1000px;position:relative;overflow:hidden}svg{position:absolute}
div{position:absolute;${place};${side};width:${width}px;text-align:${align};color:${color};${glow}}
h1{font:600 ${size}px/1.04 Literata;letter-spacing:-.018em;text-wrap:balance}
p{font:500 39px/1.2 Hanken;margin-top:24px;opacity:.92}</style>
<svg viewBox="0 0 1000 1000" width="1000" height="1000">${art}
<filter id="grain"><feTurbulence type="fractalNoise" baseFrequency=".8" numOctaves="2" seed="3"/><feColorMatrix values="0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  0 0 0 1.4 -.62"/></filter>
<rect width="1000" height="1000" filter="url(#grain)" opacity=".16"/></svg>
<div><h1>${escapeHtml(name)}</h1><p>${escapeHtml(author)}</p></div>`;
}

const fonts = new Map();
function font(file) {
  if (!fonts.has(file)) fonts.set(file, `data:font/woff2;base64,${fs.readFileSync(path.join(FONTS, file)).toString('base64')}`);
  return fonts.get(file);
}

/**
 * Writes `<fileName>.jpg` to `folder` for each of `books` that has a cover.
 * @param browser A Playwright browser.
 */
async function renderCovers(browser, books, folder) {
  fs.mkdirSync(folder, { recursive: true });
  const tab = await browser.newPage({ viewport: { width: 1000, height: 1000 }, deviceScaleFactor: PIXELS / 1000 });
  for (const book of books.filter(({ cover }) => cover)) {
    await tab.setContent(page(book));
    await tab.evaluate(() => document.fonts.ready);
    await tab.screenshot({ path: path.join(folder, `${book.fileName}.jpg`), type: 'jpeg', quality: 86 });
  }
  await tab.close();
}

module.exports = { renderCovers };
