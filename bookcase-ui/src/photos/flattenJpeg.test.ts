import { afterEach, describe, expect, it, vi } from 'vitest';
import { flattenToJpeg } from './flattenJpeg';
import { quadFromBox } from './quad';

// jsdom draws nothing, so the canvases and bitmap are stand-ins that record what
// the flatten asks of them.
function stubCanvas(naturalWidth: number, naturalHeight: number) {
  const close = vi.fn();
  vi.stubGlobal('createImageBitmap', vi.fn(() => Promise.resolve({ width: naturalWidth, height: naturalHeight, close })));
  const canvases: { width: number; height: number }[] = [];
  const context = {
    fillStyle: '',
    fillRect: vi.fn(),
    translate: vi.fn(),
    rotate: vi.fn(),
    drawImage: vi.fn(),
    putImageData: vi.fn(),
    getImageData: (_x: number, _y: number, w: number, h: number) => ({ data: new Uint8ClampedArray(w * h * 4) }),
    createImageData: (w: number, h: number) => ({ width: w, height: h, data: new Uint8ClampedArray(w * h * 4) }),
  };
  const create = document.createElement.bind(document);
  vi.spyOn(document, 'createElement').mockImplementation((tag: string) => {
    if (tag !== 'canvas') return create(tag);
    const canvas = {
      width: 0,
      height: 0,
      getContext: () => context,
      toBlob: (done: (blob: Blob) => void) => done(new Blob(['jpeg'], { type: 'image/jpeg' })),
    };
    canvases.push(canvas);
    return canvas as unknown as HTMLCanvasElement;
  });
  const last = () => canvases.at(-1) as { width: number; height: number };
  const first = () => canvases[0] as { width: number; height: number };
  return { last, first, context, close };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

const half = quadFromBox({ x: 0, y: 0, w: 0.5, h: 1 });

describe('flattenToJpeg', () => {
  it('flattens a rectangle quad to its pixel size and closes the bitmap', async () => {
    const { last, context, close } = stubCanvas(400, 200);

    const blob = await flattenToJpeg(new Blob(['photo']), half);

    expect(blob.type).toBe('image/jpeg');
    const result = last();
    expect([result.width, result.height]).toEqual([200, 200]);
    expect(context.putImageData).toHaveBeenCalled();
    expect(context.rotate).toHaveBeenCalledWith(0);
    expect(close).toHaveBeenCalled();
  });

  it('swaps the sides of the result for an odd number of quarter turns', async () => {
    const { last } = stubCanvas(400, 200);

    await flattenToJpeg(new Blob(['photo']), quadFromBox({ x: 0, y: 0, w: 1, h: 1 }), 1);

    const result = last();
    expect([result.width, result.height]).toEqual([200, 400]);
  });

  it('draws a huge photo no larger than twice the long edge limit', async () => {
    const { first } = stubCanvas(6400, 3200);

    await flattenToJpeg(new Blob(['photo']), quadFromBox({ x: 0, y: 0, w: 1, h: 1 }));

    expect([first().width, first().height]).toEqual([3200, 1600]);
  });

  it('closes the bitmap when drawing fails', async () => {
    const { context, close } = stubCanvas(400, 200);
    context.drawImage.mockImplementation(() => {
      throw new Error('boom');
    });

    await expect(flattenToJpeg(new Blob(['photo']), half)).rejects.toThrow('boom');
    expect(close).toHaveBeenCalled();
  });
});
