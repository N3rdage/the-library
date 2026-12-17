import { afterEach, describe, expect, it, vi } from 'vitest';
import { cropToJpeg } from './cropJpeg';
import { maxEdge } from './resizeJpeg';

// jsdom draws nothing, so the canvas and bitmap are stand-ins that record what
// the crop asks of them.
function stubCanvas(naturalWidth: number, naturalHeight: number) {
  const close = vi.fn();
  vi.stubGlobal('createImageBitmap', vi.fn(() => Promise.resolve({ width: naturalWidth, height: naturalHeight, close })));
  const context = { fillStyle: '', fillRect: vi.fn(), translate: vi.fn(), rotate: vi.fn(), drawImage: vi.fn() };
  const canvas = {
    width: 0,
    height: 0,
    getContext: () => context,
    toBlob: (done: (blob: Blob) => void) => done(new Blob(['jpeg'], { type: 'image/jpeg' })),
  };
  const create = document.createElement.bind(document);
  vi.spyOn(document, 'createElement').mockImplementation((tag: string) =>
    tag === 'canvas' ? (canvas as unknown as HTMLCanvasElement) : create(tag),
  );
  return { canvas, context, close };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('cropToJpeg', () => {
  it('draws the boxed region upright by default', async () => {
    const { canvas, context, close } = stubCanvas(400, 200);

    await cropToJpeg(new Blob(['photo']), { x: 0.5, y: 0, w: 0.5, h: 1 });

    expect([canvas.width, canvas.height]).toEqual([200, 200]);
    expect(context.rotate).toHaveBeenCalledWith(0);
    expect(context.drawImage).toHaveBeenCalledWith(expect.anything(), 200, 0, 200, 200, -100, -100, 200, 200);
    expect(close).toHaveBeenCalled();
  });

  it('turns the crop clockwise after cropping, swapping the canvas sides', async () => {
    const { canvas, context } = stubCanvas(400, 200);

    await cropToJpeg(new Blob(['photo']), { x: 0, y: 0, w: 1, h: 1 }, 1);

    expect([canvas.width, canvas.height]).toEqual([200, 400]);
    expect(context.translate).toHaveBeenCalledWith(100, 200);
    expect(context.rotate).toHaveBeenCalledWith(Math.PI / 2);
    expect(context.drawImage).toHaveBeenCalledWith(expect.anything(), 0, 0, 400, 200, -200, -100, 400, 200);
  });

  it('keeps the long edge within the same limit when turned', async () => {
    const { canvas } = stubCanvas(4000, 1000);

    await cropToJpeg(new Blob(['photo']), { x: 0, y: 0, w: 1, h: 1 }, 3);

    expect(Math.max(canvas.width, canvas.height)).toBe(maxEdge);
    expect(canvas.height).toBeGreaterThan(canvas.width);
  });
});
