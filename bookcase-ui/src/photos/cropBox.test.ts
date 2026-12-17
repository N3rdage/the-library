import { describe, expect, it } from 'vitest';
import { cropRect, fullBox, minFraction, moveBox, placePhoto, resizeBox, turnedCanvas } from './cropBox';

describe('moveBox', () => {
  const start = { x: 0.2, y: 0.3, w: 0.5, h: 0.4 };

  it('moves by the drag', () => {
    expect(moveBox(start, 0.1, -0.1)).toEqual({ x: expect.closeTo(0.3), y: expect.closeTo(0.2), w: 0.5, h: 0.4 });
  });

  it('stops at the left and top edges', () => {
    expect(moveBox(start, -1, -1)).toEqual({ x: 0, y: 0, w: 0.5, h: 0.4 });
  });

  it('stops at the right and bottom edges', () => {
    expect(moveBox(start, 1, 1)).toEqual({ x: 0.5, y: 0.6, w: 0.5, h: 0.4 });
  });

  it('cannot move a full box', () => {
    expect(moveBox(fullBox(), 0.3, -0.3)).toEqual(fullBox());
  });
});

describe('resizeBox', () => {
  const start = { x: 0.2, y: 0.3, w: 0.5, h: 0.4 };

  it('grows and shrinks from the top-left corner', () => {
    expect(resizeBox(start, 0.1, -0.1)).toEqual({ x: 0.2, y: 0.3, w: expect.closeTo(0.6), h: expect.closeTo(0.3) });
  });

  it('stops at the right and bottom edges', () => {
    expect(resizeBox(start, 1, 1)).toEqual({ x: 0.2, y: 0.3, w: 0.8, h: 0.7 });
  });

  it('keeps a minimum size', () => {
    expect(resizeBox(start, -1, -1)).toEqual({ x: 0.2, y: 0.3, w: minFraction, h: minFraction });
  });
});

describe('cropRect', () => {
  it('takes the whole image for the full box', () => {
    expect(cropRect(fullBox(), 800, 1200, 1600)).toEqual({ sx: 0, sy: 0, sw: 800, sh: 1200, width: 800, height: 1200 });
  });

  it('rounds the region to whole pixels', () => {
    const rect = cropRect({ x: 0.25, y: 0.5, w: 0.5, h: 0.25 }, 1001, 1001, 1600);
    expect(rect).toEqual({ sx: 250, sy: 501, sw: 501, sh: 250, width: 501, height: 250 });
  });

  it('caps the long edge and keeps the proportions', () => {
    const rect = cropRect({ x: 0, y: 0, w: 1, h: 0.5 }, 4000, 3000, 1600);
    expect(rect).toMatchObject({ sw: 4000, sh: 1500, width: 1600, height: 600 });
  });

  it('is never empty or outside the image', () => {
    const rect = cropRect({ x: 1, y: 1, w: 0, h: 0 }, 50, 40, 1600);
    expect(rect).toEqual({ sx: 49, sy: 39, sw: 1, sh: 1, width: 1, height: 1 });
  });
});

describe('placePhoto', () => {
  it('keeps the photo centre at the region centre when the box is the whole photo', () => {
    const rect = cropRect(fullBox(), 400, 200, 1600);
    expect(placePhoto(rect, 400, 200)).toEqual({ scale: 1, dx: 0, dy: 0 });
  });

  it('offsets the photo centre from the box centre, scaled to the output', () => {
    const rect = cropRect({ x: 0.5, y: 0, w: 0.5, h: 1 }, 4000, 2000, 1600);
    // The 2000 x 2000 region is drawn at 1600, and the photo centre lies 1000 source pixels left of it.
    expect(rect.width).toBe(1600);
    expect(placePhoto(rect, 4000, 2000)).toEqual({ scale: 0.8, dx: -1000, dy: 0 });
  });

  it('puts the photo centre at the bottom-right of a top-left quarter box', () => {
    const rect = cropRect({ x: 0, y: 0, w: 0.5, h: 0.5 }, 400, 200, 1600);
    expect(placePhoto(rect, 400, 200)).toEqual({ scale: 1, dx: 100, dy: 50 });
  });
});

describe('turnedCanvas', () => {
  it('keeps the size and draws upright with no turn', () => {
    expect(turnedCanvas(300, 200, 0)).toEqual({ width: 300, height: 200, angle: 0 });
  });

  it('swaps the sides for a quarter or three quarter turn, so the capped long edge stays capped', () => {
    expect(turnedCanvas(1600, 600, 1)).toEqual({ width: 600, height: 1600, angle: Math.PI / 2 });
    expect(turnedCanvas(1600, 600, 3)).toEqual({ width: 600, height: 1600, angle: (3 * Math.PI) / 2 });
  });

  it('keeps the size for a half turn', () => {
    expect(turnedCanvas(300, 200, 2)).toEqual({ width: 300, height: 200, angle: Math.PI });
  });
});
