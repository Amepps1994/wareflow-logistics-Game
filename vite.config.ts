import { appendFileSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { defineConfig, type Plugin } from 'vite';
import react from '@vitejs/plugin-react';

const { version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8')) as { version: string };

/** Third-party notices shipped with the build (dist/ goes into the desktop app as is). */
const NOTICES = 'THIRD-PARTY-NOTICES.md';

/**
 * Third-party code that is not a package, so Vite's licence file does not list
 * it: the icons are a generated subset of Lucide (src/components/ui/icons.tsx),
 * and the upscalers are ports of AMD's and NVIDIA's shaders
 * (src/game/render/upscale). Their notices are appended once the file is
 * written (Vite emits it after every other plugin has run).
 */
const EXTRA_NOTICES = [
  { title: 'lucide (ISC)', file: './src/components/ui/LICENSE-lucide.txt' },
  { title: 'AMD FidelityFX Super Resolution 1.0 (MIT)', file: './src/game/render/upscale/LICENSE-fsr.txt' },
  { title: 'NVIDIA Image Scaling SDK (MIT)', file: './src/game/render/upscale/LICENSE-nis.txt' },
];

function extraNotices(): Plugin {
  return {
    name: 'wareflow:extra-notices',
    apply: 'build',
    writeBundle(options) {
      for (const { title, file } of EXTRA_NOTICES) {
        const text = readFileSync(new URL(file, import.meta.url), 'utf8').trim();
        appendFileSync(join(options.dir ?? 'dist', NOTICES), `\n## ${title}\n\n${text}\n`);
      }
    },
  };
}

// https://vite.dev/config/
export default defineConfig({
  // relative asset URLs, so the build works from any folder or host path
  base: './',
  plugins: [react(), extraNotices()],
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
