/** @type {import('tailwindcss').Config} */

// Every color is a token defined in src/index.css. Declaring them as channel triplets keeps
// Tailwind's opacity modifiers working (bg-surface/60, ring-accent/70).
const token = (name) => `rgb(var(--color-${name}) / <alpha-value>)`;

// Layout spacing sticks to whole 4px steps (p-2, gap-3, px-5): 8px between related things, 16px
// between groups, 20px inside cards. Half steps are only for sizes and 2px insets (the track round a
// segmented control), never for the space between two things.
module.exports = {
  content: ['./index.html', './src/**/*.{js,ts,jsx,tsx}'],
  theme: {
    extend: {
      colors: {
        canvas: token('canvas'),
        surface: token('surface'),
        raised: token('raised'),
        line: token('line'),
        'line-strong': token('line-strong'),

        fg: token('fg'),
        'fg-muted': token('fg-muted'),
        'fg-subtle': token('fg-subtle'),

        accent: token('accent'),
        'accent-hover': token('accent-hover'),
        'accent-fg': token('accent-fg'),

        // Series numbers and the progress of a running sort, and nothing else.
        brass: token('brass'),

        positive: token('positive'),
        caution: token('caution'),
        critical: token('critical'),
        'critical-solid': token('critical-solid'),
        'critical-solid-fg': token('critical-solid-fg'),

        // Lettering stamped on the generated covers and spines; the cloths are picked per book, see
        // src/cloth.js.
        'cloth-fg': token('cloth-fg'),
        foil: token('foil'),

        scrim: token('scrim'),
      },
      // Both faces ship with the app (src/fonts.css). What follows them covers scripts they lack.
      fontFamily: {
        sans: ['"Hanken Grotesk"', 'system-ui', '-apple-system', '"Segoe UI"', 'Roboto', '"Helvetica Neue"', 'Arial', 'sans-serif'],
        serif: ['Literata', '"Iowan Old Style"', 'Georgia', '"Noto Serif"', 'serif'],
      },
      // Themed in src/index.css: a soft lift in light mode, nothing in dark.
      boxShadow: {
        card: 'var(--shadow-card)',
        overlay: 'var(--shadow-overlay)',
      },
      borderRadius: {
        sm: 'var(--radius-sm)',
        DEFAULT: 'var(--radius)',
        lg: 'var(--radius-lg)',
      },
      height: {
        control: 'var(--control-height)',
        // A control sitting inside another control's track, 2px in from each edge.
        'control-inner': 'calc(var(--control-height) - 6px)',
      },
      minHeight: {
        control: 'var(--control-height)',
        'control-inner': 'calc(var(--control-height) - 6px)',
      },
      width: {
        control: 'var(--control-height)',
      },
      minWidth: {
        control: 'var(--control-height)',
      },
      fontSize: {
        // A deliberately short scale: meta, small, body, emphasis, section, figures, page.
        '2xs': ['12px', '17px'],
        xs: ['13px', '19px'],
        sm: ['14px', '20px'],
        base: ['15px', '22px'],
        lg: ['17px', '24px'],
        xl: ['21px', '28px'],
        '2xl': ['27px', '34px'],
      },
      animation: {
        'fade-in': 'fade-in 150ms ease-out',
        'rise-in': 'rise-in 180ms ease-out',
        'slide-in': 'slide-in 200ms ease-out',
        indeterminate: 'indeterminate 1.6s ease-in-out infinite',
      },
      keyframes: {
        'fade-in': { from: { opacity: '0' } },
        'rise-in': { from: { opacity: '0', transform: 'translateY(6px)' } },
        'slide-in': { from: { opacity: '0', transform: 'translateX(24px)' } },
        indeterminate: { from: { transform: 'translateX(-100%)' }, to: { transform: 'translateX(300%)' } },
      },
    },
  },
  plugins: [],
};
