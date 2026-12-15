import { fitWithin, maxEdge } from './resizeJpeg';

export interface Camera {
  capture(): Promise<Blob>;
  stop(): void;
}

// A live rear-camera preview inside host, kept running so one capture follows
// another until stop() releases it.
export async function startCamera(host: HTMLElement): Promise<Camera> {
  // Ideal sizes only, so any camera still opens. Photos are redrawn at maxEdge
  // anyway, but with no size asked many phones give 640x480.
  const stream = await navigator.mediaDevices.getUserMedia({
    video: { facingMode: 'environment', width: { ideal: 4096 }, height: { ideal: 4096 } },
  });
  const video = document.createElement('video');
  video.srcObject = stream;
  video.muted = true;
  video.setAttribute('playsinline', 'true');
  video.style.width = '100%';
  host.appendChild(video);
  const stop = () => {
    stream.getTracks().forEach((track) => track.stop());
    video.remove();
  };
  try {
    await video.play();
  } catch (error) {
    stop();
    throw error;
  }
  return {
    stop,
    capture() {
      const { width, height } = fitWithin(video.videoWidth, video.videoHeight, maxEdge);
      const canvas = document.createElement('canvas');
      canvas.width = width;
      canvas.height = height;
      const context = canvas.getContext('2d');
      if (!context) return Promise.reject(new Error('A canvas is not available to capture the photo.'));
      context.drawImage(video, 0, 0, width, height);
      return new Promise<Blob>((resolve, reject) => {
        canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('The photo could not be converted.'))), 'image/jpeg', 0.85);
      });
    },
  };
}
