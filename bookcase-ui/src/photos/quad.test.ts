import { describe, expect, it } from 'vitest';
import { applyHomography, flatSize, homography, moveCorner, quadFromBox, warpPixels, type Point, type Quad } from './quad';

const square: Quad = quadFromBox({ x: 0.2, y: 0.2, w: 0.6, h: 0.6 });

describe('moveCorner', () => {
  it('moves one corner by the given fractions', () => {
    const moved = moveCorner(square, 0, 0.1, 0.05);

    expect(moved[0].x).toBeCloseTo(0.3);
    expect(moved[0].y).toBeCloseTo(0.25);
    expect(moved.slice(1)).toEqual(square.slice(1));
  });

  it('stops a corner at the edge of the photo', () => {
    const moved = moveCorner(square, 2, 5, 5);

    expect(moved[2]).toEqual({ x: 1, y: 1 });
  });

  it('refuses a move that crosses the opposite side', () => {
    expect(moveCorner(square, 0, 0.7, 0.7)).toBe(square);
  });

  it('refuses a move that makes the quad concave', () => {
    expect(moveCorner(square, 2, -0.5, -0.5)).toBe(square);
  });

  it('refuses a move that makes a side shorter than the smallest box', () => {
    expect(moveCorner(square, 1, -0.55, 0)).toBe(square);
  });
});

describe('flatSize', () => {
  it('is the pixel rectangle for a rectangle quad', () => {
    expect(flatSize(quadFromBox({ x: 0.1, y: 0.2, w: 0.5, h: 0.5 }), 400, 200, 1600)).toEqual({ width: 200, height: 100 });
  });

  it('averages opposite sides of a trapezium', () => {
    const trapezium: Quad = [{ x: 0.25, y: 0 }, { x: 0.75, y: 0 }, { x: 1, y: 1 }, { x: 0, y: 1 }];

    expect(flatSize(trapezium, 100, 100, 1600).width).toBe(75);
  });

  it('is capped at the longest edge', () => {
    expect(flatSize(quadFromBox({ x: 0, y: 0, w: 1, h: 1 }), 4000, 2000, 1600)).toEqual({ width: 1600, height: 800 });
  });
});

describe('homography', () => {
  const from: Point[] = [{ x: 0, y: 0 }, { x: 100, y: 0 }, { x: 100, y: 150 }, { x: 0, y: 150 }];

  it('maps the from points onto the to points', () => {
    const to: Point[] = [{ x: 30, y: 10 }, { x: 80, y: 20 }, { x: 120, y: 160 }, { x: 5, y: 140 }];
    const h = homography(from, to);

    expect(h[8]).toBe(1);
    from.forEach((p, i) => {
      const at = applyHomography(h, p.x, p.y);
      expect(at.x).toBeCloseTo(to[i]?.x ?? NaN, 6);
      expect(at.y).toBeCloseTo(to[i]?.y ?? NaN, 6);
    });
  });

  it('is the identity when the points stay put', () => {
    const h = homography(from, from);

    [1, 0, 0, 0, 1, 0, 0, 0, 1].forEach((value, i) => expect(h[i]).toBeCloseTo(value, 9));
  });
});

describe('warpPixels', () => {
  const pixels = (...values: number[]) => new Uint8ClampedArray(values.flatMap((v) => [v, v, v, 0]));

  it('copies the pixels for the identity', () => {
    const src = pixels(10, 20, 30, 40);
    const dst = new Uint8ClampedArray(16);

    warpPixels(src, 2, 2, dst, 2, 2, [1, 0, 0, 0, 1, 0, 0, 0, 1]);

    expect(Array.from(dst)).toEqual(Array.from(src).map((v, i) => (i % 4 === 3 ? 255 : v)));
  });

  it('blends neighbours between pixel centres and holds to the edge', () => {
    const src = pixels(0, 100);
    const dst = new Uint8ClampedArray(4 * 3);

    // Shifts the sampling half a pixel right and then off the end of the source.
    warpPixels(src, 2, 1, dst, 3, 1, [1, 0, 0.5, 0, 1, 0, 0, 0, 1]);

    expect([dst[0], dst[4], dst[8]]).toEqual([50, 100, 100]);
  });
});
