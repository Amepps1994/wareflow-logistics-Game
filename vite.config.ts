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
  server: {
    port: 5173,
    open: true,
  },
  build: {
    target: 'es2020',
    chunkSizeWarningLimit: 1600,
  },
});
