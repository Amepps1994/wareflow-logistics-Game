// `npm run dev`: the game in its desktop window with hot reload. Starts Vite's
// dev server, then the desktop app (desktop/main.mjs) pointed at it through
// WAREFLOW_DEV_SERVER; closing the window stops both. Arguments are passed on
// to Electron, so Chromium switches work too, e.g.
//   npm run dev -- --use-adapter-luid=0,<low part>    draw with a second graphics chip (chrome://gpu lists their LUIDs)
//   npm run dev -- --disable-gpu                      draw in software, like a PC without a usable GPU
import { spawn } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createServer } from 'vite';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const server = await createServer({ root, configFile: path.join(root, 'vite.config.ts') });
await server.listen();
const url = server.resolvedUrls?.local[0]?.replace(/\/$/, '');
if (!url) throw new Error('the Vite dev server has no local address');
server.printUrls();

const electron = (await import('electron')).default;
const app = spawn(electron, [root, ...process.argv.slice(2)], {
  env: { ...process.env, WAREFLOW_DEV_SERVER: url },
  stdio: 'inherit',
});
const stop = async (code) => {
  await server.close();
  process.exit(code ?? 0);
};
app.on('exit', (code) => void stop(code));
for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => app.kill());
