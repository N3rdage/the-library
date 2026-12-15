import { cropRect, type CropBox } from './cropBox';
import { maxEdge } from './resizeJpeg';

const jpegQuality = 0.85;

// Draws the boxed region of the photo as a JPEG within the same limits as
// resizeToJpeg. The bitmap is read with its EXIF orientation applied, the same
// way the crop dialog shows it, so the box lands on what the user saw.
export async function cropToJpeg(source: Blob, box: CropBox): Promise<Blob> {
  const bitmap = await createImageBitmap(source, { imageOrientation: 'from-image' });
  try {
    const { sx, sy, sw, sh, width, height } = cropRect(box, bitmap.width, bitmap.height, maxEdge);
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext('2d');
    if (!context) throw new Error('A canvas is not available to crop the photo.');
    // JPEG has no alpha, so transparent areas of a PNG would turn black.
    context.fillStyle = '#fff';
    context.fillRect(0, 0, width, height);
    context.drawImage(bitmap, sx, sy, sw, sh, 0, 0, width, height);
    return await new Promise<Blob>((resolve, reject) => {
      canvas.toBlob(
        (blob) => (blob ? resolve(blob) : reject(new Error('The photo could not be cropped.'))),
        'image/jpeg',
        jpegQuality,
      );
    });
  } finally {
    bitmap.close();
  }
}
