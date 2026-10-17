/**
 * A stand-in for the browser's canvas, so the render layers' textures
 * (render/textures.ts) can be made in Node: every drawing call is accepted
 * and ignored, and reads give blank pixels. Import it before any render module
 * in a test that builds the layers; it does nothing where a document exists.
 */
type Handler = (...args: unknown[]) => unknown;

class FakeCanvas {
  width = 0;
  height = 0;
  getContext(): CanvasRenderingContext2D {
    const gradient = { addColorStop: () => undefined };
    const handlers: Record<string, Handler> = {
      getImageData: (...args) => {
        const w = Number(args[2]);
        const h = Number(args[3]);
        return { width: w, height: h, data: new Uint8ClampedArray(w * h * 4) };
      },
      createLinearGradient: () => gradient,
      createRadialGradient: () => gradient,
      createPattern: () => null,
      measureText: () => ({ width: 0, actualBoundingBoxAscent: 0, actualBoundingBoxDescent: 0 }),
    };
    return new Proxy({} as CanvasRenderingContext2D, {
      get: (_, key) => {
        if (key === 'canvas') return this;
        return (typeof key === 'string' && handlers[key]) || (() => undefined);
      },
      set: () => true,
    });
  }
  toDataURL(): string {
    return '';
  }
}

if (typeof globalThis.document === 'undefined') {
  (globalThis as { document?: unknown }).document = {
    createElement: (tag: string) => {
      if (tag !== 'canvas') throw new Error(`fakeCanvas: cannot create <${tag}>`);
      return new FakeCanvas();
    },
  };
}
