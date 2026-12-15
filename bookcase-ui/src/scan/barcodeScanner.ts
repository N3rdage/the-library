import { looksLikeIsbn, normaliseIsbn } from '../pages/addBookRules';

export type ScannerKind = 'barcode-detector' | 'html5-qrcode';
export type StopScan = () => Promise<void>;

interface Detector {
  detect(source: HTMLVideoElement): Promise<{ rawValue: string }[]>;
}
type DetectorConstructor = (new (options: { formats: string[] }) => Detector) & {
  getSupportedFormats?: () => Promise<string[]>;
};

// The browser's own detector where it has one that reads EAN-13, the barcode
// an ISBN is printed as (Chrome on Android); else the html5-qrcode library,
// which is only loaded when it is chosen. Desktop Chrome can have the detector
// without EAN-13.
export async function chooseScanner(win: object): Promise<ScannerKind> {
  if (!('BarcodeDetector' in win) || typeof win.BarcodeDetector !== 'function') return 'html5-qrcode';
  const formats: string[] | undefined = await (win.BarcodeDetector as DetectorConstructor)
    .getSupportedFormats?.()
    .catch((): string[] => []);
  return formats?.includes('ean_13') ? 'barcode-detector' : 'html5-qrcode';
}

async function startDetector(host: HTMLElement, onCode: (code: string) => void): Promise<StopScan> {
  const Detect = (window as unknown as { BarcodeDetector: DetectorConstructor }).BarcodeDetector;
  const detector = new Detect({ formats: ['ean_13'] });
  const stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } });
  const video = document.createElement('video');
  video.srcObject = stream;
  video.muted = true;
  video.setAttribute('playsinline', 'true');
  video.style.width = '100%';
  host.appendChild(video);
  const timer = setInterval(() => {
    detector.detect(video).then(
      (found) => {
        if (found[0]) onCode(found[0].rawValue);
      },
      () => undefined,
    );
  }, 250);
  const stop: StopScan = () => {
    clearInterval(timer);
    stream.getTracks().forEach((track) => track.stop());
    video.remove();
    return Promise.resolve();
  };
  try {
    await video.play();
  } catch (error) {
    await stop();
    throw error;
  }
  return stop;
}

// Wide and short, the shape of a book's barcode: a box to aim at, and a camera
// frame that suits the short camera view.
export const fallbackScanConfig = { fps: 10, qrbox: { width: 280, height: 80 }, aspectRatio: 2.0 };

async function startFallback(host: HTMLElement, onCode: (code: string) => void): Promise<StopScan> {
  const { Html5Qrcode, Html5QrcodeSupportedFormats } = await import('html5-qrcode');
  const scanner = new Html5Qrcode(host.id, { verbose: false, formatsToSupport: [Html5QrcodeSupportedFormats.EAN_13] });
  await scanner.start({ facingMode: 'environment' }, fallbackScanConfig, onCode, () => undefined);
  return async () => {
    await scanner.stop();
    scanner.clear();
  };
}

// Reads ISBN-shaped codes into the host element (which needs an id for the
// fallback) until the returned function stops the camera.
export async function startScan(host: HTMLElement, onIsbn: (isbn: string) => void): Promise<StopScan> {
  const onCode = (code: string) => {
    if (looksLikeIsbn(code)) onIsbn(normaliseIsbn(code));
  };
  return (await chooseScanner(window)) === 'barcode-detector' ? startDetector(host, onCode) : startFallback(host, onCode);
}
