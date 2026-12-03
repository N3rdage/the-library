import { describe, expect, it } from 'vitest';
import { chooseScanner } from './barcodeScanner';

function detector(formats: string[] | Error) {
  return class {
    static getSupportedFormats() {
      return formats instanceof Error ? Promise.reject(formats) : Promise.resolve(formats);
    }
  };
}

describe('chooseScanner', () => {
  it('uses the browser detector where it reads EAN-13', async () => {
    expect(await chooseScanner({ BarcodeDetector: detector(['qr_code', 'ean_13']) })).toBe('barcode-detector');
  });

  it('falls back to html5-qrcode when the detector cannot read EAN-13', async () => {
    expect(await chooseScanner({ BarcodeDetector: detector(['qr_code']) })).toBe('html5-qrcode');
    expect(await chooseScanner({ BarcodeDetector: detector(new Error('unsupported')) })).toBe('html5-qrcode');
    expect(await chooseScanner({ BarcodeDetector: class {} })).toBe('html5-qrcode');
  });

  it('falls back to html5-qrcode without a detector', async () => {
    expect(await chooseScanner({})).toBe('html5-qrcode');
    expect(await chooseScanner({ BarcodeDetector: undefined })).toBe('html5-qrcode');
  });
});
