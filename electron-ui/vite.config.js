const { defineConfig } = require('vite');
const react = require('@vitejs/plugin-react');

module.exports = defineConfig({
  plugins: [react()],
  base: './',
  server: {
    port: 5173,
  },
  build: {
    outDir: 'dist',
    // Small files are otherwise written into the stylesheet as data: addresses, which the page's
    // content security policy refuses for fonts.
    assetsInlineLimit: 0,
  },
  test: {
    // Hook and page tests render React; the pure-function tests do not mind the DOM being there.
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.js'],
    // Longer than the longest wait in a test (see setup.js), so that what was waited for is what gets reported.
    testTimeout: 30_000,
  },
});
