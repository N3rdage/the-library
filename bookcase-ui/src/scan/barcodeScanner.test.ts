import { describe, expect, it } from 'vitest';
import { chooseScanner } from './barcodeScanner';

describe('chooseScanner', () => {
  it('uses the browser detector where the window has one', () => {
    expect(chooseScanner({ BarcodeDetector: class {} })).toBe('barcode-detector');
  });

  it('falls back to html5-qrcode without one', () => {
    expect(chooseScanner({})).toBe('html5-qrcode');
    expect(chooseScanner({ BarcodeDetector: undefined })).toBe('html5-qrcode');
  });
});
