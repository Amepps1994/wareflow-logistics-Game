import { readFileSync } from 'node:fs';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const { version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8')) as { version: string };

// https://vite.dev/config/
export default defineConfig({
  // relative asset URLs, so the build works from any folder or host path
  base: './',
  plugins: [react()],
  // the version shown on the title screen (src/game/version.ts)
  define: { __APP_VERSION__: JSON.stringify(version) },
  // `npm run dev` (scripts/dev.mjs) opens the game in its desktop window, not a browser tab
  server: {
    port: 5173,
    strictPort: true,
    open: false,
  },
  build: {
    // the game only runs in its desktop app: Electron 44's Chromium 152
    target: 'chrome140',
    chunkSizeWarningLimit: 1600,
  },
});
