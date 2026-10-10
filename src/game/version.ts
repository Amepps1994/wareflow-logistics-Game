/** This build's version (package.json), or 'dev' where Vite did not fill it in (the unit tests). */
export const APP_VERSION: string = typeof __APP_VERSION__ === 'string' ? __APP_VERSION__ : 'dev';
