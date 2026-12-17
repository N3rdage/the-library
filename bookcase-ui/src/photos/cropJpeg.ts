import { cropRect, turnedCanvas, type CropBox, type QuarterTurns } from './cropBox';
import { maxEdge } from './resizeJpeg';

const jpegQuality = 0.85;

export function canvasToJpeg(canvas: HTMLCanvasElement): Promise<Blob> {
  return new Promise<Blob>((resolve, reject) => {
    canvas.toBlob(
      (blob) => (blob ? resolve(blob) : reject(new Error('The photo could not be cropped.'))),
      'image/jpeg',
      jpegQuality,
    );
  });
}

// Draws the boxed region of the photo as a JPEG within the same limits as
// resizeToJpeg. The bitmap is read with its EXIF orientation applied, the same
// way the crop dialog shows it, so the box lands on what the user saw. Quarter
// turns rotate the cropped region clockwise after the crop.
export async function cropToJpeg(source: Blob, box: CropBox, quarterTurns: QuarterTurns = 0): Promise<Blob> {
  const bitmap = await createImageBitmap(source, { imageOrientation: 'from-image' });
  try {
    const { sx, sy, sw, sh, width, height } = cropRect(box, bitmap.width, bitmap.height, maxEdge);
    const turned = turnedCanvas(width, height, quarterTurns);
    const canvas = document.createElement('canvas');
    canvas.width = turned.width;
    canvas.height = turned.height;
    const context = canvas.getContext('2d');
    if (!context) throw new Error('A canvas is not available to crop the photo.');
    // JPEG has no alpha, so transparent areas of a PNG would turn black.
    context.fillStyle = '#fff';
    context.fillRect(0, 0, turned.width, turned.height);
    context.translate(turned.width / 2, turned.height / 2);
    context.rotate(turned.angle);
    context.drawImage(bitmap, sx, sy, sw, sh, -width / 2, -height / 2, width, height);
    return await canvasToJpeg(canvas);
  } finally {
    bitmap.close();
  }
}
