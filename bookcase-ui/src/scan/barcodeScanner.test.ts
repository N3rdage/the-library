import { describe, expect, it } from 'vitest';
import { chooseScanner, fallbackScanConfig } from './barcodeScanner';

const baseCss = Object.values(
  import.meta.glob<string>('../theme/base.css', { query: '?raw', import: 'default', eager: true }),
)[0]!;

// The legacy page's limits: a short, wide view, shorter again on a phone.
describe('the camera view', () => {
  it('is capped at the legacy page height, and lower on a phone', () => {
    const rules = baseCss.slice(baseCss.indexOf('.bc-camera {'));
    expect(rules).toMatch(/\.bc-camera \{[^}]*max-height: 250px;/);
    expect(rules).toMatch(/\.bc-camera video \{[^}]*max-height: 220px;[^}]*object-fit: cover;/);
    expect(rules).toMatch(/@media \(max-width: 767\.98px\) \{[^@]*\.bc-camera video \{[^}]*max-height: 170px;/);
  });

  it('asks the fallback scanner for a wide frame and a barcode-shaped box', () => {
    expect(fallbackScanConfig).toMatchObject({ aspectRatio: 2, qrbox: { width: 280, height: 80 } });
  });
});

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
