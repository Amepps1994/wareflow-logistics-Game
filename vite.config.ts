import { appendFileSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { defineConfig, type Plugin } from 'vite';
import react from '@vitejs/plugin-react';

const { version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8')) as { version: string };

/** Third-party notices shipped with the build (dist/ goes into the desktop app as is). */
const NOTICES = 'THIRD-PARTY-NOTICES.md';

/**
 * The icons are a generated subset of Lucide (src/components/ui/icons.tsx), not a
 * package, so Vite's licence file does not list them: their notice is appended
 * once the file is written (Vite emits it after every other plugin has run).
 */
function lucideNotice(): Plugin {
  return {
    name: 'wareflow:lucide-notice',
    apply: 'build',
    writeBundle(options) {
      const text = readFileSync(new URL('./src/components/ui/LICENSE-lucide.txt', import.meta.url), 'utf8').trim();
      appendFileSync(join(options.dir ?? 'dist', NOTICES), `\n## lucide (ISC)\n\n${text}\n`);
    },
  };
}

// https://vite.dev/config/
export default defineConfig({
  // relative asset URLs, so the build works from any folder or host path
  base: './',
  plugins: [react(), lucideNotice()],
  // the version shown on the title screen (src/game/version.ts)
  define: { __APP_VERSION__: JSON.stringify(version) },
  server: {
    port: 5173,
    open: true,
  },
  build: {
    target: 'es2020',
    chunkSizeWarningLimit: 1600,
    // copyright and licence texts of everything bundled (React, Three.js, zustand, the Barlow fonts)
    license: { fileName: NOTICES },
  },
});
