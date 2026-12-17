import { turnedCanvas, type QuarterTurns } from './cropBox';
import { canvasToJpeg } from './cropJpeg';
import { flatSize, homography, warpPixels, type Quad } from './quad';
import { maxEdge } from './resizeJpeg';

function canvasContext(width: number, height: number) {
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  const context = canvas.getContext('2d');
  if (!context) throw new Error('A canvas is not available to flatten the photo.');
  return { canvas, context };
}

// Flattens the quadrilateral of the photo onto a rectangle and returns it as a
// JPEG within the same limits as resizeToJpeg. The bitmap is read with its EXIF
// orientation applied, as the crop dialog shows it. To bound memory the photo is
// first drawn at no more than twice maxEdge on its long edge. Quarter turns
// rotate the flattened cover clockwise after.
export async function flattenToJpeg(source: Blob, quad: Quad, quarterTurns: QuarterTurns = 0): Promise<Blob> {
  const bitmap = await createImageBitmap(source, { imageOrientation: 'from-image' });
  try {
    const scale = Math.min(1, (2 * maxEdge) / Math.max(bitmap.width, bitmap.height));
    const srcW = Math.max(1, Math.round(bitmap.width * scale));
    const srcH = Math.max(1, Math.round(bitmap.height * scale));
    const from = canvasContext(srcW, srcH);
    // JPEG has no alpha, so transparent areas of a PNG would turn black.
    from.context.fillStyle = '#fff';
    from.context.fillRect(0, 0, srcW, srcH);
    from.context.drawImage(bitmap, 0, 0, srcW, srcH);
    const pixels = from.context.getImageData(0, 0, srcW, srcH);

    const { width, height } = flatSize(quad, srcW, srcH, maxEdge);
    const flat = canvasContext(width, height);
    const out = flat.context.createImageData(width, height);
    const corners = [
      { x: 0, y: 0 },
      { x: width, y: 0 },
      { x: width, y: height },
      { x: 0, y: height },
    ];
    const h = homography(corners, quad.map((p) => ({ x: p.x * srcW, y: p.y * srcH })));
    warpPixels(pixels.data, srcW, srcH, out.data, width, height, h);
    flat.context.putImageData(out, 0, 0);

    const turned = turnedCanvas(width, height, quarterTurns);
    const result = canvasContext(turned.width, turned.height);
    result.context.translate(turned.width / 2, turned.height / 2);
    result.context.rotate(turned.angle);
    result.context.drawImage(flat.canvas, -width / 2, -height / 2);
    return await canvasToJpeg(result.canvas);
  } finally {
    bitmap.close();
  }
}
