/// <reference lib="dom" />
// Ambient declarations so the project type-checks without vite/client types.
declare module '*.module.css' {
  const classes: { readonly [key: string]: string };
  export default classes;
}
declare module '*.css';

interface ImportMetaEnv {
  readonly DEV: boolean;
  readonly PROD: boolean;
  readonly MODE: string;
  readonly BASE_URL: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}

/** package.json's version, filled in by Vite (vite.config.ts). */
declare const __APP_VERSION__: string | undefined;
