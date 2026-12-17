import { cropRect, placePhoto, turnedCanvas, type CropBox, type QuarterTurns } from './cropBox';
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
// turns rotate the cropped region clockwise after the crop. A straighten angle
// (degrees, clockwise) turns the photo about its centre before the box is cut
// from it; the corners that turn in are filled white.
export async function cropToJpeg(
  source: Blob,
  box: CropBox,
  quarterTurns: QuarterTurns = 0,
  straightenDegrees = 0,
): Promise<Blob> {
  const bitmap = await createImageBitmap(source, { imageOrientation: 'from-image' });
  try {
    const rect = cropRect(box, bitmap.width, bitmap.height, maxEdge);
    const { width, height } = rect;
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
    const { scale, dx, dy } = placePhoto(rect, bitmap.width, bitmap.height);
    context.scale(scale, scale);
    context.translate(dx, dy);
    context.rotate((straightenDegrees * Math.PI) / 180);
    context.drawImage(bitmap, -bitmap.width / 2, -bitmap.height / 2);
    return await canvasToJpeg(canvas);
  } finally {
    bitmap.close();
  }
}
