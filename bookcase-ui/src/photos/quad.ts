import { minFraction, type CropBox } from './cropBox';
import { fitWithin } from './resizeJpeg';

export interface Point {
  x: number;
  y: number;
}

// Four corners as fractions of the displayed image: top-left, top-right,
// bottom-right, bottom-left.
export type Quad = [Point, Point, Point, Point];

export function quadFromBox(box: CropBox): Quad {
  return [
    { x: box.x, y: box.y },
    { x: box.x + box.w, y: box.y },
    { x: box.x + box.w, y: box.y + box.h },
    { x: box.x, y: box.y + box.h },
  ];
}

const clamp = (value: number, low: number, high: number) => Math.min(Math.max(value, low), high);

// An item at an index that is known to be in range.
const at = <T>(items: ArrayLike<T>, index: number): T => items[index] as T;

// The cross product at each vertex of the turn from the incoming to the outgoing side.
function turns(quad: Quad): number[] {
  return quad.map((p, i) => {
    const a = at(quad, (i + 3) % 4);
    const b = at(quad, (i + 1) % 4);
    return (p.x - a.x) * (b.y - p.y) - (p.y - a.y) * (b.x - p.x);
  });
}

const distance = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.y - b.y);

// Moves one corner by a fraction of the image, never past the image's edge. A
// move that would leave a concave or crossed shape, turn the quad over, or
// make a side shorter than the smallest crop box is refused: the quad stays.
export function moveCorner(quad: Quad, index: number, dx: number, dy: number): Quad {
  const next = quad.map((p, i) =>
    i === index ? { x: clamp(p.x + dx, 0, 1), y: clamp(p.y + dy, 0, 1) } : p,
  ) as Quad;
  const before = Math.sign(at(turns(quad), 0));
  const convex = turns(next).every((turn) => Math.sign(turn) === before && turn !== 0);
  const long = next.every((p, i) => distance(p, at(next, (i + 1) % 4)) >= minFraction);
  return convex && long ? next : quad;
}

// The size of the flattened cover in pixels: its width is the mean of the top
// and bottom edges and its height the mean of the left and right edges, as
// measured on the source, then fitted within `longest`.
export function flatSize(quad: Quad, naturalWidth: number, naturalHeight: number, longest: number) {
  const [tl, tr, br, bl] = quad.map((p) => ({ x: p.x * naturalWidth, y: p.y * naturalHeight })) as Quad;
  const width = Math.max(1, Math.round((distance(tl, tr) + distance(bl, br)) / 2));
  const height = Math.max(1, Math.round((distance(tl, bl) + distance(tr, br)) / 2));
  return fitWithin(width, height, longest);
}

// The 3x3 matrix, row by row with the last entry 1, that maps each `from` point
// onto the `to` point, found by solving the eight linear equations with
// Gaussian elimination and partial pivoting.
export function homography(from: Point[], to: Point[]): number[] {
  const rows: number[][] = [];
  from.forEach(({ x, y }, i) => {
    const { x: u, y: v } = at(to, i);
    rows.push([x, y, 1, 0, 0, 0, -u * x, -u * y, u]);
    rows.push([0, 0, 0, x, y, 1, -v * x, -v * y, v]);
  });
  for (let col = 0; col < 8; col++) {
    let pivot = col;
    for (let r = col + 1; r < 8; r++) if (Math.abs(at(at(rows, r), col)) > Math.abs(at(at(rows, pivot), col))) pivot = r;
    const swap = at(rows, col);
    rows[col] = at(rows, pivot);
    rows[pivot] = swap;
    const lead = at(rows, col);
    for (let r = col + 1; r < 8; r++) {
      const row = at(rows, r);
      const factor = at(row, col) / at(lead, col);
      for (let c = col; c < 9; c++) row[c] = at(row, c) - factor * at(lead, c);
    }
  }
  const h = new Array<number>(9).fill(1);
  for (let r = 7; r >= 0; r--) {
    const row = at(rows, r);
    let sum = at(row, 8);
    for (let c = r + 1; c < 8; c++) sum -= at(row, c) * at(h, c);
    h[r] = sum / at(row, r);
  }
  return h;
}

export function applyHomography(h: number[], x: number, y: number): Point {
  const [a, b, c, d, e, f, g, i, j] = h as [number, number, number, number, number, number, number, number, number];
  const w = g * x + i * y + j;
  return { x: (a * x + b * y + c) / w, y: (d * x + e * y + f) / w };
}

// Fills `dst` (RGBA) by mapping each destination pixel's centre through `h` to
// a source position and sampling the four pixels around it bilinearly, with
// positions held inside the source.
export function warpPixels(
  src: Uint8ClampedArray,
  srcW: number,
  srcH: number,
  dst: Uint8ClampedArray,
  dstW: number,
  dstH: number,
  h: number[],
) {
  for (let v = 0; v < dstH; v++) {
    for (let u = 0; u < dstW; u++) {
      const from = applyHomography(h, u + 0.5, v + 0.5);
      const fx = clamp(from.x - 0.5, 0, srcW - 1);
      const fy = clamp(from.y - 0.5, 0, srcH - 1);
      const x0 = Math.floor(fx);
      const y0 = Math.floor(fy);
      const x1 = Math.min(x0 + 1, srcW - 1);
      const y1 = Math.min(y0 + 1, srcH - 1);
      const tx = fx - x0;
      const ty = fy - y0;
      const out = (v * dstW + u) * 4;
      for (let c = 0; c < 3; c++) {
        const top = at(src, (y0 * srcW + x0) * 4 + c) * (1 - tx) + at(src, (y0 * srcW + x1) * 4 + c) * tx;
        const bottom = at(src, (y1 * srcW + x0) * 4 + c) * (1 - tx) + at(src, (y1 * srcW + x1) * 4 + c) * tx;
        dst[out + c] = top * (1 - ty) + bottom * ty;
      }
      dst[out + 3] = 255;
    }
  }
}
