import { fitWithin } from './resizeJpeg';

// The crop box as fractions of the displayed image, so it stays put when the
// layout resizes.
export interface CropBox {
  x: number;
  y: number;
  w: number;
  h: number;
}

export const minFraction = 0.1;

const clamp = (value: number, low: number, high: number) => Math.min(Math.max(value, low), high);

export function fullBox(): CropBox {
  return { x: 0, y: 0, w: 1, h: 1 };
}

// Dragging the box moves it, and it never leaves the image.
export function moveBox(start: CropBox, dx: number, dy: number): CropBox {
  return {
    x: clamp(start.x + dx, 0, 1 - start.w),
    y: clamp(start.y + dy, 0, 1 - start.h),
    w: start.w,
    h: start.h,
  };
}

// Dragging the bottom-right corner resizes the box from its fixed top-left.
export function resizeBox(start: CropBox, dx: number, dy: number): CropBox {
  return {
    x: start.x,
    y: start.y,
    w: clamp(start.w + dx, minFraction, 1 - start.x),
    h: clamp(start.h + dy, minFraction, 1 - start.y),
  };
}

export interface CropRect {
  sx: number;
  sy: number;
  sw: number;
  sh: number;
  width: number;
  height: number;
}

// The region of the source to draw, in whole pixels and never empty, and the
// size to draw it at, with the long edge capped at `longest`.
export function cropRect(box: CropBox, naturalWidth: number, naturalHeight: number, longest: number): CropRect {
  const sx = clamp(Math.round(box.x * naturalWidth), 0, naturalWidth - 1);
  const sy = clamp(Math.round(box.y * naturalHeight), 0, naturalHeight - 1);
  const sw = clamp(Math.round(box.w * naturalWidth), 1, naturalWidth - sx);
  const sh = clamp(Math.round(box.h * naturalHeight), 1, naturalHeight - sy);
  const { width, height } = fitWithin(sw, sh, longest);
  return { sx, sy, sw, sh, width, height };
}

export const maxStraighten = 15;

export interface Placement {
  scale: number;
  dx: number;
  dy: number;
}

// Where the whole photo sits when only the cropped region is drawn. The photo is
// turned about its own centre first and the box is read from that turned frame,
// which is the frame the dialog shows (the stage keeps the photo's size and
// clips what turns outside it). In the drawn region's coordinates, centred on
// the region and scaled to the output, the photo's centre is at (dx, dy) in
// source pixels, and `scale` maps source pixels to output pixels.
export function placePhoto(rect: CropRect, naturalWidth: number, naturalHeight: number): Placement {
  return {
    scale: rect.width / rect.sw,
    dx: naturalWidth / 2 - (rect.sx + rect.sw / 2),
    dy: naturalHeight / 2 - (rect.sy + rect.sh / 2),
  };
}

export type QuarterTurns = 0 | 1 | 2 | 3;

export interface TurnedCanvas {
  width: number;
  height: number;
  angle: number;
}

// The canvas a drawn region of `width` x `height` needs once turned clockwise by
// quarter turns, and the angle to turn it by: an odd number of turns swaps the
// sides, so the long edge stays within the same limit.
export function turnedCanvas(width: number, height: number, quarterTurns: QuarterTurns): TurnedCanvas {
  const swapped = quarterTurns % 2 === 1;
  return {
    width: swapped ? height : width,
    height: swapped ? width : height,
    angle: (quarterTurns * Math.PI) / 2,
  };
}
